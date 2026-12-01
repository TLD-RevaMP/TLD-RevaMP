using System.Collections.Generic;
using UnityEngine;
using Ent = TLDRevamp.Net.Entities.Ent;
using Rag = TLDRevamp.Net.Entities.Rag;

namespace TLDRevamp.Net
{
    /// Bodies made of limbs (tosaveitemscript.ragdollPos): a dead player's body (PlayerRagdol), the skeleton, and the
    /// creatures (the mansion's workers, the rabbits) once dead. The limbs are separate rigidbodies joined together; the
    /// item's own transform does not follow them (a dead player's body has no body of its own; a creature's limbs come off
    /// it when it dies, ragdollactivatescript.unparent). States carried that transform only, and a copy holds every body
    /// of an item still: on the other screens a dead player's body stayed in the pose it spawned in, wherever that was
    /// (in the air where the player died), and a dead creature fell its own way on every machine.
    /// The game's own MP sends every limb's pose with the item's position (tosaveitemscript.SyncRagdoll →
    /// syncScript.SendRagdoll). The same here: while limp, every state carries the limbs' poses (relative to the item);
    /// a copy keeps its limbs kinematic and follows them. A copy's creature still alive when the owner's is limp dies the
    /// game's way first (newAiScript / aiscript.Die). Grabbing a limb of a copy takes the body (pickup claim).
    internal static partial class EntityRagdolls
    {
        internal static long RagdollStatesSent, RagdollStatesApplied, ModLimpErrors;
        private static readonly HashSet<Ent> RagdollCopies = new HashSet<Ent>();
        internal static System.Collections.Generic.IReadOnlyCollection<TLDRevamp.Net.Entities.Ent> ObservedRagdollCopies => RagdollCopies;
        private static readonly Dictionary<GameObject, Ent> RagdollLimbOwner = new Dictionary<GameObject, Ent>();
        private const float RagdollFollowRate = 20f;   // 1/s: a copy's limbs close this share of the gap per second (~50 ms lag)
        internal static float RagdollKeyEveryS = 2f;          // a fresh Key while streaming: bounds what a lost Key costs a copy
        internal static float RagdollDeltaMaxShare = 0.5f;    // a Delta bigger than this share of a Key goes as a Key (twitching rabbit, 2026-10-22: 0.25 2.6 KB/s, 0.5 1.1, 0.75 1.9)
        internal static long RagdollKeysSent, RagdollDeltasSent, RagdollFramesSent, RagdollLimbsSent, RagdollBlockBytes;
        internal static long RagdollDeltasNoKey, RagdollHashMismatch, RagdollKeysIn, RagdollDeltasIn, RagdollLateKeys, RagdollReleasedOnNone;
        private static readonly RagdollWire.Block _ragBlock = new RagdollWire.Block();

        /// The limbs' names in order, hashed: both machines must mean the same limbs by the same index.
        private static ushort LimbHash(Rag g, Transform[] ls)
        {
            if (g.HashedLimbs == ls) return g.Hash;
            var names = new string[ls.Length];
            for (int i = 0; i < ls.Length; i++) names[i] = ls[i] != null ? ls[i].name : "";
            g.HashedLimbs = ls; g.Hash = RagdollWire.HierarchyHash(names);
            return g.Hash;
        }

        internal static Transform[] Limbs(Ent e)
        {
            // a mod's own ragdoll (MpApi.RegisterRagdoll) first, then the game's limb list
            if (e.Root != null && e.PartIndex < 0 && TLDRevamp.Multiplayer.MpApi.TryGetRagdoll(e.Root.gameObject, out var modLimbs, out _)) return modLimbs;
            var rp = e.Root != null && e.PartIndex < 0 ? e.Root.ragdollPos : null;
            return rp != null && rp.childs != null && rp.childs.Length > 0 && rp.childs.Length < 64 ? rp.childs : null;
        }

