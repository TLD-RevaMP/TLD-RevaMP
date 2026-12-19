using UnityEngine;

namespace TLDRevamp.Diagnostics
{
    /// Bench probe for CarDepenetration (bridge `jolt <item id> <x> <y> <z>|seat|dash` | `jolt drop <m>` | `jolt result`): an item spawned at a point
    /// in the nearest car's own frame (inside its dashboard, on a seat), then the car watched for WatchS of physics steps:
    /// its top speed, its largest one-step speed change (km/h, as the game's crash damage reads it) and how far it rose.
    /// Item 294 is the player ragdoll (a corpse). The car is not driven: it lies still before the spawn.
    public static class JoltLab
    {
        public static float WatchS = 3f;
        public static string Last = "{\"state\":\"none\"}";

        public static string Command(string arg)
        {
            var a = (arg ?? "").Trim().Split(' ');
            if (a[0] == "result" || a[0].Length == 0) return Last;
            if (a[0] == "depen" && a.Length > 1)
            {   // the nearest car's own value back to a number (CarDepenetration only lowers it; the A/B's "off" side)
                var nc = Nearest();
                if (nc == null) return "{\"error\":\"no car within 30 m\"}";
                nc.RB.maxDepenetrationVelocity = float.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture);
                return "{\"car\":" + Json.Str(nc.name) + ",\"carDepen\":" + nc.RB.maxDepenetrationVelocity.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "}";
            }
            if (a[0] == "drop") return Drop(a.Length > 1 ? float.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture) : 15f);
            bool named = a.Length >= 2 && (a[1] == "seat" || a[1] == "dash" || a[1] == "com");
            if (a.Length < 2 || (!named && a.Length < 4))
                return "{\"error\":\"jolt <item id> <x> <y> <z>|seat|dash [m]|com [kin] [joint] | jolt drop <m> | jolt result\"}";
            int id = int.Parse(a[0]);
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var local = !named ? new Vector3(float.Parse(a[1], ci), float.Parse(a[2], ci), float.Parse(a[3], ci)) : Vector3.zero;
            var p = mainscript.s != null ? mainscript.s.player : null;
            if (p == null || itemdatabase.s == null) return "{\"error\":\"no world\"}";
            carscript car = null; float best = 30f;
            foreach (var c in Object.FindObjectsOfType<carscript>())
            {
                if (c == null || c.RB == null) continue;
                float d = (c.transform.position - p.transform.position).magnitude;
                if (d < best) { best = d; car = c; }
            }
            if (car == null) return "{\"error\":\"no car within 30 m\"}";
            var prefab = itemdatabase.s.items != null && id >= 0 && id < itemdatabase.s.items.Length ? itemdatabase.s.items[id] : null;
            if (prefab == null) return "{\"error\":\"no item " + id + "\"}";
            car.RB.isKinematic = false; car.RB.velocity = Vector3.zero; car.RB.angularVelocity = Vector3.zero;
            var at = car.transform.TransformPoint(local);
            if (a[1] == "seat")
            {   // the first seat's own point, the item's centre 0.3 m above it (a body sat in it, limbs through the seat and door)
                var seat = car.GetComponentInChildren<seatscript>();
                if (seat == null) return "{\"error\":\"car has no seat\"}";
                at = seat.transform.position + car.transform.up * 0.3f;
            }
            else if (a[1] == "dash")
            {   // where the driver's hand turns the key: inside the dashboard's colliders
                if (car.IgnitionHandPos == null) return "{\"error\":\"car has no ignition point\"}";
                // the key's point, then `m` (default 0.2) on along the car's forward: into the dashboard
                float m = a.Length > 2 && float.TryParse(a[2], System.Globalization.NumberStyles.Float, ci, out float mm) ? mm : 0.2f;
                at = car.IgnitionHandPos.position + car.transform.forward * m;
            }
            else if (a[1] == "com") at = car.RB.worldCenterOfMass;   // the middle of the car's body
            var go = Object.Instantiate(prefab, at, car.transform.rotation);
            savedatascript.s.InitAfterSpawn(go, savedatascript.s.GetNewKey());
            // flags after the point: kin = the item kinematic (a frozen/physlocked item, a kinematic copy: infinitely heavy to the
            // car), joint = the item fixed to the car by a joint while inside it (glued or linked: the joint and the contact fight)
            bool kin = System.Array.IndexOf(a, "kin") > 0, joint = System.Array.IndexOf(a, "joint") > 0;
            foreach (var rb in go.GetComponentsInChildren<Rigidbody>()) { rb.isKinematic = kin; rb.velocity = Vector3.zero; }
            var irb = go.GetComponent<Rigidbody>();
            if (joint && irb != null) { var fj = go.AddComponent<FixedJoint>(); fj.connectedBody = car.RB; }
            var w = new GameObject("TLDRevampJoltWatch") { hideFlags = HideFlags.HideAndDontSave }.AddComponent<Watch>();
            w.Car = car; w.Item = go; w.Name = prefab.name; w.Until = Time.time + WatchS; w.Y0 = car.RB.position.y;
            w.CarDepen = car.RB.maxDepenetrationVelocity;
            Last = "{\"state\":\"watching\"}";
            Physics.SyncTransforms();
            return "{\"overlap\":" + Overlap(go, car) + ",\"carKinematic\":" + (car.RB.isKinematic ? "true" : "false") + ",\"spawned\":" + Json.Str(prefab.name) + ",\"car\":" + Json.Str(car.name) + ",\"carDepen\":" + car.RB.maxDepenetrationVelocity.ToString("F2", ci) +
                   ",\"defaultDepen\":" + Physics.defaultMaxDepenetrationVelocity.ToString("F2", ci) + "}";
        }

        /// A real impact, for comparison: the nearest car lifted `height` m and let fall (its impact speed and the largest
        /// one-step change must not depend on CarDepenetration).
        private static string Drop(float height)
        {
            var p = mainscript.s != null ? mainscript.s.player : null;
            if (p == null) return "{\"error\":\"no world\"}";
            carscript car = null; float best = 30f;
            foreach (var c in Object.FindObjectsOfType<carscript>())
            {
                if (c == null || c.RB == null) continue;
                float d = (c.transform.position - p.transform.position).magnitude;
                if (d < best) { best = d; car = c; }
            }
            if (car == null) return "{\"error\":\"no car within 30 m\"}";
            car.RB.isKinematic = false; car.RB.velocity = Vector3.zero; car.RB.angularVelocity = Vector3.zero;
            float y0 = car.RB.position.y;
            car.RB.position += Vector3.up * height; car.transform.position = car.RB.position;
            var w = new GameObject("TLDRevampJoltWatch") { hideFlags = HideFlags.HideAndDontSave }.AddComponent<Watch>();
            w.Car = car; w.Name = "drop " + height.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " m"; w.Until = Time.time + WatchS; w.Y0 = y0 + height;
            w.CarDepen = car.RB.maxDepenetrationVelocity;
            Last = "{\"state\":\"watching\"}";
            return "{\"dropped\":" + Json.Str(car.name) + "}";
        }

        /// The car's colliders the item's own colliders are inside right after the spawn, deepest first: "name depth m".
        private static string Overlap(GameObject item, carscript car)
        {
            var hits = new System.Collections.Generic.List<(float d, string n)>();
            var carCols = car.GetComponentsInChildren<Collider>(false);
            foreach (var ic in item.GetComponentsInChildren<Collider>(false))
            {
                if (ic == null || ic.isTrigger) continue;
                foreach (var cc in carCols)
                {
                    if (cc == null || cc.isTrigger || !cc.enabled || !ic.bounds.Intersects(cc.bounds)) continue;
                    if (Physics.ComputePenetration(ic, ic.transform.position, ic.transform.rotation, cc, cc.transform.position, cc.transform.rotation, out _, out float d) && d > 0f)
                        hits.Add((d, cc.name + (cc is MeshCollider mc && !mc.convex ? " (mesh)" : "")));
                }
            }
            hits.Sort((x, y) => y.d.CompareTo(x.d));
            var sb = new System.Text.StringBuilder("[");
            for (int i = 0; i < hits.Count && i < 6; i++) { if (i > 0) sb.Append(','); sb.Append(Json.Str(hits[i].n + " " + hits[i].d.ToString("F3", System.Globalization.CultureInfo.InvariantCulture))); }
            return sb.Append(']').ToString();
        }

        private static carscript Nearest()
        {
            var p = mainscript.s != null ? mainscript.s.player : null;
            if (p == null) return null;
            carscript car = null; float best = 30f;
            foreach (var c in Object.FindObjectsOfType<carscript>())
            {
                if (c == null || c.RB == null) continue;
                float d = (c.transform.position - p.transform.position).magnitude;
                if (d < best) { best = d; car = c; }
            }
            return car;
        }

        private sealed class Watch : MonoBehaviour
        {
            public carscript Car; public GameObject Item; public string Name; public float Until, Y0, CarDepen;
            private float _top, _topStep, _rise, _last = -1f; private int _steps;
            private void FixedUpdate()
            {
                if (Car == null || Car.RB == null) { Finish(); return; }
                float v = Car.RB.velocity.magnitude * 3.6f;
                if (_last >= 0f) _topStep = Mathf.Max(_topStep, Mathf.Abs(v - _last));
                _last = v; _top = Mathf.Max(_top, v); _rise = Mathf.Max(_rise, Car.RB.position.y - Y0); _steps++;
                if (Time.time >= Until) Finish();
            }
            private void Finish()
            {
                var ci = System.Globalization.CultureInfo.InvariantCulture;
                Last = "{\"state\":\"done\",\"item\":" + Json.Str(Name) + ",\"steps\":" + _steps + ",\"topKmh\":" + _top.ToString("F1", ci) +
                       ",\"topStepKmh\":" + _topStep.ToString("F1", ci) + ",\"riseM\":" + _rise.ToString("F2", ci) + ",\"carDepen\":" + CarDepen.ToString("F2", ci) + ",\"carDepenEnd\":" + (Car != null && Car.RB != null ? Car.RB.maxDepenetrationVelocity : -1f).ToString("F2", ci) + "}";
                if (Item != null) Object.Destroy(Item);
                Destroy(gameObject);
            }
        }
    }
}
