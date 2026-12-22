using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// What every saved item does while a world loads (Volkan, 2026-12-19: "it took a couple of seconds before those items
    /// were frozen ... that can ruin saves"; issue #53: a basket's items move out of place at every load). From the frame the
    /// world is made until WatchS later, each saved item: when it appeared, whether it was frozen (kinematic, stored in a
    /// container, fitted, in a hand) from then on, when it was first let go, when a container stored it, and how far it
    /// moved from where it appeared — measured in the frame of what it rests on (the car, basket or box under it, a part's
    /// car), so a car settling on its springs doesn't count against what it carries. Read with the bridge's `loadaudit`
    /// (`loadaudit all`: every item, not just the ones that moved). tools/loadaudit.py loads a save N times and reads it.
    [HarmonyPatch(typeof(fpscontroller), "Update")]
    public static class LoadAudit
    {
        public static bool Enabled = true;   // a diagnostic: off in the player edition
        public static float WatchS = 40f;
        private class Row
        {
            public tosaveitemscript It; public string Name; public uint Save; public float Seen, FreeAt = -1, StoredAt = -1, UnstoredAt = -1, MaxAt = -1, HoldMaxAt = -1;
            public bool FrozenAtSeen, WasStored, Parented, Wheel; public float Gap0 = -1, GapFree = -1; public string Under0 = "", UnderFree = ""; public Vector3d P0; public Transform Anchor; public string AnchorName = ""; public Vector3 Rel0;
            public float Max, HoldMax, TopV, FreeDuringHold = -1, EarlyAt = -1, RefrozeAt = -1, EarlyFreeS; public int FreeFramesDuringHold, Early;
        }
        private static readonly List<Row> _rows = new List<Row>();
        private static readonly Dictionary<int, Row> _byId = new Dictionary<int, Row>();
        public static long EarlyUnfreezes;
        // frames and seconds (realtime) of the load's milestones: the map made, its first Update (the streamer's pass and
        // the player's seat), RevaMP's hold engaged, the first fpscontroller frame
        private static long _loadsAtMap = -1;
        private static int _fMap = -1, _fFirstRun = -1, _fHold = -1, _fPlayer = -1, _fFirstEarly = -1;
        private static float _tMap = -1, _tFirstRun = -1, _tHold = -1, _tPlayer = -1;
        private static readonly HashSet<int> _seen = new HashSet<int>();
        private static mapSettingScript _map;
        private static float _t0 = -1, _releaseAt = -1;
        private static int _frame = -1;
        private static bool _wasHolding;
        private static readonly RaycastHit[] _hits = new RaycastHit[16];
        // the world's origin shift (mainscript.visszarakva) moves every transform and the offset in steps that the frame
        // can see apart: world-frame distances are not counted for a couple of frames after it changes
        private static Vector3d _origin;
        private static int _shiftQuiet;
        public static long OriginShifts;

        [HarmonyPostfix]
        private static void Postfix()
        {
            if (Time.frameCount == _frame) return;
            _frame = Time.frameCount;
            var map = menuhandler.s != null ? menuhandler.s.currentMainMap : null;
            if (map != _map) { _map = map; _rows.Clear(); _byId.Clear(); _seen.Clear(); EarlyUnfreezes = 0; _fHold = -1; _fPlayer = -1; _fFirstEarly = -1; _t0 = -1; _releaseAt = -1; _wasHolding = false; }
            if (!Enabled || map == null || savedatascript.s == null || savedatascript.s.items == null) return;
            float now = Time.realtimeSinceStartup;
            if (_fPlayer < 0) { _fPlayer = Time.frameCount; _tPlayer = now; }
            if (_fHold < 0 && LoadFreeze.Holding) { _fHold = Time.frameCount; _tHold = now; }
            if (_t0 < 0) _t0 = now;
            float t = now - _t0;
            if (t > WatchS) return;
            bool holding = LoadFreeze.Holding;
            if (mainscript.s != null)
            {
                var o = mainscript.s.visszarakva;
                if ((o - _origin).magnitude > 0.01) { _origin = o; _shiftQuiet = 3; OriginShifts++; }
                else if (_shiftQuiet > 0) _shiftQuiet--;
            }
            if (_wasHolding && !holding && _releaseAt < 0) _releaseAt = t;
            _wasHolding |= holding;
            foreach (var kv in savedatascript.s.items)
            {
                var it = kv.Value;
                if (it == null) continue;
                if (_seen.Add(it.GetInstanceID())) { var nr = NewRow(it, kv.Key, t); _rows.Add(nr); _byId[it.GetInstanceID()] = nr; }
            }
            foreach (var r in _rows)
            {
                var it = r.It;
                if (it == null) continue;
                var rb = it.RB != null ? it.RB : it.GetComponent<Rigidbody>();
                bool stored = it.P != null && it.P.physlock != null;
                if (stored && r.StoredAt < 0) { r.StoredAt = t; if (r.Max < 0.005f) SetAnchor(r, it.transform.root); else { r.Anchor = it.transform.root; r.AnchorName = r.Anchor.name.Replace("(Clone)", "") + " (stored)"; r.Rel0 = Quaternion.Inverse(r.Anchor.rotation) * (it.transform.position - r.Anchor.position); } }
                if (!stored && r.WasStored && r.UnstoredAt < 0) r.UnstoredAt = t;
                r.WasStored |= stored;
                bool free = rb != null && !rb.isKinematic && !stored && it.transform.parent == null && !(it.P != null && (it.P.pickedUp || it.P.inRightHand));
                if (free && r.FreeAt < 0) { r.FreeAt = t; GapAt(r); }
                if (r.Early > 0 && r.RefrozeAt < 0 && !free) { r.RefrozeAt = t; }
                if (free && (holding || _releaseAt < 0)) { r.FreeFramesDuringHold++; if (r.FreeDuringHold < 0) r.FreeDuringHold = t; }
                if (free) { float v = rb.velocity.magnitude; if (v > r.TopV) r.TopV = v; }
                if (r.Anchor == null && r.FreeAt < 0 && t - r.Seen < 10f && !r.Parented) FindAnchor(r);   // what it rests on may come later
                if (_shiftQuiet > 0 && r.Anchor == null) continue;
                float d = Moved(r);
                if (d > r.Max) { r.Max = d; r.MaxAt = t; }
                if ((holding || _releaseAt < 0) && d > r.HoldMax) { r.HoldMax = d; r.HoldMaxAt = t; }
            }
        }

        /// The game's own unfreeze, caught where it happens: an item let go before RevaMP's load hold ends (or before it
        /// began) and frozen again in the same frame would not show in the once-a-frame sample.
        [HarmonyPatch(typeof(tosaveitemscript), nameof(tosaveitemscript.DistUnFreezeRB))]
        private static class EarlyUnfreeze
        {
            [HarmonyPostfix, HarmonyPriority(Priority.Last)]
            private static void Postfix(tosaveitemscript __instance)
            {
                if (!Enabled || __instance == null || __instance.RB == null || __instance.RB.isKinematic) return;
                // before RevaMP's hold engaged for this map, or while it holds (its own release pass is not early)
                if (!(LoadFreeze.Holding || (_loadsAtMap >= 0 && LoadFreeze.Loads == _loadsAtMap))) return;
                EarlyUnfreezes++;
                if (_fFirstEarly < 0) _fFirstEarly = Time.frameCount;
                if (_byId.TryGetValue(__instance.GetInstanceID(), out var r)) { r.Early++; if (r.EarlyAt < 0) r.EarlyAt = _t0 < 0 ? 0f : Time.realtimeSinceStartup - _t0; }
                if (EarlyUnfreezes <= 5) Plugin.Log.LogWarning($"load audit: {__instance.name} let go by the streamer before the load hold ended (holding {LoadFreeze.Holding}, frame {Time.frameCount})");
            }
        }

        /// The map's frames: made (menuhandler.LoadMap) and its first Update (mapSettingScript: firstRun set there).
        [HarmonyPatch(typeof(menuhandler), nameof(menuhandler.LoadMap))]
        private static class MapMade
        {
            [HarmonyPostfix] private static void Postfix() { _fMap = Time.frameCount; _tMap = Time.realtimeSinceStartup; _fFirstRun = -1; _loadsAtMap = LoadFreeze.Loads; }
        }
        [HarmonyPatch(typeof(mapSettingScript), "Update")]
        private static class MapFirstUpdate
        {
            [HarmonyPrefix] private static void Prefix(mapSettingScript __instance, out bool __state) { __state = __instance.started && !__instance.firstRun; }
            [HarmonyPostfix] private static void Postfix(mapSettingScript __instance, bool __state)
            { if (__state && __instance.firstRun) { _fFirstRun = Time.frameCount; _tFirstRun = Time.realtimeSinceStartup; } }
        }

        private static Row NewRow(tosaveitemscript it, uint key, float t)
        {
            var rb = it.RB != null ? it.RB : it.GetComponent<Rigidbody>();
            bool stored = it.P != null && it.P.physlock != null;
            var r = new Row
            {
                It = it, Name = it.name.Replace("(Clone)", ""), Save = key, Seen = t,
                Parented = it.transform.parent != null,
                Wheel = it.transform.parent != null && (it.name.Contains("Tire") || it.name.Contains("Felni") || it.name.Contains("Gumi") || it.name.Contains("Wheel")),
                FrozenAtSeen = rb == null || rb.isKinematic || stored || it.transform.parent != null,
                P0 = mainscript.GlobalFromUnityPos(it.transform.position),
            };
            if (r.Parented) SetAnchor(r, it.transform.root);
            else FindAnchor(r);
            return r;
        }

        private static void FindAnchor(Row r)
        {
            var it = r.It;
            var root = it.transform.root;
            int n = Physics.RaycastNonAlloc(it.transform.position + Vector3.up * 0.3f, Vector3.down, _hits, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue; Transform under = null;
            for (int i = 0; i < n; i++)
            {
                var c = _hits[i].collider;
                if (c == null || c.transform.root == root) continue;
                if (_hits[i].distance < best) { best = _hits[i].distance; under = c.transform.root; }
            }
            if (r.Gap0 < 0) { r.Gap0 = under != null ? best - 0.3f : 99f; r.Under0 = under != null ? under.name.Replace("(Clone)", "") : "nothing within 3 m"; }
            // only what can move carries it in its frame: a car, a basket, a box (a building or the terrain: the world)
            if (under != null && (under.GetComponentInChildren<Rigidbody>() != null || under.GetComponent<tosaveitemscript>() != null)) SetAnchor(r, under);
        }

        /// How far what it rests on is under the item's lowest collider when it is let go (99: nothing within 3 m).
        private static readonly List<Collider> _cols = new List<Collider>();
        private static void GapAt(Row r)
        {
            var it = r.It; var root = it.transform.root;
            _cols.Clear(); it.GetComponentsInChildren(false, _cols);
            float bottom = float.MaxValue; foreach (var c in _cols) if (c != null && c.enabled && !c.isTrigger) bottom = Mathf.Min(bottom, c.bounds.min.y);
            if (bottom == float.MaxValue) bottom = it.transform.position.y;
            var from = it.transform.position; from.y = bottom + 0.3f;
            int n = Physics.RaycastNonAlloc(from, Vector3.down, _hits, 3.3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue; Transform under = null;
            for (int i = 0; i < n; i++) { var c = _hits[i].collider; if (c == null || c.transform.root == root) continue; if (_hits[i].distance < best) { best = _hits[i].distance; under = c.transform.root; } }
            r.GapFree = under != null ? best - 0.3f : 99f; r.UnderFree = under != null ? under.name.Replace("(Clone)", "") : "";
        }

        private static void SetAnchor(Row r, Transform a)
        {
            if (a == null || a == r.It.transform) return;
            // re-based on the anchor: what moved so far stays counted (Max), from here on in the anchor's frame
            r.Anchor = a; r.AnchorName = a.name.Replace("(Clone)", "");
            r.Rel0 = Quaternion.Inverse(a.rotation) * (r.It.transform.position - a.position);
            r.P0 = mainscript.GlobalFromUnityPos(r.It.transform.position);
        }

        private static float Moved(Row r)
        {
            var p = r.It.transform.position;
            if (r.Anchor != null) return (Quaternion.Inverse(r.Anchor.rotation) * (p - r.Anchor.position) - r.Rel0).magnitude;
            return (float)(mainscript.GlobalFromUnityPos(p) - r.P0).magnitude;
        }

        /// Test scene: item `id` spawned dx/dz metres from the player (east/north), set on what is under it.
        public static string Spawn(int id, float dx, float dz, float up)
        {
            var prefab = itemdatabase.s.Item(id);
            if (prefab == null) return "{\"error\":\"no item " + id + "\"}";
            var pl = mainscript.s.player.transform.position;
            var at = new Vector3(pl.x + dx, pl.y + 20f, pl.z + dz);
            if (Physics.Raycast(at, Vector3.down, out var hit, 60f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) at.y = hit.point.y + up; else at.y = pl.y + up;
            var g = mainscript.s.Spawn(prefab);
            if (g == null) return "{\"error\":\"spawn failed\"}";
            g.transform.SetPositionAndRotation(at, Quaternion.identity);
            foreach (var rb in g.GetComponentsInChildren<Rigidbody>()) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            Physics.SyncTransforms();
            return "{\"spawned\":" + Json.Str(g.name) + "}";
        }

        /// Test scene: n of item `id` put in every storing container (mountStuff that stores now) within r metres of the
        /// player, on a grid inside its box; each container takes them on its own (its once-a-second look).
        public static string Fill(int id, int n, float r)
        {
            var prefab = itemdatabase.s.Item(id);
            if (prefab == null) return "{\"error\":\"no item " + id + "\"}";
            var pl = mainscript.s.player.transform.position;
            var rows = new List<string>();
            foreach (var m in Object.FindObjectsOfType<mountStuff>())
            {
                if (m == null || m.col == null || !m.isActiveAndEnabled || m.noPhysicsLock || !m.CanStore()) continue;
                if (m.col.transform.parent == null || m.GetComponentInParent<tosaveitemscript>() == null) continue;   // a saved item's container (not a building's)
                SpreadContainers.Box(m, out var c, out var h, out var rot);
                if ((c - pl).sqrMagnitude > r * r) continue;
                int side = Mathf.Max(1, Mathf.CeilToInt(Mathf.Sqrt(n)));
                for (int i = 0; i < n; i++)
                {
                    var g = mainscript.s.Spawn(prefab);
                    if (g == null) continue;
                    float fx = (i % side + 0.5f) / side - 0.5f, fz = (i / side % side + 0.5f) / side - 0.5f;
                    var at = c + rot * new Vector3(fx * h.x * 1.4f, -h.y * 0.6f + 0.12f * (i / (side * side)), fz * h.z * 1.4f);
                    g.transform.SetPositionAndRotation(at, rot * Quaternion.Euler(0f, 37f * i, 0f));
                }
                rows.Add("[" + Json.Str(m.transform.root.name + "/" + m.name) + ",\"" + m.sType + "\"," + Json.Str((h * 2f).ToString("F2")) + "]");
            }
            Physics.SyncTransforms();
            return "{\"filled\":[" + string.Join(",", rows) + "]}";
        }

        /// Test: a push (velocity change, metres a second, sideways) on the saved item with this save id: a sleeping one
        /// wakes and moves as anything would.
        public static string Nudge(uint save, float ms)
        {
            if (savedatascript.s == null || !savedatascript.s.items.TryGetValue(save, out var it) || it == null) return "{\"error\":\"no item " + save + "\"}";
            var rb = it.RB != null ? it.RB : it.GetComponent<Rigidbody>();
            if (rb == null || rb.isKinematic) return "{\"error\":\"frozen or no body\"}";
            bool was = rb.IsSleeping();
            rb.AddForce(Vector3.right * ms, ForceMode.VelocityChange);
            var g = mainscript.GlobalFromUnityPos(it.transform.position);
            return "{\"item\":" + Json.Str(it.name) + ",\"wasAsleep\":" + (was ? "true" : "false") + ",\"pos\":" + Json.Str(g.ToString()) + "}";
        }

        /// Test: a vehicle's wheels - every WheelCollider (grounded, suspension, where its pose puts the wheel, what is under
        /// it) and every saved part on it, in the vehicle's own frame (x right, y up, z forward).
        public static string Wheels(uint save)
        {
            if (savedatascript.s == null || !savedatascript.s.items.TryGetValue(save, out var it) || it == null) return "{\"error\":\"no item " + save + "\"}";
            var root = it.transform.root; var ic = System.Globalization.CultureInfo.InvariantCulture;
            string V(Vector3 v) => "[" + v.x.ToString("F3", ic) + "," + v.y.ToString("F3", ic) + "," + v.z.ToString("F3", ic) + "]";
            var rows = new List<string>();
            float GroundY(Vector3 at, out string what)
            {
                what = "nothing";
                var hits = Physics.RaycastAll(at + Vector3.up * 3f, Vector3.down, 13f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                float best = float.MaxValue, y = float.NaN;
                foreach (var h in hits) if (h.collider != null && h.collider.transform.root != root && h.collider.attachedRigidbody == null && h.distance < best) { best = h.distance; y = h.point.y; what = h.collider.transform.root.name.Replace("(Clone)", "") + "/" + h.collider.name; }
                return y;
            }
            foreach (var wc in root.GetComponentsInChildren<WheelCollider>(true))
            {
                wc.GetWorldPose(out var pos, out _);
                bool g = wc.GetGroundHit(out var hit);
                float under = GroundY(pos, out var uw);
                rows.Add("{\"wc\":" + Json.Str(wc.transform.parent != null ? wc.transform.parent.name + "/" + wc.name : wc.name) + ",\"enabled\":" + (wc.enabled && wc.gameObject.activeInHierarchy ? "true" : "false")
                    + ",\"grounded\":" + (g ? "true" : "false") + ",\"radius\":" + wc.radius.ToString("F3", ic) + ",\"susp\":" + wc.suspensionDistance.ToString("F3", ic)
                    + ",\"local\":" + V(root.InverseTransformPoint(wc.transform.position)) + ",\"pose\":" + V(root.InverseTransformPoint(pos))
                    + ",\"spring\":" + wc.suspensionSpring.spring.ToString("F0", ic) + ",\"damper\":" + wc.suspensionSpring.damper.ToString("F0", ic) + ",\"target\":" + wc.suspensionSpring.targetPosition.ToString("F2", ic) + ",\"sprungMass\":" + wc.sprungMass.ToString("F0", ic) + ",\"force\":" + (g ? hit.force.ToString("F0", ic) : "0")
                    + ",\"mountRay\":" + Json.Str(MountRay(wc, root)) + ",\"layer\":" + wc.gameObject.layer + ",\"center\":" + V(wc.center)
                    + ",\"mountOverGround\":" + (float.IsNaN(GroundY(wc.transform.position, out _)) ? "null" : (wc.transform.position.y - GroundY(wc.transform.position, out _)).ToString("F3", ic))
                    + ",\"poseOverGround\":" + (float.IsNaN(under) ? "null" : (pos.y - under).ToString("F3", ic)) + ",\"under\":" + Json.Str(uw) + ",\"groundHit\":" + (g ? Json.Str(hit.collider != null ? hit.collider.name : "?") : "null") + "}");
            }
            foreach (var t in root.GetComponentsInChildren<tosaveitemscript>(true))
            {
                if (t == null || t.transform == root) continue;
                if (!(t.name.Contains("Tire") || t.name.Contains("Felni") || t.name.Contains("Gumi") || t.name.Contains("Wheel"))) continue;
                var p = t.transform.position;
                float under = GroundY(p, out var pw);
                rows.Add("{\"part\":" + Json.Str(t.name.Replace("(Clone)", "")) + ",\"save\":" + t.idInSave + ",\"parent\":" + Json.Str(t.transform.parent != null ? t.transform.parent.name : "-")
                    + ",\"local\":" + V(root.InverseTransformPoint(p)) + ",\"centreOverGround\":" + (float.IsNaN(under) ? "null" : (p.y - under).ToString("F3", ic)) + ",\"under\":" + Json.Str(pw) + "}");
            }
            var rb = root.GetComponent<Rigidbody>();
            // other bodies on or right over it (a car carried on a trailer): mass and where, in its frame
            var near = new List<string>();
            foreach (var orb in Object.FindObjectsOfType<Rigidbody>())
            {
                if (orb == null || orb.transform.root == root || orb.mass < 50f) continue;
                var lp = root.InverseTransformPoint(orb.worldCenterOfMass);
                if (Mathf.Abs(lp.x) > 2f || Mathf.Abs(lp.z) > 4f || lp.y < -0.5f || lp.y > 3f) continue;
                near.Add("{\"body\":" + Json.Str(orb.transform.root.name.Replace("(Clone)", "")) + ",\"mass\":" + orb.mass.ToString("F0", ic) + ",\"com\":" + V(lp) + ",\"kinematic\":" + (orb.isKinematic ? "true" : "false") + "}");
            }
            return "{\"root\":" + Json.Str(root.name) + ",\"mass\":" + (rb != null ? rb.mass.ToString("F0", ic) : "0") + ",\"com\":" + (rb != null ? V(root.InverseTransformPoint(rb.worldCenterOfMass)) : "null") + ",\"on\":[" + string.Join(",", near) + "],\"kinematic\":" + (rb != null && rb.isKinematic ? "true" : "false") + ",\"up\":" + V(root.up) + ",\"rows\":[" + string.Join(",", rows) + "]}";
        }

        /// Test: a saved item's whole vehicle moved `dx` metres sideways (world x) at rest, out of what it stood on.
        public static string Away(uint save, float dx)
        {
            if (savedatascript.s == null || !savedatascript.s.items.TryGetValue(save, out var it) || it == null) return "{\"error\":\"no item " + save + "\"}";
            var root = it.transform.root;
            var d = new Vector3(dx, 1f, 0f);
            foreach (var rb in root.GetComponentsInChildren<Rigidbody>()) { rb.position += d; rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            root.position += d;
            Physics.SyncTransforms();
            return "{\"moved\":" + Json.Str(root.name) + "}";
        }

        /// What a wheel's suspension sees: every hit along its axis from its mount, travel + radius long (the root's own
        /// colliders marked), and whether the mount itself is inside a collider.
        private static string MountRay(WheelCollider wc, Transform root)
        {
            var from = wc.transform.TransformPoint(wc.center);
            var dir = -wc.transform.up;
            var hits = Physics.RaycastAll(from, dir, wc.suspensionDistance + wc.radius + 0.5f, ~0, QueryTriggerInteraction.Ignore);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            var sb = new StringBuilder();
            var ownRb = root.GetComponent<Rigidbody>();
            foreach (var h in hits) sb.Append(h.collider.transform.root == root ? (h.collider.attachedRigidbody != ownRb ? "OWN-OTHER-BODY(" + (h.collider.attachedRigidbody != null ? h.collider.attachedRigidbody.name : "static") + "):" : "own:") : "").Append(Physics.GetIgnoreCollision(wc, h.collider) ? "IGNORED:" : "").Append(h.collider.name).Append("@").Append(h.distance.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)).Append("(L").Append(h.collider.gameObject.layer).Append(" n").Append(Vector3.Angle(h.normal, wc.transform.up).ToString("F0", System.Globalization.CultureInfo.InvariantCulture)).Append("deg) ");
            var inside = Physics.OverlapSphere(from, 0.02f, ~0, QueryTriggerInteraction.Ignore);
            foreach (var c in inside) if (c.transform.root != root) sb.Append("INSIDE:").Append(c.name).Append(' ');
            // the same, from one radius above the mount (where a suspension cast of the wheel's whole size would start)
            var top = from + wc.transform.up * wc.radius;
            sb.Append("| from +r: ");
            var hits2 = Physics.RaycastAll(top, dir, wc.suspensionDistance + 2f * wc.radius + 0.5f, ~0, QueryTriggerInteraction.Ignore);
            System.Array.Sort(hits2, (a, b) => a.distance.CompareTo(b.distance));
            var own = root.GetComponent<Rigidbody>();
            foreach (var h in hits2) sb.Append(h.collider.transform.root == root ? (h.collider.attachedRigidbody != own ? "OWN-OTHER-BODY(" + (h.collider.attachedRigidbody != null ? h.collider.attachedRigidbody.name + (h.collider.attachedRigidbody.isKinematic ? ",kin" : "") : "static") + "):" : "own:") : h.collider.transform.root.name.Replace("(Clone)", "") + ":").Append(h.collider.name).Append("@").Append(h.distance.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)).Append(' ');
            foreach (var c in Physics.OverlapSphere(top, 0.005f, ~0, QueryTriggerInteraction.Ignore)) if (c.attachedRigidbody != root.GetComponent<Rigidbody>()) sb.Append("START-INSIDE:").Append(c.transform.root.name.Replace("(Clone)", "")).Append("/").Append(c.name).Append(' ');
            sb.Append("top y ").Append(root.InverseTransformPoint(top).y.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)).Append(' ');
            foreach (var c in Physics.OverlapSphere(top, wc.radius * 0.5f, ~0, QueryTriggerInteraction.Ignore)) if (c.transform.root != root) sb.Append("NEAR-TOP:").Append(c.transform.root.name.Replace("(Clone)", "")).Append("/").Append(c.name).Append(' ');
            return sb.ToString();
        }

        /// Test: a vehicle's WheelColliders switched off and on again (PhysX makes its wheels anew).
        public static string WcReset(uint save)
        {
            if (savedatascript.s == null || !savedatascript.s.items.TryGetValue(save, out var it) || it == null) return "{\"error\":\"no item " + save + "\"}";
            int n = 0;
            foreach (var wc in it.transform.root.GetComponentsInChildren<WheelCollider>()) { wc.enabled = false; wc.enabled = true; n++; }
            return "{\"reset\":" + n + "}";
        }

        /// Test: where a saved item is now and whether its body sleeps.
        public static string Where(uint save)
        {
            if (savedatascript.s == null || !savedatascript.s.items.TryGetValue(save, out var it) || it == null) return "{\"error\":\"no item " + save + "\"}";
            var rb = it.RB != null ? it.RB : it.GetComponent<Rigidbody>();
            var g = mainscript.GlobalFromUnityPos(it.transform.position);
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            return "{\"item\":" + Json.Str(it.name) + ",\"asleep\":" + (rb != null && rb.IsSleeping() ? "true" : "false") + ",\"kinematic\":" + (rb != null && rb.isKinematic ? "true" : "false")
                + ",\"v\":" + (rb != null ? rb.velocity.magnitude : 0f).ToString("F2", ic) + ",\"pos\":[" + g.x.ToString("F3", ic) + "," + g.y.ToString("F3", ic) + "," + g.z.ToString("F3", ic) + "]}";
        }

        /// Test: item ids whose prefab has a physics-lock container (mountStuff), with each container's kind.
        public static string Mounts()
        {
            var rows = new List<string>();
            for (int k = 0; k < itemdatabase.s.items.Length; k++)
            {
                var g = itemdatabase.s.items[k];
                if (g == null) continue;
                var ms = g.GetComponentsInChildren<mountStuff>(true);
                if (ms.Length == 0) continue;
                var kinds = new List<string>();
                foreach (var m in ms) kinds.Add(m.sType + (m.noPhysicsLock ? "(nolock)" : "") + (m.onlyManual ? "(manual)" : ""));
                rows.Add("[" + k + "," + Json.Str(g.name) + "," + Json.Str(string.Join("|", kinds)) + "]");
            }
            return "{\"physicsLock\":" + (settingsscript.s != null && settingsscript.s.S != null ? settingsscript.s.S.IPhysicsLock : -1) + ",\"items\":[" + string.Join(",", rows) + "]}";
        }

        public static string Stats(bool all)
        {
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            int seenFree = 0, freeInHold = 0, moved1 = 0, moved5 = 0, moved20 = 0, moved100 = 0, holdMoved1 = 0, stored = 0, storedLate = 0, gone = 0;
            float worst = 0, worstHold = 0;
            foreach (var r in _rows)
            {
                if (r.It == null) { gone++; continue; }
                if (!r.FrozenAtSeen) seenFree++;
                if (r.FreeFramesDuringHold > 0) freeInHold++;
                if (r.Wheel || r.Name == "Nyul" || r.Name.StartsWith("BeerGib") || r.It.GetComponent<gibscript>() != null) continue;   // a fitted wheel hangs on its suspension (frozen car: fully let down); a living rabbit walks
                if (r.Max > 0.01f) moved1++; if (r.Max > 0.05f) moved5++; if (r.Max > 0.2f) moved20++; if (r.Max > 1f) moved100++;
                if (r.HoldMax > 0.01f) holdMoved1++;
                if (r.WasStored) { stored++; if (r.StoredAt - r.Seen > 0.5f) storedLate++; }
                if (r.Max > worst) worst = r.Max; if (r.HoldMax > worstHold) worstHold = r.HoldMax;
            }
            var sb = new StringBuilder("{\"t\":").Append(_t0 < 0 ? "-1" : (Time.realtimeSinceStartup - _t0).ToString("F1", ic))
                .Append(",\"releaseAt\":").Append(_releaseAt.ToString("F2", ic)).Append(",\"items\":").Append(_rows.Count).Append(",\"gone\":").Append(gone)
                .Append(",\"seenFree\":").Append(seenFree).Append(",\"freeDuringHold\":").Append(freeInHold)
                .Append(",\"moved1cm\":").Append(moved1).Append(",\"moved5cm\":").Append(moved5).Append(",\"moved20cm\":").Append(moved20).Append(",\"moved1m\":").Append(moved100)
                .Append(",\"movedDuringHold1cm\":").Append(holdMoved1).Append(",\"worst\":").Append(worst.ToString("F3", ic)).Append(",\"worstDuringHold\":").Append(worstHold.ToString("F3", ic))
                .Append(",\"earlyUnfreezes\":").Append(EarlyUnfreezes).Append(",\"originShifts\":").Append(OriginShifts)
                .Append(",\"frames\":{\"map\":").Append(_fMap).Append(",\"firstRun\":").Append(_fFirstRun).Append(",\"player\":").Append(_fPlayer).Append(",\"hold\":").Append(_fHold).Append(",\"firstEarly\":").Append(_fFirstEarly)
                .Append(",\"tFirstRun\":").Append((_tFirstRun - _tMap).ToString("F2", ic)).Append(",\"tPlayer\":").Append((_tPlayer - _tMap).ToString("F2", ic)).Append(",\"tHold\":").Append((_tHold - _tMap).ToString("F2", ic)).Append("}").Append(",\"stored\":").Append(stored).Append(",\"storedLate\":").Append(storedLate).Append(",\"rows\":[");
            var list = new List<Row>(_rows); list.Sort((a, b) => b.Max.CompareTo(a.Max));
            bool first = true;
            foreach (var r in list)
            {
                if (r.It == null) continue;
                if (!all && r.Max <= 0.01f && r.FrozenAtSeen && r.FreeFramesDuringHold == 0 && r.Early == 0 && !(r.WasStored && r.StoredAt - r.Seen > 0.5f)) continue;
                if (!first) sb.Append(','); first = false;
                var g = mainscript.GlobalFromUnityPos(r.It.transform.position);
                sb.Append("{\"name\":").Append(Json.Str(r.Name)).Append(",\"save\":").Append(r.Save)
                  .Append(",\"seen\":").Append(r.Seen.ToString("F2", ic)).Append(",\"frozenAtSeen\":").Append(r.FrozenAtSeen ? "true" : "false")
                  .Append(",\"freeAt\":").Append(r.FreeAt.ToString("F2", ic)).Append(",\"freeDuringHold\":").Append(r.FreeDuringHold.ToString("F2", ic)).Append(",\"freeFramesDuringHold\":").Append(r.FreeFramesDuringHold)
                  .Append(",\"storedAt\":").Append(r.StoredAt.ToString("F2", ic)).Append(",\"unstoredAt\":").Append(r.UnstoredAt.ToString("F2", ic))
                  .Append(",\"max\":").Append(r.Max.ToString("F3", ic)).Append(",\"maxAt\":").Append(r.MaxAt.ToString("F2", ic))
                  .Append(",\"holdMax\":").Append(r.HoldMax.ToString("F3", ic)).Append(",\"now\":").Append(Moved(r).ToString("F3", ic)).Append(",\"topV\":").Append(r.TopV.ToString("F2", ic))
                  .Append(",\"anchor\":").Append(Json.Str(r.Anchor != null ? r.AnchorName : r.AnchorName.Length > 0 ? r.AnchorName + " (gone)" : "world"))
                  .Append(",\"early\":").Append(r.Early).Append(",\"earlyAt\":").Append(r.EarlyAt.ToString("F2", ic)).Append(",\"refrozeAt\":").Append(r.RefrozeAt.ToString("F2", ic)).Append(",\"gap0\":").Append(r.Gap0.ToString("F2", ic)).Append(",\"gapFree\":").Append(r.GapFree.ToString("F2", ic)).Append(",\"underFree\":").Append(Json.Str(r.UnderFree)).Append(",\"under0\":").Append(Json.Str(r.Under0))
                  .Append(",\"p0\":[").Append(r.P0.x.ToString("F2", ic)).Append(',').Append(r.P0.y.ToString("F2", ic)).Append(',').Append(r.P0.z.ToString("F2", ic)).Append("]")
                  .Append(",\"wheel\":").Append(r.Wheel ? "true" : "false").Append(",\"asleep\":").Append(r.It.RB != null && r.It.RB.IsSleeping() ? "true" : "false").Append(",\"parented\":").Append(r.Parented ? "true" : "false")
                  .Append(",\"pos\":[").Append(g.x.ToString("F2", ic)).Append(',').Append(g.y.ToString("F2", ic)).Append(',').Append(g.z.ToString("F2", ic)).Append("]}");
            }
            return sb.Append("]}").ToString();
        }
    }
}
