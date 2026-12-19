using System.Collections.Generic;
using HarmonyLib;

namespace TLDRevamp.Net
{
    /// Items a player's own action makes outside mainscript.Spawn (SpawnShare covers that): the game instantiates the
    /// prefab and starts it as a new item (tosaveitemscript.FStart() - a new save id; a stored or streamed item starts
    /// with its key instead). These existed on that player's machine only:
    ///   a turd (fpscontroller.Shit)
    ///   a cigarette taken out of its pack, in hand or in the hand's pack (usePickedUpStuff) or a pack looked at (RayStuff)
    ///   a snowball or a snow wall made from the snow looked at (RayStuff). These start with a key (savedatascript
    ///   InitAfterSpawn -> FStart(key), the key from GetNewKey just before), not FStart(): they were never shared, so the
    ///   other players never saw a snowball (Volkan's playtest 2026-12-18, "one of the only things that haven't been
    ///   synced"). A keyed start counts only with a key handed out during the same action: a stored or streamed item
    ///   starts with its old key.
    /// A new item started during one of these is shared once the action is done (worn, picked up: finished).
    internal static partial class EntityLifetimeStreaming
    {
        internal static long PlayerMadeShared;
        private static int _playerAction;
        private static readonly List<tosaveitemscript> _playerMade = new List<tosaveitemscript>();
        private static readonly HashSet<uint> _newKeys = new HashSet<uint>();   // GetNewKey during the current action

        [HarmonyPatch]
        private static class PlayerActions
        {
            private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
            {
                yield return GameLookups.Method(typeof(fpscontroller), nameof(fpscontroller.Shit));
                yield return GameLookups.Method(typeof(fpscontroller), nameof(fpscontroller.usePickedUpStuff));
                yield return GameLookups.Method(typeof(fpscontroller), nameof(fpscontroller.RayStuff));
            }

            [HarmonyPrefix] private static void Prefix(fpscontroller __instance) { if (Entities.LifetimeInSession && mainscript.s != null && __instance == mainscript.s.player) _playerAction++; }

            [HarmonyFinalizer]
            private static void Finalizer(fpscontroller __instance)
            {
                if (!Entities.LifetimeInSession || mainscript.s == null || __instance != mainscript.s.player || _playerAction == 0) return;
                if (--_playerAction > 0) return;
                _newKeys.Clear();
                if (_playerMade.Count == 0) return;
                var made = _playerMade.ToArray(); _playerMade.Clear();
                foreach (var it in made)
                {
                    if (it == null) continue;
                    long before = Entities.LifetimeSpawnCount;
                    Entities.ShareLifetimeSpawn(it.gameObject);
                    if (Entities.LifetimeSpawnCount > before) PlayerMadeShared++;
                }
            }
        }

        [HarmonyPatch(typeof(savedatascript), nameof(savedatascript.GetNewKey))]
        private static class NewKeyInAction
        {
            [HarmonyPostfix] private static void Postfix(uint __result) { if (_playerAction > 0 && Entities.LifetimeInSession) _newKeys.Add(__result); }
        }

        [HarmonyPatch(typeof(tosaveitemscript), nameof(tosaveitemscript.FStart), new[] { typeof(uint) })]
        private static class NewKeyedItemInAction
        {
            [HarmonyPrefix] private static void Prefix(tosaveitemscript __instance, out bool __state) => __state = __instance.started;

            [HarmonyPostfix]
            private static void Postfix(tosaveitemscript __instance, uint _key, bool __state)
            {
                if (_playerAction > 0 && !__state && __instance.started && Entities.LifetimeInSession && _newKeys.Remove(_key)) _playerMade.Add(__instance);
            }
        }

        [HarmonyPatch(typeof(tosaveitemscript), nameof(tosaveitemscript.FStart), new System.Type[0])]
        private static class NewItemInAction
        {
            [HarmonyPrefix] private static void Prefix(tosaveitemscript __instance, out bool __state) => __state = __instance.started;

            [HarmonyPostfix]
            private static void Postfix(tosaveitemscript __instance, bool __state)
            {
                if (_playerAction > 0 && !__state && __instance.started && Entities.LifetimeInSession) _playerMade.Add(__instance);
            }
        }
    }
}
