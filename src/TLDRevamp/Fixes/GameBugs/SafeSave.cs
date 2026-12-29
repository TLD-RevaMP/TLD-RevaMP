using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Formatters.Binary;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// A save that was interrupted destroyed the one before it. pathscript.SaveBinary opens the save with FileMode.Create:
    /// the old save is emptied first, then the new one is written, and an error on the way is only a line in the log. A
    /// crash, a power cut or a full disk in between left a cut-off file, which loads as nothing (back to the main menu),
    /// and the save screen said "saved" all the same.
    ///
    /// Here the two files newSaveScreenScript.Save writes go through SafeSaveFile: a new file first, then the swap. The
    /// format is the game's own (binary, or text with its savejson setting). When the world can't be written, Save stops
    /// with the error: no "saved" sign, the last-played save stays the one that is really there, and the mod's files next
    /// to it (leases, players, tuning) stay with it. The small file with the save list's date and distance never stops the
    /// world's.
    ///
    /// Autosaves are written in the background, as in the game, one after another. Closing the game, or reading a save,
    /// waits up to 5 s for one that is still being written.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.SafeSave.Enabled
    [HarmonyPatch]
    public static class SafeSave
    {
        public static bool Enabled = true;
        public static int Patched;
        public static long Written, Failures;
        private static Task _pending = Task.CompletedTask;

        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.Save)), HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Save(IEnumerable<CodeInstruction> instructions)
        {
            var game = GameLookups.Method(typeof(pathscript), nameof(pathscript.SaveSave));
            var p = new GamePatch(nameof(SafeSave), instructions);
            p.Calls(game.MakeGenericMethod(typeof(saveproperties)), GameLookups.Method(typeof(SafeSave), nameof(SaveProperties)), 1);
            p.Calls(game.MakeGenericMethod(typeof(savedata)), GameLookups.Method(typeof(SafeSave), nameof(SaveWorld)), 1);
            return p.Result(ref Patched);
        }

        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.ReadSave)), HarmonyPrefix]
        private static void BeforeRead() => FinishPending();

        [HarmonyPatch(typeof(menuhandler), nameof(menuhandler.FStart)), HarmonyPostfix]
        private static void Started() { Application.quitting -= FinishPending; Application.quitting += FinishPending; }

        public static void SaveProperties(string path, saveproperties data, bool inBackground)
        {
            if (!Enabled) { pathscript.SaveSave(path, data, inBackground); return; }
            try { Write(path, data, inBackground, false); }
            catch (Exception e) { Failed(path, e); }
        }

        public static void SaveWorld(string path, savedata data, bool inBackground)
        {
            if (!Enabled) { pathscript.SaveSave(path, data, inBackground); return; }
            Write(path, data, inBackground, true);
        }

        private static void Write(string path, object data, bool inBackground, bool world)
        {
            path = pathscript.UnDuckStringBecauseItIsDuckedByDefault(path);
            Action<Stream> write;
            if (kaposztaleves.s.settings.savejson)
            {
                byte[] text = new UTF8Encoding(false).GetBytes(JsonUtility.ToJson(data, true));   // main thread only
                write = stream => stream.Write(text, 0, text.Length);
            }
            else write = stream => new BinaryFormatter().Serialize(stream, data);

            if (inBackground)
            {
                _pending = _pending.ContinueWith(_ =>
                {
                    try { SafeSaveFile.Write(path, write); Interlocked.Increment(ref Written); }
                    catch (Exception e) { Failed(path, e); }
                }, TaskScheduler.Default);
                if (world) TelemetryHooks.SavingIn(_pending);
                return;
            }
            FinishPending();   // an older autosave of the same name must not land on top of this one
            try { SafeSaveFile.Write(path, write); Interlocked.Increment(ref Written); }
            catch (Exception e) when (world) { Failed(path, e); throw; }
        }

        private static void Failed(string path, Exception e)
        {
            Interlocked.Increment(ref Failures);
            Plugin.Log.LogError("save failed, the one before it is untouched: " + Path.GetFileName(path) + ": " + e.Message);
        }

        private static void FinishPending()
        {
            try { if (!_pending.Wait(5000)) Plugin.Log.LogWarning("a save is still being written after 5 s"); }
            catch (AggregateException e) { Diagnostics.QuietErrors.Once("SafeSave.Pending", e); }
        }
    }
}
