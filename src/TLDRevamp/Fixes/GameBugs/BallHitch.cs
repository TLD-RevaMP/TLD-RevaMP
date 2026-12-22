using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// A hitched trailer comes off its car, or hangs a hand's width behind the ball, under load (playtest 2026-12-20: Car 11
    /// on the car trailer behind a Car06P, "the ball socket should hold, no matter what ... it's not rigid").
    ///
    /// The game couples a trailer through a chain of three bodies: the trailer is jointed to its drawbar (attachgripscript.J,
    /// linear locked, no projection), a separate 10 kg body, and attachablescript.Attach joints the drawbar to the car's ball.
    /// PhysX's iterative solver can't hold two "locked" joints either side of a body 130-200 times lighter than its
    /// neighbours: measured on that save (bench, 20 m/s on rough ground) the joints carried 188 kN and the chain stretched
    /// 0.28 m at the trailer and 0.10 m at the ball before projection snapped it back; with the drawbar pulled off the ball
    /// the game's Update detaches it.
    ///
    /// Here the drawbar carries no force. The joint the game just made between drawbar and car is replaced by one joint from
    /// the trailer's own body to the car, at the trailer's coupler (attachgripscript.GripPos) and the car's ball: linear
    /// locked, unbreakable, angles limited like a real ball coupling (tilt and roll; turning free), projection once it has
    /// closed up. It goes in the same field, attachablescript.J, so everything that reads or removes the hitch joint works on
    /// it unchanged: the game's Update (which keeps the drawbar on the ball and detaches when the joint is gone) and Detach,
    /// RevaMP's multiplayer (copies never keep a joint: HitchRemoveJoint; HitchRestore; transfers), telemetry, the car
    /// trailer's sway damper. While hitched the drawbar's own joint to the trailer is loosened (its motions free), so the
    /// drawbar, still moved onto the ball by the game every frame, can't pull on the trailer; Detach puts it back.
    ///
    [HarmonyPatch(typeof(attachablescript), nameof(attachablescript.Attach), new[] { typeof(Transform) })]
    public static class BallHitch
    {
        public static bool Enabled = true;
        public static float TiltLimit = 35f;              // degrees up/down at the ball (a ball coupling allows about this much)
        public static float RollLimit = 30f;              // degrees of roll between trailer and car
        public static float ProjectionDistance = 0.01f;   // m: an error beyond this is put right at once (after it has closed up)
        public static float ProjectionAngle = 3f;         // degrees, likewise for the angle limits
        public static float ArmGap = 0.05f;               // m: projection switches on once coupler and ball are this close
        public static float MassScale = 1f, ConnectedMassScale = 1f;
        public static int SolverIterations = 40;           // a hitched trailer's and its car's solver iterations while hitched (0: as they are; the game uses 20)
        public static float CorrectGap = 0.03f;           // m: past this the trailer (and what is welded to it) is put back on the ball
        public static long Corrections, RiderBodiesMoved;   // snap-backs put right, and carried bodies moved with the trailer
        public static long Made, Skipped;
        public static string Last = "";

        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(attachablescript __instance)
        {
            if (!Enabled) return;
            try { Replace(__instance); }
            catch (System.Exception e) { Diagnostics.QuietErrors.Once("BallHitch.Replace", e); }
        }

        /// The game's drawbar-to-car joint, replaced by the trailer-to-car ball joint (nothing when this isn't a trailer's
        /// drawbar on a car's ball, or when multiplayer left no joint: a copy).
        public static bool Replace(attachablescript at)
        {
            if (at == null || at.utanfuto == null || at.parentAtAttach || !at.attached || at.point == null) return false;
            var old = at.J;
            if (old == null || old.gameObject == at.utanfuto.gameObject) return false;   // a copy (no joint), or already ours
            var car = old.connectedBody;
            var tr = at.utanfuto.GetComponent<Rigidbody>();
            // the game puts a kinematic 2 kg body on an attach point that has none (not a car): leave that as the game made it
            if (car == null || tr == null || car == tr || (car.isKinematic && car.GetComponent<carscript>() == null)) { Skipped++; return false; }
            var grip = at.utanfuto.GetComponent<attachgripscript>();
            Vector3 coupler = grip != null && grip.GripPos != null ? grip.GripPos.position : at.transform.position;
            Vector3 ball = at.point.position;

            Object.DestroyImmediate(old);
            // The angle limits count from the angle the two bodies have when the joint is made: made with the trailer turned
            // to the car's heading (then put back), they count from straight behind, whatever angle it is hitched at.
            var t = tr.transform;
            Vector3 pos0 = t.position; Quaternion rot0 = t.rotation;
            Vector3 anchor = t.InverseTransformPoint(coupler);   // the coupler in the trailer's own frame
            t.rotation = car.transform.rotation;
            var j = tr.gameObject.AddComponent<ConfigurableJoint>();
            j.autoConfigureConnectedAnchor = false;
            j.axis = Vector3.right;            // X: tilt (pitch)
            j.secondaryAxis = Vector3.up;      // Y: turning (yaw) - free; Z: roll
            j.anchor = anchor;
            j.connectedBody = car;
            j.connectedAnchor = car.transform.InverseTransformPoint(ball);
            j.xMotion = j.yMotion = j.zMotion = ConfigurableJointMotion.Locked;
            j.angularXMotion = ConfigurableJointMotion.Limited;
            j.angularYMotion = ConfigurableJointMotion.Free;
            j.angularZMotion = ConfigurableJointMotion.Limited;
            j.lowAngularXLimit = new SoftJointLimit { limit = -TiltLimit };
            j.highAngularXLimit = new SoftJointLimit { limit = TiltLimit };
            j.angularZLimit = new SoftJointLimit { limit = RollLimit };
            j.breakForce = float.PositiveInfinity;
            j.breakTorque = float.PositiveInfinity;
            j.enableCollision = false;
            j.enablePreprocessing = false;
            j.massScale = MassScale;
            j.connectedMassScale = ConnectedMassScale;
            j.projectionMode = JointProjectionMode.None;   // switched on by the monitor once coupler and ball have met
            j.projectionDistance = ProjectionDistance;
            j.projectionAngle = ProjectionAngle;
            t.SetPositionAndRotation(pos0, rot0);
            at.J = j;

            var m = tr.GetComponent<Monitor>() ?? tr.gameObject.AddComponent<Monitor>();
            m.Begin(at, j, grip);
            Made++;
            Last = at.utanfuto.name + " on " + car.name + ": coupler-ball " + (coupler - ball).magnitude.ToString("F3") + " m, masses " + tr.mass.ToString("F0") + "/" + car.mass.ToString("F0");
            return true;
        }

        /// While this trailer's ball joint lives: switches projection on once coupler and ball have met, keeps the drawbar's
        /// own joint loose and its body on the ball (and puts the joint back when the hitch ends, whoever ends it), and keeps
        /// the gap and force for tests.
        public sealed class Monitor : MonoBehaviour
        {
            private attachablescript _at;
            private ConfigurableJoint _j;
            private ConfigurableJoint _gripJ;
            private Rigidbody _rb, _drb, _car;
            private Quaternion _drawbarRel;
            private int _trIt, _trVel, _carIt, _carVel;
            private ConfigurableJointMotion _gx, _gy, _gz;
            private bool _loosened;
            public float MaxGap, MaxDrawnGap, MaxForce, MaxTorque, Gap, LastShift;
            public int Steps, LastRiders;
            public long RidersMoved;
            public string LastRider = "";

            public void Begin(attachablescript at, ConfigurableJoint j, attachgripscript grip)
            {
                Restore();
                _at = at; _j = j; MaxGap = MaxDrawnGap = MaxForce = MaxTorque = 0f; Steps = 0;
                LastRiders = 0; RidersMoved = 0; LastShift = 0f; LastRider = "";
                _gripJ = grip != null ? grip.J as ConfigurableJoint : null;
                if (_gripJ != null)
                {
                    _gx = _gripJ.xMotion; _gy = _gripJ.yMotion; _gz = _gripJ.zMotion;
                    _gripJ.xMotion = _gripJ.yMotion = _gripJ.zMotion = ConfigurableJointMotion.Free;
                    _loosened = true;
                }
                // the drawbar body: kept on the ball every physics step (the game moves only its transform, once a frame,
                // and the body drifted off between frames, up to a metre at speed)
                _rb = GetComponent<Rigidbody>();
                _drb = grip != null && grip.Grip != null ? grip.Grip.GetComponent<Rigidbody>() : null;
                if (_drb != null && _rb != null) _drawbarRel = Quaternion.Inverse(_rb.rotation) * _drb.rotation;
                _car = j.connectedBody;
                if (SolverIterations > 0 && _rb != null && _car != null)
                {
                    _trIt = _rb.solverIterations; _trVel = _rb.solverVelocityIterations; _carIt = _car.solverIterations; _carVel = _car.solverVelocityIterations;
                    _rb.solverIterations = Mathf.Max(_rb.solverIterations, SolverIterations); _rb.solverVelocityIterations = Mathf.Max(_rb.solverVelocityIterations, SolverIterations);
                    _car.solverIterations = Mathf.Max(_car.solverIterations, SolverIterations); _car.solverVelocityIterations = Mathf.Max(_car.solverVelocityIterations, SolverIterations);
                }
                else _car = null;
                enabled = true;
                StopAllCoroutines();
                StartCoroutine(AfterSteps());
            }

            // Right after each physics step (so the frame drawn next shows the result): the drawbar put on the ball, a stretch
            // put right, the gap and forces kept.
            private System.Collections.IEnumerator AfterSteps()
            {
                var wait = new WaitForFixedUpdate();
                while (true)
                {
                    yield return wait;
                    if (!AfterStep()) yield break;
                }
            }

            private bool AfterStep()
            {
                if (_j == null || _at == null || _at.J != _j || !_at.attached) { Restore(); enabled = false; return false; }
                var car = _j.connectedBody;
                if (car == null) return true;
                // the physics poses: a driven car's transform is interpolated (Smooth motion) and lags its body at speed
                var own = _rb != null ? _rb : (_rb = GetComponent<Rigidbody>());
                Gap = (own.position + own.rotation * Vector3.Scale(_j.anchor, transform.lossyScale) - (car.position + car.rotation * Vector3.Scale(_j.connectedAnchor, car.transform.lossyScale))).magnitude;
                if (_drb != null && !_drb.isKinematic)
                {
                    Vector3 ball = car.position + car.rotation * Vector3.Scale(_j.connectedAnchor, car.transform.lossyScale);
                    _drb.position = ball; _drb.rotation = own.rotation * _drawbarRel;
                    _drb.velocity = car.GetPointVelocity(ball); _drb.angularVelocity = own.angularVelocity;
                }
                bool corrected = Gap > CorrectGap && _j.projectionMode != JointProjectionMode.None;
                if (corrected) Correct(own, car);
                float drawn = corrected ? 0.005f : Gap;
                if (drawn > MaxDrawnGap && _j.projectionMode != JointProjectionMode.None) MaxDrawnGap = drawn;
                if (_j.projectionMode == JointProjectionMode.None && Gap <= ArmGap) _j.projectionMode = JointProjectionMode.PositionAndRotation;
                Steps++;
                if (Gap > MaxGap && _j.projectionMode != JointProjectionMode.None) MaxGap = Gap;
                float f = _j.currentForce.magnitude, tq = _j.currentTorque.magnitude;
                if (f > MaxForce) MaxForce = f;
                if (tq > MaxTorque) MaxTorque = tq;
                return true;
            }

            /// A violent moment (a crash, a hard landing) can stretch the joint past what the solver closes in a step (the
            /// joint's own projection doesn't act on this joint group): the trailer, every body welded to it and every
            /// body carried on its deck (a loaded car and its attached parts), moved back together so the coupler is on
            /// the ball and nothing on the deck is left behind, and their speed away from the ball taken out.
            private void Correct(Rigidbody own, Rigidbody car)
            {
                Vector3 ball = car.position + car.rotation * Vector3.Scale(_j.connectedAnchor, car.transform.lossyScale);
                Vector3 coupler = own.position + own.rotation * Vector3.Scale(_j.anchor, transform.lossyScale);
                Vector3 err = ball - coupler; float d = err.magnitude;
                if (d < 1e-4f) return;
                Vector3 shift = err * (1f - 0.005f / d);
                Vector3 dir = err / d;
                float away = Vector3.Dot(own.GetPointVelocity(coupler) - car.GetPointVelocity(ball), -dir);   // > 0: opening
                _group.Clear(); _seen.Clear(); _group.Add(own); _seen.Add(own);
                foreach (var fj in FindObjectsOfType<FixedJoint>())
                {
                    if (fj == null) continue;
                    var b = fj.GetComponent<Rigidbody>();
                    if (fj.connectedBody == own && b != null && !b.isKinematic && _seen.Add(b)) _group.Add(b);
                }
                _riderNames.Clear();
                BallHitchRiders.Gather(own, car, _group, _seen, _riderNames, out int riders);
                foreach (var b in _group)
                {
                    b.position += shift; b.transform.position = b.position;
                    if (away > 0f) b.velocity += dir * away;
                }
                LastRiders = riders;
                LastShift = shift.magnitude;
                if (riders > 0)
                {
                    RidersMoved += riders;
                    RiderBodiesMoved += riders;
                    LastRider = FormatRiders(_riderNames);
                }
                Corrections++;
            }

            private static string FormatRiders(System.Collections.Generic.List<string> names)
            {
                if (names == null || names.Count == 0) return "";
                int n = Mathf.Min(names.Count, 6);
                string s = string.Join(",", names.GetRange(0, n));
                return names.Count > n ? s + ",+" + (names.Count - n) : s;
            }

            private readonly System.Collections.Generic.List<Rigidbody> _group = new System.Collections.Generic.List<Rigidbody>();
            private readonly System.Collections.Generic.HashSet<Rigidbody> _seen = new System.Collections.Generic.HashSet<Rigidbody>();
            private readonly System.Collections.Generic.List<string> _riderNames = new System.Collections.Generic.List<string>();

            private void Restore()
            {
                if (_loosened && _gripJ != null) { _gripJ.xMotion = _gx; _gripJ.yMotion = _gy; _gripJ.zMotion = _gz; }
                _loosened = false;
                if (_car != null && _rb != null)
                {
                    _rb.solverIterations = _trIt; _rb.solverVelocityIterations = _trVel; _car.solverIterations = _carIt; _car.solverVelocityIterations = _carVel;
                }
                _car = null; _drb = null;
            }

            private void OnDestroy() => Restore();
        }

        /// The nearest hitched trailer's ball joint, for tests: gap now and the maxima since it was made.
        public static string Stats()
        {
            var pl = mainscript.s != null && mainscript.s.player != null ? mainscript.s.player.transform.position : Vector3.zero;
            Monitor best = null; float bd = float.MaxValue;
            foreach (var m in Object.FindObjectsOfType<Monitor>())
            {
                float d = (m.transform.position - pl).sqrMagnitude;
                if (d < bd) { bd = d; best = m; }
            }
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            return "{\"made\":" + Made + ",\"skipped\":" + Skipped + ",\"corrections\":" + Corrections + ",\"ridersMoved\":" + RiderBodiesMoved + ",\"last\":" + Json.Str(Last) +
                   (best == null ? "" : ",\"trailer\":" + Json.Str(best.name) + ",\"active\":" + (best.enabled ? "true" : "false") + ",\"gap\":" + best.Gap.ToString("F4", ic) +
                    ",\"maxGap\":" + best.MaxGap.ToString("F4", ic) + ",\"maxDrawnGap\":" + best.MaxDrawnGap.ToString("F4", ic) + ",\"maxForce\":" + best.MaxForce.ToString("F0", ic) + ",\"maxTorque\":" + best.MaxTorque.ToString("F0", ic) + ",\"steps\":" + best.Steps +
                    ",\"riders\":" + best.LastRiders + ",\"trailerRidersMoved\":" + best.RidersMoved + ",\"lastRider\":" + Json.Str(best.LastRider) + ",\"lastShift\":" + best.LastShift.ToString("F4", ic)) + "}";
        }
    }
}
