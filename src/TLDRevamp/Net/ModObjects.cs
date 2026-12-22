using System;
using System.Collections.Generic;
using System.Text;
using TLDRevamp.Multiplayer;
using UnityEngine;

namespace TLDRevamp.Net
{
    /// The session side of the modding API (TLDRevamp.Multiplayer.MpApi, docs/MODDING-MULTIPLAYER.md): other mods' own
    /// objects, shared with the same rules as the game's (Entities), but on their own path — a mod object has no game
    /// save script, so it never enters the game's record groups, the far store or the leases.
    ///  - Share: the creator sends the type key and the first record; the host assigns an id, keeps the record (for
    ///    joiners) and sends it to everyone, who build the object through the mod's factory.
    ///  - One owner per object, with an epoch (as Entities): records and poses from an older owner are ignored. The
    ///    owner's machine runs the object; copies are kinematic. A player who leaves hands their objects to the host.
    ///  - Edits go to the owner, who decides (SharedType.OnEdit); an accepted edit sends a new record to everyone, or,
    ///    for a type that replays its edits (SharedType.ReplayEdits), the edit itself: every copy runs the same OnEdit
    ///    and checks its result against the owner's (EditChain). The host keeps those edits for later copies.
    ///  - Poses (SharedType.SyncPose): the owner sends them while the object moves; copies play them back through a
    ///    PoseInterpolator, like car copies.
    ///  - State records (SharedType.HasState): the owner sends small state when it changes, at most StateHz; the host
    ///    passes it to players within StateRange and gives a player who comes within range the latest.
    ///  - The far store (SharedType.ViewRange): the host keeps every record; a player's machine has a copy only while
    ///    the player is near (ServerInterestTick). An owner far away hands the object to the nearest player, or the host.
    ///  - Session-wide settings (MpApi.RegisterSetting): the host's values go to every player, at join and on change.
    ///  - The host checks everything from players before it is passed on: a registered type with the same version,
    ///    size caps, rates, finite positions, the sender being the owner. A broken or hostile record can't reach a
    ///    mod's reader as anything but bytes, and the reader never throws (RecordReader.Bad).
    /// Mods must match at join (MpServer Hello, ModCheck): the same mod ids, versions and DLL hashes.
    public sealed class ModObjects : MpApi.IBackend
    {
        internal static System.Collections.Generic.IEnumerable<(string Id, string File)> ObservedMods { get { foreach (var mod in MpApi.Mods) yield return (mod.Id, mod.File); } }
        // client → server, server → client (one id per direction where the layout is the same)
        public const byte ModShare = 70;      // c→s: u32 tag, str key, u8 ver, pos, rot, bytes record
        public const byte ModAssigned = 71;   // s→c: u32 tag, u32 id, u32 epoch
        public const byte ModAdd = 72;        // s→c: u32 id, varint owner, u32 epoch, str key, u8 ver, u8 flags, pos, rot, bytes record, bytes state, u32 seq
        public const byte ModRecord = 73;     // c→s / s→c: u32 id, u32 epoch, pos, rot, bytes record, u32 seq
        public const byte ModEdit = 74;       // c→s: u32 id, bytes edit.  s→owner: u32 id, varint from, bytes edit
        public const byte ModOwner = 75;      // s→c: u32 id, varint owner, u32 epoch
        public const byte ModRemove = 76;     // c→s / s→c: u32 id
        public const byte ModPose = 77;       // c→s / s→c (unreliable): u32 id, u32 epoch, stamp, pos, rot, vel
        public const byte ModEvent = 78;      // c→s: str key, u8 target, u32 about, bytes.  s→c: str key, varint from, u32 about, bytes
        public const byte ModClaim = 79;      // c→s: u32 id
        public const byte ModClock = 80;      // c→s: f64 clientT.  s→c: f64 clientT, f64 hostT
        // API 2 (81 is ModsNeeded; 82–83 are retired)
        public const byte ModState = 87;      // c→s / s→c: u32 id, u32 epoch, bytes state
        public const byte ModStore = 88;      // s→c: u32 id (the copy here goes into the far store)
        public const byte ModSetting = 89;    // s→c: varint n, n × (str key, str value)
        // API 6: replayed edits (EditChain)
        public const byte ModEdited = 114;    // owner→s / s→c: u32 id, u32 epoch, u32 seq, varint from, f64 time, u64 hash, bytes edit
        public const byte ModResync = 115;    // c→s: u32 id.  s→c: u32 id, varint from, u8 kind (ResyncSend: send your record; ResyncDone: the history you asked for ends here)
        internal static readonly byte ResyncSend = 0, ResyncDone = 1;   // ModResync kinds (not message types: no const)

        public static bool IsModMessage(byte t) => t >= ModShare && t <= ModClock || t >= ModState && t <= ModSetting || t == ModEdited || t == ModResync;
        public static int MaxObjectsPerPlayer = 1000;
        public static float RecordMinInterval = 0.2f;   // the owner merges record changes to at most 5 a second per object
        public static float PoseKeepAliveS = 2f;
        public static long Shared, Added, AddMissingType, AddFailed, Records, Edits, EditsRefused, Poses, Events, Dropped, OwnerChanges, Removes;
        public static long States, StatesIn, Placed, StoredHere, StoresSent, PlacesSent, SettingsIn, SettingsSent, StatesForwarded, StatesHeld;
        public static long EditsForwarded, EditsReplayed, ReplayRefused, ReplayMismatch, ReplayGaps, ResyncsAsked, ResyncsServed, KeptSent, KeptDropped, HistoriesSent, EditsHeld, ResyncsRefused;
        /// Copies' replays that came to another record than the owner's, per type: past MismatchWarnAt the log says so once.
        private static readonly Dictionary<string, int> MismatchByType = new Dictionary<string, int>();
        public static int MismatchWarnAt = 5;
        /// A copy waiting for a whole record asks its owner again after this long.
        public static float ResyncRetryS = 3f;
        /// The far store's margin: a copy goes when its player is this many times ViewRange away (it came at ViewRange).
        public static float StoreMargin = 1.25f;
        public static float InterestInterval = 0.5f, SettingsInterval = 1f;
        public static string LastDrop = "";
        /// A joiner's mod session starts only once its Ready has gone to the host (ModSessionGate): shares sent before
        /// it were dropped by the host and never sent again.
        public static bool StartAfterReady = true;
        /// A stop with no session (hosting and joining stop first) leaves the objects mods shared before the session
        /// (ModSessionGate.ResetOnStop): they go out when it starts.
        public static bool KeepWithoutSession = true;

        internal static readonly ModObjects I = new ModObjects();
        private static readonly NetWriter W = new NetWriter();

        public static void Install() { MpApi.Backend = I; }

        // ------------------------------------------------------------------ IBackend

        public bool InSession => Entities.InSession;
        public bool IsHost => Entities.IsHost;
        public int MyPlayerId => Entities.MyId < 0 ? 0 : Entities.MyId;
        public double SessionTime => double.IsNaN(_editTime) ? ClockTime : _editTime;
        // while OnEdit runs: the owner's time of the edit, the same on every machine that replays it
        private static double _editTime = double.NaN;
        internal static double ClockTime => Time.realtimeSinceStartupAsDouble + (Mp.Client != null ? _clockOffset : 0.0);
        internal static void ResetClock(double offset = 0)
        {
            _clockOffset = offset; _clockBestRtt = double.MaxValue; _clockSent = 0; _clockAt = -100f;
        }
        public IReadOnlyList<PlayerInfo> Players
        {
            get
            {
                _players.Clear();
                _players.Add(new PlayerInfo(MyPlayerId, Session.MyName()));
                foreach (var kv in RemotePlayers.Names()) _players.Add(new PlayerInfo(kv.Key, kv.Value));
                return _players;
            }
        }
        private readonly List<PlayerInfo> _players = new List<PlayerInfo>();

        public void Log(string line) => Plugin.Log.LogInfo(line);

        public void Share(SharedObject so)
        {
            if (!InSession || !_started) return;   // local for now; shared when this machine hosts (SessionStart)
            SendShare(so);
        }

        public bool RequestEdit(SharedObject so, Action<RecordWriter> write)
        {
            if (so.Removed || so.Type == null) return false;
            var w = new RecordWriter();
            write?.Invoke(w);
            if (w.Length > so.Type.MaxEditBytes) { Drop($"edit on {so} is {w.Length} bytes (max {so.Type.MaxEditBytes})"); return false; }
            if (so.IsMine || !InSession)
            {
                return ApplyEdit(so, w.Buf, w.Length, MyPlayerId);
            }
            if (so.Id == 0) return false;
            W.Reset(); W.U8(ModEdit); W.U32(so.Id); WriteBytes(W, w.Buf, w.Length);
            ToServer(W, true);
            return true;
        }

        public void RequestOwnership(SharedObject so)
        {
            if (so.Removed || so.IsMine || so.Id == 0 || !InSession) return;
            W.Reset(); W.U8(ModClaim); W.U32(so.Id);
            ToServer(W, true);
        }

