using System;
using UnityEngine;

namespace TLDRevamp.Net
{
    /// A guest presses Save (or types /save): the host's game saves the world. The host's machine writes the file, because
    /// only the host has the whole world; nothing is written on the guest's side (JoinerSaveBlock).
    /// It has a save slot of its own, so a guest can neither replace a save the host named nor push out the autosaves.
    public static class GuestSave
    {
        public const string Slot = "Saved by guest";
        public const float WaitS = 60f;   // for all guests together: each save stops the host's game for a moment
        public static bool Enabled = true;
        public static long Saved, Refused;
        internal static float LastAt = float.NegativeInfinity;
        private static MpServer _waiting; private static string _waitingName;   // asked for, until the host's hands are free

        /// The guest's side: ask the host. The answer comes back as a chat line.
        internal static void Ask()
        {
            if (!Session.Say("/save")) Session.Show(1, "", "The world can't be saved yet: you're still joining.");
        }

        /// The host's side. What the guest reads, or null when everyone was told that it is saved.
        internal static string For(MpServer server, string name)
        {
            float left = WaitS - (Time.realtimeSinceStartup - LastAt);
            string no = !Enabled ? "The host has turned saving by guests off."
                : left > 0f ? "The world was saved less than a minute ago. Try again in " + Mathf.CeilToInt(left) + " seconds."
                : mainscript.s == null || mainscript.s.died ? "The host is dead, so the world can't be saved right now."
                : null;
            if (no != null) { Refused++; return no; }
            if (Free()) return Write(server, name);
            _waiting = server; _waitingName = name;
            return "The world is saved as soon as the host stands still with empty hands.";
        }

        /// When the game's own autosave would run (mainscript.Update): not while the host carries or pushes something,
        /// is in the air or sleeps.
        private static bool Free()
        {
            var m = mainscript.s; var p = m != null ? m.player : null;
            return p != null && !m.died && !m.sleeping && (p.lastGrounded || p.Bsitting) && p.pickedUp == null && !p.pushgripping;
        }

        /// The host's side, every frame: a save that was waiting.
        internal static void Tick(MpServer server)
        {
            if (_waiting == null) return;
            if (_waiting != server || !Enabled || mainscript.s == null || mainscript.s.died) { _waiting = null; return; }
            if (!Free()) return;
            _waiting = null;
            string no = Write(server, _waitingName);
            if (no != null) server.Notice(no);
        }

        private static string Write(MpServer server, string name)
        {
            try
            {
                var scr = savedatascript.s != null ? savedatascript.s.saveScreen : null;
                if (scr == null) scr = UnityEngine.Object.FindObjectOfType<newSaveScreenScript>(true);
                if (scr == null) { Refused++; return "The host's game can't save right now."; }
                var sw = System.Diagnostics.Stopwatch.StartNew();
                scr.Save(new savedata(savedatascript.s.data), mainscript.s.menuBackGroundSaveSprite, Slot, _async: false);
                LastAt = Time.realtimeSinceStartup; Saved++;
                Mp.LastSaveMs = (float)sw.Elapsed.TotalMilliseconds; Mp.LastSaveItems = savedatascript.s.items.Count;
                Plugin.Log.LogInfo("guest save: " + Mp.LastSaveItems + " items in " + Mp.LastSaveMs.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " ms");
                server.Notice(name + " saved the world. It's in the host's saves as \"" + Slot + "\".");
                return null;
            }
            catch (Exception e)
            {
                Refused++; Plugin.Log.LogWarning("guest save: " + e);
                return "The host's game couldn't save the world.";
            }
        }
    }
}
