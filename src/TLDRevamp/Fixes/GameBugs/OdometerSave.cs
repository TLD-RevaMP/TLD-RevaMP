using HarmonyLib;

namespace TLDRevamp.Fixes
{
    /// A car's odometer ("kilometerszamlalo") and trip meter ("napiszamlalo") are counters of its meterscript (szamlapok,
    /// counted up by carscript as it drives). save_meterscript.Save writes the needles (mutatok) with their value and type,
    /// but each counter as an empty save_meter: no value, no type. Load matches counters by type, so a saved counter never
    /// matched and every odometer came back at 0 after loading a save (players, long known; Volkan 2026-12-06). The
    /// game's own copy of the record (save_meter(szamlap)) exists and is never called.
    ///
    /// Saved: each counter's value and type, as the needles are. Loaded: the game's type match then finds them; the dial
    /// is redrawn at once (it only moved when the car drove on), and two counters of one type each take their own value
    /// (the game's match gives every one of them the last). Saves from before the fix hold nothing to restore: those
    /// odometers start at 0 once more and keep their distance from then on. A/B: false = before 2026-12-06.
    [HarmonyPatch]
    public static class OdometerSave
    {
        public static bool Enabled = true;
        /// Counters saved with their value, and loaded back (bridge: get TLDRevamp.Fixes.OdometerSave.Saved / .Loaded).
        public static long Saved, Loaded;

        [HarmonyPatch(typeof(save_meterscript), nameof(save_meterscript.Save), new[] { typeof(meterscript), typeof(uint) })]
        [HarmonyPostfix]
        private static void AfterSave(save_meterscript __instance, meterscript _script, uint _id)
        {
            if (!Enabled || _script == null || _script.szamlapok == null || __instance.szamlapok == null) return;
            for (int j = 0; j < _script.szamlapok.Count && j < __instance.szamlapok.Length; j++)
            {
                var c = _script.szamlapok[j];
                if (c == null) continue;
                __instance.szamlapok[j] = new save_meterscript.save_meter(c) { id = _id };
                Saved++;
            }
        }

        [HarmonyPatch(typeof(save_meterscript), nameof(save_meterscript.Load), new[] { typeof(meterscript) })]
        [HarmonyPostfix]
        private static void AfterLoad(save_meterscript __instance, meterscript _script)
        {
            if (!Enabled || _script == null || _script.szamlapok == null || __instance.szamlapok == null) return;
            bool sameOrder = __instance.szamlapok.Length == _script.szamlapok.Count;
            for (int k = 0; k < _script.szamlapok.Count; k++)
            {
                var c = _script.szamlapok[k];
                if (c == null) continue;
                var s = sameOrder ? __instance.szamlapok[k] : null;
                if (s != null && s.tipus != null && s.tipus == c.tipus) c.value = s.value;   // its own record, not the last of its type
                else if (!Has(__instance, c.tipus)) continue;                                  // an old save: nothing was kept
                if (c.forgo != null) c.forgo.Upd(c.value);
                Loaded++;
            }
        }

        private static bool Has(save_meterscript saved, string tipus)
        {
            if (tipus == null) return false;
            foreach (var s in saved.szamlapok)
                if (s != null && s.tipus == tipus) return true;
            return false;
        }
    }
}