        public void Remove(SharedObject so)
        {
            if (so.Removed) return;
            if (InSession && !so.IsMine) { Log($"mods: {so}: only its owner removes it (ask the owner with an edit)"); return; }
            if (InSession && so.Id != 0) { W.Reset(); W.U8(ModRemove); W.U32(so.Id); ToServer(W, true); }
            // pending (no id yet): ModAssigned finds it removed and removes it on the host
            RemoveHere(so);
        }

        public bool SendEvent(string key, byte[] data, EventTarget target, SharedObject about)
        {
            if (target == EventTarget.Owner && (about == null || about.Id == 0)) return false;
            W.Reset(); W.U8(ModEvent); W.Str(key); W.U8((byte)target); W.U32(about?.Id ?? 0); WriteBytes(W, data, data.Length);
            ToServer(W, true);
            return true;
        }

        public uint WorldObjectId(GameObject go) => EntityModApi.NetIdOf(go);
        public GameObject FindWorldObject(uint id) => EntityModApi.GameObjectOf(id);
        public bool ShareWorldObject(GameObject go) => EntityModApi.ShareGameObject(go);
        public bool SimulatedHere(GameObject go) => EntityModApi.SimulatedHere(go);
        public bool SetObjectData(string modId, GameObject go, byte[] data) => ObjectData.Set(modId, go, data);
        public byte[] GetObjectData(string modId, GameObject go) => ObjectData.Get(modId, go);

        // ------------------------------------------------------------------ local side

        private sealed class Local
        {
            public PoseInterpolator Ip;
            public readonly List<KeyValuePair<Rigidbody, bool>> Kinematic = new List<KeyValuePair<Rigidbody, bool>>();
            public float PoseAcc, PoseSentAt = -100f, RecordAt = -100f;
            public Vector3d SentPos; public Quaternion SentRot = Quaternion.identity; public bool HasSent;
            public Vector3d PrevPos; public bool HasPrev;
            public float StateAcc; public byte[] LastState;
            public int ChainEdits, ChainBytes, RecordBytes;   // the owner's edits forwarded since its last whole record
            // edits that came to this machine as the new owner before it caught up with the host's history (Behind)
            public readonly List<KeyValuePair<byte[], int>> Held = new List<KeyValuePair<byte[], int>>();
        }

        private static readonly Dictionary<SharedObject, Local> Locals = new Dictionary<SharedObject, Local>();
        private static readonly Dictionary<uint, SharedObject> PendingByTag = new Dictionary<uint, SharedObject>();
        private static uint _tag;
        private static bool _started;
        private static double _clockOffset; private static double _clockBestRtt = double.MaxValue; private static float _clockAt = -100f, _clockBestAt;
        private static int _clockSent;

        private static Local L(SharedObject so)
        {
            if (!Locals.TryGetValue(so, out var l)) Locals[so] = l = new Local();
            return l;
        }

        private static void SendShare(SharedObject so)
        {
            if (so.Removed || so.GameObject == null || so.Id != 0 || PendingByTag.ContainsValue(so)) return;
            if (!WriteRecord(so, out var rec)) return;
            so.LocalTag = ++_tag;
            so.Owner = I.MyPlayerId;
            so.Seq = 0; so.Behind = false;   // the host starts the record at version 0
            var lo = L(so); lo.ChainEdits = 0; lo.ChainBytes = 0; lo.RecordBytes = rec.Length;
            PendingByTag[so.LocalTag] = so;
            var t = so.GameObject.transform;
            W.Reset(); W.U8(ModShare); W.U32(so.LocalTag); W.Str(so.Type.Key); W.U8(so.Type.Version);
            WriteWorldPose(W, t.position, t.rotation);
            WriteBytes(W, rec, rec.Length);
            ToServer(W, true);
            Shared++;
        }

        private static bool WriteRecord(SharedObject so, out byte[] rec)
        {
            rec = null;
            var w = new RecordWriter();
            try { so.Type.Write(so.GameObject, w); }
            catch (Exception e) { Drop($"{so.Type.Key}.Write threw: {e}"); return false; }
            if (w.Length > so.Type.MaxRecordBytes) { Drop($"{so} record is {w.Length} bytes (max {so.Type.MaxRecordBytes}): stays local"); return false; }
            rec = w.ToArray();
            return true;
        }

        /// The owner applies an edit (or this machine alone): accepted, it goes to the copies as a new record or, for a
        /// type that replays its edits, as the edit itself (Forward).
        private static bool ApplyEdit(SharedObject so, byte[] edit, int len, int from)
        {
            // a new owner still catching up with the host's history: the edit waits for it (ResyncDone), applied on
            // the record everyone has, not on this machine's older one
            if (so.Behind && so.IsMine && so.Type.ReplayEdits && InSessionNow)
            {
                var held = L(so).Held;
                if (held.Count >= 256) { EditsRefused++; return false; }
                var copy = new byte[len]; Buffer.BlockCopy(edit, 0, copy, 0, len);
                held.Add(new KeyValuePair<byte[], int>(copy, from)); EditsHeld++;
                return true;
            }
            double t = ClockTime;
            if (!RunEdit(so, edit, len, from, t)) { EditsRefused++; return false; }
            Edits++;
            if (!Forward(so, edit, len, from, t)) so.RecordDirty = true;
            return true;
        }

        /// The type's OnEdit, with MpApi.SessionTime held at the edit's time `t` (the owner's, on every machine).
        private static bool RunEdit(SharedObject so, byte[] edit, int len, int from, double t)
        {
            double before = _editTime;   // an OnEdit that edits another object runs this again inside
            _editTime = t;
            try { return so.Type.OnEdit(so, new RecordReader(edit, 0, len), from); }
            catch (Exception e) { Drop($"{so.Type.Key}.OnEdit threw: {e}"); return false; }
            finally { _editTime = before; }
        }

        /// The owner: an accepted edit to every copy as the edit itself, with the record's next version and a hash of
        /// the record it gave. False: the whole record goes instead (not a replaying type, not shared yet, a change of
        /// the owner's own still unsent, or enough edits since the last whole record: EditChain.Forward).
        private static bool Forward(SharedObject so, byte[] edit, int len, int from, double t)
        {
            if (!so.Type.ReplayEdits || !InSessionNow || !_started || so.Id == 0 || !so.IsMine || so.Removed || so.RecordDirty || so.Behind || so.GameObject == null) return false;
            var l = L(so);
            if (!EditChain.Forward(l.ChainEdits, l.ChainBytes, len, l.RecordBytes)) return false;
            if (!WriteRecord(so, out var rec)) return false;
            so.Seq++;
            l.ChainEdits++; l.ChainBytes += len;
            W.Reset(); W.U8(ModEdited); W.U32(so.Id); W.U32(so.Epoch); W.U32(so.Seq); W.VarU32((uint)Math.Max(0, from)); W.F64(t);
            W.U64(EditChain.Hash(rec, rec.Length)); WriteBytes(W, edit, len);
            ToServer(W, true);
            EditsForwarded++;
            return true;
        }

        private static bool InSessionNow => Entities.InSession;

        /// A copy that can't follow the edits (a gap, a refusal, another result) waits for the whole record; CopyTick asks
        /// the owner for it, now and again every ResyncRetryS until it comes (not from here: this can run inside the
        /// host's own relay, which is still writing W).
        private static void Behind(SharedObject so, string why)
        {
            if (!so.Behind && ResyncsAsked < 20) Plugin.Log.LogInfo($"mods: {so}: {why}; waiting for the whole record");
            so.Behind = true; so.ResyncAskedAt = -100f;
        }

        /// A new owner has the host's history (ResyncDone): it runs the object from the record everyone has, and the
        /// edits that came meanwhile are applied now, in order. Then its record goes to everyone once: the last owner may
        /// have applied edits of its own after it lost the object (the host refused them), and it comes back in step.
        private static void CaughtUp(SharedObject so)
        {
            so.Behind = false;
            so.RecordDirty = true;
            if (!Locals.TryGetValue(so, out var l) || l.Held.Count == 0) return;
            var held = l.Held.ToArray(); l.Held.Clear();
            foreach (var h in held) ApplyEdit(so, h.Key, h.Key.Length, h.Value);
        }

        /// A copy's replay came to another record than the owner's: counted per type, and said once in the log when it
        /// keeps happening (its OnEdit isn't deterministic, or its record changes outside OnEdit).
        private static void Mismatched(SharedObject so)
        {
            ReplayMismatch++;
            MismatchByType.TryGetValue(so.Type.Key, out int n);
            MismatchByType[so.Type.Key] = ++n;
            if (n == MismatchWarnAt)
                Plugin.Log.LogWarning($"[anomaly] mods: {so.Type.Key}: {n} replayed edits came to another record than the owner's. Its OnEdit is not the same on every machine, or its record changes outside OnEdit; each such edit costs a whole record (SharedType.ReplayEdits)");
        }

        private static void RemoveHere(SharedObject so)
        {
            if (so.Removed) return;
            so.Removed = true; Removes++;
            try { so.Type.OnRemoved(so); }
            catch (Exception e) { Drop($"{so.Type.Key}.OnRemoved threw: {e}"); }
            MpApi.Local.Remove(so); Locals.Remove(so);
        }

