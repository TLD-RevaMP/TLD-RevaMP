using System;
using System.Collections.Generic;
using Steamworks;
using UnityEngine;

namespace TLDRevamp.Net
{
    /// Shared objects (milestone 2: cars). docs/MULTIPLAYER-ARCHITECTURE.md §4b–4d.
    ///  - A car becomes shared when its owner sits in a driver seat (or a scenario shares it): its record group (car +
    ///    parts + locked items, ItemSnapshot/RecordCodec) goes to the server once; the server assigns a network id,
    ///    keeps the record (for later joiners) and sends it to everyone, who spawn it through the game's own load path
    ///    with local ids (ids differ per machine; the network id maps them).
    ///  - Exactly one machine simulates it: the owner. It sends the car's state 20×/s; everyone else shows the car
    ///    kinematic, through PoseInterpolator — never simulating it (the official MP's teleport + dynamic body fight).
    ///  - Ownership changes only through the server, with an epoch: states from an older epoch are ignored. Sitting in
    ///    the driver seat of someone else's car claims it.
    public static partial class Entities
    {
        public const byte Share = 20, Assigned = 21, Add = 22, State = 23, Claim = 24, Owner = 25, PartOff = 26, PartDetached = 27;
        public const byte RemoveItem = 35, CompactState = 98;

        public sealed class Ent
        {
            public Vector3d PlacedPos; public bool HasPlaced;                       // where our copy was last placed (Entities.Anomaly)
            public double LockOffSince;                                             // our copy stored in a container here, its owner's pose elsewhere since (CopyLockRelease)
            public bool ReleaseGhost; public float ReleaseClearSince = -1f;         // taken out of a container here: no collisions until clear of every car (CopyLockSafe)
            public uint NetId, Epoch;
            internal double TelemetryReceived;
            internal double TelemetryReceiptAt;
            internal double TelemetrySentAt;
            internal double TelemetryPhysicsAt;
            internal uint TelemetrySentEpoch;
            internal float TelemetryInterval;
            internal bool TelemetryPhysics;
            internal uint TelemetryEpoch;
            internal int TelemetrySnapFrame = -1;
            internal float TelemetrySnapDistance, TelemetryServoCorrection;
            internal Vector3 TelemetryVelocity;
            internal Vector3d TelemetryPosition;
            internal tosaveitemscript TelemetryRoot;
            internal int TelemetryCategory = 7;
            public int OwnerId;
            public tosaveitemscript Root;
            public List<tosaveitemscript> Items = new List<tosaveitemscript>();
            public bool Proxy;
            public float ScanTracedAt;   // diagnostics: the cargo scan's last trace line for it (EntityCargoInteraction.ClaimTrace)
            public PoseInterpolator Ip;
            internal double RidingPreviousClock;
            public ushort SeqOut, SeqIn; public int Recv, WhyAwake, WhyPos, WhyRot, WhyStored;   // Recv: states this copy received (diagnostics)
            public float SendAcc;
            internal bool StateAudience;
            internal double InterestSentAt;
            public bool Driven;
            internal bool SentDriven;
            internal readonly byte[] SentState = new byte[1536];
            internal int SentStateLength;
            internal double LastStateAt;
            internal double LastPoseStamp;
            internal BandwidthRules.Tail QuietTail;
            internal BandwidthRules.RestWindow RestWindow;
            internal Vector3d RestReferencePos; internal Quaternion RestReferenceRot;
            internal PhysLockPose LockPose;
            internal bool PoseLocked;
            internal uint LockFrame, LockContainer, SentLockContainer;
            internal int LockItem = -1, LockMount = -1;
            internal mountStuff PoseLockMount;
            internal Vector3 LockLocalPos; internal Quaternion LockLocalRot;
            internal double ReceivedStateAt; internal uint ReceivedStateEpoch;
            internal byte[] SettledState, RabbitSnapshot;
            internal uint LastStateEpoch;
            internal bool SentMoving;
            internal bool ReleaseMoving;
            internal double CompactStamp; internal uint CompactEpoch; public Vector3d CompactPos;
            public bool Stored, SentStored;   // in the owner's inventory (state flag 2); what this owner last sent
            internal bool ReceivedAtRest;
            public bool Held, SentHeld;       // in the owner's player's hands (state flag 4); what this owner last sent
            internal bool HandPose, SentHandPose;
            internal uint HandEpoch; internal int HandOwner;
            internal Vector3 HandPos, HandFrom, SentHandPos;
            internal Quaternion HandRot = Quaternion.identity, HandFromRot = Quaternion.identity, SentHandRot = Quaternion.identity;
            internal double HandSince;
            internal double FastSendUntil;   // owner: sends at HeldStateHz until then (just let go)
            internal Vector3d HandWorld; internal Quaternion HandWorldRot = Quaternion.identity;
            internal readonly HandItemGlide HandDraw = new HandItemGlide();
            public int WornBy = -1, WornSlot = -1; public Vector3 WornLp; public Quaternion WornLq = Quaternion.identity;   // copy: on this player's head (Entities.Worn)
            public tosaveitemscript WornOffFor;   // copy: the object whose collisions were switched off for that
            public float WornClaimAt = -100f; public int WornClaims;   // on the local head as a copy: claimed back (Entities.Worn)
            public int SentWornSlot = -1;     // owner: the slot last announced (-1 = not worn)
            public uint CarriedBy;            // copy: held by a player seated in this car — its states are in the car's frame (Entities.Carried)
            public uint RideCar;              // owner: the car this loose item lies in, its states sent in that car's frame (Entities.Carried)
            public Vector3d CarriedGlobal; public Quaternion CarriedGlobalRot;   // the last state's world pose (the car not here)
            public bool Spraying, SentSpraying; public int SprayRepeat;   // a spray can firing (state flag 8): copies / owner
            public bool HitchHasVelocity; public Vector3 HitchVelocity;
            public readonly HashSet<uint> HitchAnnounced = new HashSet<uint>();
            public int HitchAuthorityOwner = -1;
            public bool HitchWaiting; public float HitchUntil = -100f;
            public readonly List<Rigidbody> HitchBodies = new List<Rigidbody>();
            public float OwnerAt = -100f;     // realtime of the last owner change / cargo claim try (Entities.Cargo)
            public bool CargoGhost; public int CargoGhostTick;   // in our car's zone, not ours yet: no collisions here (Entities.Cargo)
            public float LetGoAt = -100f;     // realtime its owner's states went from held to not: a car here may take it at once (Entities.Cargo)
            public readonly List<Rigidbody> MadeKinematic = new List<Rigidbody>();
            public Rag Rag;   // a body of limbs (Entities.Ragdoll)
            public Vector3 LastVel;
            public Vector3d ShownPos;
            public Vector3d LastSentPos; public Quaternion LastSentRot = Quaternion.identity; public bool SentAtRest;
            public wheelgraphicsscript[] Wheels;           // car wheel graphics, hierarchy order (same prefab everywhere)
            public float[] WTravel, WSteer, WRpm, WSpin, WBrake, WMotor; public bool HasTorques;   // proxies: latest from the owner (+ spin integrated here)
            public bool EngRunning, EngStart, EngWasRunning, EngHasTemp; public float EngRpm, EngTemp, EngStarterAt = -999f;   // proxies: the owner's engine (+ local sound timing)
            public int SentSigKey = -1, SigRepeat;                    // owner: engine/signal flags last sent (CarSignalKey)
            public bool SigHas, SigIgnition, SigBrake, SigHandbrake; public int SigGear; public float SigHorn, SigSteer, SteerWheelShown;   // proxies: the owner's car signals (CarSignals)
            public float ResyncAcc; public bool ResyncPhased; public int ResyncCursor = -1; public ulong[] ResyncHashes;
            public Dictionary<int, float> EditHoldUntil;    // items we changed on this copy: sent to the owner
            public Vector3d FarPos; public Quaternion FarRot; public bool FarDirty; public float FarFlushAt;   // dormant: latest pose for the far store   // owner: per item, last record sent
            public uint RootId;                             // local idInSave: survives the game's far-item streaming
            public List<uint> ItemIds;
            public HashSet<int> Split;
            // physical copy (Entities.Physical): a real body near cars simulated here, steered along the owner's path
            public float StepSpeed, StepTurn; public bool StepExtrap;   // diagnostics: the copy body's last physics-step move (m/s), extrapolated
            public bool Physical, HasServoPrev, GhostOn, CrashTaking, MovedByBody, PartsColOff; public List<Collider> PartCols; public RigidbodyInterpolation OrigInterp; public Transform FreeHit; public RigidbodyInterpolation PhysInterp; public float FreeFrom = -10f, FreeUntil = -10f;
            public Vector3d ServoPrevPos; public Quaternion ServoPrevRot;
            public float RestOffSince = -1f;                                         // a physical copy off its owner's resting pose since (RestSnap)
            public readonly List<Rigidbody> JointBodies = new List<Rigidbody>();      // group members that came off: their own entity now — the group's resync skips them
            public uint ParentNet;          // a part that came off car ParentNet
            public int PartIndex = -1;
            // what a viewer sees: per-frame deviation from smooth motion (as VehicleLab), visible jump = > 20 cm
            public Vector3d P1, P2; public float Dt1; public int Frames, Jumps, ExtrapFrames; public float MaxDevCm;
            public readonly float[] ShownSpeed = new float[600]; public int ShownN;   // shown horizontal speed per frame (mp copymotion)
            public void Observe(Vector3d p, float dt)
            {
                if (dt <= 0f) return;
                if (Frames >= 1) { var dh = p - P1; ShownSpeed[ShownN++ % ShownSpeed.Length] = (float)Math.Sqrt(dh.x * dh.x + dh.z * dh.z) / dt; }
                if (Frames >= 2)
                {
                    var v = (Vector3)(P1 - P2) / Mathf.Max(1e-4f, Dt1);
                    var d = (Vector3)(p - P1) - v * dt;
                    float dev = d.magnitude * 100f;
                    if (dev > 20f) { Jumps++; LogJump(this, dev, Mathf.Abs(d.y) * 100f, dt); }
                    if (dev > MaxDevCm) MaxDevCm = dev;
                }
                P2 = P1; P1 = p; Dt1 = dt; Frames++;
            }
        }

        public static long StateTailMisses;   // States whose tail StateTail could not size (they still go on)
        private sealed partial class SEnt
        {
            internal int TelemetryCategory = 7;
            /// Every owner change on the server goes through here: the one who had it may send the object's last state
            /// once (HandoverState, Entities.Resync) — nobody else, and not long after.
            public int OwnerId
            {
                get => _owner;
                set
                {
                    if (value == _owner) return;
                    if (_owner >= 0) { PrevOwnerId = _owner; PrevOwnerAt = Time.realtimeSinceStartup; HandoverOpen = true; }
                    _owner = value;
                }
            }
            private int _owner = -1;
            public int PrevOwnerId = -1; public float PrevOwnerAt = -100f; public bool HandoverOpen; public uint RabbitHandoverEpoch;
            public uint NetId;
            /// Every ownership path increments Epoch; release its old anchor before any replay can see it.
            public uint Epoch
            {
                get => _epoch;
                set { if (value == _epoch) return; _epoch = value; RagdollKeyState = null; RagdollKeyEpoch = 0; }
            }
            private uint _epoch;
            public byte[] Record; public bool HasState; public Vector3d Pos; public Quaternion Rot;
            public Vector3d Where;                                                   // for interest: last state, else the record's position
            public bool Driven; public float DrivenAt;                                // the owner's player sits in its driver seat
            public int ClaimedBy = -1; public float ClaimedAt = -100f;               // the last granted claim (Entities.Seat)
            public uint ClaimedFromEpoch;                                             // the epoch that claim replaced (ClaimEpochOk)
            public bool Stored;                                                       // in the owner's inventory
            internal bool AtRest;
            public bool Held;                                                         // in the owner's player's hands: nobody takes it over by touch
            public int WornBy = -1, WornSlot = -1; public Vector3 WornLp; public Quaternion WornLq;   // on its owner's head (Entities.Worn)
            public float Speed;                                                       // its last state's speed (m/s)
            public readonly Dictionary<int, byte[]> ItemState = new Dictionary<int, byte[]>(); // latest record per group index, for later joiners
            public uint ParentNet; public int PartIndex = -1;                         // a part that came off
            public HashSet<int> RepairOff;                                            // members a copy reports on and the owner has off (Entities.Repair)
            public uint CarrierNet; public int CarrierSlot = -1;                      // off a member carried away from its group (Entities.PartOff)
            public readonly List<uint> Parts = new List<uint>();                     // parts that came off this car, in order
            public List<int> Broken;                                                  // breakables its owner broke, in order (BreaksKept)
            public readonly HashSet<int> SplitOff = new HashSet<int>();             // kept even if the detached entity is later removed
            public int CrashReturnTo = -1; public float CrashUntil;                  // crash lease (EntityPhysics.CrashAuthority): owner to return to
            public bool Hitch; public uint HitchCar; public int HitchSlot;
            public byte[] LastAttach; public uint AttachParent;                    // its last AttachSync (until a DetachSync), for later joiners
            public HashSet<uint> AttachKids;                                         // objects whose last attach is onto this one
            public double CompactStamp; public uint CompactEpoch;
            internal double ReceivedStateAt; internal uint ReceivedStateEpoch;
            internal byte[] SettledState, RabbitSnapshot;
            public bool Rabbit, Car; public float RabbitHoldUntil;                   // what the record's root is (Entities.Rabbits)
            internal byte[] LatestState;
            internal uint AiSnapshotEpoch;
            internal readonly Dictionary<int, byte[]> AiSnapshots = new Dictionary<int, byte[]>();
            internal uint LockFrame, LockContainer;
            internal Vector3 LockLocalPos; internal Quaternion LockLocalRot;
            internal bool Locked;
            public HashSet<int> Gone;                                                // members destroyed on the owner's machine (Entities.MemberGone)
        }

        private static readonly Dictionary<uint, Ent> ByNet = new Dictionary<uint, Ent>();
        private static readonly Dictionary<uint, SEnt> Server = new Dictionary<uint, SEnt>();
        private static readonly Dictionary<uint, Ent> PendingShare = new Dictionary<uint, Ent>(); // local root id → ent
        private static uint _nextNet = 1;
        private static readonly NetWriter W = new NetWriter();
        private static readonly NetWriter WS = new NetWriter();
        private static float _driverCheck;
        public static long StatesSent, StatesIn, StatesStale, StatesNonFinite, Spawned, OwnerChanges;
        public static long OwnerClockResets;

        internal static bool IsHost => Mp.Server != null;
        internal static bool InSession => Mp.Server != null || (Mp.Client != null && Mp.Client.MyId > 0);
        public static int MyId => Mp.Server != null ? 0 : Mp.Client != null ? Mp.Client.MyId : -1;

        /// Session over. The host keeps the shared world: display copies become its real cars where the others left
        /// them, and the hidden local duplicates (stale versions of cars that moved on) are removed. A client goes back
        /// to its own world: the network copies disappear and its hidden cars come back where they were.
        /// What the session left on bodies and in lists keyed by its objects (the next session's net ids start at 1 again):
        /// glued copies' joints left free (CopyJointTick runs in a session only: they stayed position-free until a reload),
        /// bodies left at a gentle depenetration, crash holds and waits, parts thrown off a carrier.
        private static void ResetSessionLeftovers()
        {
            EntityPhysics.ResetFreedJoints();
            EntityLocks.ResetGentleBodies();
            EntityPhysics.ResetCrashHolds(); DevHooks.CrashReset?.Invoke(); EntityAttachments.ResetCarriedOff();
        }

