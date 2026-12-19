using System.Collections.Generic;
using UnityEngine;

namespace TLDRevamp.Net
{
    /// #12, the throw that is left: hitching another player's trailer by hand threw the hitching player at 15 m/s
    /// (two-player round 2026-12-19: the player's largest one-step change 9.97 m/s, Unity's default depenetration 10).
    /// In single player the drawbar is dropped and attached in the same frame. Here the attach goes to the car's owner, so
    /// the drawbar lies loose against the player for a round trip, and then the trailer's copy slides to the owner's
    /// aligned pose (the drawbar onto the ball) through the player standing at it. Each time the player's own capsule was
    /// pushed out at 10 m/s. The death guard (HitchFallGuard) only began with the freeze message, after the drop.
    /// Now a hitch window starts at the player's own request (EntityHitches.RequestHitch), and while one is open within
    /// 6 m the local player's body leaves an overlap at HitchPlayerDepenetration (1 m/s), its own value again afterwards.
    public static partial class Entities
    {
        public static bool HitchPlayerGentle = true;
        public static float HitchPlayerDepenetration = 1f;   // m/s
        public static long HitchPlayerGentled;
        private static readonly HashSet<Ent> HitchWindows = new HashSet<Ent>();
        private static readonly List<Ent> _hitchWindowGone = new List<Ent>();
        private static float _playerDepenOwn = -1f;

        /// A hitch window on `e` until `until` (never shortened): the fall guard (HitchFallGuard), the damage-anomaly
        /// labels and the player's gentle depenetration below all read it.
        internal static void HitchWindow(Ent e, float until) { if (e == null) return; if (until > e.HitchUntil) e.HitchUntil = until; HitchWindows.Add(e); }

        /// Runner.FixedUpdate (FixedTick): the local player's depenetration while a hitch window is open near it.
        private static void HitchPlayerTick()
        {
            var pl = mainscript.s != null ? mainscript.s.player : null;
            var rb = pl != null ? pl.RB : null;
            bool near = false;
            if (HitchWindows.Count > 0)
            {
                float now = Time.time;
                foreach (var e in HitchWindows)
                {
                    if (e.Root == null || now >= e.HitchUntil) { _hitchWindowGone.Add(e); continue; }
                    if (rb != null && (e.Root.transform.position - pl.transform.position).sqrMagnitude <= 36f) near = true;
                }
                foreach (var e in _hitchWindowGone) HitchWindows.Remove(e);
                _hitchWindowGone.Clear();
            }
            if (rb == null) { _playerDepenOwn = -1f; return; }
            if (near && HitchPlayerGentle && HitchPlayerDepenetration > 0f)
            {
                if (_playerDepenOwn < 0f) { _playerDepenOwn = rb.maxDepenetrationVelocity; HitchPlayerGentled++; }
                rb.maxDepenetrationVelocity = Mathf.Min(_playerDepenOwn, HitchPlayerDepenetration);
            }
            else if (_playerDepenOwn >= 0f) { rb.maxDepenetrationVelocity = _playerDepenOwn; _playerDepenOwn = -1f; }
        }

        private static void ResetHitchPlayer()
        {
            HitchWindows.Clear();
            var rb = mainscript.s != null && mainscript.s.player != null ? mainscript.s.player.RB : null;
            if (rb != null && _playerDepenOwn >= 0f) rb.maxDepenetrationVelocity = _playerDepenOwn;
            _playerDepenOwn = -1f;
        }
    }
}