        /// Limp: a body with no creature (dead player, skeleton), or a creature in its ragdoll.
        internal static bool Limp(Ent e)
        {
            if (e.Rag == null) e.Rag = new Rag();
            if (e.Root != null && TLDRevamp.Multiplayer.MpApi.TryGetRagdoll(e.Root.gameObject, out _, out var isLimp))
            {
                if (isLimp == null) return true;
                try { return isLimp(); } catch (System.Exception ex) { if (ModLimpErrors++ < 5) Plugin.Log.LogWarning("mods: a ragdoll's limp test threw: " + ex.Message); return false; }
            }
            // looked up again for a new root: a dead rabbit streamed back in is a new, living creature, and the old one's
            // script (destroyed) read as "limp", so it never died and its animator pulled the placed legs 0.4-0.8 m off
            // the owner's (two copies, re-entry, 2026-10-22)
            if (e.Rag.ActFor != e.Root.gameObject) { e.Rag.ActFor = e.Root.gameObject; e.Rag.Act = e.Root.GetComponentInChildren<ragdollactivatescript>(true); }
            return e.Rag.Act == null || e.Rag.Act.ragdoll;
        }

        internal static void LocalPose(Transform root, Transform limb, out Vector3 p, out Quaternion q)
        {
            var inv = Quaternion.Inverse(root.rotation);
            p = inv * (limb.position - root.position); q = inv * limb.rotation;
        }

        /// The owner: has a limb moved (1 cm / 0.3 deg) since the last state? - a body sent like any item: while it
        /// moves, one state at rest.
        internal static bool RagdollMoved(Ent e)
        {
            var ls = Limbs(e);
            if (ls == null || !Limp(e)) return false;
            var r = e.Rag;
            if (r.SentPos == null || r.SentPos.Length != ls.Length) return true;
            var t = Entities.RagdollFrame(e);
            for (int i = 0; i < ls.Length; i++)
            {
                if (ls[i] == null || t != e.Root.transform && ls[i] == e.Root.transform) continue;
                Vector3d p; Quaternion q;
                if (e.Root.car == null) { p = mainscript.GlobalFromUnityPos(ls[i].position); q = ls[i].rotation; }
                else { LocalPose(t, ls[i], out var lp, out q); p = new Vector3d(lp.x, lp.y, lp.z); }
                if (BandwidthRules.PoseChanged((p - r.SentPos[i]).sqrMagnitude, Quaternion.Angle(q, r.SentRot[i]))) return true;
            }
            return false;
        }