        /// Once per frame (Mp.Tick).
        public static void Tick()
        {
            float t = Time.realtimeSinceStartup;
            if (Mp.Client != null && SessionLog.Sid != null && (_clockSent < 10 ? t - _clockAt > 1f : t - _clockAt > 5f))
            {
                _clockAt = t; _clockSent++;
                W.Reset(); W.U8(ModClock); W.F64(Time.realtimeSinceStartupAsDouble);
                ToServer(W, true);
            }
            bool now = ModSessionGate.MayStart(Entities.InSession, mainscript.s != null && mainscript.s.player != null,
                Mp.Client != null && !Entities.IsHost, Mp.Client != null && Mp.Client.Ready, StartAfterReady);
            if (now && !_started) SessionStart();
            if (!_started) return;
            if (I.IsHost) ServerTick(Time.unscaledDeltaTime);
            int me = I.MyPlayerId;
            var list = MpApi.Local;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var so = list[i];
                if (so.GameObject == null) { if (so.Owner == me) I.Remove(so); else { so.Removed = true; list.RemoveAt(i); Locals.Remove(so); } continue; }
                if (so.Id == 0) continue;
                if (so.Owner == me) OwnerTick(so, t);
                else CopyTick(so);
            }
        }

        private static void OwnerTick(SharedObject so, float t)
        {
            var l = L(so);
            // a new owner catching up: it asks the host for the history (again every ResyncRetryS) and sends no record of
            // its own until it has it (that would be this machine's older state, taken as the truth everywhere)
            if (so.Behind && so.Type.ReplayEdits)
            {
                if (t - so.ResyncAskedAt >= ResyncRetryS)
                {
                    so.ResyncAskedAt = t; ResyncsAsked++;
                    W.Reset(); W.U8(ModResync); W.U32(so.Id); ToServer(W, true);
                }
            }
            else if (so.RecordDirty && t - l.RecordAt >= RecordMinInterval)
            {
                so.RecordDirty = false; l.RecordAt = t;
                if (WriteRecord(so, out var rec))
                {
                    var tr = so.GameObject.transform;
                    so.Seq++; l.ChainEdits = 0; l.ChainBytes = 0; l.RecordBytes = rec.Length;
                    W.Reset(); W.U8(ModRecord); W.U32(so.Id); W.U32(so.Epoch); WriteWorldPose(W, tr.position, tr.rotation); WriteBytes(W, rec, rec.Length); W.U32(so.Seq);
                    ToServer(W, true);
                    Records++;
                }
            }
            if (so.Type.HasState)
            {
                l.StateAcc += Time.unscaledDeltaTime;
                if (l.StateAcc >= 1f / Mathf.Clamp(so.Type.StateHz, 0.5f, 20f))
                {
                    l.StateAcc = 0f;
                    var sw = new RecordWriter(64);
                    bool ok = true;
                    try { so.Type.WriteState(so.GameObject, sw); }
                    catch (Exception e) { Drop($"{so.Type.Key}.WriteState threw: {e}"); ok = false; }
                    if (ok && sw.Length > so.Type.MaxStateBytes) { Drop($"{so} state is {sw.Length} bytes (max {so.Type.MaxStateBytes}): not sent"); ok = false; }
                    if (ok && !SameBytes(l.LastState, sw.Buf, sw.Length))
                    {
                        l.LastState = sw.ToArray();
                        W.Reset(); W.U8(ModState); W.U32(so.Id); W.U32(so.Epoch); WriteBytes(W, sw.Buf, sw.Length);
                        ToServer(W, true);
                        States++;
                    }
                }
            }
            if (!so.Type.SyncPose || so.GameObject.transform.parent != null) return;
            float hz = Mathf.Clamp(so.Type.PoseHz, 0.5f, 20f);
            l.PoseAcc += Time.unscaledDeltaTime;
            if (l.PoseAcc < 1f / hz) return;
            float dt = l.PoseAcc; l.PoseAcc = 0f;
            var tf = so.GameObject.transform;
            var g = mainscript.GlobalFromUnityPos(tf.position);
            var vel = l.HasPrev ? (Vector3)(g - l.PrevPos) / Mathf.Max(1e-3f, dt) : Vector3.zero;
            var rb = so.GameObject.GetComponent<Rigidbody>();
            if (rb != null && !rb.isKinematic) vel = rb.velocity;
            l.PrevPos = g; l.HasPrev = true;
            bool moved = !l.HasSent || (g - l.SentPos).sqrMagnitude > 1e-4 || Quaternion.Angle(tf.rotation, l.SentRot) > 0.5f;
            if (!moved && t - l.PoseSentAt < PoseKeepAliveS) return;
            l.SentPos = g; l.SentRot = tf.rotation; l.HasSent = true; l.PoseSentAt = t;
            W.Reset(); W.U8(ModPose); W.U32(so.Id); W.U32(so.Epoch); Protocol.WriteStamp(W, Time.realtimeSinceStartupAsDouble);
            W.F64(g.x); W.F64(g.y); W.F64(g.z); WriteRot(W, tf.rotation); W.F32(vel.x); W.F32(vel.y); W.F32(vel.z);
            ToServer(W, false);
            Poses++;
        }

        private static void CopyTick(SharedObject so)
        {
            if (so.Behind && Time.realtimeSinceStartup - so.ResyncAskedAt >= ResyncRetryS)
            {
                so.ResyncAskedAt = Time.realtimeSinceStartup; ResyncsAsked++;
                W.Reset(); W.U8(ModResync); W.U32(so.Id); ToServer(W, true);
            }
            if (!so.Type.SyncPose || so.GameObject.transform.parent != null) return;
            var l = L(so);
            if (l.Ip == null || !l.Ip.Ready) return;
            l.Ip.Evaluate(Time.realtimeSinceStartupAsDouble, Time.unscaledDeltaTime, out var g, out var rot);
            var tf = so.GameObject.transform;
            tf.SetPositionAndRotation(mainscript.UnityPosFromGlobal(g), rot);
        }

        private static void SessionStart()
        {
            _started = true;
            Plugin.Log.LogInfo($"mods: session started ({MpApi.Mods.Count} mod(s), {MpApi.Types.Count} type(s), {MpApi.Local.Count} object(s) here)");
            // what this machine made before the session (a host's world) or while joining: shared now, owned here
            int me = I.MyPlayerId;
            foreach (var so in MpApi.Local.ToArray()) if (so.Id == 0 && !so.Removed) { so.Owner = me; SendShare(so); }
            MpApi.RaiseSessionStarted();
        }

        /// Session over (Mp.Stop). The host keeps every object where it is, as its own (copies become real objects); a
        /// client goes back to its own world, so everything shared there disappears from it.
        public static void Reset(bool wasHost, bool hadSession = true)
        {
            if (!ModSessionGate.ResetOnStop(hadSession, KeepWithoutSession)) return;
            bool was = _started;
            _started = false;
            PendingByTag.Clear();
            foreach (var so in MpApi.Local.ToArray())
            {
                if (wasHost)
                {
                    bool wasCopy = so.Owner != 0;
                    so.Id = 0; so.Epoch = 0; so.Owner = 0; so.RecordDirty = false; so.Seq = 0; so.Behind = false;
                    if (wasCopy && so.GameObject != null) { MakeOwned(so); Notify(so, true); }
                }
                else RemoveHere(so);
            }
            Locals.Clear();
            ServerReset();
            foreach (var st in MpApi.Settings)
            {
                if (st.FromHost) { st.FromHost = false; if (st.Own != null && st.Own != st.SafeGet()) st.SafeApply(st.Own); }
                st.Own = null; st.LastSent = null;
            }
            if (was) MpApi.RaiseSessionEnded();
        }

        private static void MakeCopy(SharedObject so)
        {
            var l = L(so);
            l.Ip = new PoseInterpolator { SendInterval = 1f / Mathf.Clamp(so.Type.PoseHz, 0.5f, 20f) };
            l.HasSent = false; l.HasPrev = false;
            if (!so.Type.KinematicCopies || so.GameObject == null) return;
            l.Kinematic.Clear();
            foreach (var rb in so.GameObject.GetComponentsInChildren<Rigidbody>(true))
            {
                l.Kinematic.Add(new KeyValuePair<Rigidbody, bool>(rb, rb.isKinematic));
                rb.isKinematic = true;
            }
        }

        private static void MakeOwned(SharedObject so)
        {
            if (!Locals.TryGetValue(so, out var l)) return;
            foreach (var kv in l.Kinematic) if (kv.Key != null) kv.Key.isKinematic = kv.Value;
            l.Kinematic.Clear();
            l.Ip = null; l.HasSent = false; l.HasPrev = false; l.LastState = null; l.StateAcc = 0f;
        }

        private static void Notify(SharedObject so, bool mine)
        {
            try { so.Type.OnOwnerChanged(so, mine); }
            catch (Exception e) { Drop($"{so.Type.Key}.OnOwnerChanged threw: {e}"); }
        }