        public static void Reset(bool wasHost = true)
        {
            // a session that ends is a reconnect's other half: the VR state of the old player must not survive it
            // (the held grab, the open UI press, the latched stick, the seat). A read-only call: it changes no state
            // on the wire and touches no protocol field.
            try { Fixes.VrContractBridge.SanitizeReconnect(); } catch (System.Exception quietError) { Diagnostics.QuietErrors.Once("Entities.SanitizeReconnect", quietError); }
            // the death's corpse and item ids belong to the session that made them
            EntityRagdolls.DeathReset();
            Tpa.ResetTelemetry();
            ResetTpaSync();
            DevHooks.TrafficReset?.Invoke();   // session ids start at 1 again; no old object's traffic belongs to the next one
            EntityPhysics.ResetStandInterpolation();
            foreach (var e in ByNet.Values)
            {
                if (e.Root == null || !e.Proxy) continue;
                if (wasHost) SetProxy(e, false);
                else
                {
                    foreach (var it in e.Items) if (it != null) UnityEngine.Object.Destroy(it.gameObject);   // OnDestroy takes it off the save list
                    UnityEngine.Object.Destroy(e.Root.gameObject);
                }
            }
            ProxyItems.Clear(); EntityCarSignals.ResetSignals(); _rideCars.Clear(); CargoGhostNets.Clear(); EntityRagdolls.ResetCopies(); EntityEffects.ResetSpraying();
            EntityLocks.ResetHostSetting();   // a client: its own setting again
            EntityWeather.StormReset();   // a client keeps the storms it has: its own from now
            ClearProxyBindings();
            EntityWorldLeases.RestoreBuiltIns();
            HitchReset(wasHost);
            ResetSessionLeftovers();
            if (wasHost) ObjectData.KeepStoredSaved();   // needs the groups: before they are cleared
            ByNet.Clear(); Server.Clear(); _ownerHistoryEvents = 0; _lateOwners.Clear(); _reconfirmedAt.Clear(); PendingShare.Clear(); _nextNet = 1; _serverLocked.Clear(); _placed.Clear(); _byItem.Clear(); _byOwn.Clear(); _placedDirty = true; DevHooks.EntitySessionReset?.Invoke();
            // keyed by copies and network ids (which start at 1 again next session). (Known, the server's "sent to player N"
            // sets, needs nothing here: ServerOnJoin starts every joiner with an empty one - rehost.py)
            EntityPhysics.ResetPhysicalCars(); _refetchedAt.Clear(); _refetchLater.Clear(); _lostParts.Clear(); EntityAI.BreaksReset();
            EntityEdits.ResetTankEditTruth(); _tankAddsOut.Clear(); _censusFirst.Clear(); _censusDue.Clear(); _repairWait.Clear(); _repairCycle.Clear(); _repairCursor = 0; _repairRunAt.Clear(); _placeRunAt.Clear(); _placeWait.Clear();
            EntityRepair.ResetPoiCensus(); EntityWorldLeases.ResetLeaseSession();
            EntitySeats.ShotgunReset();
            EntityAI.AiReset();
            EntityRabbits.RabbitReset();
            PoiUsablesReset(); LiveUsablesReset();
            InterestReset(); EditCheckReset();
            EntityHands.WornReset();
            EntityLifetimeStreaming.ClearPlayerDeleted();
            EntityWorldClock.ClockReset();
            _hitchOps.Clear(); _hitchTransfers.Clear(); EntityHitches.ClearCommands(); _hitchDeparted.Clear();
        }

        // ------------------------------------------------------------------ local side

        /// Load test: a car's shareable record (the same bytes a Share carries), for bots that "drive" copies of it.
        public static byte[] CaptureRecord(tosaveitemscript root) =>
            RecordCodec.Encode(ItemSnapshot.CaptureGroup(ItemSnapshot.Group(root), new List<itemDataClass>()));

        /// Share the car (group root) — owner = this machine.
        public static string ShareCar(tosaveitemscript root)
        {
            if (root == null || root.car == null) return "{\"error\":\"not a car\"}";
            return ShareItem(root, null);
        }

        /// Share an item or car with everything that belongs to it (parts, locked items) — owner = this machine.
        public static string ShareItem(tosaveitemscript root, List<tosaveitemscript> group)
        {
            if (!InSession) return "{\"error\":\"not in a session\"}";
            if (root == null) return "{\"error\":\"nothing\"}";
            // by reference only: a stored-away object's RootId can equal a new item's idInSave on a joiner (the host's ids
            // and the joiner's own counter), and the new item was never shared (stackcargo, 2026-11-11)
            foreach (var e0 in ByNet.Values) if (ReferenceEquals(e0.Root, root)) return "{\"already\":" + e0.NetId + "}";
            if (PendingShare.ContainsKey(root.idInSave)) return "{\"pending\":true}";
            EntityRabbits.RabbitBeforeShare(root);
            var items = group ?? ItemSnapshot.Group(root);
            var contents = StoredContentsApart ? StoredContents(root, items) : null;
            var perItem = new List<itemDataClass>();
            var cap = ItemSnapshot.CaptureGroup(items, perItem);
            // one record per member, or the copies' indices drift from ours (parts go by index): a member the game
            // can't save (SaveToDictionary returns nothing) stays out of the shared group
            bool aligned = true;
            for (int i = 0; i < items.Count; i++) if (perItem[i] == null || perItem[i].items.Count != 1) { aligned = false; break; }
            if (!aligned)
            {
                var keep = new List<tosaveitemscript>();
                for (int i = 0; i < items.Count; i++)
                {
                    if (perItem[i] != null && perItem[i].items.Count == 1) { keep.Add(items[i]); continue; }
                    ShareMembersDropped++;
                    if (ShareMembersDropped <= 30) Plugin.Log.LogWarning($"share {root.name}: member {i} {(items[i] != null ? items[i].name : "null")} gives {(perItem[i] != null ? perItem[i].items.Count : 0)} records - left out of the group");
                }
                items = keep; perItem = new List<itemDataClass>();
                cap = ItemSnapshot.CaptureGroup(items, perItem);
            }
            byte[] rec = RecordCodec.Encode(cap);
            var ent = new Ent { Root = root, Items = items, OwnerId = MyId, ResyncHashes = EntityResync.StateHashes(items, perItem) };
            PendingShare[root.idInSave] = ent;
            W.Reset(); W.U8(Share); W.U32(root.idInSave); W.VarU32((uint)rec.Length); W.Bytes(rec, 0, rec.Length);
            EntityHands.WriteShareWorn(W, root);   // [u8 slot, pose]: already on the local player's head (Entities.Worn)
            ToServer(W, true);
            if (contents != null) foreach (var c in contents) { ShareItem(c, null); StoredContentsShared++; }
            return "{\"shared\":true,\"items\":" + items.Count + ",\"bytes\":" + rec.Length + "}";
        }

        /// A/B: what lies stored in a container of the object (a car's trunk, a crate: physics-locked, loose) is shared as
        /// an object of its own, stored there, as everything stored after the car was shared already is. As a member of
        /// the car's group it had no way to leave it: no pose of its own, the census sees a loose member only as "off",
        /// and another player picking it up claimed the whole car (no object of its own to claim) or, with someone in
        /// the car, nothing. Playtest 2026-11-06 ("things from my trunk are STILL desynced, they don't appear for me when
        /// they take it from my trunk"): the host's Car06P held three such members from the session's start. False = before.
        public static bool StoredContentsApart = true;
        public static long StoredContentsShared;

        /// Takes the stored contents (and what is on or in them) out of `items`; returns them, the outermost ones only.
        private static List<tosaveitemscript> StoredContents(tosaveitemscript root, List<tosaveitemscript> items)
        {
            List<tosaveitemscript> outer = null;
            foreach (var it in items)
            {
                if (it == null || it == root || it.P == null || it.P.physlock == null) continue;
                if (it.attachable != null && it.attachable.attached) continue;
                (outer ?? (outer = new List<tosaveitemscript>())).Add(it);
            }
            if (outer == null) return null;
            // stored inside another stored thing (cans in a crate in the trunk): they go with that one's own share
            outer.RemoveAll(c => outer.Exists(o => o != c && c.transform.IsChildOf(o.transform)));
            var gone = new HashSet<tosaveitemscript>();
            foreach (var c in outer) foreach (var m in ItemSnapshot.Group(c)) gone.Add(m);
            items.RemoveAll(m => m != root && (gone.Contains(m) || outer.Exists(c => m != null && m.transform.IsChildOf(c.transform))));
            return outer;
        }

        internal static void ToServer(NetWriter w, bool reliable)
        {
            if (w.Len >= 5 && (w.Buf[0] == Claim || w.Buf[0] == RemoveItem))
            {
                uint net = (uint)(w.Buf[1] | w.Buf[2] << 8 | w.Buf[3] << 16 | w.Buf[4] << 24);
                ByNet.TryGetValue(net, out var telemetryEntity);
                SessionLog.Event(w.Buf[0] == Claim ? "claim-sent" : "remove-sent", net, from: MyId, epoch: telemetryEntity != null ? telemetryEntity.Epoch : 0, count: w.Len, result: w.Buf[0] == Claim && w.Len >= 6 ? ClaimName((ClaimReason)w.Buf[5]) : "ok");
            }
            if (IsHost)
            {
                var r = new NetReader(); r.Load(w.Len); Buffer.BlockCopy(w.Buf, 0, r.Buf, 0, w.Len);
                byte type = r.U8();
                ServerReceive(0, type, r);
            }
            else Mp.Client?.SendRaw(w, reliable ? SteamTransport.SendReliable : SteamTransport.SendUnreliable);
        }

        /// In the local player's inventory with its model hidden (fpscontroller.InvStore: parented to the inventory point,
        /// disableThisWhenStored off). The copies elsewhere showed it floating in the middle of that player (v0.64.4,
        /// first play session with a friend).
        internal static bool IsStored(tosaveitemscript it)
        {
            var p = it != null ? it.P : null;
            return p != null && p.disableThisWhenStored != null && !p.disableThisWhenStored.gameObject.activeSelf && p.inInventory() > 0 ||
                   EntityHoses.AnyStored(it);   // a hose is stored by the end in the hand (Entities.Hoses)
        }

        /// A copy follows its owner's inventory: hidden the way the game hides a stored item, shown again when it comes out.
        private static void ShowStored(Ent e, bool stored)
        {
            e.Stored = stored;
            var p = e.Root != null ? e.Root.P : null;
            if (p != null && p.disableThisWhenStored != null) p.disableThisWhenStored.gameObject.SetActive(!stored);
            EntityHoses.ShowStored(e, stored);
            ShowCarriedCollisions(e);
            StoredShown++;
        }
        public static long StoredShown;

        /// Per frame (after Mp.Tick): owner states out, proxies shown, driver-seat claims.
        private static float _lastDriveClaimTry;
        /// below these a loose, awake body counts as at rest (m/s, rad/s)
        public static float RestSpeed = 0.05f, RestSpin = 0.5f;
        private static void DriveClaimTick()
        {
            if (Time.unscaledTime - _lastDriveClaimTry < 1.5f) return;
            _lastDriveClaimTry = Time.unscaledTime;
            var pl = mainscript.s != null ? mainscript.s.player : null;
            if (pl == null || !pl.Bsitting || pl.seat == null) { _frozenAtWheel = null; return; }
            if (!pl.seat.driverSeat0) { _frozenAtWheel = null; return; }   // passengers never claim — incl. shotgun (driverSeat1 = the front passenger)
            var root = pl.seat.transform.root;
            foreach (var e in LookupSet())
                if (e.Root != null && e.Root.transform.root == root && (e.Root.transform == root))
                {
                    if (!e.Proxy) { FreeOwnedCarAtWheel(e); return; }
                    _frozenAtWheel = null;
                    W.Reset(); WriteClaim(W, e.NetId, ClaimReason.DriverRetry); ToServer(W, true);
                    ClaimsSent++;
                    return;
                }
            _frozenAtWheel = null;
        }

        /// Our car, our player at its wheel, its body still frozen two checks (1.5 s) apart: let it go. Taking a car over
        /// only restores the bodies the copy froze (MadeKinematic); one the GAME had frozen first (every placed item is
        /// frozen; a car placed again for a player who comes back to it) goes through the game's unfreeze, which
        /// UnfreezeOnGround holds while it finds no ground under the car's middle (up to 2 minutes). The friend sat at the
        /// wheel of a car frozen two wheels up and couldn't move it; the host, whose own body had been frozen by the copy
        /// and was restored at once, drove off (2026-11-21). A player in the seat means the world around it is there.
        /// Holds that are real stay: a teleport's landing, a world loading, a join, a trailer waiting for its hitch — and
        /// burial: a car marked buried is buried in the game's own sense (undergroundSpawnScript buries what it spawns, the
        /// shovel digs it out, the flag is saved and shared), never dug out by sitting in it. The car's other members the
        /// game froze (a door or hood on a joint holds the car where it is) go with it, as the game's own unfreeze
        /// (tosaveitemscript.DistUnFreezeRB) would let them go: not buried, not in a hand.
        private static Ent _frozenAtWheel;
        private static float _frozenAtWheelSince;
        public static long CarsFreedAtWheel, MembersFreedAtWheel;
        private static void FreeOwnedCarAtWheel(Ent e)
        {
            var it = e.Root;
            var rb = it.GetComponent<Rigidbody>();
            if (rb == null || !rb.isKinematic || it.buried || Tpa.Holding(rb) || Fixes.LoadFreeze.Holding || JoinLoading.Showing || e.HitchWaiting)
            { _frozenAtWheel = null; return; }
            float now = Time.realtimeSinceStartup;
            if (_frozenAtWheel != e) { _frozenAtWheel = e; _frozenAtWheelSince = now; return; }
            string why = Fixes.UnfreezeOnGround.Holding(it) ? "the unfreeze ground check found no ground under its middle" : "frozen with no hold known";
            Fixes.UnfreezeOnGround.Forget(it);
            rb.isKinematic = false;
            int members = 0;
            for (int i = 0; i < e.Items.Count; i++)
            {
                var m = e.Items[i];
                if (m == null || m == it || PartApart(e, i) || m.buried || (m.P != null && m.P.inRightHand)) continue;
                var mrb = m.GetComponent<Rigidbody>();
                if (mrb == null || !mrb.isKinematic || Tpa.Holding(mrb)) continue;
                Fixes.UnfreezeOnGround.Forget(m);
                mrb.isKinematic = false;
                members++;
            }
            CarsFreedAtWheel++; MembersFreedAtWheel += members;
            if (CarsFreedAtWheel <= 20)
                Plugin.Log.LogWarning($"car frozen at our wheel: {it.name} net {e.NetId} (owner {e.OwnerId}, ours), {now - _frozenAtWheelSince:F1} s: {why} — let go, with {members} frozen member(s)");
            SessionLog.Event("car-freed-at-wheel", e.NetId, epoch: e.Epoch, count: members, result: why);
            _frozenAtWheel = null;
        }

        public static void Tick()
        {
            EntityProxyPresentation.CopyLodTick();
            if (!InSession) return;
            TickSessionWork();
            float dt = Time.unscaledDeltaTime;
            TickClocks(dt);
            double now = Time.realtimeSinceStartupAsDouble;
            TickWorld(dt);
            TickDormant();
            TickStates(dt, now);
            TickEffects(dt);
        }