        /// After the car signals in every state: the ragdoll block (RagdollWire): none, Frame (every limb relative to the
        /// transmitted frame: vehicles, a limb out of millimetre range, RagdollDelta off), Key or Delta. `key`: a Key is
        /// due whatever else (a first state, the final one). Returns true when it wrote a Key, which RagdollSent commits
        /// only if the state actually goes out (a Key no copy got must not be what the next Deltas refer to).
        internal static bool WriteRagdoll(NetWriter w, Ent e, bool key)
        {
            var ls = Limbs(e);
            if (ls == null || !Limp(e)) { RagdollWire.WriteNone(w); return false; }
            var r = e.Rag; var t = Entities.RagdollFrame(e); int n = ls.Length;
            if (r.SentPos == null || r.SentPos.Length != n) { r.SentPos = new Vector3d[n]; r.SentRot = new Quaternion[n]; }
            if (r.WPos == null || r.WPos.Length != n) { r.WPos = new Vector3[n]; r.WRot = new Quaternion[n]; }
            var pos = r.WPos; var rot = r.WRot;   // the wire arrays: exactly one per limb, kept with the body
            int at = w.Len;
            r.Staged = false;
            if (e.Root.car != null)
            {
                WriteFrameBlock(w, e, ls, t, pos, rot);
                RagdollFramesSent++; RagdollBlockBytes += w.Len - at;
                return false;
            }
            // the limbs' world poses now (also the baseline RagdollMoved compares against)
            for (int i = 0; i < n; i++)
            {
                if (ls[i] == null || t != e.Root.transform && ls[i] == e.Root.transform) { r.SentPos[i] = default; r.SentRot[i] = Quaternion.identity; continue; }
                r.SentPos[i] = mainscript.GlobalFromUnityPos(ls[i].position); r.SentRot[i] = ls[i].rotation;
            }
            float now = Time.realtimeSinceStartup;
            bool needKey = key || r.KeyEpoch != e.Epoch || r.KeyN != n || r.KeyWorld == null || now - r.KeyAt > RagdollKeyEveryS;
            ulong mask = 0;
            if (!needKey)
            {
                var inv = Quaternion.Inverse(r.KeyAnchorRot);
                for (int i = 0; i < n && !needKey; i++)
                {
                    if (ls[i] == null || t != e.Root.transform && ls[i] == e.Root.transform) continue;
                    if (!BandwidthRules.PoseChanged((r.SentPos[i] - r.KeyWorld[i]).sqrMagnitude, Quaternion.Angle(r.SentRot[i], r.KeyWorldRot[i]))) continue;
                    var d = r.SentPos[i] - r.KeyAnchor;
                    pos[i] = inv * new Vector3((float)d.x, (float)d.y, (float)d.z); rot[i] = inv * r.SentRot[i];
                    if (!RagdollWire.Fits(pos[i])) { needKey = true; break; }
                    mask |= 1UL << i;
                }
                if (!needKey && RagdollWire.DeltaSize(n, mask) > RagdollDeltaMaxShare * RagdollWire.KeySize(n)) needKey = true;
            }
            if (!needKey)
            {
                RagdollWire.WriteDelta(w, r.KeyId, mask, pos, rot);
                RagdollDeltasSent++; RagdollBlockBytes += w.Len - at;
                for (ulong m = mask; m != 0; m &= m - 1) RagdollLimbsSent++;
                return false;
            }
            // a Key: the anchor is the frame's pose now; every limb relative to it
            var anchor = mainscript.GlobalFromUnityPos(t.position); var anchorRot = t.rotation; var ainv = Quaternion.Inverse(anchorRot);
            for (int i = 0; i < n; i++)
            {
                if (ls[i] == null || t != e.Root.transform && ls[i] == e.Root.transform) { pos[i] = Vector3.zero; rot[i] = Quaternion.identity; continue; }
                var d = r.SentPos[i] - anchor;
                pos[i] = ainv * new Vector3((float)d.x, (float)d.y, (float)d.z); rot[i] = ainv * r.SentRot[i];
                if (!RagdollWire.Fits(pos[i])) { w.Len = at; WriteFrameBlock(w, e, ls, t, pos, rot); RagdollFramesSent++; RagdollBlockBytes += w.Len - at; return false; }
            }
            byte id = (byte)(r.KeyId + 1);
            RagdollWire.WriteKey(w, id, LimbHash(r, ls), pos, rot, anchor.x, anchor.y, anchor.z, anchorRot);
            RagdollKeysSent++; RagdollLimbsSent += n; RagdollBlockBytes += w.Len - at;
            r.Staged = true; r.StagedId = id; r.StagedAnchor = anchor; r.StagedAnchorRot = anchorRot;
            if (r.StagedWorld == null || r.StagedWorld.Length != n) { r.StagedWorld = new Vector3d[n]; r.StagedWorldRot = new Quaternion[n]; }
            System.Array.Copy(r.SentPos, r.StagedWorld, n); System.Array.Copy(r.SentRot, r.StagedWorldRot, n);
            return true;
        }

        /// Every limb relative to the transmitted frame, f32 (the form before protocol 54, now with its mode byte).
        private static void WriteFrameBlock(NetWriter w, Ent e, Transform[] ls, Transform t, Vector3[] pos, Quaternion[] rot)
        {
            var r = e.Rag; int n = ls.Length;
            for (int i = 0; i < n; i++)
            {
                Vector3 p = Vector3.zero; Quaternion q = Quaternion.identity;
                if (ls[i] != null && (t == e.Root.transform || ls[i] != e.Root.transform)) LocalPose(t, ls[i], out p, out q);
                // A moving limb frame amplifies opposing jitter in every other limb. Compare what is visible in
                // world space; keep the wire poses relative and complete, including on the final state.
                r.SentPos[i] = e.Root.car == null && ls[i] != null ? mainscript.GlobalFromUnityPos(ls[i].position) : new Vector3d(p.x, p.y, p.z);
                r.SentRot[i] = e.Root.car == null && ls[i] != null ? ls[i].rotation : q;
                pos[i] = p; rot[i] = q;
            }
            RagdollWire.WriteFrame(w, pos, rot);
            RagdollLimbsSent += n;
        }
        private static T[] SubArray<T>(T[] a, int n) { var b = new T[n]; System.Array.Copy(a, b, n); return b; }

        /// A copy: this Key is what the next Deltas refer to (its arrays reused).
        private static void KeepKey(Rag g, Ent e, RagdollWire.Block b)
        {
            int n = b.N;
            g.CHas = true; g.CEpoch = e.Epoch; g.CId = b.Anchor; g.CHash = b.Hash;
            g.CAnchor = new Vector3d(b.AX, b.AY, b.AZ); g.CAnchorRot = b.ARot;
            if (g.CRel == null || g.CRel.Length != n) { g.CRel = new Vector3[n]; g.CRelRot = new Quaternion[n]; }
            System.Array.Copy(b.Pos, g.CRel, n); System.Array.Copy(b.Rot, g.CRelRot, n);
        }