        public static void ClientReceive(byte type, NetReader r)
        {
            switch (type)
            {
                case ModAssigned:
                {
                    uint tag = r.U32(), id = r.U32(), epoch = r.U32();
                    if (r.Bad || !PendingByTag.TryGetValue(tag, out var so)) return;
                    PendingByTag.Remove(tag);
                    so.Id = id; so.Epoch = epoch;
                    if (so.Removed) { W.Reset(); W.U8(ModRemove); W.U32(id); ToServer(W, true); }
                    break;
                }
                case ModAdd:
                {
                    uint id = r.U32(); int owner = (int)r.VarU32(); uint epoch = r.U32(); string key = r.Str(); byte ver = r.U8(); byte flags = r.U8();
                    ReadWorldPose(r, out var pos, out var rot);
                    var rec = ReadBytes(r, 1 << 20);
                    var state = ReadBytes(r, 1 << 16);
                    uint seq = r.U32();
                    if (r.Bad || rec == null) return;
                    if (MpApi.Find(id) != null) return;
                    if (!MpApi.Types.TryGetValue(key, out var st) || st.Version != ver)
                    {
                        AddMissingType++;
                        if (AddMissingType <= 20) Plugin.Log.LogWarning($"[anomaly] mods: object {id} of type {key} v{ver}: not registered here{(st != null ? " (v" + st.Version + ")" : "")} - no copy");
                        return;
                    }
                    GameObject go = null;
                    try { go = st.Create(new RecordReader(rec), pos, rot); }
                    catch (Exception e) { Plugin.Log.LogError($"mods: {key}.Create threw: {e}"); }
                    if (go == null) { AddFailed++; if (AddFailed <= 20) Plugin.Log.LogWarning($"mods: object {id} ({key}): the mod made nothing from its record"); return; }
                    if (go.transform.parent == null && go.GetComponent<visszarako>() == null)
                        go.AddComponent<visszarako>().rb = go.GetComponent<Rigidbody>() != null;   // moves with this machine's floating origin
                    var so = new SharedObject { Id = id, Type = st, GameObject = go, Owner = owner, Epoch = epoch, Seq = seq };
                    MpApi.Local.Add(so);
                    Added++;
                    if (state.Length > 0 && st.HasState)
                    {
                        try { st.ReadState(go, new RecordReader(state)); }
                        catch (Exception e) { Drop($"{key}.ReadState threw: {e}"); }
                        if (owner == I.MyPlayerId) L(so).LastState = state;   // the owner sends it again only when it changes
                    }
                    // the owner by arrival (the far store): the edits kept since the record follow, then ResyncDone; until
                    // then its edits wait (ApplyEdit) and it sends no record
                    if (owner == I.MyPlayerId && st.ReplayEdits) { so.Behind = true; so.ResyncAskedAt = Time.realtimeSinceStartup; }
                    if (owner == I.MyPlayerId) Notify(so, true);
                    else MakeCopy(so);
                    if ((flags & AddPlaced) != 0)
                    {
                        Placed++;
                        try { st.OnPlaced(so); } catch (Exception e) { Drop($"{key}.OnPlaced threw: {e}"); }
                    }
                    break;
                }
                case ModRecord:
                {
                    uint id = r.U32(), epoch = r.U32();
                    ReadWorldPose(r, out var pos, out var rot);
                    var rec = ReadBytes(r, 1 << 20);
                    uint seq = r.U32();
                    var so = MpApi.Find(id);
                    // a copy; or a new owner catching up, for whom only the host's history comes (records of the last owner
                    // came before its ModOwner, the host refuses later ones)
                    bool catchingUp = so != null && so.IsMine && so.Behind;
                    if (r.Bad || so == null || so.IsMine && !catchingUp || epoch < so.Epoch || so.GameObject == null) return;
                    try { so.Type.Read(so.GameObject, new RecordReader(rec)); }
                    catch (Exception e) { Drop($"{so.Type.Key}.Read threw: {e}"); }
                    so.Seq = seq;   // a whole record: the edits after it follow from here
                    if (!catchingUp) so.Behind = false;
                    if (!so.Type.SyncPose && so.GameObject.transform.parent == null) so.GameObject.transform.SetPositionAndRotation(pos, rot);
                    break;
                }
                case ModEdit:
                {
                    uint id = r.U32(); int from = (int)r.VarU32(); var edit = ReadBytes(r, 1 << 16);
                    var so = MpApi.Find(id);
                    if (r.Bad || so == null || !so.IsMine) { EditsRefused++; return; }
                    if (edit.Length > so.Type.MaxEditBytes) { EditsRefused++; return; }
                    ApplyEdit(so, edit, edit.Length, from);
                    break;
                }
                case ModEdited:
                {
                    // an edit the owner accepted: this copy runs the same OnEdit and must come to the owner's record. An
                    // owner gets one only as history: the edits kept since the record it was given with the object (it
                    // became the owner on arriving near it); its own never come back to it.
                    uint id = r.U32(); r.U32(); uint seq = r.U32(); int from = (int)r.VarU32(); double t = r.F64(); ulong hash = r.U64();
                    var edit = ReadBytes(r, 1 << 16);
                    var so = MpApi.Find(id);
                    if (r.Bad || so == null || so.Removed || so.GameObject == null || so.Behind && !so.IsMine) return;
                    var step = EditChain.Next(so.Seq, seq);
                    if (step == EditChain.Step.Old) return;
                    string bad = null;
                    if (step == EditChain.Step.Gap) { ReplayGaps++; bad = $"edit {seq} after {so.Seq}"; }
                    else if (!so.Type.ReplayEdits || edit.Length > so.Type.MaxEditBytes || !RunEdit(so, edit, edit.Length, from, t)) { ReplayRefused++; bad = $"edit {seq} refused here"; }
                    else if (!WriteRecord(so, out var rec) || EditChain.Hash(rec, rec.Length) != hash) { Mismatched(so); bad = $"edit {seq} gave another record than the owner's"; }
                    if (bad == null) { so.Seq = seq; EditsReplayed++; }
                    else if (so.IsMine) so.RecordDirty = true;   // the owner's record is the truth: everyone gets it
                    else Behind(so, bad);
                    break;
                }
                case ModResync:
                {
                    uint id = r.U32(); r.VarU32(); byte kind = r.U8();
                    var so = MpApi.Find(id);
                    if (r.Bad || so == null || !so.IsMine || so.Removed || !so.Type.ReplayEdits) return;
                    if (kind == ResyncDone) { if (so.Behind) CaughtUp(so); return; }
                    // a copy needs the whole record: it goes to everyone with the next OwnerTick
                    so.RecordDirty = true; ResyncsServed++;
                    break;
                }
                case ModOwner:
                {
                    uint id = r.U32(); int owner = (int)r.VarU32(); uint epoch = r.U32();
                    var so = MpApi.Find(id);
                    if (r.Bad || so == null || epoch <= so.Epoch) return;
                    bool wasMine = so.IsMine;
                    so.Owner = owner; so.Epoch = epoch; OwnerChanges++;
                    bool mine = so.IsMine;
                    if (mine && !wasMine)
                    {
                        // replayed edits: this machine may have missed one or come to another record (Behind), so it first takes
                        // the host's history (OwnerTick asks), and runs the object from there
                        if (so.Type.ReplayEdits) { so.Behind = true; so.ResyncAskedAt = -100f; }
                        MakeOwned(so); Notify(so, true);
                    }
                    else if (!mine && wasMine) { MakeCopy(so); Notify(so, false); }
                    break;
                }
                case ModRemove:
                {
                    uint id = r.U32();
                    var so = MpApi.Find(id);
                    if (!r.Bad && so != null) RemoveHere(so);
                    break;
                }
                case ModPose:
                {
                    uint id = r.U32(), epoch = r.U32(); double stamp = Protocol.ReadStamp(r);
                    var g = new Vector3d(r.F64(), r.F64(), r.F64()); var rot = ReadRot(r); var vel = new Vector3(r.F32(), r.F32(), r.F32());
                    var so = MpApi.Find(id);
                    if (r.Bad || so == null || so.IsMine || epoch < so.Epoch || !EntityNumbers.Finite(vel)) return;
                    var l = L(so);
                    if (l.Ip == null) MakeCopy(so);
                    l.Ip.Add(new PoseInterpolator.Sample { T = stamp, Pos = g, Rot = rot, Vel = vel }, Time.realtimeSinceStartupAsDouble);
                    break;
                }
                case ModEvent:
                {
                    string key = r.Str(); int from = (int)r.VarU32(); uint about = r.U32(); var data = ReadBytes(r, MpApi.MaxEventBytes);
                    if (r.Bad) return;
                    Events++;
                    MpApi.DeliverEvent(key, from, MpApi.Find(about), data);
                    break;
                }
                case ModState:
                {
                    uint id = r.U32(), epoch = r.U32(); var st = ReadBytes(r, 1 << 16);
                    var so = MpApi.Find(id);
                    if (r.Bad || so == null || so.IsMine || epoch < so.Epoch || so.GameObject == null) return;
                    StatesIn++;
                    try { so.Type.ReadState(so.GameObject, new RecordReader(st)); }
                    catch (Exception e) { Drop($"{so.Type.Key}.ReadState threw: {e}"); }
                    break;
                }
                case ModStore:
                {
                    uint id = r.U32();
                    var so = MpApi.Find(id);
                    if (r.Bad || so == null) return;
                    if (so.IsMine) { Drop($"{so}: told to store it while owning it, kept"); return; }
                    StoredHere++;
                    so.Stored = true;
                    try { so.Type.OnStored(so); } catch (Exception e) { Drop($"{so.Type.Key}.OnStored threw: {e}"); }
                    MpApi.Local.Remove(so); Locals.Remove(so);
                    break;
                }
                case ModSetting:
                {
                    uint n = r.VarU32();
                    for (uint i = 0; i < n && i < 4096 && !r.Bad; i++)
                    {
                        string key = r.Str(), v = r.Str();
                        if (r.Bad) break;
                        var st = MpApi.Settings.Find(x => x.Key == key);
                        if (st == null || I.IsHost || v.Length > MpApi.MaxSettingBytes) continue;
                        SettingsIn++;
                        if (!st.FromHost) { st.Own = st.SafeGet(); st.FromHost = true; }
                        if (v != st.SafeGet()) st.SafeApply(v);
                    }
                    break;
                }
                case ModClock:
                {
                    double sent = r.F64(), host = r.F64();
                    if (r.Bad) return;
                    double now = Time.realtimeSinceStartupAsDouble, rtt = now - sent;
                    if (rtt < 0 || rtt > 5) return;
                    // the least delayed answer is the truest (NTP's rule); an old best is let go after a minute (drift, a
                    // route change)
                    if (rtt <= _clockBestRtt * 1.2 || Time.realtimeSinceStartup - _clockBestAt > 60f)
                    {
                        _clockBestRtt = Math.Min(rtt, _clockBestRtt); _clockBestAt = Time.realtimeSinceStartup;
                        double off = host + rtt * 0.5 - now;
                        _clockOffset = _clockSent <= 1 ? off : _clockOffset + (off - _clockOffset) * 0.5;
                    }
                    break;
                }
            }
        }

