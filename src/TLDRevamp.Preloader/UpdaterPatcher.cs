using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Logging;
using Mono.Cecil;
using TLDRevamp.Updater;

namespace TLDRevamp.Preloader
{
    /// The updater's start-up half (docs/plans/AUTO-UPDATE-PLAN.md): before any RevaMP plugin DLL loads, finish an
    /// interrupted swap, end or count a new version's trial (the previous version back after two starts that never
    /// reached the main menu), and put a release the player chose to install in place. Without BepInEx/revamp-update/
    /// (the plugin makes it only when updates are switched on) it does nothing. Network: none, the plugin downloads.
    public static class UpdaterPatcher
    {
        public static IEnumerable<string> TargetDLLs => Array.Empty<string>();
        public static void Patch(AssemblyDefinition assembly) { }

        public static void Initialize()
        {
            try
            {
                if (!Directory.Exists(UpdateSwap.Dir(Paths.GameRootPath))) return;
                var log = Logger.CreateLogSource("RevaMP updater");
                var keys = UpdateKeys.Trusted();
                if (UpdateKeys.HasTestKey) log.LogWarning("this preloader trusts a TEST key (a test build, never a release)");
                var r = UpdateSwap.Startup(Paths.GameRootPath, keys, typeof(UpdaterPatcher).Assembly.Location, m => log.LogWarning(m));
                if (r.Replayed) log.LogInfo("an interrupted update was finished");
                if (r.TrialPassed) log.LogInfo("RevaMP " + r.TrialVersion + " reached the main menu: its trial is over");
                else if (r.RolledBack) log.LogWarning("RevaMP " + r.TrialVersion + " never reached the main menu: the previous version is back, " + r.TrialVersion + " is skipped");
                else if (r.TrialVersion != null && !r.Applied) log.LogInfo("RevaMP " + r.TrialVersion + " on trial, start " + r.TrialAttempt + " of " + UpdateSwap.TrialStarts);
                if (r.Applied) log.LogInfo("RevaMP " + r.Version + " put in place (trial start 1 of " + UpdateSwap.TrialStarts + ")");
                if (r.Refused != null) log.LogWarning("a staged update was refused and set aside: " + r.Refused);
                if (r.WentBack) log.LogInfo("went back to RevaMP " + (r.BackTo.Length > 0 ? r.BackTo : "(previous)") + "; " + r.Version + " is skipped");
                if (r.GoBackRefused != null) log.LogWarning("going back was refused: " + r.GoBackRefused);
                foreach (var f in r.Failed) log.LogError("updater: " + f);
            }
            catch (Exception e)
            {
                // the updater never stops the game from starting
                try { Logger.CreateLogSource("RevaMP updater").LogError(e.ToString()); } catch (Exception) { }
            }
        }
    }
}