        private static void TickSessionWork()
        {
            DevHooks.EntityWatch?.Invoke();
            AnomalyTick();
            DevHooks.EntityScans?.Invoke();
            GrabRefusedTick();
            RefetchLaterTick();
            EntityAI.BreakWaitTick();
            EntityCarTuning.CarTuneTick();
            ObjectData.Tick();
            EntityAI.WorldBreakTick();
            EntityRepair.PoiCensusTick();
        }

        private static void TickClocks(float dt)
        {
            EntityWorldClock.HostClockTick();
            DriveClaimTick();
            EntitySeats.ShotgunTick(dt);
            EntityCargoInteraction.PushTick(dt);
            EntityRadio.RadioTick(dt);
            EntitySeats.KeyTick(); DevHooks.KeyTestTick?.Invoke();
            HitchTick(); EntityEditBack.EditBackTick();
            EntityLocks.PhysLockTick(dt);
            EntityCargoInteraction.PushGripTick();
            EntityWeather.StormTick(dt);
            EntityWorldClock.ServerTimeTick(dt);
            ServerInterestTick(dt);
            ServerHandoffTick(dt);
            EntityRabbits.ServerRabbitTick(dt);
            EntityWorldClock.SleepTick(dt);
        }

        private static void TickWorld(float dt)
        {
            _driverCheck += dt;
            if (_driverCheck > 0.5f) { _driverCheck = 0; CheckDriverSeat(); }
            EntityWorldLeases.LeaseTick();
            LiveUsableTick();
            EditTick();
            EntityCarTuning.CopyFluidTick();
            ReshareTick();
            EntityExplosions.BlastTick();
            MemberGoneTick();
            if (IsHost) EntityAuthorityInterest.ShareQuotaTick();
            EntityAI.AiTick();
            EntityRabbits.RabbitTick();
            EntityHands.WornTick();
            EntityLocks.GentleTick();
            EntityCargoInteraction.ClaimTraceTick();
            ResyncFrameTick(dt);
        }

        private static void TickDormant()
        {
            // the stored-away objects' far records: every DormantEveryFrames frames, not every frame (Entities.Placed)
            if (LoopPlacedOnly && Time.frameCount - _dormantFrame >= DormantEveryFrames)
            {
                _dormantFrame = Time.frameCount;
                foreach (var e in ByNet.Values) if (ReferenceEquals(e.Root, null) || e.Root == null) DormantTick(e);
            }
        }

        private static void TickStates(float dt, double now)
        {
            foreach (var e in LoopPlacedOnly ? Placed() : AllEnts())
            {
                if (e.Root == null)   // ResyncFrameTick resolved the group; still in the far store: dormant
                {
                    if (!LoopPlacedOnly) DormantTick(e);
                    continue;
                }
                // bolted in: moves with its parent — after one last state if the last one said "in my hands" (held, then
                // bolted on: that state was the server's last word on it)
                // a copy stored in a container here while its owner has it elsewhere (every kind of copy: shown by its
                // interpolator, simulated, at rest, bolted on — before the skip below: a part bolted on in a container)
                bool wornRides = EntityHands.WornRides(e);   // on its wearer's head here: placed by WornLate
                TickPoseLock(e);
                if (e.Proxy && !e.PoseLocked && (e.CarriedBy == 0 || (e.Held)) && !wornRides) EntityLocks.CheckCopyLock(e, now);
                if (e.ReleaseGhost) EntityLocks.ReleaseGhostTick(e);
                bool attachedRides = RidesBolted(e) || EntityProxyPresentation.AttachedCarPart(e);
                if (attachedRides && e.Proxy) continue;
                if (!e.Proxy) TickOwnedState(e, dt, now, attachedRides);
                else TickCopyState(e, dt, now, wornRides);
            }
        }

        private static void TickOwnedState(Ent e, float dt, double now, bool attachedRides)
        {
            if (e.HitchWaiting) { e.RestWindow = default; return; }
            var mount = e.Root.P != null ? e.Root.P.physlock : null;
            bool locked = mount != null;
            uint lockFrame = LockedFrame(e, mount, RagdollFrame(e), out var lockPos, out var lockRot, out int lockItem, out int lockMount);
            uint lockContainer = locked && lockFrame == 0 && lockPos.sqrMagnitude <= 1e4f ? WorldLockContainer(e) : 0;
            bool lockChange = e.LockPose.Transition(locked, mount, lockFrame, e.Epoch) || lockContainer != e.SentLockContainer;
            e.SendAcc += dt;
            // held, or let go less than FastAfterReleaseS ago: HeldStateHz. The copies need about one send interval of
            // buffer to show it smoothly: at 20 Hz a held barrel was drawn ~90 ms behind and fell that late.
            float sendEvery = 1f / (EntityHands.HeldStateHz > Protocol.StateHz && (e.SentHeld || now < e.FastSendUntil) ? EntityHands.HeldStateHz : Protocol.StateHz);
            if (!lockChange && e.SendAcc < sendEvery) return;
            e.SendAcc = Mathf.Max(0f, e.SendAcc - sendEvery);
            if (e.SendAcc > sendEvery) e.SendAcc = 0;
            if (attachedRides && !lockChange && (!(e.SentHeld || e.SentStored))) { e.RestWindow = default; StatesSkippedAttached++; return; }
            var rb = e.Root.GetComponent<Rigidbody>();
            var t = RagdollFrame(e);
            var poseBody = t == e.Root.transform ? rb : t.GetComponent<Rigidbody>();
            OwnerPose.Read(t, poseBody, out var tp, out var q);   // the body's pose at the stamp's physics step
            var g = mainscript.GlobalFromUnityPos(tp);
            bool stored = IsStored(e.Root), wStored = stored != e.SentStored;
            bool held = IsHeld(e.Root), wHeld = held != e.SentHeld;
            bool handPose = EntityHands.LocalHandPose(e, held, stored, locked, out var handPos, out var handRot);
            bool wHand = handPose != e.SentHandPose || handPose && ((handPos - e.SentHandPos).sqrMagnitude > .001f * .001f || Quaternion.Angle(handRot, e.SentHandRot) > .1f);
            bool spraying = EntityEffects.IsSpraying(e.Root);
            bool ground = EntityProxyPresentation.CompactGround(e) && !held && !stored && !spraying;
            bool compact = (EntityProxyPresentation.CompactFlyer(e) || ground) && !held && !stored && !spraying;
            if (compact) q = Quaternion.Euler(0, q.eulerAngles.y, 0);
            // Resting suspension creep needs 2 cm to wake the stream; moving poses keep the 1 cm threshold.
            bool wPos = BandwidthRules.PositionChanged((g - e.LastSentPos).sqrMagnitude, e.Root.car != null && e.SentAtRest && !e.SentDriven);
            bool wRot = Quaternion.Angle(q, e.LastSentRot) > BandwidthRules.RotationDeg;
            Vector3d lockBaseline = lockFrame != 0 ? new Vector3d(lockPos.x, lockPos.y, lockPos.z) : g;
            var lockBaselineRot = lockFrame != 0 ? lockRot : q;
            if (locked) { wPos = e.LockPose.Moved(lockBaseline, lockBaselineRot); wRot = false; }
            if (lockChange) { e.QuietTail = default; e.SentAtRest = false; }
            if (spraying != e.SentSpraying) { e.SentSpraying = spraying; e.SprayRepeat = 3; }
            bool wSpray = e.SprayRepeat > 0;
            if (wSpray) e.SprayRepeat--;
            int sig = EntityCarSignals.CarSignalKey(e);
            if (sig != e.SentSigKey) { e.SentSigKey = sig; e.SigRepeat = 3; }
            bool wSig = e.SigRepeat > 0;
            if (wSig) e.SigRepeat--;
            bool limbs = EntityRagdolls.RagdollMoved(e);
            bool wAwake = poseBody != null && !poseBody.isKinematic && !poseBody.IsSleeping() &&
                          (poseBody.velocity.sqrMagnitude > RestSpeed * RestSpeed || poseBody.angularVelocity.sqrMagnitude > RestSpin * RestSpin);
            bool corpseRoot = t != e.Root.transform && rb != null && rb.velocity.sqrMagnitude > RestSpeed * RestSpeed;
            bool driven = IsLocalDriver(e.Root), wDriver = driven != e.SentDriven;
            bool velocityMoving = poseBody != null && !poseBody.isKinematic && poseBody.velocity.sqrMagnitude > RestSpeed * RestSpeed;
            bool unlocked = e.LockPose.Locked && !locked;
            bool released = !held && !stored && (e.SentHeld || e.SentStored || unlocked);
            bool audience = OwnerAudience(g);
            bool entered = audience && !e.StateAudience;
            e.StateAudience = audience;
            bool first = e.LastStateEpoch != e.Epoch || entered;
            bool restEligible = BandwidthRules.RestEligible(driven, held, stored, locked,
                attachedRides || e.RideCar != 0, limbs, spraying)
                && HangsOnJoint(e);   // hanging things (fresheners) only: cars and loose items, in containers too, keep the old thresholds (physlockcheck)
            bool outsideRest = BandwidthRules.RestPoseChanged((g - e.LastSentPos).sqrMagnitude, Quaternion.Angle(q, e.LastSentRot));
            bool restWake = restEligible && e.SentAtRest && outsideRest;
            if (BandwidthRules.RestReference(ref e.RestWindow, now, restEligible, first || released || unlocked || lockChange || restWake,
                BandwidthRules.RestPoseChanged((g - e.RestReferencePos).sqrMagnitude, Quaternion.Angle(q, e.RestReferenceRot))))
            { e.RestReferencePos = g; e.RestReferenceRot = q; }
            // wastecheck, 2026-11-17: a hanging pendulum settles inside 2 cm / 1 degree (BandwidthRules.RestWake*).
            // While at rest the baseline is the sent rest pose, never the previous physics sample.
            bool restQuiet = BandwidthRules.RestQuiet(restEligible, e.SentAtRest, outsideRest, now - e.RestWindow.Since) &&
                             !first && !released && !unlocked && !lockChange;
            if (restQuiet) { wPos = wRot = wAwake = velocityMoving = false; }
            bool moving = EntityProxyPresentation.StateMoving(e, wPos || wRot, limbs, wAwake, ref velocityMoving, ground);
            // Resume across release, ownership and unlock, including the sample before physics starts.
            // Position/rotation above count even when the solver reports no velocity or sleeps.
            EntityProxyPresentation.ReleaseMotion(ref e.ReleaseMoving, released, held, stored, ref moving, first, unlocked);
            if (released && e.SentHeld) e.FastSendUntil = now + EntityHands.FastAfterReleaseS;
            bool control = lockChange || wStored || wHeld || wHand || wSig || wSpray || wDriver;
            WS.Reset(); EntityProxyPresentation.WriteWheels(WS, e); EntityProxyPresentation.WriteEngine(WS, e); EntityCarSignals.WriteSignals(WS, e);
            bool visual = BandwidthRules.CarVisualChanged(e.SentState, e.SentStateLength, WS.Buf, WS.Len);
            var quiet = BandwidthRules.StateQuiet(ref e.QuietTail, now, first || released || unlocked, wPos || wRot, limbs, visual, control, moving, e.SentAtRest,
                                                 locked, attachedRides, now - e.LastStateAt, driven, stored, e.ReleaseMoving, restQuiet);
            if (quiet != BandwidthRules.Quiet.None && quiet != BandwidthRules.Quiet.Final)
            {
                if (quiet == BandwidthRules.Quiet.Locked) StatesSkippedLocked++;
                else if (e.Rag != null && e.Rag.SentPos != null) { StatesSkippedRagdoll++; if (corpseRoot) StatesSkippedCorpseRoot++; }
                else { StatesSkippedPose++; if (corpseRoot) StatesSkippedCorpseRoot++; }
                return;
            }
            if (wAwake) e.WhyAwake++; if (wPos) e.WhyPos++; if (wRot) e.WhyRot++; if (wStored) e.WhyStored++;
            Buffer.BlockCopy(WS.Buf, 0, e.SentState, 0, WS.Len); e.SentStateLength = WS.Len;
            bool final = EntityProxyPresentation.FinalState(locked, lockFrame, quiet, moving, driven);
            e.SentAtRest = !moving || final; e.SentMoving = velocityMoving;
            var v = poseBody != null && moving && !final ? poseBody.velocity : Vector3.zero;
            // stored in a container (no body of its own): the velocity of the body it rides — with none, its copies
            // lagged the car 5-6 m at 50 km/h and the release rule took them out of the car (takeover.py A)
            if (poseBody == null && moving && !final && e.Root.P != null && e.Root.P.physlock != null)
            {
                var carrier = t.parent != null ? t.parent.GetComponentInParent<Rigidbody>() : null;
                if (carrier != null && !carrier.isKinematic) v = carrier.GetPointVelocity(t.position);
            }
            // (not just out of a lock, a container or a hand: it rode its carrier without world poses, so the gap is that trip)
            if (e.SeqOut > 0 && !unlocked && !released && !lockChange && ((g - e.LastSentPos).sqrMagnitude > 250000.0 || v.sqrMagnitude > 250000f) && OwnerJumps++ < 30)
                Plugin.Log.LogWarning($"owner jump: {e.Root.name} net {e.NetId} {System.Math.Sqrt((g - e.LastSentPos).sqrMagnitude):F0} m since the last state, v {v.magnitude:F0} m/s, " +
                                      $"at global {g.x:F0},{g.y:F0},{g.z:F0} parent {(t.parent != null ? t.parent.name : "none")} kin {(rb != null && rb.isKinematic)}");
            // pose is from the last physics step: its time on the frame-start clock. `now` (read here, partway
            // through the frame) was off by however long the frame had run so far — 0–15 ms, varying with
            // load: at 16 m/s up to 24 cm of timing noise per state, every copy correcting at once (relay
            // convoy, 16 players: 69 jumps, all copies in the same normal frame, interpolating; v0.57.85)
            double stamp = Time.unscaledTimeAsDouble - (Time.timeAsDouble - Time.fixedTimeAsDouble);
            // A lock/unlock can happen in the same physics step as the previous pose. The receiver orders ms.
            stamp = EntityProxyPresentation.PoseStamp(stamp, e.LastPoseStamp, first);
            e.LastPoseStamp = stamp;
            Vector3 lp = default; Quaternion lq = Quaternion.identity;
            uint carriedBy = held ? EntityHands.CarriedBy(e, tp, q, out lp, out lq) : !stored && !locked && !compact ? RidingCar(e, t, tp, q, out lp, out lq, resting: final || !moving) : 0;
            if (locked && lockFrame != 0) { carriedBy = lockFrame; lp = lockPos; lq = lockRot; }
            else if (lockContainer != 0) { lp = lockPos; lq = lockRot; }
            WS.Reset();
            bool ragKey = false;
            if (compact) CompactPoseCodec.Write(WS, e.NetId, e.Epoch, (ushort)(e.SeqOut + 1), stamp, g.x, g.y, g.z, q.eulerAngles.y, moving && !final, final);
            else
            {
                EntityCodec.WriteStateHead(WS, e.NetId, e.Epoch, (ushort)(e.SeqOut + 1), stamp, g, q, v, driven, stored, held, spraying, carriedBy, lp, lq, final, locked, lockItem, lockMount, lockContainer, handPose, handPos, handRot);
                WS.Bytes(e.SentState, 0, e.SentStateLength);
                int ragAt = WS.Len; ragKey = EntityRagdolls.WriteRagdoll(WS, e, first || final);
                if (WS.Buf[ragAt] > 0) EntityRagdolls.RagdollStatesSent++;
            }
            e.SentStored = stored; e.SentHeld = held;
            e.SentHandPose = handPose; e.SentHandPos = handPos; e.SentHandRot = handRot;
            if (lockChange && (locked || e.LockPose.Locked))
                SessionLog.Event(locked ? "physlock-lock" : "physlock-unlock", e.NetId, lockFrame, from: MyId, epoch: e.Epoch);
            e.LockPose.Sent(locked, mount, lockFrame, e.Epoch, lockBaseline, lockBaselineRot);
            e.SentLockContainer = lockContainer;
            e.LastStateAt = now; e.LastStateEpoch = e.Epoch;
            e.SentDriven = driven; e.SeqOut++;
            bool poseSent = OwnerPoseDue(e, audience, first || final || restWake || lockChange || wStored || wHeld || wHand || wDriver, now);
            if (poseSent)
            {
                TelemetrySentTeleport(e, g, v);
                ToServer(WS, final || restWake || lockChange || wStored || wHeld || ragKey);   // a ragdoll Key: the Deltas after it need it
                EntityTelemetry.TelemetryPose(e, 0, stamp, g, q, v);
                StatesSent++;
            }
            EntityRagdolls.RagdollSent(e, poseSent);
            e.LastSentPos = g; e.LastSentRot = q;
        }

