using System;
using System.IO;
using HarmonyLib;

namespace TLDRevamp.WorldGen
{
    /// What is picked for a world on the new-game screen besides the game's own choices: Hardcore and starting fuel
    /// (NewGameOptions has the boxes; asked 2026-12-22, they were in Settings, where Hardcore was one switch for every
    /// world of the player).
    ///
    /// The picks are remembered for the next new game (tldrevamp-settings.txt). Starting fuel is used up when the world
    /// is made. Hardcore belongs to the world: Net.Hardcore.Own is the running world's, set as the world starts and kept
    /// next to its save (`<save>.world`, written with every save by the machine whose world it is, rotated with the
    /// autosaves like the other side files). A save from before has no such file: it follows the old switch.
    public static class WorldOptions
    {
        internal const string NewHardcoreKey = "newGameHardcore", OldHardcoreKey = "hardcore", StartingFuelKey = "startingFuel";
        public const string Suffix = ".world";

        /// Hardcore for the next new game; until it is picked there, the old switch's value.
        public static bool NewHardcore
        {
            get => RevampSettings.Int(NewHardcoreKey, RevampSettings.Int(OldHardcoreKey, 0)) != 0;
            set { RevampSettings.SetInt(NewHardcoreKey, value ? 1 : 0); RevampSettings.Save(); }
        }

        public static bool NewStartingFuel
        {
            get => Fixes.StartingFuel.On;
            set { Fixes.StartingFuel.On = value; RevampSettings.SetInt(StartingFuelKey, value ? 1 : 0); RevampSettings.Save(); }
        }

        /// This machine's own world is running (single player or the host): Hardcore can be changed for it in Settings.
        internal static bool InOwnWorld => Net.Mp.Client == null && mainscript.s != null && DataFromMenuScript.s != null && !DataFromMenuScript.s.mainmenu;

        /// The world starts (a save has been read by now, ReadSave): its Hardcore.
        [HarmonyPatch(typeof(mapSettingScript), nameof(mapSettingScript.FStart))]
        private static class WorldStart
        {
            [HarmonyPrefix]
            private static void Prefix(bool _newGame)
            {
                try
                {
                    var d = DataFromMenuScript.s;
                    if (d == null || Net.Mp.Client != null) return;   // a joiner plays by the host's
                    string save = _newGame || d.mainmenu || d.multi ? null : Net.EntityWorldLeases.WorldSaveFile;
                    bool on = d.mainmenu || d.multi ? false : save == null ? NewHardcore : Read(save + Suffix) ?? RevampSettings.Int(OldHardcoreKey, 0) != 0;
                    Net.Hardcore.SetOwn(on);
                }
                catch (Exception e) { Plugin.Log.LogError("world options: " + e); }
            }
        }

        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.Save))]
        private static class WithSave
        {
            [HarmonyPostfix]
            private static void Postfix(string _text, bool __runOriginal)
            {
                if (!__runOriginal || Net.Mp.Client != null) return;
                try { Write(pathscript.SaveDataName(pathscript.UnDuckStringBecauseItIsDuckedByDefault(_text)) + Suffix, Net.Hardcore.Own); }
                catch (Exception e) { Plugin.Log.LogWarning("world options: not saved: " + e.Message); }
            }
        }

        /// The file's Hardcore, or null when there is none (or it can't be read).
        internal static bool? Read(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                foreach (var line in File.ReadAllLines(path))
                    if (line.Trim() == "hardcore=1") return true;
                    else if (line.Trim() == "hardcore=0") return false;
            }
            catch (Exception e) { Plugin.Log.LogWarning("world options: " + Path.GetFileName(path) + " not readable: " + e.Message); }
            return null;
        }

        internal static void Write(string path, bool hardcore) => File.WriteAllText(path, "hardcore=" + (hardcore ? "1" : "0") + "\n");
    }
}