        /// A Key in a state this machine won't apply - older than the newest it has (a reliable Key overtaken by an
        /// unreliable Delta), or the object briefly ours (a provisional claim later refused): its limbs are still what the
        /// Deltas after it refer to. Kept if it is newer than the Key held. `at`: where the message (its type byte) starts.
        internal static void KeepLateKey(NetReader r, int at, Ent e, uint epoch)
        {
            if (e == null || epoch != e.Epoch) return;
            if (!StateTail.TryRead(r.Buf, at, r.End - at, out var tail) || tail.Mode != StateTail.Mode.Key) return;
            if (e.Rag == null) e.Rag = new Rag();
            var g = e.Rag;
            if (g.CHas && g.CEpoch == e.Epoch && (sbyte)(tail.Anchor - g.CId) <= 0) return;   // not newer than ours
            var kr = new NetReader { Buf = r.Buf, Pos = tail.Offset, End = r.End };
            if (!RagdollWire.Read(kr, _ragBlock) || _ragBlock.Mode != RagdollWire.Key) return;
            KeepKey(g, e, _ragBlock);
            RagdollLateKeys++;
        }

        /// The state carrying the block went out (or not): only a sent Key becomes the one the next Deltas refer to.
        internal static void RagdollSent(Ent e, bool sent)
        {
            var r = e.Rag;
            if (r == null || !r.Staged) return;
            r.Staged = false;
            if (!sent) return;
            r.KeyId = r.StagedId; r.KeyEpoch = e.Epoch; r.KeyN = r.StagedWorld.Length; r.KeyAt = Time.realtimeSinceStartup;
            r.KeyAnchor = r.StagedAnchor; r.KeyAnchorRot = r.StagedAnchorRot;
            var kw = r.KeyWorld; var kr = r.KeyWorldRot;
            r.KeyWorld = r.StagedWorld; r.KeyWorldRot = r.StagedWorldRot;
            r.StagedWorld = kw; r.StagedWorldRot = kr;   // reuse the arrays
        }

        /// `framePos`/`frameRot`: the state's own frame (its header pose, global). A Key's and a Delta's limbs are relative to
        /// the Key's anchor; they are turned into frame-relative targets here, so the display (RagdollTick, MoveLimbs) is
        /// the same for every form. The Key is kept even while the copy isn't placed (streamed out) or isn't a copy.
        internal static void ReadRagdoll(NetReader r, Ent e, Vector3d framePos, Quaternion frameRot)
        {
            if (r.Pos >= r.End) return;   // a sender without them (bots)
            var b = _ragBlock;
            if (!RagdollWire.Read(r, b))
            {
                // none: not limp (any more) - a copy following an earlier pose lets it go (a mod's body back on its feet).
                // A hose is never stood up: its limbs stay with it (a sender without limbs, the player bots)
                if (!r.Bad && RagdollCopies.Contains(e) && !EntityHoses.Is(e)) { RagdollRelease(e); RagdollReleasedOnNone++; }
                return;
            }
            int n = b.N;
            if (e.Rag == null) e.Rag = new Rag();
            var g = e.Rag;
            if (g.SPos == null || g.SPos.Length != n) { g.SPos = new Vector3[n]; g.SRot = new Quaternion[n]; }
            var tp = g.SPos; var tq = g.SRot;
            if (b.Mode == RagdollWire.Frame)
            {
                System.Array.Copy(b.Pos, tp, n); System.Array.Copy(b.Rot, tq, n);
            }
            else
            {
                if (b.Mode == RagdollWire.Key) { RagdollKeysIn++; KeepKey(g, e, b); }
                else
                {
                    RagdollDeltasIn++;
                    if (!g.CHas || g.CEpoch != e.Epoch || g.CId != b.Anchor || g.CRel == null || g.CRel.Length != n) { RagdollDeltasNoKey++; return; }
                }
                // every limb: the Delta's where it has one, the Key's otherwise; anchor-relative → world → frame-relative
                var finv = Quaternion.Inverse(frameRot);
                for (int i = 0; i < n; i++)
                {
                    bool d = b.Mode == RagdollWire.Delta && (b.Mask & (1UL << i)) != 0;
                    var rel = d ? b.Pos[i] : g.CRel[i]; var relRot = d ? b.Rot[i] : g.CRelRot[i];
                    var wp = g.CAnchorRot * rel; var wq = g.CAnchorRot * relRot;
                    var off = new Vector3((float)(g.CAnchor.x - framePos.x + wp.x), (float)(g.CAnchor.y - framePos.y + wp.y), (float)(g.CAnchor.z - framePos.z + wp.z));
                    tp[i] = finv * off; tq[i] = finv * wq;
                }
            }
            if (r.Bad || !e.Proxy || e.Root == null) return;
            // limbs in the root's frame (a vehicle's back section: ~10 m); a NaN went into the copy's kinematic bodies
            for (int i = 0; i < n; i++) if (!Entities.IsFinite(tp[i]) || tp[i].sqrMagnitude > 2500f) return;
            var ls = Limbs(e);
            if (ls == null || ls.Length != n) return;
            if (b.Mode != RagdollWire.Frame && g.CHash != LimbHash(g, ls))
            {
                if (RagdollHashMismatch++ < 5) Plugin.Log.LogWarning($"ragdoll {e.Root.name} net {e.NetId}: its owner's limbs aren't these (limb names differ) - not moved");
                return;
            }
            // the new targets in place; the old arrays are the next scratch
            var op = g.TPos; var oq = g.TRot;
            g.TPos = tp; g.TRot = tq;
            g.SPos = op != null && op.Length == n ? op : null; g.SRot = oq != null && oq.Length == n ? oq : null;
            if (!g.Has || g.Pos == null || g.Pos.Length != n) { g.Pos = (Vector3[])tp.Clone(); g.Rot = (Quaternion[])tq.Clone(); }
            if (e.Root.car == null)
            {
                g.FrameT = framePos; g.FrameTRot = frameRot;
                if (!g.Has || !g.FrameHas) { g.FrameS = framePos; g.FrameSRot = frameRot; g.FrameHas = true; }
            }
            g.Has = true;
            RagdollCopies.Add(e);
            RagdollStatesApplied++;
        }