        private static void TickCopyState(Ent e, float dt, double now, bool wornRides)
        {
            if (EntityHands.HandManaged(e)) { }   // HandItemRender, after final hand targets and before IK
            else if (wornRides) { }
            else if (e.Physical || (e.MovedByBody && e.CarriedBy == 0))
            {
                // moved by physics (FixedTick steers it, or moves the kinematic body): what the viewer sees is the
                // interpolated body
                e.Observe(mainscript.GlobalFromUnityPos(e.Root.transform.position), dt);
            }
            else if (EntityLocks.RidesOwnersContainer(e)) EntityLocks.StoredRides++;   // in its owner's car's container: it rides that car's copy
            else if (e.Ip != null && e.Ip.Ready && !(EntityLocks.LockedAway(e)))   // held in a container here, its owner's far: it rides that
            {
                EntityHands.EvalShown(e, now, dt, out var pos, out var rot);
                e.ShownPos = pos;
                e.Observe(pos, dt);
                if (e.Ip.Extrapolating) e.ExtrapFrames++;
                var t = e.Root.transform;
                t.SetPositionAndRotation(mainscript.UnityPosFromGlobal(pos), rot);
            }
        }

        private static void TickEffects(float dt)
        {
            EntityEffects.SprayTick(dt);
            EntityRagdolls.RagdollTick(dt);   // after the copies moved: their limbs relative to where they are now
        }


        public static long OwnerJumps;

        private static bool IsLocalDriver(tosaveitemscript root)
        {
            var pl = mainscript.s != null ? mainscript.s.player : null;
            if (pl == null || !pl.Bsitting || pl.seat == null || !pl.seat.driverSeat0) return false;   // driverSeat1 is shotgun
            // the car itself, not what lies in it: a lamp stored on the back seat reported "driven" with every state while
            // the host sat at the wheel, and the server refused anyone's grab of it as a takeover (takeover.py B)
            return pl.seat.transform.root == root.transform.root && root.transform == root.transform.root;
        }

        private static void CheckDriverSeat()
        {
            var pl = mainscript.s != null ? mainscript.s.player : null;
            if (pl == null || !pl.Bsitting || pl.seat == null || !pl.seat.driverSeat0) { _claimedFor = 0; return; }
            var root = pl.seat.transform.root.GetComponent<tosaveitemscript>();
            if (root == null || root.car == null) return;
            foreach (var e in Placed())
                if (e.Root == root)
                {
                    if (e.OwnerId != MyId && _claimedFor != e.NetId)
                    {
                        _claimedFor = e.NetId;          // once per sit-down (reset when standing up)
                        W.Reset(); WriteClaim(W, e.NetId, ClaimReason.Driver); ToServer(W, true);
                        ClaimsSent++;
                    }
                    else EntitySeats.DriverSeatConflictTick(pl, e);   // our claim answered: someone else at this wheel (Entities.Seat)
                    return;
                }
            ShareItem(root, null);
        }

        // ------------------------------------------------------------------ server side (host)

        /// Messages from player `from` (0 = the host itself).
        public static void ServerReceive(int from, byte type, NetReader r)
        {
            switch (type)
            {
                case Share: ServerMessageShare(from, r); return;
                case CompactState:
                case State: ServerMessageState(from, type, r); return;
                case PartOff: ServerMessagePartOff(from, r); return;
                case LeaseReq: EntityWorldLeases.ServerLeaseRequest(from, r); break;
                case LeaseDone: EntityWorldLeases.ServerLeaseDoneRequest(from, r); break;
                case Resync: ServerResync(from, r); break;
                case Edit: ServerEdit(from, r); break;
                case Protocol.LiveUsable: ServerLiveUsable(from, r); break;
                case IgnitionKey: EntitySeats.ServerKey(from, r); break;
                case ShotgunIn: EntitySeats.ServerShotgun(from, r); break;
                case PushIn: ServerPush(from, r); break;
                case PlayerCombat.PlayerDamage: PlayerCombat.ServerReceive(from, r); break;
                case ShotFx: EntityEffects.ServerShotFx(from, r); break;
                case ExplodeReq: EntityExplosions.ServerExplodeReq(from, r); break;
                case ExplosionFx: EntityExplosions.ServerExplosionFx(from, r); break;
                case PlayerSound: EntityEffects.ServerPlayerSound(from, r); break;
                case BreakHit: ServerBreakHit(from, r); break;
                case BreakFx: ServerMessageBreakFx(from, r); return;
                case CarTune: ServerMessageCarTune(from, r); return;
                case ModData: if (ServerKeepObjectData(from, r)) ServerFwdAll(from, r, true); return;
                case WorldBreak: ServerMessageWorldBreak(from, r); return;
                case AiState: ServerMessageAiState(from, r); return;
                case AiSound: ServerFwdAll(from, r, true); break;
                case RabbitState: ServerMessageRabbitState(from, r); return;
                case RabbitFx: ServerFwdAll(from, r, true); break;
                case PoiUsable: ServerPoiUsable(from, r); break;
                case RemoveItem: ServerMessageRemoveItem(from, r); return;
                case Refetch: ServerMessageRefetch(from, r); return;
                case SleepSync: ServerMessageSleepSync(from, r); return;
                case ContactImpulse: ServerMessageContactImpulse(from, r); return;
                case DetachReq: ServerMessageDetachReq(from, r); return;
                case AttachSync: ServerAttach(from, r); break;
                case AttachReq: ServerAttachReq(from, r); break;
                case HitchRequest: ServerHitchRequest(from, r); break;
                case HitchFrozen: ServerHitchFrozen(from, r); break;
                case HitchResult: ServerHitchResult(from, r); break;
                case CensusAsk: ServerCensusAsk(from, r); break;
                case PoiCensus: EntityRepair.ServerPoiCensus(from, r); break;
                case Worn: EntityHands.ServerWorn(from, r); break;
                case MemberGone: ServerMemberGone(from, r); break;
                case CensusReply: ServerCensusReply(from, r); break;
                case CensusRepair: ServerCensusRepair(from, r); break;
                case DetachSync: ServerDetachSync(from, r); break;
                case CrashClaim: ServerMessageCrashClaim(from, r); return;
                case CrashRelease: ServerMessageCrashRelease(from, r); return;
                case HandoverState: ServerHandover(from, r); break;
                case Claim: ServerClaim(from, r); break;
            }
        }

        private static void ServerMessageShare(int from, NetReader r)
        {
            uint localRoot = r.U32(); int n = (int)r.VarU32();
            if (r.Bad || n < 0 || n > r.Remaining) return;
            if (!EntityAuthorityInterest.ShareAllowed(from, n)) return;
            var rec = new byte[n]; Buffer.BlockCopy(r.Buf, r.Pos, rec, 0, n); r.Pos += n;
            var se = new SEnt { NetId = _nextNet++, OwnerId = from, Epoch = 1, Record = rec };
            ShareFacts(rec, se);
            ReadShareWorn(r, se, from);
            Server[se.NetId] = se;
            SessionLog.Event("spawn-add", se.NetId, from: from, epoch: se.Epoch, count: 1);
            // the sharer learns its network id; everyone else gets it by distance (Entities.FarStore: interest)
            W.Reset(); W.U8(Assigned); W.U32(localRoot); W.U32(se.NetId); W.U32(se.Epoch);
            ServerSendTo(from, W, true);
            KnownBy(from).Add(se.NetId);
            Offer(se, from);
        }

        private static void ServerMessageState(int from, byte type, NetReader r)
        {
            EntityProxyPresentation.ReadEntityHead(r, type == CompactState, out uint net, out uint epoch, out double st, out var sp, out var sq, out var sv, out bool driven, out bool stored, out bool held, out _);
            bool final = EntityCodec.ReadFinalState;
            if (r.Bad || !Server.TryGetValue(net, out var se) || se.OwnerId != from || se.Epoch != epoch) { StatesStale++; return; }
            // a ragdoll Key: forwarded reliably and never thinned (the Deltas after it need it). A tail this
            // scanner can't size is only "not a Key" - the state itself goes on as before
            bool ragdollKey = false;
            if (type == State)
            {
                if (StateTail.TryRead(r.Buf, 0, r.End, out var tail)) ragdollKey = tail.Mode == StateTail.Mode.Key;
                else if (StateTailMisses++ < 3) Plugin.Log.LogWarning($"[anomaly] state tail unreadable: net {net} from player {from}, {r.End} bytes");
            }
            if (type == CompactState)
            {
                if (se.CompactEpoch != epoch) { se.CompactStamp = 0; se.CompactEpoch = epoch; }
                if (st <= se.CompactStamp) { StatesStale++; return; }
                sv = EntityProxyPresentation.CompactVelocity(EntityProxyPresentation.ReadCompactMoving, sp, st, se.Pos, se.CompactStamp);
                se.CompactStamp = st;
            }
            if (!EntityProxyPresentation.NewerState(st, epoch, ref se.ReceivedStateAt, ref se.ReceivedStateEpoch))
            {
                // a ragdoll Key overtaken by a newer Delta: still the one the Deltas need - cached (if newer than the
                // cached Key) and passed on reliably; the copies keep its Key only (KeepLateKey)
                if (ragdollKey && ServerLateKey(se, r)) { r.Pos = 0; WS.Reset(); WS.Bytes(r.Buf, 0, r.End); if (from != 0) Deliver(WS); Mp.Server?.SendCarState(WS, from, net, se.Pos, true, true, false); }
                StatesStale++; return;
            }
            // an owner whose physics blew up (NaN): keep the last good state — stored, it broke distances and the far
            // store's chunk index; relayed, everyone's copy went with it
            if (!EntityNumbers.Finite(sp) || !EntityNumbers.Finite(sv) || !EntityNumbers.Finite(sq)) { StatesNonFinite++; return; }
            // the owner's word about its car: speeds and jumps it couldn't have made (Plausibility)
            // (every root object: the host's own copy of a far car is stored out, so "is it a car" can't be asked here —
            // plausibility.py C, 2026-10-15: the teleported car wasn't checked)
            // locked in / riding on / carried by something, now or at its last state: it travelled with its carrier
            bool rode = se.Locked || se.LockContainer != 0 || se.Stored || se.Held ||
                        EntityCodec.ReadLockedState || EntityCodec.ReadLockContainer != 0 || EntityCodec.ReadCarriedBy != 0;
            if (se.PartIndex < 0 && !Plausibility.CarState(from, RemotePlayers.NameOf(from) ?? ("player " + from), net, sp, sv.magnitude, se.Speed, stored, held, rode)) return;
            // never thinned away: ragdoll Keys, the final rest state, a driver change,
            // going into / out of an inventory
            bool lockChanged = se.Locked != EntityCodec.ReadLockedState || se.LockFrame != (EntityCodec.ReadLockedState ? EntityCodec.ReadCarriedBy : 0) || se.LockContainer != EntityCodec.ReadLockContainer;
            bool force = final || ragdollKey || lockChanged || driven != se.Driven || stored != se.Stored || held != se.Held || !se.HasState;
            bool reliable = final || ragdollKey || lockChanged || stored != se.Stored || held != se.Held;
            se.Stored = stored; se.Held = held; se.Speed = sv.magnitude; se.AtRest = final || stored;
            se.Pos = sp; se.Rot = sq; se.HasState = true; se.Where = sp;
            se.LockFrame = EntityCodec.ReadLockedState ? EntityCodec.ReadCarriedBy : 0;
            if (se.LockFrame != 0) _serverLocked.Add(se); else _serverLocked.Remove(se);
            se.LockContainer = EntityCodec.ReadLockContainer;
            se.Locked = EntityCodec.ReadLockedState;
            se.LockLocalPos = EntityCodec.ReadLocalPos; se.LockLocalRot = EntityCodec.ReadLocalRot;
            // what is locked in something follows it: the locked ones only (every server object at every car state before)
            if (LoopPlacedOnly) { foreach (var child in _serverLocked) if (child.LockFrame != 0) ServerLockedPose(child); }
            else foreach (var child in Server.Values) if (child.LockFrame != 0) ServerLockedPose(child);
            se.Driven = driven; se.DrivenAt = Time.realtimeSinceStartup;
            if (se.PartIndex >= 0 && Server.TryGetValue(se.ParentNet, out var parentCar)) { } // (parts: position kept for later joiners)
            // relay the same bytes to everyone else, by distance (MpServer.SendCarState); the host applies it locally
            r.Pos = 0; int len = r.End;
            WS.Reset(); WS.Bytes(r.Buf, 0, len);
            se.SettledState = EntityProxyPresentation.FinalSnapshot(r, final || stored || held);
            CacheLatestPose(se, r);
            if (from != 0) Deliver(WS);
            Mp.Server?.SendCarState(WS, from, net, se.Pos, force, reliable, type == CompactState || sv.sqrMagnitude < 0.01f);
        }

        private static void ServerMessagePartOff(int from, NetReader r)
        {
            ServerPartOff(from, r);
        }

        private static void ServerMessageBreakFx(int from, NetReader r)
        {
            EntityAI.ServerKeepBreak(r); ServerFwdAll(from, r, true);
        }

        private static void ServerMessageCarTune(int from, NetReader r)
        {
            if (EntityCarTuning.ServerKeepTune(from, r)) ServerFwdAll(from, r, true);
        }

        private static void ServerMessageWorldBreak(int from, NetReader r)
        {
            EntityAI.ServerKeepWorldBreak(r); ServerFwdAll(from, r, true);
        }

        private static void ServerMessageAiState(int from, NetReader r)
        {
            // the creature's owner's stream, like State: a machine that just lost it doesn't keep steering the copies
            uint net = r.U32();
            if (r.Bad || !Server.TryGetValue(net, out var se) || se.OwnerId != from) { EntityAI.AiStatesStale++; return; }
            int item = (int)r.VarU32();
            if (r.Bad || r.Remaining != 15) { EntityAI.AiStatesStale++; return; }
            if (se.AiSnapshotEpoch != se.Epoch) { se.AiSnapshots.Clear(); se.AiSnapshotEpoch = se.Epoch; }
            se.AiSnapshots[item] = EntityProxyPresentation.FinalSnapshot(r, true);
            RelayCreature(se, from, r);
        }

