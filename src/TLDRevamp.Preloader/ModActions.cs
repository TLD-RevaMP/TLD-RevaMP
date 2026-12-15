using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Logging;
using Mono.Cecil;
using TLDRevamp.Net;

namespace TLDRevamp.Preloader
{
    public static class ModActions
    {
        public static IEnumerable<string> TargetDLLs => Array.Empty<string>();
        public static void Patch(AssemblyDefinition assembly) { }
        public static void Initialize()
        {
            var log = Logger.CreateLogSource("RevaMP mod actions");
            // mod sync first: which set of mods this start runs (a server's for the start that joins it, else the
            // player's own); the queued actions below then apply to the player's own mods only when those are live
            try
            {
                var sets = ModSets.Startup(Paths.BepInExRootPath, m => log.LogWarning(m));
                if (sets.Replayed) log.LogInfo("an interrupted mod set switch was finished");
                if (sets.Moves > 0) log.LogInfo("mod set " + sets.From + " -> " + sets.To + " (" + sets.Moves + " files)");
                if (sets.Refused != null) log.LogWarning("mod set switch refused: " + sets.Refused);
                foreach (var f in sets.Failed) log.LogError("mod sets: " + f);
            }
            catch (Exception e) { log.LogError("mod sets: " + e.Message); }   // never stops the start
            if (ModSets.Active(Paths.BepInExRootPath) != ModSets.Mine) return;
            string dir = Path.Combine(Paths.PluginPath, "TLDRevampMods");
            try
            {
                foreach (string id in ModActivation.Ids(dir))
                    try { ModActivation.Apply(dir, id); }
                    catch (Exception e)
                    {
                        // The action's own error (which says what failed and that the files and the intent
                        // were preserved) is shown as it is. One mod's failure never stops the others and
                        // never fails the whole start.
                        log.LogError("A queued mod action could not finish; its files and intent were preserved. Check the mod browser. " + e.Message);
                    }
            }
            catch (Exception) { log.LogError("Mod actions could not be read; no files were deleted."); }
        }
    }
}
