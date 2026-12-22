using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// The game draws every physics body where its last physics step left it (mainscript.RBI() is None: nothing is
    /// interpolated) and physics runs at 50 Hz. Your own body and the car you sit in therefore move only on those steps:
    /// at 300 fps the view holds still for 5 or 6 frames, then jumps. Your eyes follow the motion smoothly, so every jump
    /// reads as a smear or a double image while you move, however high the FPS. Measured 2026-12-05 on a player's save
    /// (falling, the view checked at the end of every frame): 75 of 948 frames moved; with the two bodies interpolated
    /// 902 of 903. The player who asked for it tried it in game and kept it.
    ///
    /// On: Unity interpolates your body (on foot) and the car you sit in (drawn between their last two physics steps, up
    /// to one step behind). Only bodies that are ours: another player's car is a copy that Net.Entities already draws
    /// interpolated. The car's colliders are then up to a step ahead of where it is drawn: the game's use and pick rays run
    /// from the car's physics frame (Net.EntitySeats.SeatAim), so a radio dial is hit where it is seen.
    /// A floating-origin shift (mainscript.VisszaRakas) moves the transforms: drawn from their old pose the bodies would
    /// jump by the whole shift for a step. Their interpolation is off until the next physics step after a shift: without
    /// that, on foot the view was drawn 4.6 km away for a frame at the shift; with it, no jump seated or on foot
    /// (FrameProbe -frameprobe-smooth). A teleport needs nothing: Unity drops the history when the game moves the transform
    /// (0 frames drawn on the way, 2.6 km, seated and on foot).
    /// The item you drag (fpscontroller.pickedUp, a wheel carried at arm's length) is drawn the same way as your view
    /// whenever your view is interpolated. The game pulls it every frame towards a point in front of the camera
    /// (fpscontroller.PickedUpForceAdd, in Update: its velocity from the camera's position to the item's). With your body
    /// drawn up to a step behind and the item drawn at its last step, the item jumped against your hand at every physics
    /// step, and the pull itself, measured from two different moments, changed from frame to frame: "I move with this
    /// wheel and it jitters with my hand" (playtest 2026-12-18, host, nobody else connected). Both drawn from the same
    /// moment, the item holds still in the hand as in the original. Only an item that is ours (not another player's
    /// copy) and moved by physics (not kinematic); its own interpolation comes back when it is let go.
    /// Everything joined to the car you sit in by a physics joint (Fixes.JoinedBodies: a hitched trailer and its drawbar, a
    /// trailer behind it, a car on a tow line, a part on a hinge) is drawn the same way as the car. A trailer drawn at its
    /// last physics step behind a car drawn up to a step earlier: the gap between them changed every frame by up to one step
    /// of travel (28 cm at 50 km/h): "the trailer is jittering behind my car ... it's my trailer and I'm pulling it"
    /// (playtest 2026-12-20, host; hitching it again changed nothing). Only bodies that are ours and simulated: a trailer
    /// hitched in multiplayer is ours with the car (Net.HitchAuthority.CanJoin), a copy is left to the network code.
    /// Runtime switches (bridge `set`): TLDRevamp.Fixes.SmoothMotion.Enabled, .HeldFollowsView (A/B of the dragged item),
    /// .JoinedFollowsView (A/B of what hangs on the car)
    public static class SmoothMotion
    {
        public static bool Enabled;   // a player's choice: off as in the original until switched on (Settings > Revamp)
        public static bool HeldFollowsView = true;
        public static bool JoinedFollowsView = true;
        public static long Frames, Shifts;

        private static Rigidbody _player, _car, _held;
        private static RigidbodyInterpolation _heldWas;
        public static long HeldFrames, JoinedFrames;
        private static readonly List<Rigidbody> _joined = new List<Rigidbody>(), _wantJoined = new List<Rigidbody>();
        private static float _holdUntilFixed = -1f;

        /// The car body our player sits in, when it is ours to draw (not a copy of another player's).
        private static Rigidbody SeatBody(fpscontroller pl)
        {
            if (!pl.Bsitting || pl.seat == null) return null;
            var rb = pl.seat.GetComponentInParent<Rigidbody>();
            if (rb == null || rb.isKinematic || Net.Entities.ProxyOf(rb.transform.root) != null) return null;
            return rb;
        }

        /// The item our player drags, when it is ours to draw: moved by physics, not another player's copy.
        private static Rigidbody HeldBody(fpscontroller pl)
        {
            var p = pl.pickedUp;
            if (p == null || p == pl.inHandP) return null;
            var rb = p.RB;
            if (rb == null || rb.isKinematic || Net.Entities.ProxyOf(rb.transform.root) != null) return null;
            return rb;
        }

        /// Whether the view is drawn between physics steps: by us (wantPlayer, wantCar), or by Net.EntityPhysics (standing on
        /// another player's car, sitting in a copy: their bodies are drawn interpolated).
        private static bool ViewSmooth(fpscontroller pl, Rigidbody wantPlayer, Rigidbody wantCar)
        {
            if (wantPlayer != null || wantCar != null) return true;
            var view = pl.Bsitting && pl.seat != null ? pl.seat.GetComponentInParent<Rigidbody>() : pl.RB;
            return view != null && view.interpolation == RigidbodyInterpolation.Interpolate;
        }

        /// What our player's own body is drawn with when nothing else decides (Net.EntityPhysics' standing-on-a-car
        /// interpolation hands it back here).
        internal static RigidbodyInterpolation PlayerRest(Rigidbody rb) =>
            Enabled && rb != null && rb == _player ? RigidbodyInterpolation.Interpolate : mainscript.RBI();

        public static void Tick()
        {
            var pl = mainscript.s != null ? mainscript.s.player : null;
            Rigidbody wantPlayer = null, wantCar = null, wantHeld = null;
            if (Enabled && pl != null)
            {
                var own = pl.RB;
                if (own != null && !pl.Bsitting && !own.isKinematic) wantPlayer = own;
                wantCar = SeatBody(pl);
            }
            if (_player != null && _player != wantPlayer) Give(_player);
            if (_car != null && _car != wantCar) Give(_car);
            _wantJoined.Clear();
            if (wantCar != null && JoinedFollowsView)
                foreach (var rb in JoinedBodies.Of(wantCar))
                    if (rb != null && rb != wantCar && !rb.isKinematic && Net.Entities.ProxyOf(rb.transform.root) == null && !_wantJoined.Contains(rb)) _wantJoined.Add(rb);
            // given back, unless it became another player's copy since: the network code draws that one
            foreach (var rb in _joined) if (rb != null && !_wantJoined.Contains(rb) && Net.Entities.ProxyOf(rb.transform.root) == null) Give(rb);
            _joined.Clear(); _joined.AddRange(_wantJoined);
            if (pl != null && HeldFollowsView)
            {
                // after the bodies above are given back: a view the network code interpolates counts, ours no longer does
                wantHeld = HeldBody(pl);
                if (wantHeld != null && (wantHeld == wantPlayer || wantHeld == wantCar || _joined.Contains(wantHeld) || !ViewSmooth(pl, wantPlayer, wantCar))) wantHeld = null;
            }
            if (_held != null && _held != wantHeld) { if (_held != wantPlayer && _held != wantCar && !_joined.Contains(_held)) _held.interpolation = _heldWas; _held = null; }
            if (wantHeld != null && _held != wantHeld) { _heldWas = wantHeld.interpolation; _held = wantHeld; }
            _player = wantPlayer; _car = wantCar;
            if (_player == null && _car == null && _held == null && _joined.Count == 0) return;
            var mode = Time.fixedTime <= _holdUntilFixed ? RigidbodyInterpolation.None : RigidbodyInterpolation.Interpolate;
            if (_player != null && _player.interpolation != mode) _player.interpolation = mode;
            if (_car != null && _car.interpolation != mode) _car.interpolation = mode;
            if (_held != null) { if (_held.interpolation != mode) _held.interpolation = mode; HeldFrames++; }
            if (_joined.Count > 0) { foreach (var rb in _joined) if (rb.interpolation != mode) rb.interpolation = mode; JoinedFrames++; }
            Frames++;
        }

        /// A body we stop drawing interpolated: back to the game's own value.
        private static void Give(Rigidbody rb)
        {
            if (rb == null) return;
            if (rb.interpolation != mainscript.RBI()) rb.interpolation = mainscript.RBI();
        }

        [HarmonyPatch(typeof(mainscript), nameof(mainscript.VisszaRakas))]
        private static class AfterShift
        {
            [HarmonyPrefix] private static void Pre(mainscript __instance, out Vector3d __state) => __state = __instance.visszarakva;
            [HarmonyPostfix]
            private static void Post(mainscript __instance, Vector3d __state)
            {
                if (__instance.visszarakva.x == __state.x && __instance.visszarakva.y == __state.y && __instance.visszarakva.z == __state.z) return;
                if (_player == null && _car == null && _held == null && _joined.Count == 0) return;
                Shifts++;
                if (_player != null) _player.interpolation = RigidbodyInterpolation.None;
                if (_car != null) _car.interpolation = RigidbodyInterpolation.None;
                if (_held != null) _held.interpolation = RigidbodyInterpolation.None;
                foreach (var rb in _joined) if (rb != null) rb.interpolation = RigidbodyInterpolation.None;
                _holdUntilFixed = Time.fixedTime;   // on again after the next physics step
            }
        }

        internal static string Status() =>
            "{\"enabled\":" + (Enabled ? "true" : "false") + ",\"frames\":" + Frames + ",\"shifts\":" + Shifts +
            ",\"player\":" + (_player != null ? "\"" + _player.interpolation + "\"" : "null") +
            ",\"car\":" + (_car != null ? "\"" + _car.name + " " + _car.interpolation + "\"" : "null") +
            ",\"held\":" + (_held != null ? "\"" + _held.name + " " + _held.interpolation + "\"" : "null") + ",\"heldFrames\":" + HeldFrames +
            ",\"joined\":" + _joined.Count + ",\"joinedFrames\":" + JoinedFrames +
            ",\"joinedScans\":" + JoinedBodies.Scans + ",\"joinedBodies\":" + JoinedBodies.LastBodies +
            ",\"joinedLastWalkMs\":" + JoinedBodies.LastWalkMs.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
            ",\"joinedMaxWalkMs\":" + JoinedBodies.MaxWalkMs.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
            ",\"joinedTotalWalkMs\":" + JoinedBodies.TotalWalkMs.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "}";
    }
}