        // ------------------------------------------------------------------ the host

        private sealed class SObj
        {
            public uint Id, Epoch; public int Owner; public string Key; public byte Ver;
            public Vector3d Pos; public Quaternion Rot = Quaternion.identity; public byte[] Record;
            public byte[] State; public int StateSeq;
            public SharedType Type;
            // replayed edits: the latest version and the stored record's, and the edits between them (ModEdited as sent)
            // for later copies
            public uint Seq, RecordSeq;
            public readonly List<byte[]> Kept = new List<byte[]>(); public int KeptBytes;
        }

        private sealed class Budget
        {
            public float Tokens, At;
            public bool Take(float perSecond, float burst)
            {
                float now = Time.realtimeSinceStartup;
                Tokens = Mathf.Min(burst, Tokens + (now - At) * perSecond); At = now;
                if (Tokens < 1f) return false;
                Tokens -= 1f;
                return true;
            }
        }

        private static readonly Dictionary<uint, SObj> Server = new Dictionary<uint, SObj>();
        private static readonly Dictionary<int, Budget> MsgBudget = new Dictionary<int, Budget>();
        private static readonly Dictionary<int, Budget> PoseBudget = new Dictionary<int, Budget>();
        private static readonly Dictionary<int, Budget> StateBudget = new Dictionary<int, Budget>();
        /// Which objects each player's machine has (the host is player 0), and which state of each it got last.
        private static readonly Dictionary<int, HashSet<uint>> Shown = new Dictionary<int, HashSet<uint>>();
        private static readonly Dictionary<int, Dictionary<uint, int>> StateSent = new Dictionary<int, Dictionary<uint, int>>();
        private static readonly List<KeyValuePair<int, Vector3d>> _where = new List<KeyValuePair<int, Vector3d>>();
        private static float _interestAcc, _settingsAcc;
        private static uint _nextId = 1;

        private static void ServerReset()
        {
            Server.Clear(); MsgBudget.Clear(); PoseBudget.Clear(); StateBudget.Clear(); Shown.Clear(); StateSent.Clear(); _nextId = 1;
            _interestAcc = 0f; _settingsAcc = 0f;
        }

        private static HashSet<uint> ShownTo(int player)
        {
            if (!Shown.TryGetValue(player, out var s)) Shown[player] = s = new HashSet<uint>();
            return s;
        }

        private static bool Spend(Dictionary<int, Budget> d, int player, float perSecond, float burst)
        {
            if (!d.TryGetValue(player, out var b)) d[player] = b = new Budget { Tokens = burst, At = Time.realtimeSinceStartup };
            return b.Take(perSecond, burst);
        }

