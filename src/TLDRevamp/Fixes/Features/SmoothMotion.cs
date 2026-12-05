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
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.SmoothMotion.Enabled
    public static class SmoothMotion
    {
        public static bool Enabled = true;
        public static long Frames, Shifts;

        private static Rigidbody _player, _car;
        private static float _holdUntilFixed = -1f;

        /// The car body our player sits in, when it is ours to draw (not a copy of another player's).
        private static Rigidbody SeatBody(fpscontroller pl)
        {
            if (!pl.Bsitting || pl.seat == null) return null;
            var rb = pl.seat.GetComponentInParent<Rigidbody>();
            if (rb == null || rb.isKinematic || Net.Entities.ProxyOf(rb.transform.root) != null) return null;
            return rb;
        }

        /// What our player's own body is drawn with when nothing else decides (Net.EntityPhysics' standing-on-a-car
        /// interpolation hands it back here).
        internal static RigidbodyInterpolation PlayerRest(Rigidbody rb) =>
            Enabled && rb != null && rb == _player ? RigidbodyInterpolation.Interpolate : mainscript.RBI();

        public static void Tick()
        {
            var pl = mainscript.s != null ? mainscript.s.player : null;
            Rigidbody wantPlayer = null, wantCar = null;
            if (Enabled && pl != null)
            {
                var own = pl.RB;
                if (own != null && !pl.Bsitting && !own.isKinematic) wantPlayer = own;
                wantCar = SeatBody(pl);
            }
            if (_player != null && _player != wantPlayer) Give(_player);
            if (_car != null && _car != wantCar) Give(_car);
            _player = wantPlayer; _car = wantCar;
            if (_player == null && _car == null) return;
            var mode = Time.fixedTime <= _holdUntilFixed ? RigidbodyInterpolation.None : RigidbodyInterpolation.Interpolate;
            if (_player != null && _player.interpolation != mode) _player.interpolation = mode;
            if (_car != null && _car.interpolation != mode) _car.interpolation = mode;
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
                if (_player == null && _car == null) return;
                Shifts++;
                if (_player != null) _player.interpolation = RigidbodyInterpolation.None;
                if (_car != null) _car.interpolation = RigidbodyInterpolation.None;
                _holdUntilFixed = Time.fixedTime;   // on again after the next physics step
            }
        }

        internal static string Status() =>
            "{\"enabled\":" + (Enabled ? "true" : "false") + ",\"frames\":" + Frames + ",\"shifts\":" + Shifts +
            ",\"player\":" + (_player != null ? "\"" + _player.interpolation + "\"" : "null") +
            ",\"car\":" + (_car != null ? "\"" + _car.name + " " + _car.interpolation + "\"" : "null") + "}";
    }
}
