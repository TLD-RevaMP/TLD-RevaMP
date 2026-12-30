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
    /// world's, and in a save that isn't in the background it is written after it, so it never describes a world that
    /// isn't there.
    ///
    /// Autosaves are written in the background, as in the game, one after another. Closing the game, reading a save or
    /// listing them waits up to 5 s for one that is still being written. The autosave before has been moved aside by
    /// then, so "Continue" points to it until the new one is written, and stays there if it never is (also when a
    /// session's end save, which isn't in the background, fails).
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.SafeSave.Enabled
    [HarmonyPatch]
    public static class SafeSave
    {
        public static bool Enabled = true;
        public static int Patched;
        public static long Written, Failures;
        private static Task _pending = Task.CompletedTask;
        private static Action _properties;   // a waiting save's small file, written once its world is
        private static string _continueAt;   // a background save that "Continue" moves to once it is written

        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.Save)), HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Save(IEnumerable<CodeInstruction> instructions)
        {
            var game = GameLookups.Method(typeof(pathscript), nameof(pathscript.SaveSave));
            var p = new GamePatch(nameof(SafeSave), instructions);
            p.Calls(game.MakeGenericMethod(typeof(saveproperties)), GameLookups.Method(typeof(SafeSave), nameof(SaveProperties)), 1);
            p.Calls(game.MakeGenericMethod(typeof(savedata)), GameLookups.Method(typeof(SafeSave), nameof(SaveWorld)), 1);
            p.Calls(GameLookups.Method(typeof(mainscript), nameof(mainscript.SetLastSave)), GameLookups.Method(typeof(SafeSave), nameof(SetLastSave)), 1);
            return p.Result(ref Patched);
        }

        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.ReadSave)), HarmonyPrefix]
        private static void BeforeRead() => FinishPending();

        /// An autosave that is still being written isn't in the folder yet: it would be left out of the list.
        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.ReadFiles)), HarmonyPrefix]
        private static void BeforeList() => FinishPending();

        [HarmonyPatch(typeof(menuhandler), nameof(menuhandler.FStart)), HarmonyPostfix]
        private static void Started() { Application.quitting -= FinishPending; Application.quitting += FinishPending; }

        public static void SaveProperties(string path, saveproperties data, bool inBackground)
        {
            _properties = null;
            if (!Enabled) { pathscript.SaveSave(path, data, inBackground); return; }
            Action small = () =>
            {
                try { Write(path, data, inBackground, false); }
                catch (Exception e) { Failed(path, e); }
            };
            if (inBackground) small(); else _properties = small;
        }

        public static void SaveWorld(string path, savedata data, bool inBackground)
        {
            var small = _properties; _properties = null;
            if (!Enabled) pathscript.SaveSave(path, data, inBackground);
            else
                try { Write(path, data, inBackground, true); }
                catch { KeepContinue(); throw; }
            small?.Invoke();
        }

        public static void SetLastSave(string name)
        {
            _continueAt = null;
            if (!Enabled || File.Exists(pathscript.SaveDataName(name))) { mainscript.SetLastSave(name); return; }
            KeepContinue();   // still being written in the background
            _continueAt = name;
            _pending.ContinueWith(_ => ContinueThere(), TaskScheduler.FromCurrentSynchronizationContext());
        }

        /// An autosave, the game's or the one at a session's end, moves the one before to autosave2 and only then
        /// writes: until the new one is there, and if it never is, "Continue" must not point at the gap.
        private static void KeepContinue()
        {
            if (!File.Exists(mainscript.GetLastSavePath()) && File.Exists(pathscript.SaveDataName(pathscript.autosaveName2)))
                mainscript.SetLastSave(pathscript.autosaveName2);
        }

        private static void ContinueThere()
        {
            var name = _continueAt;
            if (name == null || !_pending.IsCompleted) return;
            _continueAt = null;
            if (File.Exists(pathscript.SaveDataName(name))) mainscript.SetLastSave(name);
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
            ContinueThere();   // at the game's exit, nothing later would do it
        }
    }
}