        /// A copy whose owner hasn't sent its limbs yet: held where they are now, relative to the item, so they move with it
        /// (RagdollTick) until the owner's first limb poses take over (ReadRagdoll eases from here). For the siphon hose
        /// (Entities.Hoses), whose limbs hang on joints from its item: frozen where the copy began, they were metres from it
        /// once its owner moved it, and a takeover snapped the chain together.
        internal static void FollowRoot(Ent e)
        {
            var ls = Limbs(e);
            if (ls == null || e.Root == null || !e.Proxy) return;
            if (e.Rag == null) e.Rag = new Rag();
            var g = e.Rag;
            if (g.Has && g.TPos != null && g.TPos.Length == ls.Length) return;   // the owner's poses are here already
            int n = ls.Length;
            var t = e.Root.transform;
            g.TPos = new Vector3[n]; g.TRot = new Quaternion[n];
            for (int i = 0; i < n; i++)
            {
                if (ls[i] == null) { g.TRot[i] = Quaternion.identity; continue; }
                LocalPose(t, ls[i], out g.TPos[i], out g.TRot[i]);
            }
            g.Pos = (Vector3[])g.TPos.Clone(); g.Rot = (Quaternion[])g.TRot.Clone();
            g.FrameHas = false; g.Has = true;
            RagdollCopies.Add(e);
        }

        /// Per frame: copies' limbs to the owner's poses.
        private static readonly List<Ent> _ragDrop = new List<Ent>();
        /// Limbs placed parents first: a limb set before its parent moves along when the parent is set. The game's deaths
        /// unparent the limbs; a mod's registered ragdoll may keep them in a hierarchy.
        private static int[] LimbOrder(Rag g, Transform[] ls)
        {
            if (g.OrderFor == ls && g.Order != null) return g.Order;
            var depth = new int[ls.Length]; var order = new int[ls.Length];
            for (int i = 0; i < ls.Length; i++)
            {
                order[i] = i;
                for (var p = ls[i] != null ? ls[i].parent : null; p != null; p = p.parent) depth[i]++;
            }
            System.Array.Sort(depth, order);   // stable enough: equal depths can't move each other
            g.OrderFor = ls; g.Order = order;
            return order;
        }

        public static long RagdollDeathsFailed;