        private static void ServerMessageRabbitState(int from, NetReader r)
        {
            ServerRabbitState(from, r);
        }

        private static void ServerMessageRemoveItem(int from, NetReader r)
        {
 uint net = r.U32(); if (!r.Bad) ServerRemoveItem(from, net);
        }

        private static void ServerMessageRefetch(int from, NetReader r)
        {
 uint net = r.U32(); bool itself = !r.Bad && r.Remaining > 0 && r.Bool(); if (!r.Bad) ServerRefetch(from, net, itself);
        }

        private static void ServerMessageSleepSync(int from, NetReader r)
        {
 float wt = r.F32(); double st = r.F64(); float sp = r.Remaining >= 4 ? r.F32() : float.NaN; if (!r.Bad && EntityNumbers.Finite(wt) && !double.IsNaN(st) && !double.IsInfinity(st)) EntityWorldClock.ServerSleepSync(from, wt, st, sp);
        }

        private static void ServerMessageContactImpulse(int from, NetReader r)
        {
            uint net = r.U32();
            var imp = new Vector3(r.F32(), r.F32(), r.F32());
            var gp = new Vector3d(r.F64(), r.F64(), r.F64());
            if (!r.Bad && EntityNumbers.Finite(imp) && EntityNumbers.Finite(gp)) ServerContactImpulse(from, net, imp, gp);
        }

        private static void ServerMessageDetachReq(int from, NetReader r)
        {
 uint net = r.U32(); int idx = (int)r.VarU32(); if (!r.Bad) ServerDetachReq(from, net, idx);
        }

        private static void ServerMessageCrashClaim(int from, NetReader r)
        {
 uint net = r.U32(), partner = r.U32(); if (!r.Bad) ServerCrashClaim(from, net, partner);
        }

        private static void ServerMessageCrashRelease(int from, NetReader r)
        {
 uint net = r.U32(); if (!r.Bad) ServerCrashRelease(from, net);
        }

        /// A refused claim: the claimer learns who owns it (it may already simulate it — PickupClaim takes provisional
        /// ownership); the owner hears the same, unchanged, which makes it send one fresh state (Owner: ours again). An
        /// item at rest in its owner's hands sends nothing more — the claimer's copy stayed where its own player had
        /// dropped it, 1.5 m from the owner's hands (contested.py A, v0.65.43).
        public static long RefusedCrash, RefusedHeld, RefusedStored, RefusedDriven;
        private static readonly Dictionary<uint, int> _refuseLogged = new Dictionary<uint, int>();
        private static void RefuseClaim(int from, SEnt se, string why, ClaimReason reason = 0)
        {
            LogOwnerHistory(se);
            SessionLog.Event("claim-refused", se.NetId, from: from, to: se.OwnerId, result: why, epoch: se.Epoch, count: (int)reason);
            ClaimsRefused++;
            if (why.StartsWith("crash")) RefusedCrash++; else if (why == "held") RefusedHeld++; else if (why == "stored") RefusedStored++; else if (why == "worn") EntityHands.WornRefused++; else RefusedDriven++;
            // playtest 2026-10-09: 90 refusals in 7 minutes on the host, "parts locked for both players" — which, and why
            _refuseLogged.TryGetValue(se.NetId, out int n);
            if (n < 3 && _refuseLogged.Count < 60)
            {
                _refuseLogged[se.NetId] = n + 1;
                string nm = ByNet.TryGetValue(se.NetId, out var be) && be.Root != null ? be.Root.name : "not loaded on the host";
                Plugin.Log.LogWarning($"claim refused: net {se.NetId} ({nm}{(se.ParentNet != 0 ? ", part " + se.PartIndex + " of net " + se.ParentNet : "")}) by player {from}, owner {se.OwnerId}: {why} (producer {reason})" +
                                      $" (held {se.Held}, stored {se.Stored}, driven {se.Driven} {(Time.realtimeSinceStartup - se.DrivenAt):F1} s ago, crash {se.CrashReturnTo})");
            }
            W.Reset(); W.U8(Owner); W.U32(se.NetId); W.VarU32((uint)se.OwnerId); W.U32(se.Epoch);
            ServerSendTo(from, W, true);
            if (se.OwnerId == from) return;
            W.Reset(); W.U8(Owner); W.U32(se.NetId); W.VarU32((uint)se.OwnerId); W.U32(se.Epoch);
            ServerSendTo(se.OwnerId, W, true);
        }

        private static void WriteAdd(NetWriter w, SEnt se)
        {
            ServerLockedPose(se);
            w.Reset(); w.U8(Add); w.U32(se.NetId); w.VarU32((uint)se.OwnerId); w.U32(se.Epoch); w.Bool(se.HasState);
            if (se.HasState) { w.F64(se.Pos.x); w.F64(se.Pos.y); w.F64(se.Pos.z); w.F32(se.Rot.x); w.F32(se.Rot.y); w.F32(se.Rot.z); w.F32(se.Rot.w); }
            w.VarU32((uint)se.Record.Length); w.Bytes(se.Record, 0, se.Record.Length);
        }

        private static void WritePartDetached(NetWriter w, SEnt part)
        {
            w.Reset(); w.U8(PartDetached); w.U32(part.ParentNet); w.VarU32((uint)part.PartIndex); w.U32(part.NetId); w.VarU32((uint)part.OwnerId); w.U32(part.Epoch);
            w.F64(part.Pos.x); w.F64(part.Pos.y); w.F64(part.Pos.z); w.F32(part.Rot.x); w.F32(part.Rot.y); w.F32(part.Rot.z); w.F32(part.Rot.w);
            if (part.CarrierNet != 0) { w.U32(part.CarrierNet); w.VarU32((uint)part.CarrierSlot); }
        }

        public static void ServerOnJoin(int playerId)
        {
            EntityWorldClock.ServerWorldClockTo(playerId);
            // the world's objects follow by distance as soon as their position is known (ServerInterestTick)
            Known[playerId] = new HashSet<uint>();
            _hitchDeparted.Remove(playerId);
            EntityRadio.ServerRadioTo(playerId);
            ServerPoiUsablesTo(playerId);   // building doors/gates changed this session
            EntityAI.ServerWorldBreaksTo(playerId);
        }

        /// A player left: their cars go to the host (it keeps simulating them from the last state).
        /// Leases whose holder confirmed the spawn finished (LeaseDone): safe to keep if the holder leaves, because
        /// everything it spawned was already shared. Undone leases are freed: their buildings can be spawned again.

        public static float SilentTakeoverS = 1.5f;   // Mp.Server.SilentTick; 0 = off (A/B: before v0.65.24)
        public static long SilentTakeovers;

        /// Server: a player went silent — what of theirs is moving (a car driving, an item flying) goes to the host, as
        /// when they leave. At rest, held or stored things stay theirs: their copies are right as they are.
        internal static int ServerTakeSilent(int playerId)
        {
            int n = 0;
            foreach (var se in Server.Values)
                if (Busy(se, BusyKind.Hitched) == BusyKind.None && se.OwnerId == playerId && se.HasState &&
                    Busy(se, SilentBusy) == BusyKind.None && se.Speed > 0.5f)
                {
                    ServerSetOwner(se, 0, OwnerChange.PlayerSilent, CrashReturnRule.Clear, W, "player " + playerId + " silent");
                    CascadeOwner(se);
                    n++; SilentTakeovers++;
                }
            return n;
        }

        public static void ServerOnLeave(int playerId)
        {
            _hitchDeparted.Add(playerId);
            EntityAuthorityInterest.ShareQuotaForget(playerId);
            Known.Remove(playerId);
            InterestForget(playerId); EditCheckForget(playerId);
            // a car on loan to another player's crash, due back to the leaver: it stays with the machine simulating it.
            // Returned when the lease ran out, it went to a player who was gone, unsimulated until the hand-off pass gave
            // it to the nearest player (≤ 1 s, or whenever someone comes within 100 m) - crashlease.py
            foreach (var se in Server.Values)
                if (se.CrashReturnTo == playerId) { OwnerLog(se, se.OwnerId, "crash lease: player " + playerId + " left, kept"); se.CrashReturnTo = -1; EntityPhysics.CrashLeasesKept++; }
            foreach (var se in Server.Values)
                if (se.OwnerId == playerId && Busy(se, LeaveBusy) == BusyKind.None)
                {
                    ServerSetOwner(se, 0, OwnerChange.PlayerLeft, CrashReturnRule.Keep, W, "player " + playerId + " left");
                    CascadeOwner(se);
                }
            foreach (var tr in new List<SEnt>(Server.Values))
                if (tr.OwnerId == playerId && Busy(tr, BusyKind.Hitched) != BusyKind.None && Server.TryGetValue(tr.HitchCar, out var tow)) BeginHitchTransfer(tr, tow.OwnerId);
            // the leaver's leases: finished ones stay (their content is shared, holder 0 = the server), unfinished
            // ones are freed so the building isn't stuck half-spawned with spawn flags on everywhere
            EntityWorldLeases.ServerLeaseLeave(playerId);
        }

        internal static void SendToServer(NetWriter w, bool reliable) => ToServer(w, reliable);

        /// Server: pass a received message on unchanged to one player (0 = this machine).
        internal static void ServerForwardRaw(int playerId, NetReader r)
        {
            var w = new NetWriter(); w.Bytes(r.Buf, 0, r.End);
            ServerSendTo(playerId, w, true);
        }

        private static void ServerSendTo(int playerId, NetWriter w, bool reliable)
        {
            if (playerId == 0) { Deliver(w); return; }
            bool sent = Mp.Server != null && Mp.Server.SendToPlayer(playerId, w, reliable);
            if (_tpaSending && !sent) _tpaSendFailed = true;
        }

        private static void ServerSendAll(NetWriter w, bool reliable, int except, Vector3d? near = null, double range = 0)
        {
            // the players first, then the host's own copy: what the host does on receiving it (an old owner's hand-over record,
            // HandoverState) goes out after it — delivered first, the record overtook the Owner message and the new owner
            // dropped it as stale (crashtest v0.65.10: every host → client hand-over late, epoch one behind). And the host's
            // handling may reuse the writer `w` is.
            Mp.Server?.SendToAll(w, reliable, except, near, range);
            if (except != 0) Deliver(w);
        }

        private static void Deliver(NetWriter w)
        {
            var r = new NetReader(); r.Load(w.Len); Buffer.BlockCopy(w.Buf, 0, r.Buf, 0, w.Len);
            ClientReceive(r.U8(), r);
        }

        // ------------------------------------------------------------------ every machine

        /// Shared items this machine got but made no copy of, and why (bridge `mp status`: addRejects).
        public static long AddRejects; public static string AddRejectLast = "";
        private static void AddReject(uint net, string why)
        {
            AddRejects++; AddRejectLast = net + ": " + why;
            if (AddRejects <= 30) Plugin.Log.LogWarning("no copy of net " + net + ": " + why);
        }

        public static void ClientReceive(byte type, NetReader r)
        {
            if (EntityTeleportRefresh.DeferTpa(type, r)) return;
            EntityTeleportRefresh.TpaCopyMessage(type, r);
            switch (type)
            {
                case Assigned: ClientAssigned(r); return;
                case Add: ClientAdd(r); return;
                case CompactState:
                case State: ClientState(type, r); return;
                case PartDetached: ClientPartDetached(r); return;
                case LeaseGrant: ClientLeaseGrant(r); return;
                case LeaseTaken: ClientLeaseTaken(r); return;
                case LeaseFreed: ClientLeaseFreed(r); return;
                case Resync: ApplyResync(r); break;
                case Edit: ApplyEdit(r); break;
                case Protocol.LiveUsable: ApplyLiveUsable(r); break;
                case IgnitionKey: EntitySeats.ApplyKey(r); break;
                case ShotgunIn: EntitySeats.ApplyShotgun(r); break;
                case PushIn: EntityCargoInteraction.ApplyPush(r); break;
                case RadioSync: EntityRadio.ApplyRadio(r); break;
                case PhysLockSync: EntityLocks.ApplyPhysLock(r); break;
                case StormSync: EntityWeather.ApplyStorms(r); break;
                case AttachSync: ApplyAttachSync(r); break;
                case AttachReq: ApplyAttachReq(r); break;
                case HitchCommand: EntityHitches.ApplyHitchCommand(r); break;
                case HitchFreeze: EntityHitches.ApplyHitchFreeze(r); break;
                case HitchFrozen: EntityHitches.ApplyHitchFrozen(r); break;
                case HitchResult: EntityHitches.ApplyHitchResult(r); break;
                case CensusAsk: ApplyCensusAsk(r); break;
                case CensusReply: ApplyCensusReply(r); break;
                case CensusRepair: ApplyCensusRepair(r); break;
                case DetachSync: ApplyDetachSync(r); break;
                case PlayerCombat.PlayerDamage: PlayerCombat.ClientReceive(r); break;
                case ShotFx: EntityEffects.ApplyShotFx(r); break;
                case ExplodeReq: EntityExplosions.ApplyExplodeReq(r); break;
                case ExplosionFx: EntityExplosions.ApplyExplosionFx(r); break;
                case PlayerSound: EntityEffects.ApplyPlayerSound(r); break;
                case BreakHit: EntityAI.ApplyBreakHit(r); break;
                case BreakFx: EntityAI.ApplyBreakFx(r); break;
                case CarTune: EntityCarTuning.ApplyCarTune(r); break;
                case ModData: ObjectData.Apply(r); break;
                case WorldBreak: EntityAI.ApplyWorldBreak(r); break;
                case AiState: EntityAI.ApplyAiState(r); break;
                case AiSound: EntityAI.ApplyAiSound(r); break;
                case RabbitState: EntityRabbits.ApplyRabbitState(r); break;
                case RabbitFx: EntityRabbits.ApplyRabbitFx(r); break;
                case PoiUsable: ApplyPoiUsable(r); break;
                case RemoveItem: ClientRemoveItem(r); return;
                case MemberGone: ApplyMemberGone(r); break;
                case DetachReq: ClientDetachReq(r); return;
                case SleepSync: ClientSleepSync(r); return;
                case WorldClock: EntityWorldClock.ReceiveWorldClock(r); break;
                case ContactImpulse: ClientContactImpulse(r); return;
                case HandoverState: ApplyHandover(r); break;
                case Worn: EntityHands.ApplyWorn(r); break;
                case Owner: ClientOwner(r); return;
            }
        }

        private static void ClientAssigned(NetReader r)
        {
            uint localRoot = r.U32(), net = r.U32(), epoch = r.U32();
            if (!PendingShare.TryGetValue(localRoot, out var e)) return;
            PendingShare.Remove(localRoot);
            e.NetId = net; e.Epoch = epoch; e.OwnerId = MyId;
            SessionLog.Event("add-assigned", net, to: MyId, epoch: epoch);
            ByNet[net] = e;
            // Row 5: balanced removal and registration can leave both cache counts unchanged (registrycheck.py, 2026-11-17).
            _placedDirty = true;
            Bind(e);
        }