        public static void ServerReceive(int from, byte type, NetReader r)
        {
            // reliable traffic: shares, records, edits, events, claims (60/s, bursts of 120); poses have their own budget
            if (type == ModPose ? !Spend(PoseBudget, from, 25f * 20f, 1000f) : type == ModState ? !Spend(StateBudget, from, 400f, 800f) : type != ModClock && !Spend(MsgBudget, from, 60f, 120f))
            {
                Drop($"player {from}: too many mod messages, type {type} dropped");
                // a replayed edit lost here would leave the copies behind until the next one, a lost record for good:
                // the owner sends the whole record (again, every RecordMinInterval, until one gets through)
                if ((type == ModEdited || type == ModRecord) && Server.TryGetValue(r.U32(), out var lost) && lost.Owner == from && lost.Type.ReplayEdits && !r.Bad) AskOwner(lost, 0);
                return;
            }
            switch (type)
            {
                case ModShare:
                {
                    uint tag = r.U32(); string key = r.Str(); byte ver = r.U8();
                    ReadGlobalPose(r, out var pos, out var rot);
                    var rec = ReadBytes(r, 1 << 20);
                    if (r.Bad || rec == null) return;
                    if (!MpApi.Types.TryGetValue(key, out var st) || st.Version != ver) { Drop($"player {from}: share of unknown type {key} v{ver}"); return; }
                    if (rec.Length > st.MaxRecordBytes) { Drop($"player {from}: {key} record {rec.Length} bytes"); return; }
                    if (!FinitePose(pos, rot)) { Drop($"player {from}: {key} at a non-finite place"); return; }
                    int owned = 0; foreach (var s in Server.Values) if (s.Owner == from) owned++;
                    if (owned >= MaxObjectsPerPlayer) { Drop($"player {from}: over {MaxObjectsPerPlayer} mod objects"); return; }
                    var so = new SObj { Id = _nextId++, Epoch = 1, Owner = from, Key = key, Ver = ver, Pos = pos, Rot = rot, Record = rec, Type = st };
                    Server[so.Id] = so;
                    W.Reset(); W.U8(ModAssigned); W.U32(tag); W.U32(so.Id); W.U32(so.Epoch);
                    SendTo(from, W, true);
                    ShownTo(from).Add(so.Id);
                    // everyone gets it now; with a ViewRange only the players near (the others when they come near)
                    PlayerPositions(_where);
                    foreach (var pl in AllPlayers())
                    {
                        if (pl == from) continue;
                        if (st.ViewRange > 0f && !(PosOf(_where, pl, out var pp) && Dist2(pp, so.Pos) < (double)st.ViewRange * st.ViewRange)) continue;
                        SendAdd(pl, so, false);
                    }
                    break;
                }
                case ModRecord:
                {
                    uint id = r.U32(), epoch = r.U32();
                    ReadGlobalPose(r, out var pos, out var rot);
                    var rec = ReadBytes(r, 1 << 20);
                    uint seq = r.U32();
                    if (r.Bad || !Server.TryGetValue(id, out var so) || so.Owner != from || epoch != so.Epoch) return;
                    if (!MpApi.Types.TryGetValue(so.Key, out var st) || rec.Length > st.MaxRecordBytes || !FinitePose(pos, rot)) { Drop($"player {from}: bad record for {so.Key}#{id}"); return; }
                    so.Record = rec; so.Pos = pos; so.Rot = rot;
                    so.Seq = so.RecordSeq = seq; so.Kept.Clear(); so.KeptBytes = 0;
                    W.Reset(); W.U8(ModRecord); W.U32(id); W.U32(epoch); WriteGlobalPose(W, pos, rot); WriteBytes(W, rec, rec.Length); W.U32(seq);
                    SendShown(so.Id, W, true, from);
                    break;
                }
                case ModEdit:
                {
                    uint id = r.U32(); var edit = ReadBytes(r, 1 << 16);
                    if (r.Bad || !Server.TryGetValue(id, out var so)) return;
                    if (!MpApi.Types.TryGetValue(so.Key, out var st) || edit.Length > st.MaxEditBytes) { Drop($"player {from}: edit for {so.Key}#{id} too big"); return; }
                    W.Reset(); W.U8(ModEdit); W.U32(id); W.VarU32((uint)from); WriteBytes(W, edit, edit.Length);
                    SendTo(so.Owner, W, true);
                    break;
                }
                case ModEdited:
                {
                    uint id = r.U32(), epoch = r.U32(), seq = r.U32(); uint asker = r.VarU32(); double t = r.F64(); ulong hash = r.U64();
                    var edit = ReadBytes(r, 1 << 16);
                    if (r.Bad || !Server.TryGetValue(id, out var so) || so.Owner != from || epoch != so.Epoch) return;
                    if (!so.Type.ReplayEdits || edit.Length > so.Type.MaxEditBytes || double.IsNaN(t) || double.IsInfinity(t)) { Drop($"player {from}: bad replayed edit for {so.Key}#{id}"); return; }
                    // one lost on the way (a budget drop): the owner sends the whole record, its edits wait for it
                    if (seq != unchecked(so.Seq + 1)) { AskOwner(so, 0); return; }
                    so.Seq = seq;
                    // its own writer: the host's own copy replays it inside SendShown, and a mod's OnEdit there may send
                    var m = new NetWriter();
                    m.U8(ModEdited); m.U32(id); m.U32(epoch); m.U32(seq); m.VarU32(asker); m.F64(t); m.U64(hash); WriteBytes(m, edit, edit.Length);
                    bool kept = EditChain.Keep(so.Kept.Count, so.KeptBytes, m.Len);
                    if (kept) { var copy = new byte[m.Len]; Buffer.BlockCopy(m.Buf, 0, copy, 0, m.Len); so.Kept.Add(copy); so.KeptBytes += copy.Length; }
                    SendShown(id, m, true, from);
                    // too many to keep for later copies: a whole record ends the run
                    if (!kept) { so.Kept.Clear(); so.KeptBytes = 0; KeptDropped++; AskOwner(so, 0); }
                    break;
                }
                case ModResync:
                {
                    uint id = r.U32();
                    if (r.Bad || !Server.TryGetValue(id, out var so) || !so.Type.ReplayEdits) { ResyncsRefused++; return; }
                    // the owner catching up (it just became the owner): the record and the edits since it, then the end
                    if (from == so.Owner) { SendHistory(from, so, true); return; }
                    // a copy that missed one or came to another record, for an object it has: the owner sends its record
                    // (asks merge there: one record per RecordMinInterval), or, with no copy of its own loaded, the host
                    // the history it keeps
                    if (!ShownTo(from).Contains(id)) { ResyncsRefused++; return; }
                    if (ShownTo(so.Owner).Contains(id)) AskOwner(so, from);
                    else SendHistory(from, so, false);
                    break;
                }
                case ModClaim:
                {
                    uint id = r.U32();
                    if (r.Bad || !Server.TryGetValue(id, out var so) || so.Owner == from) return;
                    if (!MpApi.Types.TryGetValue(so.Key, out var st) || !st.AllowTakeOver) return;
                    SetOwner(so, from, "claimed");
                    break;
                }
                case ModRemove:
                {
                    uint id = r.U32();
                    if (r.Bad || !Server.TryGetValue(id, out var so)) return;
                    if (so.Owner != from && from != 0) { Drop($"player {from}: removing {so.Key}#{id}, owned by {so.Owner}"); return; }
                    Server.Remove(id);
                    W.Reset(); W.U8(ModRemove); W.U32(id);
                    SendShown(id, W, true, from);
                    foreach (var sh in Shown.Values) sh.Remove(id);
                    foreach (var ss in StateSent.Values) ss.Remove(id);
                    break;
                }
                case ModPose:
                {
                    uint id = r.U32(), epoch = r.U32(); double stamp = Protocol.ReadStamp(r);
                    var g = new Vector3d(r.F64(), r.F64(), r.F64()); var rot = ReadRot(r); var vel = new Vector3(r.F32(), r.F32(), r.F32());
                    if (r.Bad || !Server.TryGetValue(id, out var so) || so.Owner != from || epoch != so.Epoch) return;
                    if (!FinitePose(g, rot) || !EntityNumbers.Finite(vel)) { Drop($"player {from}: non-finite pose for {so.Key}#{id}"); return; }
                    so.Pos = g; so.Rot = rot;
                    W.Reset(); W.U8(ModPose); W.U32(id); W.U32(epoch); Protocol.WriteStamp(W, stamp);
                    W.F64(g.x); W.F64(g.y); W.F64(g.z); WriteRot(W, rot); W.F32(vel.x); W.F32(vel.y); W.F32(vel.z);
                    SendShown(so.Id, W, false, from);
                    break;
                }
                case ModState:
                {
                    uint id = r.U32(), epoch = r.U32(); var st = ReadBytes(r, 1 << 16);
                    if (r.Bad || !Server.TryGetValue(id, out var so) || so.Owner != from || epoch != so.Epoch) return;
                    if (!so.Type.HasState || st.Length > so.Type.MaxStateBytes) { Drop($"player {from}: bad state for {so.Key}#{id} ({st.Length} bytes)"); return; }
                    so.State = st; so.StateSeq++;
                    // now to the players in range; the others when they come within it (ServerInterestTick)
                    PlayerPositions(_where);
                    foreach (var kv in Shown)
                    {
                        if (kv.Key == from || !kv.Value.Contains(id) || !InStateRange(so, _where, kv.Key)) { if (kv.Key != from && kv.Value.Contains(id)) StatesHeld++; continue; }
                        SendState(kv.Key, so);
                    }
                    break;
                }
                case ModEvent:
                {
                    string key = r.Str(); var target = (EventTarget)r.U8(); uint about = r.U32(); var data = ReadBytes(r, MpApi.MaxEventBytes);
                    if (r.Bad || data == null) { Drop($"player {from}: bad mod event"); return; }
                    int slash = key.IndexOf('/');
                    if (slash <= 0 || !MpApi.EventHandlers.ContainsKey(key) && MpApi.Mods.Find(m => m.Id == key.Substring(0, slash)) == null) { Drop($"player {from}: event {key} of a mod the host hasn't"); return; }
                    W.Reset(); W.U8(ModEvent); W.Str(key); W.VarU32((uint)from); W.U32(about); WriteBytes(W, data, data.Length);
                    switch (target)
                    {
                        case EventTarget.All: SendAll(W, true, -1); break;
                        case EventTarget.Others: SendAll(W, true, from); break;
                        case EventTarget.Host: SendTo(0, W, true); break;
                        case EventTarget.Owner: if (Server.TryGetValue(about, out var so)) SendTo(so.Owner, W, true); break;
                    }
                    break;
                }
                case ModClock:
                {
                    double sent = r.F64();
                    if (r.Bad) return;
                    W.Reset(); W.U8(ModClock); W.F64(sent); W.F64(Time.realtimeSinceStartupAsDouble);
                    SendTo(from, W, true);
                    break;
                }
            }
        }

        /// The owner of `so` sends its whole record again (a copy asked, or a replayed edit went missing on the way).
        private static void AskOwner(SObj so, int asker)
        {
            W.Reset(); W.U8(ModResync); W.U32(so.Id); W.VarU32((uint)Math.Max(0, asker)); W.U8(ResyncSend);
            SendTo(so.Owner, W, true);
        }

        /// The stored record and the edits kept since it, to one player (a new owner catching up, or a copy whose
        /// owner has no copy loaded); `done`: then ResyncDone, the end of it.
        private static void SendHistory(int player, SObj so, bool done)
        {
            W.Reset(); W.U8(ModRecord); W.U32(so.Id); W.U32(so.Epoch); WriteGlobalPose(W, so.Pos, so.Rot); WriteBytes(W, so.Record, so.Record.Length); W.U32(so.RecordSeq);
            SendTo(player, W, true);
            SendKept(player, so, done);
            HistoriesSent++;
        }

        private static void SendKept(int player, SObj so, bool done)
        {
            foreach (var k in so.Kept) { W.Reset(); W.Bytes(k, 0, k.Length); SendTo(player, W, true); KeptSent++; }
            if (!done) return;
            W.Reset(); W.U8(ModResync); W.U32(so.Id); W.VarU32(0); W.U8(ResyncDone);
            SendTo(player, W, true);
        }

        /// The object to a player who hasn't it: its record, then the edits since that record (replayed edits).
        private static void SendAdd(int player, SObj so, bool placed)
        {
            WriteAdd(W, so, placed); SendTo(player, W, true); Sent(player, so);
            // the owner by arrival also gets the end of the history (it holds its edits until then)
            SendKept(player, so, player == so.Owner && so.Type.ReplayEdits);
        }

        private static void SetOwner(SObj so, int owner, string why)
        {
            so.Owner = owner; so.Epoch++;
            Plugin.Log.LogInfo($"mods: {so.Key}#{so.Id} → player {owner} ({why}), epoch {so.Epoch}");
            W.Reset(); W.U8(ModOwner); W.U32(so.Id); W.VarU32((uint)owner); W.U32(so.Epoch);
            SendAll(W, true, -1);
        }

        /// A player's world is loaded (Ready): every mod object goes to them.
        public static void ServerOnJoin(int player)
        {
            var shown = ShownTo(player);
            foreach (var so in Server.Values)
            {
                if (so.Type.ViewRange > 0f) continue;   // by distance (ServerInterestTick), once the player's position is known
                SendAdd(player, so, false);
            }
            WriteSettings(W, true);
            if (W.Len > 2) SendTo(player, W, true);
        }

        /// A player left: their objects go to the host, which runs them from where they are.
        public static void ServerOnLeave(int player)
        {
            MsgBudget.Remove(player); PoseBudget.Remove(player); StateBudget.Remove(player); Shown.Remove(player); StateSent.Remove(player);
            foreach (var so in Server.Values) if (so.Owner == player) SetOwner(so, 0, "player " + player + " left");   // far away from the host: stored by the next interest tick
        }

        public static void OnPlayerJoined(int id, string name) { if (_started) MpApi.RaisePlayerJoined(new PlayerInfo(id, name)); }
        public static void OnPlayerLeft(int id, string name) { if (_started) MpApi.RaisePlayerLeft(new PlayerInfo(id, name)); }

