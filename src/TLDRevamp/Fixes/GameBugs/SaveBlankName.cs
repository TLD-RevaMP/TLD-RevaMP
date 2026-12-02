using System;
using System.IO;
using HarmonyLib;

namespace TLDRevamp.Fixes
{
    /// A save deleted on the save screen empties the name box (PressedDeleteYes; Escape on a selected save too), and the
    /// Save button then saved under that empty name (its text holds only the input field's zero-width space, which the
    /// file name drops: TLDsaveData_.tlds). The next Save asked to overwrite it, a save with no name, as if it were the
    /// one just deleted (a player, 2026-11-29: "it asks if you want to overwrite the deleted save instead of trying to
    /// create a new save"). Now a blank name is replaced by a new one the way the screen opens with one (the date, and
    /// _1, _2... if taken), and a delete leaves that new name in the box. A/B: false = before 2026-11-29.
    [HarmonyPatch]
    public static class SaveBlankName
    {
        public static bool Enabled = true;
        public static long Named;

        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.PressedSave))]
        [HarmonyPrefix]
        private static void BeforeSave(newSaveScreenScript __instance) { if (Enabled && Blank(__instance)) Fill(__instance); }

        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.PressedDeleteYes))]
        [HarmonyPostfix]
        private static void AfterDelete(newSaveScreenScript __instance) { if (Enabled && Blank(__instance)) Fill(__instance); }

        private static bool Blank(newSaveScreenScript s)
        {
            if (s == null || s.TextSaveNameInput == null) return false;
            return s.TextSaveNameInput.text.Replace("​", "").Trim().Length == 0;
        }

        /// The name the screen opens with (newSaveScreenScript.Open): yy_MM_dd_HHmm, then _1, _2... while one exists.
        internal static string Fresh(Func<string, bool> exists)
        {
            string date = DateTime.Now.ToString("yy_MM_dd_HHmm"), name = date;
            for (int n = 1; exists(name) && n < 1000; n++) name = date + "_" + n;
            return name;
        }

        private static void Fill(newSaveScreenScript s)
        {
            string name = Fresh(n => File.Exists(pathscript.SaveDataName(n)));
            if (s.InputFieldSaveName != null) s.InputFieldSaveName.text = name;
            s.TextSaveNameInput.text = name;   // what the Save button reads, this frame
            Named++;
        }
    }
}