        /// An Owner message for an object not here at that moment (its copy lost and being fetched again, not added yet):
        /// before, dropped — and the record that came next, built before the change, made the object someone else's copy
        /// here while the server had it as ours (the friend's car frozen at his wheel, 2026-11-21). Kept for a while and
        /// applied to the record when it comes, if newer.
        private static readonly Dictionary<uint, (int Owner, uint Epoch, float At)> _lateOwners = new Dictionary<uint, (int, uint, float)>();
        public static long LateOwnersKept, LateOwnersApplied;
        internal static float LateOwnerKeepS = 120f;
        private static readonly List<uint> _lateExpired = new List<uint>();
        private static void RememberLateOwner(uint net, int owner, uint epoch)
        {
            // every Owner goes to every player, so this fills with far objects that never come here (rabbits change hands
            // often): drop the expired ones, not all — a clear could lose the one that matters
            if (_lateOwners.Count >= 4096)
            {
                float now = Time.realtimeSinceStartup;
                _lateExpired.Clear();
                foreach (var kv in _lateOwners) if (now - kv.Value.At > LateOwnerKeepS) _lateExpired.Add(kv.Key);
                foreach (var k in _lateExpired) _lateOwners.Remove(k);
                if (_lateOwners.Count >= 16384) _lateOwners.Clear();   // 16k in 2 minutes: something is wrong, start over
            }
            if (_lateOwners.TryGetValue(net, out var had) && had.Epoch > epoch) return;
            _lateOwners[net] = (owner, epoch, Time.realtimeSinceStartup);
            LateOwnersKept++;
        }
        private static void LateOwner(uint net, ref int owner, ref uint epoch)
        {
            if (!_lateOwners.TryGetValue(net, out var late)) return;
            _lateOwners.Remove(net);
            if (late.Epoch <= epoch || Time.realtimeSinceStartup - late.At > LateOwnerKeepS) return;
            owner = late.Owner; epoch = late.Epoch;
            LateOwnersApplied++;
            if (LateOwnersApplied <= 20) Plugin.Log.LogWarning($"owner of net {net} came before its record: player {owner}, epoch {epoch} (the record said older)");
        }

        private static void ClientAdd(NetReader r)
        {
            uint net = r.U32(); int owner = (int)r.VarU32(); uint epoch = r.U32();
            LateOwner(net, ref owner, ref epoch);
            bool hasState = r.Bool(); Vector3d pos = default; Quaternion rot = Quaternion.identity;
            if (hasState) { pos = new Vector3d(r.F64(), r.F64(), r.F64()); rot = new Quaternion(r.F32(), r.F32(), r.F32(), r.F32()); }
            int n = (int)r.VarU32();
            if (r.Bad || n < 0 || n > r.Remaining) { AddReject(net, r.Bad ? "bad" : "short"); return; }
            if (TpaDuplicate(net)) return;
            var rec = new byte[n]; Buffer.BlockCopy(r.Buf, r.Pos, rec, 0, n);
            var d = RecordCodec.Decode(rec);
            if (d == null || d.items.Count == 0) { AddReject(net, d == null ? "undecodable" : "empty"); return; }
            JoinReceived(net, d.items[0].prefabID);
            if (EntityLifetimeStreaming.FarFromHere(hasState ? pos : d.items[0].transform.pos))
            {
                var farPrefabs = new List<int>(); foreach (var r0 in d.items) farPrefabs.Add(r0.prefabID);
                LostPartBack(AddFar(net, owner, epoch, d, hasState, pos, rot), farPrefabs); Tpa.ObjectApplied(net); return;
            }
            uint rootOld = d.items[0].id;
            var prefabs = new List<int>(); foreach (var r0 in d.items) prefabs.Add(r0.prefabID);
            var order = new List<uint>();
            var tankRecs = new List<save_tankscript>();   // LoadStuff takes the records it loads out of d
            foreach (var t in d.tanks) if (t != null) tankRecs.Add(new save_tankscript(t));
            Dictionary<uint, uint> map;
            ObjectData.SpawningNet = net;   // its members' mod data is handed over as each is built
            try { map = ItemSnapshot.SpawnGroup(d, order); }
            finally { ObjectData.SpawningNet = 0; }
            if (!map.TryGetValue(rootOld, out var rootNew) || !savedatascript.s.items.TryGetValue(rootNew, out var root) || root == null)
            { AddReject(net, "root did not spawn (" + EntityLifetimeStreaming.PrefabName(prefabs[0]) + ")"); return; }
            var e = new Ent { NetId = net, OwnerId = owner, Epoch = epoch, Root = root };
            // every record keeps its place, a part that didn't spawn here too (empty): parts are identified by
            // their index in the group. Before v0.64.5 a missing one was skipped and every part after it moved up
            // one — the host pulled a van's grille, the owner took off its door (first play session)
            for (int i = 0; i < order.Count; i++)
            {
                if (savedatascript.s.items.TryGetValue(order[i], out var it) && it != null) { e.Items.Add(it); continue; }
                e.Items.Add(null); CopyMembersMissing++;
                if (CopyMembersMissing <= 30) Plugin.Log.LogWarning($"copy of net {net} ({root.name}): member {i} ({EntityLifetimeStreaming.PrefabName(prefabs[i])}) didn't spawn here - its place stays empty");
            }
            ByNet[net] = e;
            // Row 5: a new copy must enter the placed list even when another left this frame (registrycheck.py, 2026-11-17).
            _placedDirty = true;
            LostPartBack(e);
            Bind(e);
            if (owner != MyId)
            {
                foreach (var t in tankRecs) if (map.TryGetValue(t.id, out uint tid)) t.id = tid; else t.id = 0;
                foreach (var it in e.Items) if (it != null) EntityCarTuning.CopyTanksAre(it.idInSave, tankRecs);   // the record, never what the copy shows after loading
            }
            Spawned++;
            SessionLog.Event("add-applied", net, from: owner, epoch: epoch);
            Tpa.ObjectApplied(net);
            if (hasState) root.transform.SetPositionAndRotation(mainscript.UnityPosFromGlobal(pos), rot);
            if (owner != MyId) SetProxy(e, true);
        }

        private static void ClientState(byte type, NetReader r)
        {
            int msgAt = r.Pos - 1;   // the type byte
            EntityProxyPresentation.ReadEntityHead(r, type == CompactState, out uint net, out uint epoch, out double st, out var sp, out var sq, out var sv, out bool driven, out bool stored, out bool held, out bool spraying);
            bool final = EntityCodec.ReadFinalState;
            Ent e = null;
            if (r.Bad || !ByNet.TryGetValue(net, out e) || !e.Proxy || epoch != e.Epoch)
            {
                if (!r.Bad && e != null && type == State) EntityRagdolls.KeepLateKey(r, msgAt, e, epoch);
                StatesStale++; return;
            }
            if ((DevHooks.DropState?.Invoke(net) ?? false)) { StatesStale++; return; }
            if (type == CompactState)
            {
                if (e.CompactEpoch != epoch) { e.CompactStamp = 0; e.CompactEpoch = epoch; }
                if (st <= e.CompactStamp) { StatesStale++; return; }
                sv = EntityProxyPresentation.CompactVelocity(EntityProxyPresentation.ReadCompactMoving, sp, st, e.CompactPos, e.CompactStamp);
                e.CompactPos = sp; e.CompactStamp = st;
            }
            if (!EntityProxyPresentation.NewerState(st, epoch, ref e.ReceivedStateAt, ref e.ReceivedStateEpoch)) { if (type == State) EntityRagdolls.KeepLateKey(r, msgAt, e, epoch); StatesStale++; return; }
            e.SettledState = EntityProxyPresentation.FinalSnapshot(r, final);
            e.Recv++;
            EntityHands.TakeHandPose(e, sp, sq);
            var s = new PoseInterpolator.Sample { T = st, Pos = sp, Rot = sq, Vel = sv };
            e.LockLocalPos = EntityCodec.ReadLocalPos; e.LockLocalRot = EntityCodec.ReadLocalRot;
            ApplyPoseLock(e, EntityCodec.ReadLockedState, EntityCodec.ReadLockedState ? EntityCodec.ReadCarriedBy : 0, EntityCodec.ReadLockItem, EntityCodec.ReadLockMount, EntityCodec.ReadLockContainer);
            if (EntityHands.TakeCarried(e, ref s, sp, sq, held, stored)) return;   // let go in our car: ours now
            e.Driven = driven;
            if (stored != e.Stored) ShowStored(e, stored);
            e.ReceivedAtRest = EntityCodec.ReadFinalState || stored;
            bool letGo = e.Held && !held;
            if (letGo) { e.LetGoAt = Time.realtimeSinceStartup; if (EntityCargoInteraction.LetGoSeen++ < 20) Plugin.Log.LogInfo($"let go: {(e.Root != null ? e.Root.name : "?")} net {e.NetId} by player {e.OwnerId} (its owner since {Time.realtimeSinceStartup - e.OwnerAt:F2} s)"); }
            if (held || held != e.Held) ShowHeld(e, held);   // every state while held: a copy placed again (streaming) gets it too
            EntityEffects.ShowSpraying(e, spraying);
            if (type == State)
            {
                EntityProxyPresentation.ReadWheels(r, e);
                EntityProxyPresentation.ReadEngine(r, e);
                EntityCarSignals.ReadSignals(r, e);
                EntityRagdolls.ReadRagdoll(r, e, sp, sq);
            }
            if (r.Bad) return;
            if (HitchTrailer(e)) e.HitchWaiting = false;
            e.LastVel = sv;   // the world velocity (a car-frame state's sample has the frame's own)
            // loose only: a container's item riding a car it can't read the speed of sends its moves at 0 m/s
            e.Ip?.Add(s, Time.realtimeSinceStartupAsDouble, !EntityCodec.ReadLockedState && e.CarriedBy == 0 && !held && !stored);
            if (letGo) e.Ip?.CatchUp(Time.realtimeSinceStartupAsDouble);   // the fall now, not after the held part
            if (letGo) ClaimLetGoInCar(e, stored);   // let go in our car: ours from where it was let go, before the next physics step
            TelemetryReceived(e, st, sp, sq, sv);
            if (e.Root == null) EntityLifetimeStreaming.UpdateFarRecord(e, sp, sq);   // records always use world space, including framed states
            StatesIn++;
            SessionLog.JoinStage("firstState");
        }

        private static void ClientPartDetached(NetReader r)
        {
            uint carNet = r.U32(); int idx = (int)r.VarU32(); uint partNet = r.U32(); int owner = (int)r.VarU32(); uint epoch = r.U32();
            var pos = new Vector3d(r.F64(), r.F64(), r.F64()); var rot = new Quaternion(r.F32(), r.F32(), r.F32(), r.F32());
            uint carrierNet = r.Remaining > 0 ? r.U32() : 0; int carrierSlot = carrierNet != 0 ? (int)r.VarU32() : -1;
            if (r.Bad) { PartRejects += "bad "; return; }
            SessionLog.Event("part-detached-received", carNet, partNet, item: idx, from: owner, to: MyId, epoch: epoch);
            if (!ByNet.TryGetValue(carNet, out var car) && carrierNet == 0) { SessionLog.Event("part-off-refused", carNet, partNet, item: idx, to: MyId, result: "car absent"); PartRejects += "nocar" + carNet + " "; return; }
            if (carrierNet == 0 && (idx < 0 || idx >= car.Items.Count)) { SessionLog.Event("part-off-refused", carNet, partNet, item: idx, to: MyId, result: "item index"); PartRejects += "idx" + idx + "/" + car.Items.Count + " "; return; }
            if (ByNet.TryGetValue(partNet, out var had))
            {
                // the car fetched again (its copy was lost here) after this part came off: the part is still its own
                // object here, and the car's new copy, made from the car's first record, has it
                // bolted on a second time — that one goes, and the group's place is the part's again
                if (carrierNet == 0 && had.Root != null && car.Items[idx] != null && car.Items[idx] != had.Root && (car.Split == null || !car.Split.Contains(idx)))
                {
                    (car.Split ?? (car.Split = new HashSet<int>())).Add(idx);
                    if (car.PartsColOff && EntityPhysics.LodKeepsPartsOff) EntityPhysics.SetPartColliders(car, true);
                    var twin = car.Items[idx];
                    car.Items[idx] = had.Root;
                    if (car.ItemIds != null && idx < car.ItemIds.Count) car.ItemIds[idx] = had.Root.idInSave;
                    ProxyItems.Remove(twin.gameObject);
                    if (twin.attachable != null && twin.attachable.attached)
                    {
                        _applyingDetach = true;
                        try { EntityLifetimeStreaming.Unmount(twin.attachable, true); } finally { _applyingDetach = false; }
                    }
                    SuppressDestroyEcho = true;
                    try { twin.JustDestroy(); } finally { SuppressDestroyEcho = false; }
                    PartsDeduped++;
                    SessionLog.Event("part-off-deduped", carNet, partNet, item: idx, to: MyId, result: "car copy had it bolted on twice");
                    return;
                }
                SessionLog.Event("part-off-refused", carNet, partNet, item: idx, to: MyId, result: "already exists"); PartRejects += "dup" + partNet + " "; return;
            }
            // from now on the part's state is its own entity's: a car resync (captured before the crash, or later
            // by the car's owner, who may no longer simulate it) must not re-bolt or overwrite it
            if (car != null) (car.Split ?? (car.Split = new HashSet<int>())).Add(idx);
            // its colliders may be off with the car copy's (the collider LOD): all back on, the LOD decides again without it
            if (car != null && car.PartsColOff && EntityPhysics.LodKeepsPartsOff) EntityPhysics.SetPartColliders(car, true);
            var it = car != null && idx >= 0 && idx < car.Items.Count ? car.Items[idx] : null;
            if (it == null && carrierNet != 0) { it = EntityAttachments.CarriedItem(carrierNet, carrierSlot, owner); if (it != null) EntityAttachments.CarriedOffApplied++; }
            LiveUsablesChanged(it);
            if (it == null && car != null && RebindMembers(car) && idx >= 0 && idx < car.Items.Count) it = car.Items[idx];
            if (it == null)
            {
                uint gid = car != null && car.ItemIds != null && idx >= 0 && idx < car.ItemIds.Count ? car.ItemIds[idx] : 0;
                // our copy of the car is in the far store: the part comes off there — it's placed back loose
                // where it landed, the car without it
                if (gid != 0 && DetachStored(gid, pos, rot))
                {
                    var sp = new Ent { NetId = partNet, OwnerId = owner, Epoch = epoch, ParentNet = carNet, PartIndex = idx, RootId = gid, ItemIds = new List<uint> { gid } };
                    if (owner != MyId) { sp.Proxy = true; sp.Ip = new PoseInterpolator(); }
                    ByNet[partNet] = sp;
                    JoinReceived(partNet, -1, true);
                    PartsApplied++; PartsAppliedStored++;
                    SessionLog.Event("part-off-applied", carNet, partNet, item: idx, to: MyId, epoch: epoch, result: "far store");
                    return;
                }
                SessionLog.Event("part-off-refused", carNet, partNet, item: idx, to: MyId, result: "part absent, not in far store");
                PartRejects += "gone" + carNet + "/" + idx + (gid == 0 ? "(noid)" : savedatascript.s.items.ContainsKey(gid) ? "(dead)" : IsStored(gid) ? "(stored)" : "(missing)") + " ";
                return;
            }
            var pe = new Ent { NetId = partNet, OwnerId = owner, Epoch = epoch, Root = it, ParentNet = carNet, PartIndex = idx };
            pe.Items.Add(it);
            ByNet[partNet] = pe;
            JoinReceived(partNet, it.id, true);
            Bind(pe);
            if (owner == MyId) { PartsApplied++; SessionLog.Event("part-off-applied", carNet, partNet, item: idx, to: MyId, epoch: epoch, result: "owner already detached"); return; }   // the owner already detached it for real
            // everyone else: the same part comes off their copy, then follows the owner's stream
            // un-bolted as the owner's was (a bare Detach left it "crafted": wrong layer, colliders off —
            // the other player couldn't pick it up); fallOff: no smoothing coroutine, the pose is set below
            if (UnmountTrace.Length < 1500)
            {
                var a = it.attachable;
                UnmountTrace += it.name + "[att " + (a != null && a.attached) + " slot " + (a != null && a.slot != null) + " p0 " + (a != null && a.slot != null && a.slot.part() == a)
                                + " crafted " + (it.P != null && it.P.crafted) + "] ";
            }
            if (it.attachable != null && it.attachable.attached)
            {
                _applyingDetach = true;
                try { if (ReplayBareDetach) it.attachable.Detach(); else EntityLifetimeStreaming.Unmount(it.attachable, true); } finally { _applyingDetach = false; }
            }
            it.transform.SetPositionAndRotation(mainscript.UnityPosFromGlobal(pos), rot);
            pe.Proxy = false;           // SetProxy(true) below makes its (possibly new) body kinematic
            ProxyItems.Remove(it.gameObject);
            SetProxy(pe, true);
            PartsApplied++;
            HandOver(it);   // dismounted by this player: into the hand, as in single player
            SessionLog.Event("part-off-applied", carNet, partNet, item: idx, to: MyId, epoch: epoch);
        }