        private const byte AddPlaced = 1;   // ModAdd flags: built again because the player came near (OnPlaced)

        private static void WriteAdd(NetWriter w, SObj so, bool placed)
        {
            w.Reset(); w.U8(ModAdd); w.U32(so.Id); w.VarU32((uint)so.Owner); w.U32(so.Epoch); w.Str(so.Key); w.U8(so.Ver); w.U8(placed ? AddPlaced : (byte)0);
            WriteGlobalPose(w, so.Pos, so.Rot); WriteBytes(w, so.Record, so.Record.Length);
            // the latest state rides along: a player who becomes the owner as it arrives starts from it, not from nothing
            if (so.State != null) WriteBytes(w, so.State, so.State.Length); else w.VarU32(0);
            w.U32(so.RecordSeq);   // the stored record's version: the kept edits after it follow (SendAdd)
        }

        /// An Add went to a player: it has the object, with its latest state.
        private static void Sent(int player, SObj so)
        {
            ShownTo(player).Add(so.Id);
            if (!StateSent.TryGetValue(player, out var d)) StateSent[player] = d = new Dictionary<uint, int>();
            d[so.Id] = so.StateSeq;
        }

        private static void SendState(int player, SObj so)
        {
            if (!StateSent.TryGetValue(player, out var d)) StateSent[player] = d = new Dictionary<uint, int>();
            d[so.Id] = so.StateSeq;
            W.Reset(); W.U8(ModState); W.U32(so.Id); W.U32(so.Epoch); WriteBytes(W, so.State, so.State.Length);
            SendTo(player, W, true);
            StatesForwarded++;
        }

        /// Settings that changed on the host (all = every one): n × (key, value). Empty when nothing changed.
        private static void WriteSettings(NetWriter w, bool all)
        {
            w.Reset(); w.U8(ModSetting);
            int n = 0; var vals = new List<KeyValuePair<string, string>>();
            foreach (var st in MpApi.Settings)
            {
                string v = all ? st.LastSent ?? st.SafeGet() : st.SafeGet();
                if (v == null || System.Text.Encoding.UTF8.GetByteCount(v) > MpApi.MaxSettingBytes) continue;
                if (!all && v == st.LastSent) continue;
                if (all && st.LastSent == null) st.LastSent = v;
                if (!all) st.LastSent = v;
                vals.Add(new KeyValuePair<string, string>(st.Key, v)); n++;
            }
            if (n == 0) { w.Reset(); w.U8(ModSetting); return; }
            w.VarU32((uint)n);
            foreach (var kv in vals) { w.Str(kv.Key); w.Str(kv.Value); }
        }

        /// The host, twice a second: the far store and state by distance. Then once a second the settings.
        private static void ServerTick(float dt)
        {
            _settingsAcc += dt;
            if (_settingsAcc >= SettingsInterval && MpApi.Settings.Count > 0)
            {
                _settingsAcc = 0f;
                WriteSettings(W, false);
                if (W.Len > 1) { Mp.Server?.SendToAll(W, true, 0, null, 0); SettingsSent++; }
            }
            _interestAcc += dt;
            if (_interestAcc < InterestInterval) return;
            _interestAcc = 0f;
            PlayerPositions(_where);
            foreach (var so in Server.Values)
            {
                float vr = so.Type.ViewRange;
                if (vr > 0f)
                {
                    double near2 = (double)vr * vr, far2 = near2 * StoreMargin * StoreMargin;
                    // the owner: still near and loaded? else the nearest player within range, else the host
                    bool ownerHas = Shown.TryGetValue(so.Owner, out var os) && os.Contains(so.Id);
                    bool ownerKnown = PosOf(_where, so.Owner, out var opos);
                    bool ownerFar = ownerKnown && Dist2(opos, so.Pos) > far2;
                    if (!ownerHas || ownerFar)
                    {
                        int best = -1; double bd = near2;
                        foreach (var kv in _where) { double d = Dist2(kv.Value, so.Pos); if (d < bd) { bd = d; best = kv.Key; } }
                        if (best >= 0 && best != so.Owner) SetOwner(so, best, ownerHas ? "the owner went far" : "came near, nobody had it");
                        else if (best < 0 && so.Owner != 0) SetOwner(so, 0, "nobody near");
                    }
                    foreach (var kv in _where)
                    {
                        var sh = ShownTo(kv.Key);
                        double d = Dist2(kv.Value, so.Pos);
                        bool has = sh.Contains(so.Id);
                        if (!has && d < near2) { SendAdd(kv.Key, so, true); PlacesSent++; }
                        else if (has && d > far2 && kv.Key != so.Owner)
                        {
                            W.Reset(); W.U8(ModStore); W.U32(so.Id); SendTo(kv.Key, W, true);
                            sh.Remove(so.Id); StoresSent++;
                            if (StateSent.TryGetValue(kv.Key, out var ss)) ss.Remove(so.Id);
                        }
                    }
                    // nobody near at all: the host's own copy goes too (it stays the host's, stored)
                    if (so.Owner == 0 && ShownTo(0).Contains(so.Id) && PosOf(_where, 0, out var hp) && Dist2(hp, so.Pos) > far2)
                    {
                        bool anyNear = false;
                        foreach (var kv in _where) if (kv.Key != 0 && Dist2(kv.Value, so.Pos) < near2) { anyNear = true; break; }
                        if (!anyNear) StoreOwnHost(so);
                    }
                }
                if (so.Type.HasState && so.State != null)
                    foreach (var kv in Shown)
                    {
                        if (kv.Key == so.Owner || !kv.Value.Contains(so.Id) || !InStateRange(so, _where, kv.Key)) continue;
                        if (StateSent.TryGetValue(kv.Key, out var d) && d.TryGetValue(so.Id, out int seq) && seq == so.StateSeq) continue;
                        SendState(kv.Key, so);
                    }
            }
        }

        // the host's own copy of an object nobody is near goes into the far store (as a copy would; it stays owned by 0)
        private static void StoreOwnHost(SObj so)
        {
            ShownTo(0).Remove(so.Id); StoresSent++;
            var local = MpApi.Find(so.Id);
            if (local == null) return;
            StoredHere++;
            local.Stored = true;
            try { local.Type.OnStored(local); } catch (Exception e) { Drop($"{local.Type.Key}.OnStored threw: {e}"); }
            MpApi.Local.Remove(local); Locals.Remove(local);
        }

        private static bool InStateRange(SObj so, List<KeyValuePair<int, Vector3d>> where, int player)
        {
            float sr = so.Type.StateRange;
            if (sr <= 0f) return true;
            return PosOf(where, player, out var p) && Dist2(p, so.Pos) < (double)sr * sr;
        }