        internal static void RagdollTick(float dt)
        {
            if (RagdollCopies.Count == 0) return;
            float k = 1f - Mathf.Exp(-RagdollFollowRate * dt);
            _ragDrop.Clear();
            foreach (var e in RagdollCopies)
            {
                var ls = e.Proxy && e.Root != null && e.Rag != null && e.Rag.Has ? Limbs(e) : null;
                if (ls == null || ls.Length != e.Rag.TPos.Length) { _ragDrop.Add(e); continue; }
                // a creature with a limb's body gone throws in the game's Die, every frame: the other creature copies stopped
                // moving for as long as it lay there (itemchaos, 2725 errors in one session)
                if (!Limp(e))
                {
                    try { DieLikeTheOwner(e); }
                    catch (System.Exception ex)
                    {
                        RagdollDeathsFailed++;
                        Plugin.Log.LogWarning("creature copy " + e.NetId + ": the game's death failed: " + ex.GetType().Name);
                        _ragDrop.Add(e); continue;
                    }
                }
                var g = e.Rag; var t = e.Root.transform; bool byBody = EntityPhysics.LimbsByBody(e);
                var framePos = t.position; var frameRot = t.rotation;
                if (e.Root.car == null && g.FrameHas)
                {
                    // the frame the states came with, eased like the limbs (global: floating-origin shifts don't move it)
                    g.FrameS = new Vector3d(g.FrameS.x + (g.FrameT.x - g.FrameS.x) * k, g.FrameS.y + (g.FrameT.y - g.FrameS.y) * k, g.FrameS.z + (g.FrameT.z - g.FrameS.z) * k);
                    g.FrameSRot = Quaternion.Slerp(g.FrameSRot, g.FrameTRot, k);
                    framePos = mainscript.UnityPosFromGlobal(g.FrameS); frameRot = g.FrameSRot;
                }
                var order = LimbOrder(g, ls);
                if (Time.frameCount % 60 == (int)(e.NetId % 60)) g.OrderFor = null;   // re-check now and then: a death unparents limbs
                for (int oi = 0; oi < ls.Length; oi++)
                {
                    int i = order[oi];
                    var l = ls[i];
                    if (l == null || e.Root.car == null && l == t) continue;
                    var rb = l.GetComponent<Rigidbody>();
                    if (rb != null && !rb.isKinematic) { rb.isKinematic = true; if (!e.MadeKinematic.Contains(rb)) e.MadeKinematic.Add(rb); }
                    if (rb != null) rb.detectCollisions = !e.Held && !e.Stored && !e.ReleaseGhost && !e.CargoGhost;
                    if (!RagdollLimbOwner.ContainsKey(l.gameObject)) { RagdollLimbOwner[l.gameObject] = e; Entities.TrackRagdollLimb(l.gameObject, true); }
                    g.Pos[i] = Vector3.Lerp(g.Pos[i], g.TPos[i], k); g.Rot[i] = Quaternion.Slerp(g.Rot[i], g.TRot[i], k);
                    if ((g.Pos[i] - g.TPos[i]).sqrMagnitude < 1e-6f && Quaternion.Angle(g.Rot[i], g.TRot[i]) < 0.03f)
                    { g.Pos[i] = g.TPos[i]; g.Rot[i] = g.TRot[i]; }
                    if (rb != null && byBody) continue;   // moved as a body with the root (MoveLimbs)
                    l.SetPositionAndRotation(framePos + frameRot * g.Pos[i], frameRot * g.Rot[i]);
                }
            }
            foreach (var e in _ragDrop) RagdollRelease(e);
        }

        private static void DieLikeTheOwner(Ent e)
        {
            var ai = e.Root.GetComponentInChildren<newAiScript>(true);
            if (ai != null) { if (!ai.died) ai.Die(_playSound: false); }
            else
            {
                var rab = e.Root.GetComponentInChildren<aiscript>(true);
                if (rab != null) { bool gone = Entities.RagdollRabbitBodyGone(rab); if (rab.alive && !gone) rab.Die(_playSound: false); }
                else if (e.Rag.Act != null) e.Rag.Act.SetRagdol(true);
            }
        }

        /// No longer a copy here (taken over, session over): its limbs are the game's again (SetProxy restores the
        /// bodies it made kinematic).
        internal static void RagdollRelease(Ent e)
        {
            RagdollCopies.Remove(e);
            if (e.Rag != null) e.Rag.Has = false;
            _ragKeys.Clear();
            foreach (var kv in RagdollLimbOwner) if (kv.Value == e) _ragKeys.Add(kv.Key);
            foreach (var go in _ragKeys) { RagdollLimbOwner.Remove(go); if (go != null) Entities.TrackRagdollLimb(go, false); }
        }
        private static readonly List<GameObject> _ragKeys = new List<GameObject>();

