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
    /// Fix: a body already given up is removed on the spot when its item is taken out, so the game makes the new one.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.TakenAsStored.Enabled
    [HarmonyPatch]
    public static class TakenAsStored
    {
        public static bool Enabled = true;
        public static long Bodies;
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

        public static string Stats => "{\"enabled\":" + (Enabled ? "true" : "false") + ",\"bodies\":" + Bodies + "}";
    }
}
