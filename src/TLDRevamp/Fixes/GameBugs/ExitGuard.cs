using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// "Clicking the Exit button causes the game to become unresponsive" (issue #59, at times, Windows): the game had been
    /// told to quit and never went; its full-screen window stayed on top of everything, Task Manager included. The game
    /// saves nothing while it quits (what was not saved before the button is gone either way), so a process that is still
    /// there a while later has nothing left to do.
    ///
    /// When the game quits, Windows gets a timer: if the process still exists TimeoutS later, it is ended. The timer is
    /// Windows' own, calling Windows' own TerminateProcess: no code of the game, the mods or their runtime has to run for
    /// it, whichever of them hangs. A normal exit is over long before, and the timer goes with the process.
    ///
    /// Switch (bridge `set`): TLDRevamp.Fixes.ExitGuard.Enabled
    public static class ExitGuard
    {
        public static bool Enabled = true;
        public static int TimeoutS = 8;
        public static string Status = "";

        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string name);
        [DllImport("kernel32", CharSet = CharSet.Ansi, ExactSpelling = true)] private static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("kernel32", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CreateTimerQueueTimer(out IntPtr timer, IntPtr queue, IntPtr callback, IntPtr parameter, uint dueMs, uint periodMs, uint flags);

        private const uint InTimerThread = 0x20, Once = 0x8;

        /// Application.quitting, first thing: what the rest of the shutdown does is bounded too.
        internal static void Arm()
        {
            if (!Enabled || Status.Length > 0) return;
            try
            {
                PlayerPrefs.Save();   // the game's settings: Unity writes them later in its exit, which may never come
                // the callback's two parameters are (parameter, fired: 1), TerminateProcess's are (process, exit code):
                // -1 is Windows' handle for the process itself
                var end = GetProcAddress(GetModuleHandleW("kernel32.dll"), "TerminateProcess");
                bool ok = end != IntPtr.Zero && CreateTimerQueueTimer(out _, IntPtr.Zero, end, new IntPtr(-1), (uint)TimeoutS * 1000u, 0, InTimerThread | Once);
                Status = ok ? "armed" : "not armed (" + Marshal.GetLastWin32Error() + ")";
            }
            catch (Exception e) { Status = "not armed: " + e.Message; }
            Plugin.Log.LogInfo("exit guard: " + Status + ", " + TimeoutS + " s");
        }
    }
}