        private static void ClientLeaseGrant(NetReader r)
        {
            string key = r.Str();
            if (!r.Bad && key != null) EntityWorldLeases.OnLeaseGrant(key);
        }

        private static void ClientLeaseTaken(NetReader r)
        {
            string key = r.Str();
            int ht = r.Remaining >= 4 ? r.I32() : int.MinValue; string hn = r.Remaining > 0 ? r.Str() : "";
            if (key != null && !(r.Bad && ht == int.MinValue)) EntityWorldLeases.OnLeaseTaken(key, r.Bad ? int.MinValue : ht, hn ?? "");
        }

        private static void ClientLeaseFreed(NetReader r)
        {
            string key = r.Str();
            if (!r.Bad && key != null) EntityWorldLeases.OnLeaseFreed(key);
        }

        private static void ClientRemoveItem(NetReader r)
        {
 uint net = r.U32(); if (!r.Bad) ApplyRemoveItem(net);
        }

        private static void ClientDetachReq(NetReader r)
        {
            uint net = r.U32(); int idx = (int)r.VarU32();
            if (!r.Bad) ApplyDetachReq(MyId, net, idx);
        }

        private static void ClientSleepSync(NetReader r)
        {
            float wt = r.F32(); r.F64();
            if (!r.Bad && EntityNumbers.Finite(wt)) EntityWorldClock.ApplyWorldTime(wt, false);   // a sleeper's jump, or the server's periodic clock
        }

        private static void ClientContactImpulse(NetReader r)
        {
            uint net = r.U32();
            Vector3 imp = new Vector3(r.F32(), r.F32(), r.F32());
            Vector3d gp = new Vector3d(r.F64(), r.F64(), r.F64());
            if (!r.Bad && EntityNumbers.Finite(imp) && EntityNumbers.Finite(gp)) EntityPhysics.ApplyContactImpulse(net, imp, gp);
        }

        private static void ClientOwner(NetReader r)
        {
            uint net = r.U32(); int owner = (int)r.VarU32(); uint epoch = r.U32();
            if (r.Bad) return;
            if (!ByNet.TryGetValue(net, out var e)) { RememberLateOwner(net, owner, epoch); return; }
            if (epoch < e.Epoch) return;
            HitchBeforeOwner(e, owner, epoch);
            // ours until now, someone else's from this epoch on: our last word on its state goes to them
            if (!e.Proxy && e.OwnerId == MyId && owner != MyId && epoch != e.Epoch) { EntityRabbits.SendRabbitHandover(e, epoch); SendHandover(e, epoch); }
            if (owner == MyId) { e.SentAtRest = false; e.SentWornSlot = -1; e.SentStateLength = 0; e.LastStateEpoch = 0; e.CompactStamp = 0; }   // ours (again, or confirmed after a refused claim): one fresh state out (and what it is worn as)
            if (e.WornBy >= 0 && owner != e.WornBy) EntityHands.ClearWorn(e);   // someone else's now: off the head it was on
            // Lost a grab race (both players picked it up at once; the server gave it to the other — it never takes
            // an item out of its owner's hands): let go, the game's way, while the body is still ours to drop. Kept,
            // our player held a copy the owner moves — in two hands, 1.5 m apart on the two screens (contested.py).
            if (owner != MyId && e.Root != null)
            {
                var hp = mainscript.s != null ? mainscript.s.player : null;
                var limbs = e.Root.ragdollPos != null ? e.Root.ragdollPos.ps : null;
                if (hp != null && hp.pickedUp != null && (hp.pickedUp == e.Root.P || limbs != null && Array.IndexOf(limbs, hp.pickedUp) >= 0)) { hp.Drop(); GrabsLost++; }
            }
            SessionLog.Event("owner-applied", net, from: e.OwnerId, to: owner, epoch: epoch);
            if (e.Epoch != epoch)
                for (int i = 0; i < e.Items.Count; i++)
                    if (e.Split == null || !e.Split.Contains(i)) LiveUsablesChanged(e.Items[i]);
            // a copy that stays one, someone else's now: their states go by their own clock (every owner stamps with
            // its game's time), and the interpolator drops any sample older than the last one it has — the old
            // owner's. A new owner whose game started later than the old one's was dropped state by state, the copy
            // frozen where the old owner left it while everyone else saw it move (lobby3.py C: P2 -> a third player,
            // the host's copy 134 m behind after 12 s, 1092 states in, none shown)
            if (e.Proxy && owner != MyId && owner != e.OwnerId && e.Ip != null) { e.Ip = new PoseInterpolator(); OwnerClockResets++; }
            e.OwnerId = owner; e.HitchAuthorityOwner = owner; e.Epoch = epoch; OwnerChanges++; e.OwnerAt = Time.realtimeSinceStartup;
            SetProxy(e, owner != MyId);
            if (HitchTrailer(e) && e.HitchWaiting) EntityHitches.HitchFreezeBodies(e);
            // our car now: what it holds and carries comes with it (Entities.Cargo)
            if (owner == MyId && e.Root != null && e.Root.car != null && e.PartIndex < 0) ContentsOnOwner += ClaimContents(e.Root.car, true);
        }

        /// Proxy: every rigidbody of the group kinematic (display only), interpolator starts from where it is now.
        /// Owner again: bodies back to dynamic with the last known velocity.
        public static long GameFrozenReleased, RagdollLimbsRestored, GrabsLost;
        /// How long a car's copy coasts on its last velocity when its states stop (PoseInterpolator.MaxCoast); 0 = as
        /// any object (MaxExtrapolate).
        public static float CarCoastS = 1f;
        internal static void Coast(Ent e)
        {
            if (e.Ip == null) return;
            e.Ip.MaxCoast = CarCoastS > 0f && e.Root != null && e.Root.car != null && e.PartIndex < 0 ? CarCoastS : e.Ip.MaxExtrapolate;
        }
        internal static void SetProxy(Ent e, bool proxy, bool keepMotion = false)
        {
            if (e.Proxy == proxy) return;
            // becoming a copy around a player sitting in it (another took the wheel, a crash lease): the kinematic copy
            // pushes the capsule out — the eject GetIn's ignore prevents, applied only when the car was a copy already
            if (proxy && e.Root != null && mainscript.s != null)
            {
                var pl = mainscript.s.player;
                if (pl != null && pl.Bsitting && pl.seat != null && pl.seat.transform.root == e.Root.transform.root) EntitySeats.SeatCollisionIgnore(pl, pl.seat);
            }
            EntityCarTuning.CopyTanksOnOwnerChange(e, proxy);
            if (!proxy && e.WornBy >= 0) EntityHands.ClearWorn(e);   // ours now: loose where it was shown (on the head), the game's again
            if (!proxy && e.PoseLocked) { EnsurePoseLock(e); RecoverWorldLock(e); }
            if (!proxy)
            {
                e.PoseLocked = false; e.LockFrame = e.LockContainer = 0; e.LockItem = e.LockMount = -1; e.PoseLockMount = null;
                e.LockLocalPos = default; e.LockLocalRot = default;
            }
            if (!proxy) { e.LockPose = default; e.QuietTail = default; e.SentAtRest = false; }
            if (!proxy && e.CarriedBy != 0) EntityHands.TakeOverCarried(e);
            if (!proxy && e.Stored) ShowStored(e, false);   // ours now: the game's own state rules its model again
            if (!proxy && e.Held) ShowHeld(e, false);
            if (!proxy && e.ReleaseGhost) EntityLocks.EndGhostOnOwn(e);
            if (!proxy && e.CargoGhost) { e.CargoGhost = false; ShowCarriedCollisions(e); }
            if (!proxy) { e.HandPose = false; e.HandDraw.Reset(); }
            // not loaded here (stored): only the role changes — Resolve sets the bodies up for it when it's placed.
            // (Returning before setting it left an object handed to this machine while stored a frozen copy of nobody's.)
            // A copy needs its interpolator: states only reach a copy through it (handoff run 1: the host's creature,
            // stored when it was handed away, came back frozen where it was placed — every state dropped).
            if (e.Root == null) { e.Proxy = proxy; e.Ip = proxy ? new PoseInterpolator() : null; return; }
            if (proxy) EntityHoses.CopyNow(e);   // a hose let go of its caps: a copy's ends can't hold our car or can
            EntityPhysics.DropPhysical(e);
            EntityPhysics.StopBodyMotion(e);
            if (e.PartsColOff) EntityPhysics.SetPartColliders(e, true);
            e.Proxy = proxy;
            if (proxy)
            {
                EntityPhysics.DetachContact(e);
                e.MadeKinematic.Clear();
                ApplyProxyBodies(e);
                e.Ip = new PoseInterpolator();
            }
            else
            {
                for (int i = 0; i < e.Items.Count; i++) if (e.Items[i] != null && !PartApart(e, i)) ProxyItems.Remove(e.Items[i].gameObject);
                ProxyItems.Remove(e.Root.gameObject);
                if (HitchTrailer(e)) ProxyItems.Remove(e.Root.attachable.gameObject);
                EntityRagdolls.RagdollRelease(e);   // its limbs: the game's again (made dynamic below with the other bodies)
                if (e.Wheels != null) foreach (var w in e.Wheels) { ProxyWheelOwner.Remove(w); ProxyWheelIndex.Remove(w); }
                BindProxyEngine(e);
                // the whole group moves at the car's speed (not just the root: every body left at rest was yanked by
                // its joints) — and the game's crash detector must see that speed as "last frame's" too: a kinematic
                // copy reads 0 km/h, so the first owned frame looked like 0 → full speed = a crash against nothing
                // (seat swaps while driving: parts off, even a dead driver)
                // keepMotion (a crash taken over mid-contact, EntityPhysics.CrashAuthority): the bodies are already moving with
                // the crash — the copy was physical — so nothing is reset, and the game's crash detector judges it
                var root = e.Root.GetComponent<Rigidbody>();
                var crashVel = root != null ? root.velocity : e.LastVel;
                foreach (var rb in e.MadeKinematic)
                    if (rb != null)
                    {
                        bool wasDyn = !rb.isKinematic;
                        rb.isKinematic = false;
                        if (!keepMotion) rb.velocity = e.LastVel;
                        else if (!wasDyn) rb.velocity = crashVel;   // bodies the physical copy kept kinematic move with it
                    }
                if (root != null && !root.isKinematic && !keepMotion) root.velocity = e.LastVel;
                // a ragdoll's limbs as the game has them (ragdollactivatescript.SetRagdol: kinematic unless limp). The copy was
                // made before the creature's Start set them kinematic, so they were "dynamic" in MadeKinematic: handed to this
                // machine alive, its limbs fell under their own physics and lay where the hand-off was while it ran on —
                // 72 m behind it, its head (the eye creatures see from) with them: it never saw another player (handoff run,
                // v0.65.12 diagnostics, mp aihead). Near the camera the animator hid it; culled, the body stayed behind.
                foreach (var rd in e.Root.transform.root.GetComponentsInChildren<ragdollactivatescript>(true))
                    if (rd.RBs != null)
                        foreach (var rb in rd.RBs)
                            if (rb != null && rb.isKinematic == rd.ragdoll) { rb.isKinematic = !rd.ragdoll; RagdollLimbsRestored++; }
                // bodies the GAME froze, not us: every item is placed frozen (itemPlaceRemoveScript.PlaceOne →
                // DistFreezeRB) and unfrozen by its once-a-second pass — which skips copies (NoDistUnfreezeOnCopies). Made
                // ours, such a body stayed immovable until that pass: up to a second of a kinematic lamp in the car it
                // now rode in (buglist2m step 5, physics lock 1: the new driver's start rammed it, damage 12.5).
                // The game's own unfreeze, now, for what it would unfreeze (within its distance; ground check included).
                var ips = itemPlaceRemoveScript.s;
                var plp = mainscript.s != null && mainscript.s.player != null ? mainscript.s.player.transform.position : Vector3.zero;
                for (int i = 0; i < e.Items.Count; i++)
                {
                    var it = e.Items[i];
                    if (it == null || PartApart(e, i) || it.RB == null || !it.RB.isKinematic || it.buried) continue;
                    if (ips != null && (it.transform.position - plp).sqrMagnitude > ips.itemUnFreezeDist * ips.itemUnFreezeDist) continue;
                    it.DistUnFreezeRB();
                    if (!it.RB.isKinematic) { GameFrozenReleased++; if (!keepMotion) it.RB.velocity = e.LastVel; }
                }
                var carS = e.Root.car;
                if (carS != null && !keepMotion)
                {
                    float kmh = Vector3.Project(e.LastVel, carS.transform.forward).magnitude * 3.6f;
                    carS.speed = kmh; carS.lspeed = kmh; carS.LV = e.LastVel;
                    DamageGraceUntil[carS] = Time.time + 0.5f;   // wheels spinning up from the copy's rest
                }
                e.MadeKinematic.Clear();
                e.Ip = null;
                EntityPhysics.AttachContact(e);   // simulated here: relay contact impulses to the other machine's entity
                if (EntityHoses.Is(e)) { EntityHoses.Quiet(e, false); EntityHoses.OwnedNow(e); }   // solid again, its ends on the caps they were shown on
            }
            EntityRabbits.RabbitRole(e, proxy);
            if (proxy && e.PoseLocked && e.ReceivedStateEpoch == e.Epoch) EnsurePoseLock(e);
        }
        private static bool PartApart(Ent e, int i) => CameOff(e, i);

        // Row 6: old component keys must not retain a destroyed copy, or drive a replacement wheel (registrycheck.py, 2026-11-17).
        // Removal uses this without changing any body's role or touching a detached part's own entity.
        private static void ForgetProxyMap<T>(Dictionary<T, Ent> owners, Dictionary<T, int> indexes, Ent e)
        {
            var keys = new List<T>();
            foreach (var kv in owners) if (kv.Value == e) keys.Add(kv.Key);
            foreach (var key in keys) { owners.Remove(key); indexes?.Remove(key); }
        }