        internal static void ResetCopies() { RagdollCopies.Clear(); RagdollLimbOwner.Clear(); }
        internal static bool Following(Ent e) => RagdollCopies.Contains(e);
        internal static bool TryLimbOwner(GameObject go, out Ent e) => RagdollLimbOwner.TryGetValue(go, out e);

        /// Grabbing a limb of a copy: which body it belongs to (its limbs are not under the item once a creature died).
        internal static Ent RagdollOf(pickupable p) =>
            p != null && RagdollLimbOwner.TryGetValue(p.gameObject, out var e) ? e : null;

        /// Diagnostics (bridge `mp ragdolls`): every item prefab with limbs (tosaveitemscript.ragdollPos) or a creature
        /// ragdoll (ragdollactivatescript): [index, name, limbs, limb pickupables, creature bodies, kind].
        internal static string RagdollPrefabs()
        {
            var rows = new List<string>();
            var db = itemdatabase.s != null ? itemdatabase.s.items : null;
            if (db == null) return "{\"error\":\"no itemdatabase\"}";
            for (int i = 0; i < db.Length; i++)
            {
                var go = db[i];
                if (go == null) continue;
                var ts = go.GetComponent<tosaveitemscript>();
                var rd = go.GetComponentInChildren<ragdollactivatescript>(true);
                if ((ts == null || ts.ragdollPos == null) && rd == null) continue;
                var rp = ts != null ? ts.ragdollPos : null;
                rows.Add("[" + i + "," + Json.Str(go.name) + "," + (rp != null && rp.childs != null ? rp.childs.Length : -1) + "," +
                         (rp != null && rp.ps != null ? rp.ps.Length : -1) + "," + (rd != null ? rd.RBs != null ? rd.RBs.Length : 0 : -1) + "," +
                         Json.Str((go.GetComponent<newAiScript>() != null ? "newAi " : "") + (go.GetComponentInChildren<nyulscript>(true) != null ? "nyul " : "") +
                                  (go.GetComponentInChildren<aiscript>(true) != null ? "ai " : "") + (go.GetComponent<Rigidbody>() != null ? "rootRB" : "")) + "]");
            }
            return "{\"ragdolls\":[" + string.Join(",", rows) + "]}";
        }
    }

    public static partial class Entities
    {
        public class Rag
        {
            public ragdollactivatescript Act; public GameObject ActFor;   // looked up on this root (a body streamed back in is a new one)
            public Vector3d[] SentPos; public Quaternion[] SentRot;   // owner: global for bodies, item-relative for vehicle joints
            public Vector3[] Pos, TPos; public Quaternion[] Rot, TRot;   // a copy: shown now / received
            public bool Has;
            // owner (RagdollDelta): the Key the copies have - its id, epoch, anchor, every limb's world pose then - and the
            // one this state carries, committed only if the state is sent
            public byte KeyId; public uint KeyEpoch; public int KeyN = -1; public float KeyAt;
            public Vector3d KeyAnchor; public Quaternion KeyAnchorRot; public Vector3d[] KeyWorld; public Quaternion[] KeyWorldRot;
            public bool Staged; public byte StagedId; public Vector3d StagedAnchor; public Quaternion StagedAnchorRot;
            public Vector3d[] StagedWorld; public Quaternion[] StagedWorldRot;
            public Transform[] HashedLimbs; public ushort Hash;
            public Vector3[] WPos; public Quaternion[] WRot;
            public Vector3[] SPos; public Quaternion[] SRot;   // a copy: the next targets, built here, swapped with TPos/TRot
            // a copy, not on a car: the frame the targets are relative to - received (global) and shown (eased toward it)
            public bool FrameHas; public Vector3d FrameT, FrameS; public Quaternion FrameTRot, FrameSRot;
            public Transform[] OrderFor; public int[] Order;   // a copy: its limbs, parents before children
            // a copy: the last Key (its epoch, id, anchor, every limb relative to it)
            public bool CHas; public uint CEpoch; public byte CId; public ushort CHash;
            public Vector3d CAnchor; public Quaternion CAnchorRot; public Vector3[] CRel; public Quaternion[] CRelRot;
        }
    }
}
