using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TLDRevamp.Net
{
    /// Why a join failed (or a session ended), in full, on the Multiplayer screen: a panel built like its Session
    /// settings panel (the save card's sprite, the screen's own buttons and font). The title, what happened, what the
    /// player can do, the code for a bug report; Details shows the technical part, Copy puts it all on the clipboard.
    /// Before, the reason was the save screen's one orange line ("Can't Save"), shrunk to fit, or only a chat line
    /// that the main menu doesn't show.
    public static partial class MpScreen
    {
        private static GameObject _errPanel;
        private static TextMeshProUGUI _errHeader, _errTitle, _errWhat, _errFixHead, _errFix, _errDetails, _errCode;
        private static Button _errDetailsButton, _errCopy, _errOk, _errExtra;
        private static JoinError _err;
        private static bool _errShowDetails;
        private static Action _errExtraRun;
        internal static JoinError ObservedJoinError => _errPanel != null && _errPanel.activeSelf ? _err : null;
        internal static bool ObservedJoinErrorDetails => _errShowDetails;
        internal static TextMeshProUGUI ObservedJoinErrorWhat => _errWhat;

        private static readonly Color32 Muted = new Color32(0x4A, 0x44, 0x38, 0xFF);   // the save card's own grey-brown, for the small lines
        private static readonly Color32 Accent = new Color32(0xB0, 0x30, 0x30, 0xFF);   // the screen's "needs another version" red

        private static void BuildJoinError(Transform t)
        {
            var card = t.Find("InfoBackGround");
            var sprite = card != null ? card.GetComponent<Image>() : null;
            _errPanel = new GameObject("TLDRevampJoinError", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            _errPanel.transform.SetParent(t, false);
            _errPanel.transform.SetAsLastSibling();
            var pi = _errPanel.GetComponent<Image>();
            if (sprite != null) { pi.sprite = sprite.sprite; pi.type = sprite.type; pi.color = sprite.color; }
            else pi.color = new Color(0.09f, 0.10f, 0.08f, 0.98f);
            pi.raycastTarget = true;   // the screen behind takes no clicks while it is up
            var pr = (RectTransform)_errPanel.transform;
            pr.anchorMin = pr.anchorMax = pr.pivot = new Vector2(0.5f, 0.5f);
            pr.anchoredPosition = Vector2.zero; pr.sizeDelta = new Vector2(820f, 760f);

            _errHeader = ErrText("Header", 24f, TextAlignmentOptions.Center, -30f, 36f); _errHeader.color = Muted;
            _errTitle = ErrText("Title", 44f, TextAlignmentOptions.Center, -64f, 64f);
            _errTitle.enableAutoSizing = true; _errTitle.fontSizeMin = 28f; _errTitle.fontSizeMax = 44f; _errTitle.enableWordWrapping = false;
            _errWhat = ErrText("What", 27f, TextAlignmentOptions.TopLeft, -138f, 100f);   // between the band and the card's first ruled line
            // just under that line: a line through the text read as crossed out
            _errFixHead = ErrText("FixHead", 24f, TextAlignmentOptions.TopLeft, -252f, 34f); _errFixHead.color = Accent; _errFixHead.text = "What you can do";
            _errFix = ErrText("Fix", 27f, TextAlignmentOptions.TopLeft, -288f, 180f);
            foreach (var x in new[] { _errWhat, _errFix }) { x.enableAutoSizing = true; x.fontSizeMin = 18f; x.fontSizeMax = 27f; }
            _errDetails = ErrText("Details", 19f, TextAlignmentOptions.TopLeft, -146f, 390f);
            _errDetails.enableAutoSizing = true; _errDetails.fontSizeMin = 12f; _errDetails.fontSizeMax = 20f;
            _errCode = ErrText("Code", 20f, TextAlignmentOptions.Center, -604f, 34f);   // on the blue band, above the buttons
            _errCode.color = new Color32(0xFF, 0xF6, 0xDC, 0xFF);   // on the card's blue band, as the settings note

            _errDetailsButton = ErrButton("Details", () => { _errShowDetails = !_errShowDetails; RefreshJoinError(); });
            _errCopy = ErrButton("Copy", CopyJoinError);
            _errExtra = ErrButton("Extra", () => { var run = _errExtraRun; CloseJoinError(); run?.Invoke(); });
            _errOk = ErrButton("OK", () => { CloseJoinError(); Refresh(); });
            _errPanel.SetActive(false);
        }

        private static TextMeshProUGUI ErrText(string name, float size, TextAlignmentOptions align, float y, float h)
        {
            var tmp = NewSettingsText(_errPanel.transform, "TLDRevampJoinError" + name, "", size, align);
            var r = (RectTransform)tmp.transform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 1f); r.pivot = new Vector2(0.5f, 1f);
            r.anchoredPosition = new Vector2(0f, y); r.sizeDelta = new Vector2(730f, h);
            tmp.overflowMode = TextOverflowModes.Ellipsis;
            return tmp;
        }

        private static Button ErrButton(string name, Action click)
        {
            var go = UnityEngine.Object.Instantiate(_secondary.gameObject, _errPanel.transform);
            go.name = "TLDRevampJoinError" + name;
            var b = go.GetComponent<Button>(); b.onClick = new Button.ButtonClickedEvent();
            b.onClick.AddListener(() => click());
            var r = (RectTransform)go.transform; r.anchorMin = r.anchorMax = r.pivot = new Vector2(0.5f, 0f);
            r.sizeDelta = new Vector2(220f, 66f);
            Label(b, name);
            return b;
        }

        /// Shows a failure in the panel (the Multiplayer screen open: Session.Failed, Refresh). Taken off
        /// Session.PendingError: shown once.
        internal static void ShowJoinError(JoinError e)
        {
            if (e == null || _errPanel == null || !IsOpen) return;
            Session.PendingError = null;
            _err = e; _errShowDetails = false;
            _confirm.SetActive(false); _settingsOpen = false; _message = "";
            _errPanel.SetActive(true);
            _errPanel.transform.SetAsLastSibling();
            Label(_errCopy, "Copy");
            RefreshJoinError();
        }

        internal static void CloseJoinError()
        {
            if (_errPanel != null) _errPanel.SetActive(false);
            _err = null; _errShowDetails = false; _errExtraRun = null;
        }

        private static void RefreshJoinError()
        {
            if (_errPanel == null || !_errPanel.activeSelf || _err == null) return;
            var e = _err;
            _errHeader.text = e.WasPlaying ? "Session ended" : "Couldn't join";
            _errTitle.text = Esc(e.Title);
            _errWhat.text = Esc(e.What);
            _errFix.text = Esc(e.Fix);
            bool hasFix = e.Fix.Length > 0;
            _errDetails.text = Esc(DetailsText(e));
            _errWhat.gameObject.SetActive(!_errShowDetails);
            _errFixHead.gameObject.SetActive(!_errShowDetails && hasFix);
            _errFix.gameObject.SetActive(!_errShowDetails && hasFix);
            _errDetails.gameObject.SetActive(_errShowDetails);
            _errCode.text = "Code " + e.Code + "  ·  TLD Revamp " + Plugin.Version;
            Label(_errDetailsButton, _errShowDetails ? "Back" : "Details");

            // the updater (or a later piece) may offer one action for this failure: "Update to join"
            _errExtraRun = null; string extra = null;
            try
            {
                var offer = JoinErrors.ExtraAction?.Invoke(e);
                if (offer.HasValue && !string.IsNullOrEmpty(offer.Value.Key) && offer.Value.Value != null) { extra = offer.Value.Key; _errExtraRun = offer.Value.Value; }
            }
            catch (Exception ex) { Plugin.Log.LogWarning("join error action: " + ex.Message); }
            _errExtra.gameObject.SetActive(extra != null);
            if (extra != null) Label(_errExtra, extra);
            var row = extra != null ? new[] { _errDetailsButton, _errCopy, _errExtra, _errOk } : new[] { _errDetailsButton, _errCopy, _errOk };
            float w = extra != null ? 180f : 220f, gap = 16f, x0 = -(row.Length - 1) * (w + gap) / 2f;
            for (int i = 0; i < row.Length; i++)
            {
                var r = (RectTransform)row[i].transform;
                r.sizeDelta = new Vector2(w, 66f); r.anchoredPosition = new Vector2(x0 + i * (w + gap), 34f);
            }
        }

        private static string DetailsText(JoinError e)
        {
            string d = e.Details.Length > 0 ? e.Details : "No more details.";
            return d + "\n\nYour TLD Revamp " + Plugin.Version + ", The Long Drive " + Plugin.GameBuild + ". The full log is BepInEx/LogOutput.log.";
        }

        /// Everything about the failure as text, for a bug report or a message to the host.
        internal static string JoinErrorReport(JoinError e) =>
            "TLD Revamp join error " + e.Code + "\n" + e.Title + "\n" + e.What + (e.Fix.Length > 0 ? "\n" + e.Fix : "") + "\n\n" + DetailsText(e);

        private static void CopyJoinError()
        {
            if (_err == null) return;
            try { GUIUtility.systemCopyBuffer = JoinErrorReport(_err); Label(_errCopy, "Copied"); }
            catch (Exception ex) { Plugin.Log.LogWarning("join error copy: " + ex.Message); }
        }

        /// The panel's texts that don't fit (cut off with "…"), for the tests: "" when all fit.
        private static string Overflowing()
        {
            if (_errPanel == null || !_errPanel.activeSelf) return "";
            var names = new System.Collections.Generic.List<string>();
            foreach (var x in new[] { _errTitle, _errWhat, _errFix, _errDetails, _errCode })
                if (x != null && x.gameObject.activeSelf) { x.ForceMeshUpdate(); if (x.isTextOverflowing) names.Add(x.name.Replace("TLDRevampJoinError", "")); }
            return string.Join(",", names);
        }

        /// Test (bridge `mp error [details|ok|copy]`): the panel's state, or press its buttons.
        public static string JoinErrorProbe(string action)
        {
            if (action == "details" && _err != null) { _errShowDetails = !_errShowDetails; RefreshJoinError(); }
            else if (action == "ok" && _err != null) { CloseJoinError(); Refresh(); }
            else if (action == "copy" && _err != null) CopyJoinError();
            else if (action == "extra" && _err != null && _errExtraRun != null) { var run = _errExtraRun; CloseJoinError(); run(); }   // as its button
            var e = ObservedJoinError;
            return "{\"open\":" + (e != null ? "true" : "false") + ",\"code\":" + Json.Str(e?.Code) + ",\"title\":" + Json.Str(e?.Title) +
                   ",\"what\":" + Json.Str(e?.What) + ",\"fix\":" + Json.Str(e?.Fix) + ",\"details\":" + (_errShowDetails ? "true" : "false") +
                   ",\"extra\":" + Json.Str(_errExtra != null && _errExtra.gameObject.activeSelf ? _errExtra.GetComponentInChildren<TextMeshProUGUI>(true)?.text : null) +
                   ",\"overflow\":" + Json.Str(Overflowing()) +
                   ",\"pending\":" + Json.Str(Session.PendingError?.Code) + ",\"screen\":" + (IsOpen ? "true" : "false") + "}";
        }
    }
}
