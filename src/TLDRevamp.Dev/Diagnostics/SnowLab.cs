using UnityEngine;

namespace TLDRevamp.Diagnostics
{
    /// Bench probe for shared snowballs (Net/Entities.PlayerMade.cs): the game makes a snowball (pickup) or a snow wall (use)
    /// in fpscontroller.RayStuff from the ground looked at, only in the winter biome (napszakvaltakozas.CurrentBiome 1,
    /// ground layer 17). Bridge `snow`:
    ///   snow find [km]       the nearest winter ground around the player (global x z), searched in rings up to km (default 30)
    ///   snow pickup|use      the next RayStuff looks at the ground under the player and presses the key once
    ///   snow result          what that press made and what the player holds now
    /// The press goes through the game's own RayStuff, so the item starts exactly as a player's would.
    public static class SnowLab
    {
        private static int _armed;   // 0 none, 1 pickup, 2 use
        private static Quaternion _camRot;
        private static bool _turned, _crsr;
        public static string Last = "{\"state\":\"none\"}";

        public static string Command(string arg)
        {
            var a = (arg ?? "").Trim().Split(' ');
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var p = mainscript.s != null ? mainscript.s.player : null;
            if (a[0] == "result" || a[0].Length == 0) return Last;
            if (p == null) return "{\"error\":\"no world\"}";
            if (a[0] == "find")
            {
                var map = menuhandler.s != null ? menuhandler.s.currentMainMap : null;
                if (map == null || map.terrainGenSettings == null || map.terrainGenSettings.Count == 0) return "{\"error\":\"no terrain settings\"}";
                var g = mainscript.GlobalFromUnityPos(p.BodyRot.position);
                float km = a.Length > 1 ? float.Parse(a[1], ci) : 30f;
                for (float r = 0f; r <= km * 1000f; r += 250f)
                {
                    int n = r == 0f ? 1 : Mathf.Max(8, (int)(2f * Mathf.PI * r / 250f));
                    for (int i = 0; i < n; i++)
                    {
                        float ang = 2f * Mathf.PI * i / n;
                        var q = new Vector3d(g.x + r * Mathf.Cos(ang), g.y, g.z + r * Mathf.Sin(ang));
                        if (map.terrainGenSettings[0].GetBiomeInt(q) == 1)
                            return "{\"x\":" + q.x.ToString("F1", ci) + ",\"z\":" + q.z.ToString("F1", ci) + ",\"distM\":" + r.ToString("F0", ci) + "}";
                    }
                }
                return "{\"error\":\"no winter ground within " + km.ToString("F0", ci) + " km\"}";
            }
            if (a[0] == "pickup" || a[0] == "use")
            {
                _armed = a[0] == "pickup" ? 1 : 2;
                Last = "{\"state\":\"armed\",\"biome\":" + mainscript.s.GetCurrentBiome() + "}";
                return Last;
            }
            return "{\"error\":\"snow find [km] | snow pickup|use | snow result\"}";
        }

        [HarmonyLib.HarmonyPatch(typeof(fpscontroller), nameof(fpscontroller.RayStuff))]
        private static class Press
        {
            [HarmonyLib.HarmonyPrefix]
            private static void Pre(fpscontroller __instance)
            {
                if (_armed == 0 || __instance != (mainscript.s != null ? mainscript.s.player : null) || __instance.Cam == null || __instance.input == null) return;
                // look nearly straight down for this one call (the game reaches FrayRange, 1.85 m: a 50 degree look ran past it), then back (Post)
                var cam = __instance.Cam.transform;
                _camRot = cam.rotation; _turned = true;
                var flat = Vector3.ProjectOnPlane(cam.forward, Vector3.up);
                if (flat.sqrMagnitude < 1e-4f) flat = Vector3.forward;
                cam.rotation = Quaternion.LookRotation(flat.normalized * 0.2f + Vector3.down, Vector3.up);
                if (_armed == 1) __instance.input.pickupDown = true; else __instance.input.useDown = true;
                // RayStuff does nothing while the cursor is free (a hidden test game never locks it): locked for this call
                _crsr = mainscript.s.crsrLocked; mainscript.s.crsrLocked = true;
            }

            [HarmonyLib.HarmonyPostfix]
            private static void Post(fpscontroller __instance)
            {
                if (!_turned || __instance != (mainscript.s != null ? mainscript.s.player : null)) return;
                __instance.Cam.transform.rotation = _camRot; _turned = false; mainscript.s.crsrLocked = _crsr;
                var cam = __instance.Cam.transform;
                string looked = Physics.Raycast(cam.position, Quaternion.LookRotation(Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized * 0.2f + Vector3.down, Vector3.up) * Vector3.forward, out var hit, __instance.FrayRange, __instance.useLayer)
                    ? hit.collider.name + " layer " + hit.transform.gameObject.layer + " at " + hit.distance.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " m" : "nothing within " + __instance.FrayRange.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " m";
                var held = __instance.pickedUp != null ? __instance.pickedUp.name : "";
                Last = "{\"state\":\"done\",\"press\":" + Json.Str(_armed == 1 ? "pickup" : "use") + ",\"biome\":" + mainscript.s.GetCurrentBiome() +
                       ",\"held\":" + Json.Str(held) + ",\"looked\":" + Json.Str(looked) + "}";
                _armed = 0;
            }
        }
    }
}