        private static void ForgetProxyMaps(Ent e)
        {
            ForgetProxyMap(ProxyWheelOwner, ProxyWheelIndex, e);
            ForgetProxyMap(ProxyEngineOwner, null, e);
        }

        private static void RefreshProxyMaps(Ent e)
        {
            ForgetProxyMaps(e);
            e.Wheels = null;
            var ws = EntityProxyPresentation.WheelsOf(e);
            for (int i = 0; i < ws.Length; i++) { ProxyWheelOwner[ws[i]] = e; ProxyWheelIndex[ws[i]] = i; }
            BindProxyEngine(e);
        }

        /// Every body of every item in the group kinematic, the objects registered as display copies. Jointed parts
        /// (attachablescript.parentAtAttach off) are not children of the car — left dynamic, they were dragged into
        /// crash-level collisions and fell off.
        private static void ApplyProxyBodies(Ent e)
        {
            MarkersStale();
            for (int i = 0; i < e.Items.Count; i++)
            {
                var it = e.Items[i];
                if (it == null || PartApart(e, i)) continue;
                ProxyItems.Add(it.gameObject);
                foreach (var rb in it.GetComponentsInChildren<Rigidbody>(true))
                    if (!rb.isKinematic) { rb.isKinematic = true; e.MadeKinematic.Add(rb); }
            }
            foreach (var rb in e.Root.GetComponentsInChildren<Rigidbody>(true))
                if (!rb.isKinematic) { rb.isKinematic = true; e.MadeKinematic.Add(rb); }
            if (EntityHoses.Is(e)) { EntityHoses.CopyLimbs(e); EntityHoses.Quiet(e, true); }   // its limbs are roots of their own (Entities.Hoses)
            ProxyItems.Add(e.Root.gameObject);
            if (HitchTrailer(e))
            {
                ProxyItems.Add(e.Root.attachable.gameObject);
                foreach (var rb in EntityHitches.HitchBodies(e)) if (!rb.isKinematic) { rb.isKinematic = true; e.MadeKinematic.Add(rb); }
            }
            RefreshProxyMaps(e);
            if (e.Stored) ShowStored(e, true);
            if (e.Held) ShowHeld(e, true);
        }

        // ---- the game streams items: far from every player they go into the save's far store and their GameObjects are
        // destroyed (itemPlaceRemoveScript); near again, PlaceOne makes new GameObjects with the same idInSave. A shared
        // object is therefore tracked by id: re-bound to the new object when it comes back (display-copy mode re-applied),
        // dormant while stored — states for it then update its far-store record, so it reappears where it is.
        private static void Bind(Ent e)
        {
            e.HitchAuthorityOwner = e.OwnerId;
            if (e.Root == null) return;
            e.RootId = e.Root.idInSave;
            e.ItemIds = new List<uint>();
            foreach (var it in e.Items) e.ItemIds.Add(it != null ? it.idInSave : 0u);   // keep positions: parts and state go by index
            RebindPoseLocks(e);
            if (!e.Proxy) EntityPhysics.AttachContact(e);   // simulated here: relay contact impulses (owner flips re-attach via SetProxy)
        }

        /// A single item of a group can be streamed out and placed back on its own (a part lying in the grass, a thing in
        /// the trunk) while the car stays: its slot then holds a destroyed object. Re-bind it by id like the root.
        private static bool RebindMembers(Ent e)
        {
            if (e.ItemIds == null || e.Items == null || savedatascript.s == null) return false;
            bool any = false;
            for (int i = 0; i < e.Items.Count && i < e.ItemIds.Count; i++)
            {
                if (e.Items[i] != null || e.ItemIds[i] == 0) continue;
                if (!savedatascript.s.items.TryGetValue(e.ItemIds[i], out var it) || it == null) continue;
                e.Items[i] = it; any = true; MembersRebound++;
                if (e.Proxy && !PartApart(e, i))
                {
                    ProxyItems.Add(it.gameObject);
                    foreach (var rb in it.GetComponentsInChildren<Rigidbody>(true))
                        if (!rb.isKinematic) { rb.isKinematic = true; e.MadeKinematic.Add(rb); }
                }
            }
            if (any)
            {
                // Row 6: a placed member needs the current wheel and engine bindings too (registrycheck.py, 2026-11-17).
                MarkersStale();
                e.Wheels = null;
                if (e.Proxy && e.Root != null) RefreshProxyMaps(e);
                RebindPoseLocks(e);
            }
            return any;
        }

        internal static bool Resolve(Ent e)
        {
            if (e.Root != null)
            {
                if (((Time.frameCount + (int)e.NetId) & 31) == 0) RebindMembers(e);
                return true;
            }
            if (e.RootId == 0 || savedatascript.s == null || !savedatascript.s.items.TryGetValue(e.RootId, out var root) || root == null) return false;
            e.Root = root;
            _placedDirty = true;
            // Placed: the live copy carries the pose from now on, and the game writes its record when it streams it out
            // again. A far pose still waiting for its flush was written over that record right after the next stream-out:
            // a car driven away came back at the place it was first seen, inside the range, and flickered in and out
            // (tools/meetagain.py D3, 2026-10-22: placed at -107,-312 while its owner had it 320 m away).
            e.FarDirty = false;
            if (e.HitchAuthorityOwner < 0) e.HitchAuthorityOwner = e.OwnerId;
            // same positions as before (parts are identified by their index in the group): missing ones stay empty
            var items = new List<tosaveitemscript>();
            if (e.ItemIds != null) foreach (var id in e.ItemIds) items.Add(id != 0 && savedatascript.s.items.TryGetValue(id, out var it) && it != null ? it : null);
            else items.Add(root);
            e.Items = items;
            e.Wheels = null;
            if (e.Proxy) { e.MadeKinematic.Clear(); ApplyProxyBodies(e); AnomalyPlaced(e); ClaimIfPlacedInOwnCar(e); }
            if (e.Proxy && StoreOutTrace > 0)
            {
                var gp = mainscript.GlobalFromUnityPos(root.transform.position);
                Plugin.Log.LogInfo($"[placed] {root.name} net {e.NetId} at {gp.x:F1},{gp.y:F1},{gp.z:F1}, far pose {e.FarPos.x:F1},{e.FarPos.z:F1}, frame {Time.frameCount}");
            }
            if (e.Proxy && e.SettledState != null && e.ReceivedStateEpoch == e.Epoch)
            {
                var r = new NetReader { Buf = e.SettledState, Pos = 1, End = e.SettledState.Length };
                EntityProxyPresentation.ReadEntityHead(r, e.SettledState[0] == CompactState, out _, out _, out _, out var pos, out var rot, out _, out _, out _, out _, out _);
                if (e.CarriedBy == 0 && !e.Stored && !e.Held && !RidesBolted(e) && !EntityProxyPresentation.AttachedCarPart(e) && !EntityLocks.RidesOwnersContainer(e) && !EntityLocks.LockedAway(e))
                    root.transform.SetPositionAndRotation(mainscript.UnityPosFromGlobal(pos), rot);
                if (e.SettledState[0] == State) { EntityProxyPresentation.ReadWheels(r, e); EntityProxyPresentation.ReadEngine(r, e); EntityCarSignals.ReadSignals(r, e); EntityRagdolls.ReadRagdoll(r, e, pos, rot); }
            }
            EntityRabbits.RestoreRabbitState(e);
            RebindPoseLocks(e);
            // Simulated here: the new game object relays its contacts again, as Bind does. The relay sat on the old object,
            // which the game destroyed when it streamed out (or replaced in the same frame), so an owned object that came
            // back in no longer handed its collisions to the other machine or to the cargo/rabbit/item contact rules
            // (relaycheck.py, 2026-11-16).
            if (!e.Proxy) EntityPhysics.AttachContact(e);
            Rebound++;
            return true;
        }

        public static long CopyMembersMissing, ShareMembersDropped;
        public static long MembersRebound, Rebound, FarRecordUpdates, FarRechunked, PartsAppliedStored, PartsDeduped;
        public static long FarAttachedMoved;

        /// A state for a shared object that is in this machine's far store: move its record.
        internal static bool IsStored(uint id)
        {
            var data = savedatascript.s != null ? savedatascript.s.data : null;
            return data != null && data.itemData != null && savedatascript.IndexOfID(data.itemData.items, id, out _);
        }

        /// The group's stored records follow the owner's pose: the root's to the new pose, every stored part rigidly with
        /// it (they are records of their own, placed back by their own position — left behind, a car came back without
        /// them), each re-filed in the game's chunk index (PlaceStuff finds stored items by chunk: a record moved into
        /// another chunk but filed under the old one never comes back).
        private static void FlushFarRecords(Ent e)
        {
            e.FarDirty = false;
            var data = savedatascript.s != null ? savedatascript.s.data : null;
            if (data == null || data.itemData == null || e.RootId == 0) return;
            var list = data.itemData.items;
            if (!savedatascript.IndexOfID(list, e.RootId, out int ri)) return;
            var old = list[ri].transform;
            Vector3d oldPos = old.pos;
            Quaternion q = e.FarRot * Quaternion.Inverse(Quaternion.Euler(old.rot.Load()));
            MoveRecord(list, ri, e.FarPos, e.FarRot.eulerAngles);
            if (data.itemData.attachable != null) { MoveBoltedRecords(e, data.itemData, oldPos, q); FarRecordUpdates++; return; }
            if (e.ItemIds != null)
                foreach (var id in e.ItemIds)
                {
                    if (id == 0 || id == e.RootId || !savedatascript.IndexOfID(list, id, out int k)) continue;
                    var t = list[k].transform;
                    Vector3d off = t.pos - oldPos;
                    Vector3 r = q * new Vector3((float)off.x, (float)off.y, (float)off.z);
                    MoveRecord(list, k, e.FarPos + new Vector3d(r.x, r.y, r.z), (q * Quaternion.Euler(t.rot.Load())).eulerAngles);
                }
            // and everything bolted into the group that is an object of its own (a part that came off and went back on, a
            // wheel from another car, a hubcap on that wheel): records of their own too, with the group as their parent —
            // left where they were, the car came back without them (playtest 2026-10-09: "the wheels never right for the
            // other person looking at your car")
            if (data.itemData.attachable != null)
            {
                var moved = new HashSet<uint>();
                moved.Add(e.RootId);
                if (e.ItemIds != null) foreach (var id in e.ItemIds) if (id != 0) moved.Add(id);
                bool more = true;
                for (int pass = 0; more && pass < 8; pass++)
                {
                    more = false;
                    foreach (var a in data.itemData.attachable)
                    {
                        if (a == null || a.attachType != 1 || moved.Contains(a.id) || !moved.Contains(a.parentid)) continue;
                        moved.Add(a.id); more = true;
                        if (!savedatascript.IndexOfID(list, a.id, out int k)) continue;
                        var t = list[k].transform;
                        Vector3d off = t.pos - oldPos;
                        Vector3 r = q * new Vector3((float)off.x, (float)off.y, (float)off.z);
                        MoveRecord(list, k, e.FarPos + new Vector3d(r.x, r.y, r.z), (q * Quaternion.Euler(t.rot.Load())).eulerAngles);
                        FarAttachedMoved++;
                    }
                }
            }
            FarRecordUpdates++;
        }
        public static float FarStrayM = 15f;
        public static long FarStraysPulled;
        private static readonly FarBoltIndex<save_attachable> _boltIdx = new FarBoltIndex<save_attachable>(a => a != null && a.attachType == 1 ? a.parentid : 0);
        private static readonly Queue<uint> _boltQ = new Queue<uint>();
        private static void MoveBoltedRecords(Ent e, itemDataClass d, Vector3d oldPos, Quaternion q)
        {
            _boltIdx.Prepare(d.attachable, Time.frameCount);
            var list = d.items;
            var seen = new HashSet<uint> { e.RootId };
            _boltQ.Clear(); _boltQ.Enqueue(e.RootId);
            while (_boltQ.Count > 0)
            {
                if (!_boltIdx.TryGetValue(_boltQ.Dequeue(), out var kids)) continue;
                foreach (var a in kids)
                {
                    if (!seen.Add(a.id)) continue;
                    _boltQ.Enqueue(a.id);
                    if (!savedatascript.IndexOfID(list, a.id, out int k)) continue;
                    var t = list[k].transform;
                    Vector3d off = t.pos - oldPos;
                    if (off.magnitude > FarStrayM)
                    {
                        FarStraysPulled++;
                        if (FarStraysPulled <= 20) Plugin.Log.LogInfo($"far store: {EntityLifetimeStreaming.PrefabName(list[k].prefabID)} ({a.id}) bolted to net {e.NetId} lay {off.magnitude:F0} m from it — moved back with it");
                        off = Vector3d.zero;
                    }
                    Vector3 r = q * new Vector3((float)off.x, (float)off.y, (float)off.z);
                    MoveRecord(list, k, e.FarPos + new Vector3d(r.x, r.y, r.z), (q * Quaternion.Euler(t.rot.Load())).eulerAngles);
                    if (!(e.ItemIds != null && e.ItemIds.Contains(a.id))) FarAttachedMoved++;
                }
            }
        }

        /// A stored item comes off what it was attached to: a detached item simply has no attachable record
        /// (save_attachable.NeedsSave = attached); its record moves to where it landed.
        private static bool DetachStored(uint id, Vector3d pos, Quaternion rot)
        {
            var data = savedatascript.s != null ? savedatascript.s.data : null;
            if (data == null || data.itemData == null || !savedatascript.IndexOfID(data.itemData.items, id, out int k)) return false;
            data.itemData.attachable.RemoveAll(a => a != null && a.id == id);
            _boltIdx.Invalidate();
            MoveRecord(data.itemData.items, k, pos, rot.eulerAngles);
            return true;
        }

        // Row 4: a deleted far item has no future LoadStuff to consume its component records or its chunk entry, so they
        // stayed in the save for good (registrycheck.py, 2026-11-17). Its chunk is the one its record's position snaps to
        // (MoveRecord keeps it so): one lookup, not a walk of every chunk. The record row itself goes in EntityLifetimeStreaming.
        private static void RemoveSavedRecord(uint id)
        {
            var data = savedatascript.s != null ? savedatascript.s.data : null;
            if (data != null && data.itemData != null && savedatascript.IndexOfID(data.itemData.items, id, out int k)
                && savedatascript.s.itemChunks.TryGetValue(savedatascript.SnapChunkPos(data.itemData.items[k].transform.pos), out var ids))
                ids.Remove(id);
            EntityLifetimeStreaming.RemoveRecord(id);
            if (data != null && data.itemData != null) data.itemData.RemoveID(id);
            _boltIdx.Invalidate();
        }

        internal static void MoveRecord(List<save_item> list, int k, Vector3d pos, Vector3 euler)
        {
            var rec = list[k];
            var from = savedatascript.SnapChunkPos(rec.transform.pos);
            var to = savedatascript.SnapChunkPos(pos);
            rec.transform = new posRotd(pos, euler);
            if (from.x == to.x && from.y == to.y) return;
            var chunks = savedatascript.s.itemChunks;
            if (chunks.TryGetValue(from, out var ids)) ids.Remove(rec.id);
            savedatascript.s.AddToChunk(pos, rec.id);
            FarRechunked++;
        }

    }
}
