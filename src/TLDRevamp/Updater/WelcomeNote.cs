using System;
using BepInEx.Configuration;
using HarmonyLib;
using TLDRevamp.Net;
using UnityEngine;

namespace TLDRevamp.Updater
{
    /// The player edition's note on the main menu, once per new version: how to tell us about bugs. It asks for a
    /// description only; saves and report files stay with the player (.github/ISSUE_TEMPLATE/bug_report.yml).
    internal static class WelcomeNote
    {
        internal const string Discord = "https://discord.gg/wGwQQ4cAAY";
        internal const string GitHub = "https://github.com/TLD-RevaMP/TLD-RevaMP/issues/new/choose";
        /// the labels in Discord's and GitHub's own colours
        static readonly Color Blurple = new Color32(0x58, 0x65, 0xF2, 0xFF), GitHubDark = new Color32(0x24, 0x29, 0x2F, 0xFF), Grey = new Color32(0x82, 0x82, 0x82, 0xFF);
        static ConfigEntry<string> _seen;

        /// The note is still to be shown: this version is newer than the last one it was shown for (going back isn't).
        internal static bool Due { get; private set; }

        internal static string Text(string version) =>
            "Welcome to RevaMP " + version + "!\n\nWe're a small team and can't test everything, so your bug reports really help. " +
            "Tell us what happened on Discord or GitHub. A few sentences are enough, no files.";

        internal static void Awake(ConfigFile cfg)
        {
            _seen = cfg.Bind("Updates", "WelcomeShownFor", "", "The newest RevaMP version whose welcome note was shown on the main menu.");
            Due = PlayerEdition.On && !DedicatedServer.Enabled && (_seen.Value.Length == 0 || UpdateManifest.Newer(Plugin.BaseVersion, _seen.Value));
        }

        /// Every frame on the main menu until the card was free to show it.
        internal static void MainMenu()
        {
            if (!ModsScreen.AskOverMenu(Text(Plugin.BaseVersion), ("Discord", Blurple, () => Application.OpenURL(Discord)),
                    ("GitHub", GitHubDark, () => Application.OpenURL(GitHub)), ("OK", Grey, null))) return;
            Due = false;
            _seen.Value = Plugin.BaseVersion;
        }
    }

    [HarmonyPatch(typeof(menuhandler), "Update")]
    internal static class WelcomeMenu
    {
        [HarmonyPostfix]
        static void Postfix(menuhandler __instance)
        {
            if (!WelcomeNote.Due || __instance != menuhandler.s || DataFromMenuScript.s == null || !DataFromMenuScript.s.mainmenu || Time.timeSinceLevelLoad <= 1f) return;
            try { WelcomeNote.MainMenu(); }
            catch (Exception e) { Plugin.Log.LogWarning("welcome note: " + e.Message); }
        }
    }
}
