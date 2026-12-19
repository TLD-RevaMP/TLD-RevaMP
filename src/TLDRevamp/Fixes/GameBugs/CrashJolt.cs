using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// "Random death in car" (Volkan's playtest, 2026-12-18). The game's crash damage reads a car's change of speed in one
    /// frame (carscript.Update: DamageStuff(|speed - lspeed|), km/h): parts fall off, and a driver dies with blood on the
    /// car. A body pushed out of the car's colliders moves the car as hard as a wall would, with no crash: a player's
    /// kept corpse (a dynamic ragdoll) loaded into the car left a calf and a forearm inside its side and tank colliders,
    /// and the depenetration read as a 94 km/h crash while the car touched it at 1.3 m/s: the driver died getting in.
    /// Now that per-frame speed change counts at most what the car's collisions of the last WindowS could have done
    /// (CrashJoltRules: Factor × the strongest impact + MarginKmh). A real crash keeps its damage: the playtest's other
    /// death, 111.5 km/h against the road at 35.3 m/s, is unchanged. Explosions call DamageStuff themselves and are not
    /// touched (only the call in carscript.Update is). A/B: Enabled false = the game's count (before 2026-12-19).
    [HarmonyPatch]
    public static class CrashJolt
    {
        public static bool Enabled = true;
        public static float WindowS = 0.3f, Factor = 1.5f, MarginKmh = 5f;
        public static int Patched;
        /// Capped: jolts counted lower; Dangerous: those that would have been over the game's lowest fall-off speed.
        public static long Capped, Dangerous;
        public static string Last = "";

        private struct Impact { public float At, Ms; }
        private static readonly Dictionary<carscript, Impact> _impact = new Dictionary<carscript, Impact>();
        private static readonly Dictionary<carscript, float> _loggedAt = new Dictionary<carscript, float>();

        [HarmonyPatch(typeof(carscript), "OnCollisionEnter")]
        [HarmonyPostfix]
        private static void Collided(carscript __instance, Collision c)
        {
            if (__instance == null || c == null) return;
            float now = Time.time, ms = c.relativeVelocity.magnitude;
            if (_impact.TryGetValue(__instance, out var i) && now - i.At <= WindowS && i.Ms >= ms) return;
            if (_impact.Count > 256) _impact.Clear();
            _impact[__instance] = new Impact { At = now, Ms = ms };
        }

        [HarmonyPatch(typeof(carscript), "Update")]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Update(IEnumerable<CodeInstruction> instructions)
        {
            var p = new GamePatch(nameof(CrashJolt), instructions);
            p.Calls(GameLookups.Method(typeof(carscript), nameof(carscript.DamageStuff)), new System.Action<carscript, float>(SpeedChange).Method, 1);
            return p.Result(ref Patched);
        }

        /// In carscript.Update, in place of DamageStuff(|speed - lspeed|).
        private static void SpeedChange(carscript car, float v)
        {
            if (Enabled && car != null && v > MarginKmh)
            {
                float impact = _impact.TryGetValue(car, out var i) && Time.time - i.At <= WindowS ? i.Ms : 0f;
                float counted = CrashJoltRules.Counted(v, impact, Factor, MarginKmh);
                if (counted < v)
                {
                    Capped++;
                    var ms = mainscript.s;
                    if (ms != null && v * car.crashMultiplier * car.crashFallOffMultiplier > ms.crashSpeedMinFallOff * 0.2f)
                    {
                        Dangerous++;
                        float now = Time.time;
                        if (!_loggedAt.TryGetValue(car, out float at) || now - at >= 1f)
                        {
                            if (_loggedAt.Count > 64) _loggedAt.Clear();
                            _loggedAt[car] = now;
                            Last = $"{car.transform.root.name}: Δv {v:F1} km/h in one frame with no impact over {impact:F1} m/s in {WindowS:F1} s (a body pushed out of it, not a crash): counted as {counted:F1} km/h";
                            Plugin.Log.LogWarning("crash jolt: " + Last);
                        }
                    }
                    v = counted;
                }
            }
            car?.DamageStuff(v);
        }
    }
}
