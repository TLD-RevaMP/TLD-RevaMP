using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace TLDRevamp
{
    /// Test (bridge `motionprobe start <secs> [net]`, then `motionprobe`): what was DRAWN, frame by frame, at the end of
    /// each frame (after rendering): the camera, the item the player drags (its drawn pose and its physics pose), the
    /// player's own body and, with a network id, that object (a car: its drawn pose, the interpolator's state when it is
    /// another player's copy). `motionprobe start <secs> towed`: the object is the trailer hitched to the car the player
    /// sits in (the heaviest body joined to it), and "body in the object's frame" is that car's drawn position (the trailer against the car, as seen).
    /// Rows go back raw; tools/motionprobe.py works out the jitter. It reads only, so a joiner may run it under the host's
    /// developer policy.
    ///  Row: t, dt, physics steps since the last frame, origin shifted, cam xyz, cam fwd xyz,
    ///       item drawn xyz, item physics xyz, item in the camera's frame xyz, item interpolated (0/1),
    ///       body xyz, obj drawn xyz, obj fwd xyz, cam in the object's frame xyz, obj copy (0/1), extrapolating (0/1),
    ///       correction cm, delay ms, ahead ms, obj interpolated (0/1), body in the object's frame xyz, obj body speed,
    ///       the first remote player's drawn body in the object's frame xyz
    internal sealed class MotionProbe : MonoBehaviour
    {
        private static MotionProbe _me;
        private static readonly List<float[]> _rows = new List<float[]>(4096);
        private static float _until;
        private static uint _net;
        /// `towed` instead of a network id: the trailer hitched to the car our player sits in (single player too)
        private static bool _towed;
        private static int _steps;
        private static double _last;
        private static Vector3d _origin;
        private const int Cols = 46;

        internal static string Command(string arg)
        {
            var a = arg.Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
            if (a.Length > 0 && a[0] == "start")
            {
                float secs = a.Length > 1 ? float.Parse(a[1], CultureInfo.InvariantCulture) : 5f;
                _towed = a.Length > 2 && a[2] == "towed";
                _net = a.Length > 2 && !_towed ? uint.Parse(a[2], CultureInfo.InvariantCulture) : 0u;
                _rows.Clear(); _steps = 0; _last = Time.realtimeSinceStartupAsDouble;
                _origin = mainscript.s != null ? mainscript.s.visszarakva : default;
                _until = Time.realtimeSinceStartup + Mathf.Clamp(secs, 0.1f, 60f);
                if (_me == null)
                {
                    var go = new GameObject("TLDRevampMotionProbe") { hideFlags = HideFlags.HideAndDontSave };
                    DontDestroyOnLoad(go); _me = go.AddComponent<MotionProbe>();
                }
                _me.StopAllCoroutines(); _me.StartCoroutine(_me.Record());
                return "{\"started\":" + secs.ToString("F1", CultureInfo.InvariantCulture) + ",\"net\":" + _net + ",\"towed\":" + (_towed ? "true" : "false") + "}";
            }
            var sb = new StringBuilder(_rows.Count * Cols * 7 + 64);
            sb.Append("{\"recording\":").Append(Time.realtimeSinceStartup < _until ? "true" : "false").Append(",\"cols\":").Append(Cols).Append(",\"rows\":[");
            for (int i = 0; i < _rows.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append('[');
                var r = _rows[i];
                for (int k = 0; k < r.Length; k++) { if (k > 0) sb.Append(','); sb.Append(r[k].ToString(k == 0 ? "F4" : "F4", CultureInfo.InvariantCulture)); }
                sb.Append(']');
            }
            return sb.Append("]}").ToString();
        }

        /// Test (bridge `motiongrab [net]`): the player takes the item into its hands as its grab does (fpscontroller.Pickup):
        /// the item with that network id, else the nearest loose item within 4 m, put at arm's length in front of the camera first.
        internal static string Grab(string arg)
        {
            var pl = mainscript.s != null ? mainscript.s.player : null;
            if (pl == null) return "{\"error\":\"no player\"}";
            pickupable p = null;
            if (uint.TryParse(arg.Trim(), out uint net) && net != 0)
            {
                if (Net.Entities.ObservedEntities.TryGetValue(net, out var e) && e.Root != null) p = e.Root.GetComponent<pickupable>();
            }
            else
            {
                float best = 16f;
                foreach (var pk in FindObjectsOfType<pickupable>())
                {
                    if (pk.pickedUp || pk.RB == null || pk.RB.isKinematic || pk.GetComponentInParent<carscript>() != null) continue;
                    float d = (pk.transform.position - pl.transform.position).sqrMagnitude;
                    if (d < best) { best = d; p = pk; }
                }
            }
            if (p == null || p.RB == null) return "{\"error\":\"nothing to grab\"}";
            Transform cam = pl.Cam != null ? pl.Cam.transform : pl.Th;
            var at = cam.position + cam.forward * 1.3f - Vector3.up * 0.35f;
            p.transform.position = at; p.RB.position = at; p.RB.velocity = Vector3.zero; p.RB.angularVelocity = Vector3.zero;
            pl.Pickup(p, at);
            return "{\"grabbed\":" + Json.Str(p.name) + ",\"held\":" + (pl.pickedUp == p ? "true" : "false") + "}";
        }

        private void FixedUpdate() { _steps++; }

        private IEnumerator Record()
        {
            var eof = new WaitForEndOfFrame();
            double t0 = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartup < _until)
            {
                yield return eof;
                try { Sample(t0); } catch (System.Exception e) { Plugin.Log.LogWarning("motionprobe: " + e.Message); }
            }
        }

        private static void Sample(double t0)
        {
            var pl = mainscript.s != null ? mainscript.s.player : null;
            if (pl == null) return;
            double now = Time.realtimeSinceStartupAsDouble;
            var r = new float[Cols];
            r[0] = (float)(now - t0); r[1] = (float)(now - _last); _last = now;
            r[2] = _steps; _steps = 0;
            var o = mainscript.s.visszarakva;
            r[3] = o.x != _origin.x || o.y != _origin.y || o.z != _origin.z ? 1f : 0f; _origin = o;
            Transform cam = pl.Cam != null ? pl.Cam.transform : pl.Th;
            if (cam == null) return;
            Put(r, 4, cam.position); Put(r, 7, cam.forward);
            var held = pl.pickedUp;
            if (held != null && held.RB != null)
            {
                Put(r, 10, held.transform.position); Put(r, 13, held.RB.position);
                Put(r, 16, cam.InverseTransformPoint(held.transform.position));
                r[19] = held.RB.interpolation == RigidbodyInterpolation.Interpolate ? 1f : 0f;
            }
            else for (int k = 10; k < 20; k++) r[k] = float.NaN;
            Put(r, 20, pl.transform.position);
            for (int k = 23; k < Cols; k++) r[k] = float.NaN;
            if (_towed)
            {
                var car = pl.Bsitting && pl.seat != null ? pl.seat.GetComponentInParent<Rigidbody>() : null;
                // the heaviest body joined to the car: the trailer (not its drawbar or a door on its hinge)
                Rigidbody tr = null;
                if (car != null) foreach (var jb in Fixes.JoinedBodies.Of(car)) if (jb != null && (tr == null || jb.mass > tr.mass)) tr = jb;
                if (tr != null)
                {
                    var t = tr.transform;
                    Put(r, 23, t.position); Put(r, 26, t.forward); Put(r, 29, t.InverseTransformPoint(cam.position));
                    r[32] = 0f; r[37] = tr.interpolation == RigidbodyInterpolation.Interpolate ? 1f : 0f;
                    Put(r, 38, t.InverseTransformPoint(car.transform.position));   // the car as drawn, in the trailer's drawn frame
                    r[41] = tr.velocity.magnitude;
                }
            }
            else if (_net != 0 && Net.Entities.ObservedEntities.TryGetValue(_net, out var e) && e.Root != null)
            {
                var t = e.Root.transform;
                Put(r, 23, t.position); Put(r, 26, t.forward); Put(r, 29, t.InverseTransformPoint(cam.position));
                r[32] = e.Proxy ? 1f : 0f;
                if (e.Proxy && e.Ip != null && e.Ip.Ready)
                {
                    r[33] = e.Ip.Extrapolating ? 1f : 0f; r[34] = e.Ip.CorrCm; r[35] = e.Ip.DelayMs; r[36] = e.Ip.AheadMs;
                }
                var rb = e.Root.GetComponent<Rigidbody>();
                r[37] = rb != null && rb.interpolation == RigidbodyInterpolation.Interpolate ? 1f : 0f;
                Put(r, 38, t.InverseTransformPoint(pl.transform.position));
                r[41] = rb != null ? rb.velocity.magnitude : float.NaN;
                foreach (var kv in Net.RemotePlayers.ShownBodies()) { if (kv.Value != null) { Put(r, 42, t.InverseTransformPoint(kv.Value.position)); break; } }
            }
            r[45] = Fixes.JoinedBodies.LastScanFrame == Time.frameCount ? 1f : 0f;   // a JoinedBodies rescan ran this frame
            _rows.Add(r);
        }

        private static void Put(float[] r, int at, Vector3 v) { r[at] = v.x; r[at + 1] = v.y; r[at + 2] = v.z; }
    }
}
