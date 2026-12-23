using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// Items from the inventory that could not be used after a load (issue #58): the revolver was "in the hand", invisible,
    /// the slot didn't change, and it never left the hand again.
    ///
    /// A container (a car's cabin or trunk, a basket: mountStuff.Store) takes the body of what it stores: Destroy, which
    /// Unity carries out at the end of the frame. What is taken out gets a new one if it has none (pickupable.UnPhysicsLock).
    /// Taken out in the very frame it was stored, the old body is still there, no new one is made, and at the frame's end
    /// the item has none for good. fpscontroller then stops half-way through every switch to or from it (inHandP.RB).
    ///
    /// In the game a container looks at the frame's end, so the two never met. RevaMP lets the containers look at once for
    /// what it places (SpreadContainers), and places everything queued just before the player's things load (SeatedLoad):
    /// saved in or beside a car, the cabin or trunk stored the player's own inventory, and the load took it out again in the
    /// same frame.
    ///
    /// Fix: a body already given up is removed on the spot when its item is taken out, so the game makes the new one. An item
    /// of the inventory that has none all the same gets one when the player switches to it or away from it.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.TakenAsStored.Enabled
    [HarmonyPatch]
    public static class TakenAsStored
    {
        public static bool Enabled = true;
        public static long Bodies, Given;
        // the bodies given up this frame (few: what containers store in one frame)
        private static readonly System.Collections.Generic.HashSet<int> _givenUp = new System.Collections.Generic.HashSet<int>();
        private static int _frame = -1;

        [HarmonyPatch(typeof(mainscript), nameof(mainscript.RemoveRB), new[] { typeof(Rigidbody) }), HarmonyPrefix]
        private static void GivenUp(Rigidbody _rb)
        {
            if (_rb == null) return;
            if (_frame != Time.frameCount) { _frame = Time.frameCount; _givenUp.Clear(); }
            _givenUp.Add(_rb.GetInstanceID());
        }

        [HarmonyPatch(typeof(pickupable), nameof(pickupable.UnPhysicsLock)), HarmonyPrefix]
        private static void TakenOut(pickupable __instance)
        {
            if (!Enabled || _frame != Time.frameCount || _givenUp.Count == 0) return;
            var rb = __instance.RB != null ? __instance.RB : __instance.GetComponent<Rigidbody>();
            if (rb == null || !_givenUp.Remove(rb.GetInstanceID())) return;
            Object.DestroyImmediate(rb);
            __instance.RB = null;
            Bodies++;
        }

        // a chain of bodies (the siphon hose, a dead body): each link gives its joint and its body up, and takes a new one only
        // where the old one is gone (jointHelpScript.Freeze / UnFreezeStart)
        [HarmonyPatch(typeof(jointHelpScript), nameof(jointHelpScript.Freeze)), HarmonyPrefix]
        private static void LinkGivenUp(jointHelpScript __instance, bool ___freezed)
        {
            if (___freezed) return;
            if (_frame != Time.frameCount) { _frame = Time.frameCount; _givenUp.Clear(); }
            _givenUp.Add(__instance.GetInstanceID());
        }

        [HarmonyPatch(typeof(jointHelpScript), nameof(jointHelpScript.UnFreezeStart)), HarmonyPrefix]
        private static void LinkTakenOut(jointHelpScript __instance, bool ___freezed, CharacterJoint ___joint, ConfigurableJoint ___joint2, ref Rigidbody ___RB)
        {
            if (!Enabled || !___freezed || _frame != Time.frameCount || !_givenUp.Remove(__instance.GetInstanceID())) return;
            if (___joint != null) Object.DestroyImmediate(___joint);     // Unity keeps a body its joint needs
            if (___joint2 != null) Object.DestroyImmediate(___joint2);
            if (___RB == null) return;
            Object.DestroyImmediate(___RB);
            ___RB = null;
            Bodies++;
        }

        /// Whatever took it: an item of the inventory without a body gets one before the switch touches it, as the game gives
        /// one to anything without (pickupable.UnPhysicsLock), set up as in the hand (pickupable.Pickup).
        [HarmonyPatch(typeof(fpscontroller), nameof(fpscontroller.InvStore)), HarmonyPrefix]
        private static void Storing(fpscontroller __instance, int i) => BodyFor(__instance, i);

        [HarmonyPatch(typeof(fpscontroller), nameof(fpscontroller.InvUnStore)), HarmonyPrefix]
        private static void Unstoring(fpscontroller __instance, int i) => BodyFor(__instance, i);

        private static void BodyFor(fpscontroller pl, int i)
        {
            if (!Enabled || pl.inventory == null || i < 0 || i >= pl.inventory.Count) return;
            var p = pl.inventory[i];
            if (p == null || p.RB != null) return;
            p.RB = p.GetComponent<Rigidbody>();
            if (p.RB != null) return;
            p.RB = mainscript.AddRB(p.gameObject);
            p.RB.mass = 1f;
            p.RB.useGravity = false;
            Given++;
            Plugin.Log.LogWarning("inventory: " + p.name + " had no body, given one");
        }

        public static string Stats => "{\"enabled\":" + (Enabled ? "true" : "false") + ",\"bodies\":" + Bodies + ",\"given\":" + Given + "}";
    }
}
