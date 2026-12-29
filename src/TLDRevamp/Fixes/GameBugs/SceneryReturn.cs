using HarmonyLib;

namespace TLDRevamp.Fixes
{
    /// Rocks and trees went missing where a player turned back. Scenery of an area that is left is marked for removal
    /// (place = false) and removed a few pieces a frame. Coming back before it was all gone, the mark stayed: the rest was
    /// removed too, and the area stayed bare until the next visit.
    ///
    /// After the game's own pass (objGenScript.categoryClass.UpdGen), an area that is needed and still marked gets its
    /// marks back.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.SceneryReturn.Enabled
    [HarmonyPatch(typeof(objGenScript.categoryClass), nameof(objGenScript.categoryClass.UpdGen))]
    public static class SceneryReturn
    {
        public static bool Enabled = true;
        public static long Areas;

        [HarmonyPostfix]
        private static void Postfix(objGenScript.categoryClass __instance)
        {
            if (!Enabled) return;
            var needed = __instance.chunksNeeded;
            for (int i = 0; i < needed.Count; i++)
            {
                if (!__instance.generatedChunks.TryGetValue(needed[i], out var chunk) || !Leaving(chunk)) continue;
                foreach (var piece in chunk.objs.Values) piece.place = true;
                Areas++;
            }
        }

        /// An area is marked as a whole, so its first piece tells.
        private static bool Leaving(objGenScript.chunkClass chunk)
        {
            foreach (var piece in chunk.objs.Values) return !piece.place;
            return false;
        }
    }
}