        /// Every ready player and the host (0), where they are (global).
        private static void PlayerPositions(List<KeyValuePair<int, Vector3d>> into)
        {
            Mp.Server?.ReadyPeers(into);
            if (mainscript.s != null && mainscript.s.player != null && !DedicatedServer.Enabled)
                into.Add(new KeyValuePair<int, Vector3d>(0, mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position)));
        }

        private static IEnumerable<int> AllPlayers()
        {
            ShownTo(0);
            return new List<int>(Shown.Keys);
        }

        private static bool PosOf(List<KeyValuePair<int, Vector3d>> where, int player, out Vector3d p)
        {
            foreach (var kv in where) if (kv.Key == player) { p = kv.Value; return true; }
            p = default; return false;
        }

        private static double Dist2(Vector3d a, Vector3d b) { double dx = a.x - b.x, dz = a.z - b.z; return dx * dx + dz * dz; }

        private static void SendShown(uint id, NetWriter w, bool reliable, int except)
        {
            foreach (var kv in Shown)
                if (kv.Key != except && kv.Value.Contains(id)) SendTo(kv.Key, w, reliable);
        }

        private static bool SameBytes(byte[] a, byte[] b, int n)
        {
            if (a == null || a.Length != n) return false;
            for (int i = 0; i < n; i++) if (a[i] != b[i]) return false;
            return true;
        }

        // the host's own client side gets what it sends to player 0 at once (as Entities.ServerSendTo)
        private static void SendTo(int player, NetWriter w, bool reliable)
        {
            if (player == 0) { Deliver(w); return; }
            Mp.Server?.SendToPlayer(player, w, reliable);
        }

        private static void SendAll(NetWriter w, bool reliable, int except)
        {
            Mp.Server?.SendToAll(w, reliable, except, null, 0);
            if (except != 0) Deliver(w);
        }

        private static void ToServer(NetWriter w, bool reliable)
        {
            if (Entities.IsHost)
            {
                var r = new NetReader(); r.Load(w.Len); Buffer.BlockCopy(w.Buf, 0, r.Buf, 0, w.Len);
                ServerReceive(0, r.U8(), r);
            }
            else Mp.Client?.SendRaw(w, reliable ? SteamTransport.SendReliable : SteamTransport.SendUnreliable);
        }

        private static void Deliver(NetWriter w)
        {
            var r = new NetReader(); r.Load(w.Len); Buffer.BlockCopy(w.Buf, 0, r.Buf, 0, w.Len);
            ClientReceive(r.U8(), r);
        }

        // ------------------------------------------------------------------ mods must match (Hello)

        /// Appended to Hello: every registered mod (id, version, DLL hash) and type (key, version).
        public static void WriteModList(NetWriter w)
        {
            w.VarU32((uint)MpApi.Mods.Count);
            foreach (var m in MpApi.Mods) { w.Str(m.Id); w.Str(m.Version); w.Str(m.Hash); }
            w.VarU32((uint)MpApi.Types.Count);
            foreach (var kv in MpApi.Types) { w.Str(kv.Key); w.U8(kv.Value.Version); }
        }

        /// What differs between a joiner's mods and the host's.
        public sealed class ModCheck
        {
            /// Host mods the joiner lacks or has in another version/file: listed for installation from the catalog.
            public readonly List<ModsNeeded.Entry> Needed = new List<ModsNeeded.Entry>();
            /// Differences no download fixes (a mod the host doesn't have, a type version, an unreadable list).
            public readonly List<string> Problems = new List<string>();
            public bool Same => Needed.Count == 0 && Problems.Count == 0;

            public string Describe()
            {
                var diff = new List<string>(Problems);
                foreach (var m in Needed) diff.Add($"install {m.Name} {m.Version}");
                var sb = new StringBuilder("Your mods differ from the host's: ");
                sb.Append(string.Join("; ", diff.Count > 6 ? diff.GetRange(0, 6) : diff));
                if (diff.Count > 6) sb.Append($"; and {diff.Count - 6} more");
                sb.Append('.');
                return sb.ToString();
            }
        }

        /// The host: compare a joiner's list with its own. A joiner from before this check sends no list (r is
        /// empty): it can only match a host without mods.
        public static ModCheck CheckModList(NetReader r)
        {
            var res = new ModCheck();
            var theirs = new Dictionary<string, (string ver, string hash)>();
            var theirTypes = new Dictionary<string, byte>();
            if (r.Remaining > 0)
            {
                uint n = r.VarU32();
                if (n > 256) r.Bad = true;
                for (uint i = 0; i < n && !r.Bad; i++)
                {
                    string id = r.Str(), ver = r.Str(), hash = r.Str();
                    if (r.Bad || id == null || ver == null || hash == null) { r.Bad = true; break; }
                    theirs[id] = (ver, hash);
                }
                uint nt = r.VarU32();
                if (nt > 4096) r.Bad = true;
                for (uint i = 0; i < nt && !r.Bad; i++)
                {
                    string key = r.Str(); byte version = r.U8();
                    if (r.Bad || key == null) { r.Bad = true; break; }
                    theirTypes[key] = version;
                }
                if (r.Bad) { res.Problems.Add("your mod list could not be read"); return res; }
            }
            foreach (var m in MpApi.Mods)
            {
                bool have = theirs.TryGetValue(m.Id, out var t);
                theirs.Remove(m.Id);
                if (have && t.ver == m.Version && t.hash == m.Hash) continue;
                res.Needed.Add(new ModsNeeded.Entry { Id = m.Id, Name = m.Name, Version = m.Version, Hash = m.Hash });
            }
            foreach (var kv in theirs) res.Problems.Add($"remove {kv.Key} {kv.Value.ver} (the host doesn't have it)");
            if (res.Same)
                foreach (var kv in MpApi.Types)
                    if (!theirTypes.TryGetValue(kv.Key, out byte v) || v != kv.Value.Version) res.Problems.Add($"{kv.Key}: different object type version");
            return res;
        }

        // ------------------------------------------------------------------ helpers

        private static void Drop(string why)
        {
            Dropped++; LastDrop = why;
            if (Dropped <= 50) Plugin.Log.LogWarning("[anomaly] mods: " + why);
        }

        private static bool FinitePose(Vector3d p, Quaternion q) =>
            EntityNumbers.Finite(p) && EntityNumbers.Finite(q) && Math.Abs(p.x) < 1e8 && Math.Abs(p.y) < 1e6 && Math.Abs(p.z) < 1e8;

        private static void WriteBytes(NetWriter w, byte[] b, int n) { w.VarU32((uint)n); if (n > 0) w.Bytes(b, 0, n); }

        private static byte[] ReadBytes(NetReader r, int max)
        {
            uint n = r.VarU32();
            if (r.Bad || n > max || n > r.Remaining) { r.Bad = true; return Array.Empty<byte>(); }
            var a = new byte[n];
            Buffer.BlockCopy(r.Buf, r.Pos, a, 0, (int)n); r.Pos += (int)n;
            return a;
        }

        private static void WriteRot(NetWriter w, Quaternion q) { w.F32(q.x); w.F32(q.y); w.F32(q.z); w.F32(q.w); }
        private static Quaternion ReadRot(NetReader r)
        {
            var q = new Quaternion(r.F32(), r.F32(), r.F32(), r.F32());
            float m = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            if (float.IsNaN(m) || m < 1e-6f) return Quaternion.identity;
            float k = 1f / Mathf.Sqrt(m);
            return new Quaternion(q.x * k, q.y * k, q.z * k, q.w * k);
        }

        private static void WriteGlobalPose(NetWriter w, Vector3d g, Quaternion q) { w.F64(g.x); w.F64(g.y); w.F64(g.z); WriteRot(w, q); }
        private static void ReadGlobalPose(NetReader r, out Vector3d g, out Quaternion q) { g = new Vector3d(r.F64(), r.F64(), r.F64()); q = ReadRot(r); }
        private static void WriteWorldPose(NetWriter w, Vector3 unity, Quaternion q) => WriteGlobalPose(w, mainscript.GlobalFromUnityPos(unity), q);
        private static void ReadWorldPose(NetReader r, out Vector3 unity, out Quaternion q)
        {
            ReadGlobalPose(r, out var g, out q);
            unity = mainscript.s != null ? mainscript.UnityPosFromGlobal(g) : (Vector3)g;
        }

        /// Bridge `mp mods`: counters and every object here.
        public static string StatusJson()
        {
            var sb = new StringBuilder("{");
            sb.Append($"\"started\":{(_started ? "true" : "false")},\"mods\":{MpApi.Mods.Count},\"types\":{MpApi.Types.Count},");
            sb.Append($"\"shared\":{Shared},\"added\":{Added},\"addMissingType\":{AddMissingType},\"addFailed\":{AddFailed},\"records\":{Records},\"edits\":{Edits},\"editsRefused\":{EditsRefused},");
            sb.Append($"\"poses\":{Poses},\"events\":{Events},\"ownerChanges\":{OwnerChanges},\"removes\":{Removes},\"dropped\":{Dropped},\"lastDrop\":{Json.Str(LastDrop)},");
            sb.Append($"\"editsForwarded\":{EditsForwarded},\"editsReplayed\":{EditsReplayed},\"replayRefused\":{ReplayRefused},\"replayMismatch\":{ReplayMismatch},\"replayGaps\":{ReplayGaps},\"resyncsAsked\":{ResyncsAsked},\"resyncsServed\":{ResyncsServed},\"keptSent\":{KeptSent},\"keptDropped\":{KeptDropped},\"historiesSent\":{HistoriesSent},\"editsHeld\":{EditsHeld},\"resyncsRefused\":{ResyncsRefused},");
            sb.Append($"\"states\":{States},\"statesIn\":{StatesIn},\"statesForwarded\":{StatesForwarded},\"statesHeld\":{StatesHeld},\"placed\":{Placed},\"storedHere\":{StoredHere},\"storesSent\":{StoresSent},\"placesSent\":{PlacesSent},\"settingsIn\":{SettingsIn},\"settingsSent\":{SettingsSent},");
            sb.Append("\"settings\":[");
            for (int i = 0; i < MpApi.Settings.Count; i++) { var st = MpApi.Settings[i]; if (i > 0) sb.Append(','); sb.Append($"{{\"key\":{Json.Str(st.Key)},\"value\":{Json.Str(st.SafeGet() ?? "")},\"fromHost\":{(st.FromHost ? "true" : "false")}}}"); }
            sb.Append("],\"shown\":{");
            bool f0 = true; foreach (var kv in Shown) { if (!f0) sb.Append(','); f0 = false; sb.Append($"\"{kv.Key}\":{kv.Value.Count}"); }
            sb.Append("},");
            sb.Append($"\"clockOffsetMs\":{(_clockOffset * 1000.0).ToString("F1", System.Globalization.CultureInfo.InvariantCulture)},\"serverObjects\":{Server.Count},\"objects\":[");
            bool first = true;
            foreach (var so in MpApi.Local)
            {
                if (!first) sb.Append(','); first = false;
                var p = so.GameObject != null ? mainscript.GlobalFromUnityPos(so.GameObject.transform.position) : default;
                sb.Append(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{{\"id\":{0},\"type\":{1},\"owner\":{2},\"epoch\":{3},\"x\":{4:F2},\"y\":{5:F2},\"z\":{6:F2}",
                    so.Id, Json.Str(so.Type.Key), so.Owner, so.Epoch, p.x, p.y, p.z)).Append('}');   // not "{6:F2}}}": .NET reads "F2}" as the format
            }
            sb.Append("]}");
            return sb.ToString();
        }
    }
}
