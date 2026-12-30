using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// The game unfreezes our player on the world's first frame (fpscontroller.Update, once the map's firstRun is set),
    /// before its terrain tiles exist: terrainGenScript makes them a few at a time over the next seconds (on a thread, one
    /// placed every other frame). A player saved standing then fell through where the ground was about to be — the DevTest
    /// gas station (2026-11-10): ~600 m down, at times ("the gas station ground doesn't load"). Joining has its own hold
    /// (Net.JoinLoading); this is loading a world here, solo or to host.
    ///
    /// After a world loads, our player stays frozen until something solid is under the feet (a ray down, GroundM), at most
    /// HoldMaxS. Once the world around is complete no more ground is coming (LoadFreeze asks WorldComplete): a player
    /// saved in the air is let go, one saved under the ground (a save made with another landscape) is put on the surface.
    /// They hung there for HoldMaxS before, and the second one then fell out of the world.
    [HarmonyPatch(typeof(fpscontroller), "Update")]
    public static class LoadGroundHold
    {
        public static float GroundM = 3f, HoldMaxS = 60f;
        public static long Holds, Released, TimedOut;
        private static mapSettingScript _map;
        private static float _since, _limitFrom;
        private static bool _done = true, _holding;
        private static readonly RaycastHit[] _hits = new RaycastHit[16];

        [HarmonyPostfix]
        private static void Postfix(fpscontroller __instance)
        {
            var map = menuhandler.s != null ? menuhandler.s.currentMainMap : null;
            if (map != _map) { _map = map; _done = false; _holding = false; _since = _limitFrom = Time.realtimeSinceStartup; }
            if (_done || map == null || !map.firstRun) return;   // before firstRun the game holds the player itself
            var pl = mainscript.s != null ? mainscript.s.player : null;
            if (pl == null || __instance != pl || pl.RB == null || pl.Bsitting || Net.JoinLoading.Showing || Net.Mp.Client != null)
            {
                End();
                return;
            }
            if (Ground(pl)) { if (_holding) Released++; End(); return; }
            // the loading picture has its own limit (LoadWait): this one counts from when it is gone
            if (LoadScreen.Showing) _limitFrom = Time.realtimeSinceStartup;
            if (Time.realtimeSinceStartup - _limitFrom > HoldMaxS)
            {
                TimedOut++;
                Plugin.Log.LogWarning($"load ground hold: still nothing under the player after {HoldMaxS:F0} s at {mainscript.GlobalFromUnityPos(pl.transform.position)}: let go");
                End();
                return;
            }
            if (!_holding)
            {
                _holding = true; Holds++;
                Plugin.Log.LogInfo($"load ground hold: nothing under the player yet at {mainscript.GlobalFromUnityPos(pl.transform.position)}: held until the ground is there");
            }
            pl.RB.isKinematic = true;
        }

        private static void End()
        {
            if (_holding) Plugin.Log.LogInfo($"load ground hold: let go after {Time.realtimeSinceStartup - _since:F1} s");
            _done = true; _holding = false;
        }

        public static long LetGoInAir, Lifted;
        private static readonly RaycastHit[] _far = new RaycastHit[64];
        private static int _groundMask = -1;

        /// The world and the save's things around the player are all there and nothing is near under the feet: false when
        /// there is no surface at all here (keep waiting).
        internal static bool WorldComplete(fpscontroller pl)
        {
            if (_groundMask < 0) _groundMask = LayerMask.GetMask(Net.EntityGround.GroundLayers.Split(','));
            var p = pl.transform.position; var root = pl.transform.root;
            int n = Physics.RaycastNonAlloc(p + Vector3.up * 0.5f, Vector3.down, _far, 2000f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = _far[i].collider;
                if (c == null || c.transform.root == root || (c.attachedRigidbody != null && (_groundMask & (1 << c.gameObject.layer)) == 0)) continue;
                LetGoInAir++; End(); return true;
            }
            if (!Physics.Raycast(new Vector3(p.x, p.y + 1000f, p.z), Vector3.down, out var top, 1000f, _groundMask, QueryTriggerInteraction.Ignore)) return false;
            float bottom = p.y;
            foreach (var c in pl.GetComponentsInChildren<Collider>()) if (c.enabled && !c.isTrigger) bottom = Mathf.Min(bottom, c.bounds.min.y);
            var to = new Vector3(p.x, top.point.y + 0.3f + (p.y - bottom), p.z);
            pl.RB.position = to; pl.transform.position = to; Lifted++;
            Plugin.Log.LogWarning($"load ground hold: the player was saved {top.point.y - p.y:F0} m under the ground, put on the surface at {mainscript.GlobalFromUnityPos(to)}");
            End();
            return true;
        }

        private static bool Ground(fpscontroller pl)
        {
            var root = pl.transform.root;
            int n = Physics.RaycastNonAlloc(pl.transform.position + Vector3.up * 0.5f, Vector3.down, _hits, GroundM + 0.5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (_hits[i].collider != null && _hits[i].collider.transform.root != root) return true;
            return false;
        }

        public static string Stats => "{\"holds\":" + Holds + ",\"released\":" + Released + ",\"timedOut\":" + TimedOut + ",\"inAir\":" + LetGoInAir + ",\"lifted\":" + Lifted + ",\"holding\":" + (_holding ? "true" : "false") + "}";
    }
}
