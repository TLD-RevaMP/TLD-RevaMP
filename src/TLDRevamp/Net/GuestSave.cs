using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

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

        private const string IsOff = "The host has turned saving by guests off.", TooSoon = "The world was saved less than a minute ago.",
            HostDead = "The host is dead, so the world can't be saved right now.", Later = "The world is saved as soon as the host stands still with empty hands.",
            Failed = "The host's game couldn't save the world.", Done = " saved the world. It's in the host's saves as \"" + Slot + "\".";

        /// The guest's side: ask the host. The answer comes back as a chat line, which nobody sees behind the save screen,
        /// so it is shown there too.
        private static GuestSaveNote _note;
        internal static void Ask(newSaveScreenScript screen)
        {
            if (_note == null && screen != null) try { _note = GuestSaveNote.Put(screen); } catch (Exception e) { Plugin.Log.LogWarning("guest save: no message on the save screen: " + e.Message); }
            bool sent = Session.Say("/save");
            _note?.Say(sent ? "Asking the host's game to save\u2026" : "The world can't be saved yet: you're still joining.", sent);
        }

        /// A line of the chat: the host's answer?
        internal static void Answer(byte kind, string text)
        {
            if (_note == null || kind != 1 || Mp.Client == null) return;
            bool done = text.EndsWith(Done, StringComparison.Ordinal);
            if (done || text == IsOff || text.StartsWith(TooSoon, StringComparison.Ordinal) || text == HostDead || text == Later || text == Failed) _note.Say(text, done || text == Later);
        }

        /// The host's side. What the guest reads, or null when everyone was told that it is saved.
        internal static string For(MpServer server, string name)
        {
            float left = WaitS - (Time.realtimeSinceStartup - LastAt);
            string no = !Enabled ? IsOff
                : left > 0f ? TooSoon + " Try again in " + Mathf.CeilToInt(left) + " seconds."
                : Dead() ? HostDead
                : null;
            if (no != null) { Refused++; return no; }
            if (Free()) return Write(server, name);
            _waiting = server; _waitingName = name;
            return Later;
        }

        private static bool Dead() => mainscript.s == null || mainscript.s.died || mainscript.s.player == null || mainscript.s.player.died;

        /// When the game's own autosave would run (mainscript.Update): not while the host carries or pushes something,
        /// is in the air or sleeps.
        private static bool Free()
        {
            var m = mainscript.s; var p = m != null ? m.player : null;
            return !Dead() && !m.sleeping && (p.lastGrounded || p.Bsitting) && p.pickedUp == null && !p.pushgripping;
        }

        /// The host's side, every frame: a save that was waiting.
        internal static void Tick(MpServer server)
        {
            if (_waiting == null) return;
            if (_waiting != server || !Enabled || Dead()) { _waiting = null; return; }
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
                if (scr == null) { Refused++; return Failed; }
                var sw = System.Diagnostics.Stopwatch.StartNew();
                scr.Save(new savedata(savedatascript.s.data), mainscript.s.menuBackGroundSaveSprite, Slot, _async: false);
                LastAt = Time.realtimeSinceStartup; Saved++;
                Mp.LastSaveMs = (float)sw.Elapsed.TotalMilliseconds; Mp.LastSaveItems = savedatascript.s.items.Count;
                Plugin.Log.LogInfo("guest save: " + Mp.LastSaveItems + " items in " + Mp.LastSaveMs.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " ms");
                server.Notice(name + Done);
                return null;
            }
            catch (Exception e)
            {
                Refused++; Plugin.Log.LogWarning("guest save: " + e);
                return Failed;
            }
        }
    }

    /// The answer on the guest's save screen: a copy of the game's "can't save" text, on note paper, for a few seconds.
    internal sealed class GuestSaveNote : MonoBehaviour
    {
        private const float ShownS = 15f;
        private TextMeshProUGUI _text; private NoticePaper _paper; private float _until;

        internal static GuestSaveNote Put(newSaveScreenScript screen)
        {
            var card = screen.transform.Find("InfoBackGround");
            var go = Instantiate(screen.TextCantSave.gameObject, screen.TextCantSave.transform.parent, false);
            go.name = "TLDRevampGuestSave"; go.transform.SetAsLastSibling();
            var n = go.AddComponent<GuestSaveNote>(); n._text = go.GetComponent<TextMeshProUGUI>();
            var r = (RectTransform)go.transform; r.anchoredPosition = new Vector2(439f, 356f); r.sizeDelta = new Vector2(501f, 154f);   // under the Save button, as on the Multiplayer screen
            n._text.alignment = TextAlignmentOptions.Center;
            n._paper = NoticePaper.Put(n._text, ModsScreen.CardPlain(card.GetComponent<Image>().sprite), card.Find("Text (1)").GetComponent<TextMeshProUGUI>(), 34f, NoticePaper.Good);
            return n;
        }

        internal void Say(string text, bool good)
        {
            _text.text = text; _paper.Edge = good ? NoticePaper.Good : NoticePaper.Problem;
            _until = Time.unscaledTime + ShownS; gameObject.SetActive(true);
        }

        private void Update() { if (Time.unscaledTime > _until) gameObject.SetActive(false); }
    }
}
