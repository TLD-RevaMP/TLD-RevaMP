using System;
using System.Collections.Generic;
using HarmonyLib;
using Steamworks;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TLDRevamp.Net
{
    /// The multiplayer screen, opened by the game's own "Multiplayer" button (main menu and pause menu) in place of the
    /// game's lobby window. It is a copy of the game's Save/Load screen with its parts given new jobs, so it looks and
    /// sounds like the game:
    ///   tapes          friends playing The Long Drive (hosting ones first) — or, in a game, its players — with their
    ///                  Steam pictures; click one to select it (its name turns green, like a selected save)
    ///   note card      the selected friend or player: hosting? version, password, players / ping, muted, talking
    ///   name field     the password (to host with, or to join with), or an address (Address)
    ///   Save button    the main action: Host / Join / Leave / Stop hosting / Cancel
    ///   Delete button  Kick (the host), with the save screen's own "…?" Yes / No question; Forget, on a saved player
    ///                  who is away (the host lists them after the players: PlayerSave.AwayPlayers)
    ///   Load Last      Mute / Unmute (in a game), Refresh (otherwise)
    ///   Load button    Join by address / Back to friends; the host's own card: where joiners appear (next to me / at the start)
    [HarmonyPatch]
    public static partial class MpScreen
    {
        public static bool IsOpen => _root != null && _root.activeSelf;
        private static menuhandler _builtFor;
        private static GameObject _root;
        private static TextMeshProUGUI _title, _count, _cardName, _cardRight, _msg, _confirmText;
        internal static TextMeshProUGUI ObservedConfirmText => _confirmText;
        internal static TextMeshProUGUI ObservedMsg => _msg;
        internal static TextMeshProUGUI ObservedCardRight => _cardRight;
        internal static TextMeshProUGUI ObservedCardName => _cardName;
        internal static TextMeshProUGUI ObservedCount => _count;
        internal static TextMeshProUGUI ObservedTitle => _title;
        private static readonly List<TextMeshProUGUI> _cardLines = new List<TextMeshProUGUI>();
        internal static System.Collections.Generic.IReadOnlyList<TMPro.TextMeshProUGUI> ObservedCardLines => _cardLines;
        private static TMP_InputField _input;
        internal static TMP_InputField ObservedInput => _input;
        private static TextMeshProUGUI _inputPlaceholder;
        internal static TextMeshProUGUI ObservedInputPlaceholder => _inputPlaceholder;
        private static Button _primary, _secondary, _kick, _mute, _up, _down;
        internal static Button ObservedMute => _mute;
        internal static Button ObservedKick => _kick;
        internal static Button ObservedSecondary => _secondary;
        internal static Button ObservedPrimary => _primary;
        private static GameObject _confirm;
        internal static GameObject ObservedConfirm => _confirm;
        private static GameObject _settingsPanel, _settingsButton;
        internal static GameObject ObservedSettingsPanel => _settingsPanel;
        private static TMP_InputField _settingsPassword;
        internal static TMP_InputField ObservedSettingsPassword => _settingsPassword;
        private static readonly Button[] _settingsRows = new Button[5];
        /// What each session-settings row does, shown in the panel's note while the pointer is on the row (a player asked
        /// what Hardcore does: the row said only "Hardcore: Off", 2026-11-27). Hardcore's is the one Settings -> Revamp
        /// -> World shows.
        internal static readonly string[] SettingsHelp =
        {
            "TPA: players can ask to teleport to each other. Click to switch it off, or to change how long a player waits between requests.",
            "Joiner placement: where a player who joins appears, next to the host or at the world's start.",
            "Developer commands: who may use the F1 developer menu and the game's dev mode in this session: everyone, the host only, or nobody.",
            "Voice chat: nearby only (players hear each other from close by), or everyone hears everyone wherever they are.",
            "Hardcore: no F1 developer menu, not even for the host. Faucets and water towers are empty. A part a crash knocks off " +
            "can't be put back on and is gone a few seconds later. Cleaning tools clean nothing. For everyone in the session.",
        };
        private const string SettingsNote = "Host changes apply now. Joiners see read-only session values. Developer policy resets when the host ends.";
        private static TextMeshProUGUI _settingsNote;
        internal static System.Collections.Generic.IReadOnlyList<Button> ObservedSettingsRows => _settingsRows;
        private static bool _settingsOpen;
        internal static bool ObservedSettingsOpen { get => _settingsOpen; set => _settingsOpen = value; }
        internal sealed class Tile { public GameObject Go; public Button B; public Image Img; public TextMeshProUGUI Name; public Image NameBg; }
        private static readonly List<Tile> _tiles = new List<Tile>();
        internal static System.Collections.Generic.IReadOnlyList<TLDRevamp.Net.MpScreen.Tile> ObservedTiles => _tiles;
        private static Sprite _noImage, _paper;
        private static Button _visibility;
        private static float _refreshAt;
        private static int _page;

        // what the screen shows
        private sealed class Entry { public ulong SteamId; public int PlayerId = -1; public string Name; public bool Friend; public Session.Hosted Hosts; public Session.Player P; public PlayerSave.Away Saved; }
        private static readonly List<Entry> _entries = new List<Entry>();
        private static ulong _selSteam; private static int _selPlayer = -1; private static bool _selAny, _selSaved;
        private static bool _addressMode;
        private static string _messageText = "";
        private static string _message { get { return _messageText; } set { _messageText = value; _messageGood = false; } }
        private static bool _messageGood;   // done as asked, not a problem: the note's edge is green
        private static NoticePaper _notice;
        private static float _friendsAt = -10f;

        // ---- opening: the game's Multiplayer button (and its T key), F11 (Plugin.KeyMpScreen)
        // Not over the Mods screens: a stray T there closed them and cancelled the download running (F11 still switches);
        // and not over this screen itself, which it would set back to its start (the selection, a typed password).
        // The game's own lobby (its built-in multiplayer) instead, when the setting asks for it or this screen's button
        // did, and no RevaMP session is on: the two would both sync the world. Its window closes the same way.
        [HarmonyPatch(typeof(SteamP2PMenuHandlerScript), nameof(SteamP2PMenuHandlerScript.APressedMulti))]
        [HarmonyPrefix]
        private static bool InsteadOfGameLobby(SteamP2PMenuHandlerScript __instance)
        {
            bool toGame = _toGameLobby; _toGameLobby = false;
            if (__instance.menuOpen) return true;
            if ((toGame || Plugin.GameMultiplayerButton.Value) && !RevampSessionOn) { Close(); return true; }
            if (!ModsScreen.IsOpen && !IsOpen) Open();
            return false;
        }
        private static bool _toGameLobby;
        private static GameObject _gameLobbyButton;
        internal static GameObject ObservedGameLobbyButton => _gameLobbyButton;
        private static bool RevampSessionOn => Mp.Server != null || Mp.Client != null;

        /// The game's built-in multiplayer on: RevaMP's sessions wait until it is left (the two would both sync the world).
        public static bool GameMultiplayerOn
        {
            get { try { return GeneszSteamP2PBase.SteamP2PNetworkingUnderTheHoodScript.IsConnected(); } catch { return false; } }
        }

        /// This screen's "Game's multiplayer" button: the game's own lobby window, this once.
        private static void OpenGameLobby()
        {
            var game = SteamP2PMenuHandlerScript.ss;
            if (game == null || RevampSessionOn) return;
            _toGameLobby = true;
            game.APressedMulti();
        }

        /// Typing in this screen's own fields (the join password, the host's session password): the game takes no
        /// input, as for the chat. They are copies of the save screen's name field, which the game's check doesn't
        /// know, so its T (the Multiplayer screen) reset this screen at the first t of a password and the voice key talked.
        [HarmonyPatch(typeof(mainscript), nameof(mainscript.SomeInputSelected)), HarmonyPostfix]
        private static void Typing(ref bool __result)
        {
            if (IsOpen && (_input != null && _input.isFocused || _settingsPassword != null && _settingsPassword.isFocused)) __result = true;
        }

        public static void Toggle()
        {
            if (IsOpen) { Close(); return; }
            if (mainscript.s != null && !mainscript.s.pauseMenuOpen && DataFromMenuScript.s != null && !DataFromMenuScript.s.mainmenu)
                mainscript.s.PressedEscape(false, false);   // the pause menu first, as when pressing Escape
            Open();
        }

        public static void Open()
        {
            if (ModsScreen.IsOpen) ModsScreen.Close();
            if (!Build()) return;
            _root.SetActive(true);
            _page = 0; _addressMode = false; _confirm.SetActive(false); _settingsOpen = false;
            _selAny = false; _selPlayer = -1; _selSteam = 0;
            _message = Session.PendingError != null ? "" : Session.EndReason ?? "";   // the error panel says it in full
            if (Session.EndCode == Protocol.RejectPassword && Session.LastJoinSteamId != 0) { _selAny = true; _selSteam = Session.LastJoinSteamId; }
            CloseJoinError();
            Session.EndReason = null; Session.EndCode = 0;
            _input.SetTextWithoutNotify("");
            _friendsAt = -10f; _refreshAt = 0f; _askedAt = -AskEveryS;
            Refresh();
        }

        public static void Close()
        {
            if (_askYes != null) No();   // closing the screen answers an open question with no (the join ends)
            if (_root != null) _root.SetActive(false);
            _settingsOpen = false;
            if (_input != null) _input.DeactivateInputField();
        }

        /// Keep the pause menu's buttons hidden while this screen is up (the game re-shows them every frame, the way it
        /// hides them for its own Save/Load screen); close with the pause menu.
        [HarmonyPatch(typeof(menuhandler), "Update")]
        [HarmonyPostfix]
        private static void MenuUpdate(menuhandler __instance)
        {
            if (Session.ShowInMenu && !IsOpen && __instance == menuhandler.s && __instance != Session.ShowInMenuNotOn && DataFromMenuScript.s != null && DataFromMenuScript.s.mainmenu && Time.timeSinceLevelLoad > 1f)
            {
                Session.ShowInMenu = false; Session.ShowInMenuNotOn = null;   // sent back to the menu (kicked, the host gone): the screen says why, as a game's own dialog would
                Open();
            }
            if (!IsOpen || __instance != _builtFor) return;
            bool menu = DataFromMenuScript.s != null && DataFromMenuScript.s.mainmenu;   // the main menu has a mainscript too, never paused
            if (!menu && mainscript.s != null && !mainscript.s.pauseMenuOpen) { Close(); return; }
            if (__instance.Menu != null && __instance.Menu.activeSelf) __instance.Menu.SetActive(false);
            if (Time.unscaledTime >= _refreshAt) Refresh();
        }

        // ---- building: a copy of the Save/Load screen
        private static bool Build()
        {
            var mh = menuhandler.s;
            if (mh == null || mh.SaveLoadObject == null) return false;
            if (_builtFor == mh && _root != null) return true;
            try { BuildFrom(mh); return true; }
            catch (Exception e) { Plugin.Log.LogError("MpScreen build failed: " + e); if (_root != null) UnityEngine.Object.Destroy(_root); _root = null; return false; }
        }

        private static void BuildFrom(menuhandler mh)
        {
            _builtFor = mh; _tiles.Clear(); _cardLines.Clear();
            var src = mh.SaveLoadObject;
            var save = src.GetComponent<newSaveScreenScript>();
            _noImage = save != null ? save.spriteNoImage : null;
            _root = UnityEngine.Object.Instantiate(src, src.transform.parent);
            _root.name = "TLDRevampMultiplayer";
            _root.SetActive(false);
            var s2 = _root.GetComponent<newSaveScreenScript>();
            if (s2 != null) UnityEngine.Object.DestroyImmediate(s2);
            foreach (var c in _root.GetComponentsInChildren<languagetext>(true)) UnityEngine.Object.DestroyImmediate(c);
            foreach (var b in _root.GetComponentsInChildren<Button>(true)) b.onClick = new Button.ButtonClickedEvent();
            var t = _root.transform;

            // parts with no job here
            foreach (var n in new[] { "TextLoad", "TextSaved", "TextSaveOverwrite", "TextLoadLast", "TextLoad (1)", "TMP_IF_ScreenShotPath", "ButtonFastUp", "ButtonFastDown",
                                      "ButtonJumpUp", "ButtonJumpDown", "ButtonSetActive" })
                Hide(t.Find(n));

            _title = Tmp(t, "PageText"); _count = Tmp(t, "SaveCountText");
            // the note card: band (title left, detail right) and its five lines (the save's name/date/seed/driven/version)
            var card = t.Find("InfoBackGround"); CardHeight.Keep(card);
            _cardName = Tmp(card, "Text (1)"); _cardRight = Tmp(card, "TextMapname");
            // the screen is built anew in every scene: its own size each time
            _cardRightSize = _cardRight.enableAutoSizing ? _cardRight.fontSizeMax : _cardRight.fontSize; _cardRight.enableAutoSizing = false;
            _cardName.enableAutoSizing = true; _cardName.fontSizeMax = 50f; _cardName.fontSizeMin = 20f;
            var crt = (RectTransform)_cardName.transform; crt.sizeDelta = new Vector2(crt.sizeDelta.x + 200f, crt.sizeDelta.y); crt.anchoredPosition += new Vector2(100f, 0f);
            _cardName.alignment = TextAlignmentOptions.BottomLeft; _cardName.overflowMode = TextOverflowModes.Ellipsis;
            var info = card.Find("InfoObj");
            info.gameObject.SetActive(true);
            foreach (var n in new[] { "TMP_IF_Name", "TMP_IF_Date", "TMP_IF_Seed", "TMP_IF_Driven", "TMP_IF_Version" })
            {
                var f = info.Find(n).GetComponent<TMP_InputField>();
                var txt = (TextMeshProUGUI)f.textComponent;
                f.enabled = false;   // a line of text on the card, not a field
                var ph = f.placeholder; if (ph != null) ph.gameObject.SetActive(false);
                txt.margin += new Vector4(0f, 0f, 10f, 0f);   // clear of the card's edge
                txt.richText = true; txt.enableAutoSizing = true; txt.fontSizeMax = 34f; txt.fontSizeMin = 16f; txt.overflowMode = TextOverflowModes.Ellipsis;
                _cardLines.Add(txt);
            }

            // the input
            _input = t.Find("TMP_IF_SaveName").GetComponent<TMP_InputField>();
            _input.onEndEdit = new TMP_InputField.SubmitEvent(); _input.onSubmit = new TMP_InputField.SubmitEvent();
            _input.onValueChanged = new TMP_InputField.OnChangeEvent(); _input.onSelect = new TMP_InputField.SelectionEvent(); _input.onDeselect = new TMP_InputField.SelectionEvent();
            _input.characterLimit = 64; _input.lineType = TMP_InputField.LineType.SingleLine; _input.richText = false;
            _input.onSubmit.AddListener(_ => Primary());
            _inputPlaceholder = _input.placeholder as TextMeshProUGUI;
            if (_inputPlaceholder != null) { _inputPlaceholder.gameObject.SetActive(true); _inputPlaceholder.fontStyle = FontStyles.Italic; }

            // messages: on note paper between the two buttons (Kick and its question are there too, never with a message)
            _msg = Tmp(t, "TextCantSave");
            var mrt = (RectTransform)_msg.transform; mrt.anchoredPosition = new Vector2(439f, 356f); mrt.sizeDelta = new Vector2(501f, 154f);
            _msg.alignment = TextAlignmentOptions.Center;
            _notice = NoticePaper.Put(_msg, ModsScreen.CardPlain(card.GetComponent<Image>().sprite), _cardName, 34f, NoticePaper.Problem);
            _msg.gameObject.SetActive(false);

            _primary = Btn(t, "ButtonSave", Primary, hideIcon: true);
            _secondary = Btn(t, "ButtonLoad", Secondary, hideIcon: true);
            _kick = Btn(t, "ButtonDelete", AskKick, hideIcon: false);
            _mute = Btn(t, "ButtonLoadLast", MuteOrRefresh, hideIcon: true);
            Btn(t, "ButtonBack", Close, hideIcon: true);
            _up = Btn(t, "ButtonUp", () => { _page = Math.Max(0, _page - 1); Refresh(); }, hideIcon: false);
            _down = Btn(t, "ButtonDown", () => { _page++; Refresh(); }, hideIcon: false);
            Label(_kick, "Kick");
            BuildSessionSettings(t);
            _paper = ModsScreen.CardPlain(card.GetComponent<Image>().sprite);
            BuildBrowser(t);
            BuildJoinError(t);
            _visibility = UnityEngine.Object.Instantiate(_secondary.gameObject, t).GetComponent<Button>();
            _visibility.name = "TLDRevampVisibility"; _visibility.onClick = new Button.ButtonClickedEvent(); _visibility.onClick.AddListener(CycleVisibility);
            ((RectTransform)_visibility.transform).anchoredPosition += new Vector2(0f, -110f);
            // where the session-settings button is in a game (they never show together)
            _gameLobbyButton = UnityEngine.Object.Instantiate(_settingsButton, t);
            _gameLobbyButton.name = "TLDRevampGameLobbyButton";
            var gb = _gameLobbyButton.GetComponent<Button>(); gb.onClick = new Button.ButtonClickedEvent();
            gb.onClick.AddListener(OpenGameLobby);
            Label(gb, "Game's multiplayer");

            // the save screen's "Delete Save?" question → "Kick NAME?"
            _confirm = t.Find("TextDelete").gameObject;
            _confirmText = _confirm.GetComponent<TextMeshProUGUI>();
            var yes = _confirm.transform.Find("ButtonDeleteYes").GetComponent<Button>(); yes.onClick.AddListener(Yes);
            var no = _confirm.transform.Find("ButtonDeleteNo").GetComponent<Button>(); no.onClick.AddListener(No);
            Label(yes, "Yes"); Label(no, "No");
            _confirm.SetActive(false);

            // the tapes, in reading order
            var tapes = new List<Transform>();
            for (int i = 0; i < t.childCount; i++) if (t.GetChild(i).name.StartsWith("ButtonFile")) tapes.Add(t.GetChild(i));
            tapes.Sort((a, b) =>
            {
                var pa = ((RectTransform)a).anchoredPosition; var pb = ((RectTransform)b).anchoredPosition;
                return Mathf.Abs(pa.y - pb.y) > 1f ? pb.y.CompareTo(pa.y) : pa.x.CompareTo(pb.x);
            });
            foreach (var tp in tapes)
            {
                int idx = _tiles.Count;
                var tile = new Tile { Go = tp.gameObject, B = tp.GetComponent<Button>() };
                tile.Img = tp.Find("Mask2/ButtonImage").GetComponent<Image>(); tile.Img.preserveAspect = true;
                tile.Name = Tmp(tp, "ButtonNameTextBackground/ButtonNameText");
                tile.NameBg = tp.Find("ButtonNameTextBackground").GetComponent<Image>();
                tile.B.onClick.AddListener(() => SelectTile(idx));
                _tiles.Add(tile);
            }
            Plugin.Log.LogInfo("MpScreen: built from the save screen (" + _tiles.Count + " tapes)");
        }

        private static void Hide(Transform x) { if (x != null) x.gameObject.SetActive(false); }

        private static void BuildSessionSettings(Transform t)
        {
            _settingsButton = UnityEngine.Object.Instantiate(_primary.gameObject, t);
            _settingsButton.name = "TLDRevampSessionSettingsButton";
            _settingsButton.transform.SetAsLastSibling();
            var sbrt = (RectTransform)_settingsButton.transform;
            sbrt.anchorMin = sbrt.anchorMax = sbrt.pivot = new Vector2(0f, 0f);
            sbrt.anchoredPosition = new Vector2(35f, 35f); sbrt.sizeDelta = new Vector2(300f, 72f);
            var sb = _settingsButton.GetComponent<Button>(); sb.onClick = new Button.ButtonClickedEvent();
            sb.onClick.AddListener(() => { _settingsOpen = !_settingsOpen; _confirm.SetActive(false); Refresh(); });
            Label(sb, "Session settings");

            var card = t.Find("InfoBackGround");
            var sprite = card != null ? card.GetComponent<Image>() : null;
            _settingsPanel = new GameObject("TLDRevampSessionSettings", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            _settingsPanel.transform.SetParent(t, false);
            _settingsPanel.transform.SetAsLastSibling();
            var pi = _settingsPanel.GetComponent<Image>();
            if (sprite != null) { pi.sprite = sprite.sprite; pi.type = sprite.type; pi.color = sprite.color; }
            else pi.color = new Color(0.09f, 0.10f, 0.08f, 0.98f);
            pi.raycastTarget = true;
            var pr = (RectTransform)_settingsPanel.transform;
            pr.anchorMin = pr.anchorMax = pr.pivot = new Vector2(0.5f, 0.5f);
            pr.anchoredPosition = Vector2.zero; pr.sizeDelta = new Vector2(780f, 802f);

            var title = NewSettingsText(_settingsPanel.transform, "Title", "Session settings", 42f, TextAlignmentOptions.Center);
            var tr = (RectTransform)title.transform; tr.anchorMin = tr.anchorMax = new Vector2(0.5f, 1f); tr.pivot = new Vector2(0.5f, 1f);
            tr.anchoredPosition = new Vector2(0f, -35f); tr.sizeDelta = new Vector2(700f, 64f);

            for (int i = 0; i < _settingsRows.Length; i++)
            {
                var row = UnityEngine.Object.Instantiate(_secondary.gameObject, _settingsPanel.transform);
                row.name = "TLDRevampSetting" + i;
                var b = row.GetComponent<Button>(); b.onClick = new Button.ButtonClickedEvent();
                int index = i; b.onClick.AddListener(() => ChangeSessionSetting(index));
                var rt = (RectTransform)row.transform;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f); rt.pivot = new Vector2(0.5f, 1f);
                rt.anchoredPosition = new Vector2(0f, -120f - i * 82f); rt.sizeDelta = new Vector2(690f, 66f);
                var label = row.GetComponentInChildren<TextMeshProUGUI>(true);
                label.enableAutoSizing = false; label.fontSize = 27f; label.alignment = TextAlignmentOptions.Center; label.text = "…";
                _settingsRows[i] = b;
                var hover = row.AddComponent<SettingHover>();
                hover.Enter = () => { if (_settingsNote != null) _settingsNote.text = SettingsHelp[index]; };
                hover.Exit = () => { if (_settingsNote != null) _settingsNote.text = SettingsNote; };
            }

            _settingsPassword = UnityEngine.Object.Instantiate(_input.gameObject, _settingsPanel.transform).GetComponent<TMP_InputField>();
            _settingsPassword.name = "TLDRevampSettingPassword";
            _settingsPassword.onValueChanged = new TMP_InputField.OnChangeEvent();
            _settingsPassword.onSelect = new TMP_InputField.SelectionEvent();
            _settingsPassword.onDeselect = new TMP_InputField.SelectionEvent();
            _settingsPassword.onEndEdit = new TMP_InputField.SubmitEvent();
            _settingsPassword.onSubmit = new TMP_InputField.SubmitEvent();
            _settingsPassword.characterLimit = 64; _settingsPassword.lineType = TMP_InputField.LineType.SingleLine; _settingsPassword.richText = false;
            _settingsPassword.contentType = TMP_InputField.ContentType.Password;
            _settingsPassword.onSubmit.AddListener(_ => CommitPassword());
            _settingsPassword.onEndEdit.AddListener(_ => CommitPassword());
            var irt = (RectTransform)_settingsPassword.transform;
            irt.anchorMin = irt.anchorMax = new Vector2(0.5f, 1f); irt.pivot = new Vector2(0.5f, 1f);
            irt.anchoredPosition = new Vector2(0f, -120f - _settingsRows.Length * 82f); irt.sizeDelta = new Vector2(690f, 66f);
            var ph = _settingsPassword.placeholder as TextMeshProUGUI;
            if (ph != null) { ph.gameObject.SetActive(true); ph.text = "Host password (blank = none)"; }

            var note = NewSettingsText(_settingsPanel.transform, "Note", SettingsNote, 19f, TextAlignmentOptions.Center);
            note.enableAutoSizing = true; note.fontSizeMin = 15f; note.fontSizeMax = 21f;   // a row's help is up to four lines
            note.color = new Color32(0xFF, 0xF6, 0xDC, 0xFF);   // it sits on the card's blue band: dark text didn't read there
            _settingsNote = note;
            var nr = (RectTransform)note.transform; nr.anchorMin = nr.anchorMax = new Vector2(0.5f, 1f); nr.pivot = new Vector2(0.5f, 1f);
            nr.anchoredPosition = new Vector2(0f, -232f - _settingsRows.Length * 82f); nr.sizeDelta = new Vector2(720f, 64f);   // all on the blue band, above Close

            var close = UnityEngine.Object.Instantiate(_secondary.gameObject, _settingsPanel.transform);
            close.name = "TLDRevampSessionSettingsClose";
            var cb = close.GetComponent<Button>(); cb.onClick = new Button.ButtonClickedEvent();
            cb.onClick.AddListener(() => { _settingsOpen = false; Refresh(); }); Label(cb, "Close");
            var cr = (RectTransform)close.transform; cr.anchorMin = cr.anchorMax = cr.pivot = new Vector2(0.5f, 0f);
            cr.anchoredPosition = new Vector2(0f, 30f); cr.sizeDelta = new Vector2(250f, 66f);
            _settingsPanel.SetActive(false);
        }

        private static TextMeshProUGUI NewSettingsText(Transform parent, string name, string text, float size, TextAlignmentOptions align)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.font = _cardName.font; tmp.fontSharedMaterial = _cardName.fontSharedMaterial;
            tmp.fontSize = size; tmp.alignment = align; tmp.enableWordWrapping = true; tmp.richText = false; tmp.raycastTarget = false;
            tmp.color = _cardName.color; tmp.text = text;
            return tmp;
        }

        private static SessionSettingsSnapshot CurrentSessionSettings => Mp.Server != null ? Mp.Server.SessionSettings : DeveloperAccess.ClientSettings;

        internal static void ChangeSessionSetting(int row)
        {
            if (Mp.Server == null) return;
            var server = Mp.Server;
            if (row == 0)
            {
                var s = server.SessionSettings;
                int cur = s.TpaEnabled ? s.TpaCooldownS : -1, i = Array.IndexOf(Tpa.Choices, cur);
                int next = Tpa.Choices[(Math.Max(0, i) + 1) % Tpa.Choices.Length];
                server.UpdateSessionSettings(x => { x.TpaEnabled = next >= 0; x.TpaCooldownS = next >= 0 ? next : 0; }, true);
            }
            else if (row == 1) server.UpdateSessionSettings(x => x.JoinAtHost = !x.JoinAtHost, true);
            else if (row == 2)
                server.UpdateSessionSettings(x => x.DeveloperPolicy = (DeveloperAccessPolicy)(((int)x.DeveloperPolicy + 1) % 3), false);
            else if (row == 3) server.UpdateSessionSettings(x => x.VoiceEveryone = !x.VoiceEveryone, true);
            else if (row == 4) server.UpdateSessionSettings(x => x.Hardcore = !x.Hardcore, true);
            Refresh();
        }

        internal static void CommitPassword()
        {
            if (Mp.Server == null || _emptyPasswordCommit) return;
            string text = _settingsPassword.text;
            if (string.Equals(text, Mp.Server.Password, StringComparison.Ordinal)) return;
            Mp.Server.SetSessionPassword(text ?? "", true);
            Refresh();
        }
        private static bool _emptyPasswordCommit;

        private static void RefreshSessionSettings(bool inGame)
        {
            if (_settingsButton == null || _settingsPanel == null) return;
            bool showButton = inGame;
            if (_settingsPanel.activeSelf != (showButton && _settingsOpen)) _settingsPanel.SetActive(showButton && _settingsOpen);
            _settingsButton.SetActive(showButton && !_confirm.activeSelf);
            if (_gameLobbyButton != null)
                _gameLobbyButton.SetActive(!RevampSessionOn && SteamP2PMenuHandlerScript.ss != null && !_confirm.activeSelf);
            FillSettingRows();
        }

        /// The rows of the session-settings panel, refreshed from the current snapshot. Called when the
        /// host's settings arrive, so a closed panel never shows a stale value.
        ///
        /// The NAME and the signature are the integrated build's, unchanged: Mp.cs calls this. The source
        /// lane's name for the same thing is FillSettingRows(); both exist, both fill the rows from the
        /// current snapshot, and the one that fills them is the one below.
        internal static void RefreshSessionRows() => FillSettingRows();

        /// The five rows of the session-settings panel, with the CURRENT values. The rows are filled whether the
        /// panel is open or not, so a joiner who opens the panel later sees the host's latest values.
        ///
        /// A joiner's rows are read-only: only the host may change the session's settings.
        internal static void FillSettingRows()
        {
            if (_settingsRows[0] == null) return;   // the panel is not built yet
            var s = CurrentSessionSettings;
            bool host = Mp.Server != null;
            if (s == null)
            {
                for (int i = 0; i < _settingsRows.Length; i++) { _settingsRows[i].interactable = false; Label(_settingsRows[i], i == 0 ? "TPA: waiting for host…" : i == 1 ? "Joiner placement: waiting…" : i == 2 ? "Developer commands: waiting…" : i == 3 ? "Voice chat: waiting…" : "Hardcore: waiting…"); }
                if (_settingsPassword != null) _settingsPassword.gameObject.SetActive(false);
                return;
            }
            Label(_settingsRows[0], "TPA: " + s.TpaName); _settingsRows[0].interactable = host;
            Label(_settingsRows[1], "Joiner placement: " + s.PlacementName); _settingsRows[1].interactable = host;
            // The row says what the policy actually governs: the mutating developer commands (the bridge's dev
            // commands and the game's own dev-mode flag). The mod's own Settings -> Revamp page and the bridge's
            // read-only queries are not developer commands and stay available to everyone.
            Label(_settingsRows[2], "Developer commands: " + s.PolicyName); _settingsRows[2].interactable = host;
            Label(_settingsRows[3], "Voice chat: " + s.VoiceName); _settingsRows[3].interactable = host;
            Label(_settingsRows[4], "Hardcore: " + s.HardcoreName); _settingsRows[4].interactable = host;
            if (_settingsPassword == null) return;
            _settingsPassword.gameObject.SetActive(host);
            if (host)
            {
                if (!_settingsPassword.isFocused && !string.Equals(_settingsPassword.text, Mp.Server.Password, StringComparison.Ordinal))
                { _emptyPasswordCommit = true; _settingsPassword.SetTextWithoutNotify(Mp.Server.Password); _emptyPasswordCommit = false; }
            }
        }
        private static TextMeshProUGUI Tmp(Transform parent, string path) => parent.Find(path).GetComponent<TextMeshProUGUI>();

        private static Button Btn(Transform parent, string name, Action click, bool hideIcon)
        {
            var b = parent.Find(name).GetComponent<Button>();
            b.onClick.AddListener(() => click());
            if (hideIcon) { var icon = b.transform.Find("Image"); if (icon != null) icon.gameObject.SetActive(false); }
            return b;
        }

        private static void Label(Button b, string text)
        {
            var t = b.GetComponentInChildren<TextMeshProUGUI>(true);
            if (t != null && t.text != text) t.text = text;
        }

        private static void Show(Button b, bool on, string text = null)
        {
            if (b.gameObject.activeSelf != on) b.gameObject.SetActive(on);
            if (on && text != null) Label(b, text);
        }

        // ---- what is listed
        private static void Collect()
        {
            _entries.Clear();
            if (Session.InGame)
            {
                foreach (var p in Session.Players()) _entries.Add(new Entry { SteamId = p.SteamId, PlayerId = p.Id, Name = p.Name, P = p });
                // the host: saved players who are away (their record waits for them: PlayerSave), after the players
                if (Mp.Server != null)
                    foreach (var a in PlayerSave.AwayPlayers())
                        if (!_entries.Exists(x => x.SteamId == a.Steam)) _entries.Add(new Entry { SteamId = a.Steam, Name = a.Name, Saved = a });
                return;
            }
            if (!SteamTransport.SteamReady) return;
            bool ask = Time.unscaledTime - _friendsAt > 5f;
            if (ask) _friendsAt = Time.unscaledTime;
            uint app = SteamUtils.GetAppID().m_AppId;
            int n = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagImmediate);
            for (int i = 0; i < n; i++)
            {
                var fid = SteamFriends.GetFriendByIndex(i, EFriendFlags.k_EFriendFlagImmediate);
                if (!SteamFriends.GetFriendGamePlayed(fid, out var gi) || gi.m_gameID.AppID().m_AppId != app) continue;
                if (ask) SteamFriends.RequestFriendRichPresence(fid);
                _entries.Add(new Entry { SteamId = fid.m_SteamID, Name = Session.Persona(fid), Hosts = Session.FriendHosts(fid.m_SteamID), Friend = true });
            }
            CollectGames();
        }

        private static Entry Selected()
        {
            if (!_selAny) return null;
            foreach (var e in _entries)
                if (IsSel(e)) return e;
            return null;
        }

        private static bool IsSel(Entry e)
        {
            if (!_selAny) return false;
            if (!Session.InGame) return e.SteamId == _selSteam;
            return _selSaved ? e.Saved != null && e.SteamId == _selSteam : e.Saved == null && e.PlayerId == _selPlayer;
        }

        internal static void SelectTile(int i)
        {
            int k = _page * _tiles.Count + i;
            if (k >= _entries.Count) return;
            var e = _entries[k];
            _selAny = true; _selSteam = e.SteamId; _selPlayer = e.PlayerId; _selSaved = e.Saved != null; _addressMode = false;
            if (_askYes != null) No();
            _confirm.SetActive(false); _message = "";
            Refresh();
            if (!Session.InGame && e.Hosts != null && e.Hosts.Locked) _input.ActivateInputField();
        }

        // ---- the screen
        internal static void Refresh()
        {
            _refreshAt = Time.unscaledTime + 1f;
            Collect();
            var c = Mp.Client;
            bool connecting = c != null && !c.Ready;
            bool inGame = Session.InGame;
            bool host = Mp.Server != null;
            bool world = DataFromMenuScript.s != null && !DataFromMenuScript.s.mainmenu && mainscript.s != null && mainscript.s.player != null;

            _title.text = "Multiplayer";
            int hosting = 0; foreach (var e in _entries) if (e.Hosts != null) hosting++;
            int playing = 0, away = 0; foreach (var e in _entries) if (e.Saved != null) away++; else playing++;
            _count.text = inGame ? "Players: " + playing + "/" + MpServer.MaxPlayers + (away > 0 ? ", saved: " + away : "") : "Games: " + hosting;

            // tapes
            int per = _tiles.Count, pages = Math.Max(1, (_entries.Count + per - 1) / per);
            if (_page >= pages) _page = pages - 1;
            for (int i = 0; i < per; i++)
            {
                var tile = _tiles[i];
                int k = _page * per + i;
                bool on = inGame && k < _entries.Count && !connecting;   // the players; games are lines (DrawBrowser)
                if (tile.Go.activeSelf != on) tile.Go.SetActive(on);
                if (!on) continue;
                var e = _entries[k];
                string name = e.Name + (e.P != null && e.P.Host ? "  (host)" : "") + (e.P != null && e.P.Me ? "  (you)" : "");
                if (!inGame && e.Hosts == null) name += "  — not hosting";
                if (e.Saved != null) name += "  — away";
                tile.Name.text = name;
                bool sel = IsSel(e);
                tile.Name.color = sel ? new Color32(0xC8, 0xFF, 0xC8, 0xFF) : new Color32(0xFF, 0xFF, 0xFF, 0xC8);   // the save screen's selected save: green
                var av = Avatars.Get(e.SteamId);
                tile.Img.sprite = av != null ? av : _noImage;
                tile.Img.color = (!inGame && e.Hosts == null) || e.Saved != null ? new Color(1f, 1f, 1f, 0.45f) : Color.white;
            }
            Show(_up, inGame && _page > 0); Show(_down, inGame && _page < pages - 1);
            DrawBrowser(!inGame && !connecting);

            var sel2 = Selected();
            // the friend picked stopped playing: the screen fell back to "Host", with their password still typed in
            if (_selAny && sel2 == null && !inGame && !connecting) { _selAny = false; _input.text = ""; }
            string msg = _message;
            Show(_kick, false); Show(_mute, false); Show(_secondary, false);
            Show(_visibility, host || world && !inGame && !connecting && !_addressMode && sel2 == null, "Open to: " + VisibilityNames[(int)(host ? Mp.Server.Visibility : HostVisibility)]);
            bool showInput = false; string placeholder = "";

            if (connecting)
            {
                Card(Session.LastJoinSteamId != 0 ? KnownName(Session.LastJoinSteamId) : Session.LastJoinAddress ?? "", "",
                     "Joining…", c.MyId > 0 ? "Loading the host's world" : "Connecting", "", "", "");
                Show(_primary, true, "Cancel");
            }
            else if (inGame && sel2?.Saved != null)
            {
                // a saved player who is away (the host's list): what waits for them, and Forget
                var a = sel2.Saved;
                double km = 0;
                if (world) { var me = Mp.LocalGlobal(); km = Math.Sqrt((me.x - a.G.x) * (me.x - a.G.x) + (me.z - a.G.z) * (me.z - a.G.z)) / 1000.0; }
                Card(a.Name, "Saved", "Away: not in the game now",
                     a.Dead ? "Died last time: comes back fresh" : "Comes back where they left" + (world ? " (" + (km < 1 ? "under 1 km" : km.ToString("F0") + " km") + " from you)" : ""),
                     a.Dead ? "Their things lie where they fell" : "Carries " + a.Items + (a.Items == 1 ? " thing" : " things") + (a.Worn > 0 ? " (" + a.Worn + " worn)" : ""),
                     "Forget: they join as new next time,", a.Items > 0 && !a.Dead ? "and what they carry is gone." : "");
                Show(_kick, !_confirm.activeSelf, "Forget");
                Show(_primary, true, host ? "Stop hosting" : "Leave");
            }
            else if (inGame)
            {
                var p = sel2?.P ?? Session.Players().Find(x => x.Me);
                if (p != null)
                {
                    bool talking = p.Me ? Voice.Sending : Voice.Talking(p.Id);
                    bool muted = !p.Me && p.SteamId != 0 && Voice.Muted.Contains(p.SteamId);
                    string role = (p.Me ? (host ? "You host this game" : "You") : p.Host ? "Hosts this game" : "Player")
                                + (talking ? "  <color=#2E7D32>talking</color>" : muted ? "  <color=#B03030>muted</color>" : "");
                    if (p.Me)
                        Card(p.Name, p.Host ? "Host" : p.Ping >= 0 ? p.Ping + " ms" : "", role,
                             "Chat: " + ChatKey(), "Talk: " + TalkKey(), host && Mp.Server.Code != null ? "Join code: <b>" + Mp.Server.Code + "</b>" : "Voice: " + VoiceModeText(),
                             host ? (Mp.Server.Password.Length > 0 ? "Password: yes" : "Password: none") : "");
                    else
                        Card(p.Name, p.Host ? "Host" : p.Ping >= 0 ? p.Ping + " ms" : "", role, "", "", "", "");
                    if (p.Me && host && Mp.Server.Code != null) Show(_secondary, true, "Copy join code");
                    if (!p.Me)
                    {
                        Show(_mute, true, muted ? "Unmute" : "Mute");
                        if (host) Show(_kick, !_confirm.activeSelf, "Kick");   // the game hides Delete while its Yes/No shows (in its place)
                    }
                }
                Show(_primary, true, host ? "Stop hosting" : "Leave");
                if (!host) Show(_secondary, true, SessionSettingsPolicy.JoinByAddress);
            }
            else if (_addressMode)
            {
                Card("Join by code", "", "Type or paste the host's join code,", "e.g. K7QF-2M9X-4TRD. You don't have", "to be Steam friends.", "Or an address, e.g. on your network:", "203.0.113.5:27070");
                showInput = true; placeholder = "Join code or IP:port";
                Show(_primary, true, "Join");
                Show(_secondary, true, "Back to games");
            }
            else if (sel2 != null)
            {
                var h = sel2.Hosts;
                // the Hello refuses another release even with the same protocol: the list says so before Join (JoinChecks)
                bool compatible = h != null && JoinChecks.LobbyCompatible(h.Protocol, h.Version, Protocol.Version, Plugin.Version);
                Card(sel2.Name, h != null ? h.Players + "/" + h.Max : "",
                     h != null ? "Hosting a game" : "Playing, not hosting",
                     h == null ? "" : compatible ? "TLD Revamp " + Esc(h.Version) : "<color=#B03030>Needs TLD Revamp " + Esc(h.Version) + "</color>",
                     h == null ? "" : h.Locked ? "Password: yes" : "Password: none",
                     h != null && h.HasMode ? GameMode.Describe(h.Mode) : "", h != null && h.HasMode ? "(you play by the host's mode)" : "");
                showInput = h != null && h.Locked; placeholder = "Password";
                Show(_primary, h != null, "Join");
                if (h != null) _primary.interactable = compatible;
                Show(_secondary, true, JoinByCodeLabel);
            }
            else
            {
                // the right-hand label says what friends see: the card read as "you host" (Volkan, 2026-11-11)
                Card(Session.MyName(), "Not hosting", world ? "Host this game." : "Start or load a game first,",
                     world ? VisibilityCard[(int)HostVisibility][0] : "then host it from this menu.",
                     world ? VisibilityCard[(int)HostVisibility][1] : "", "Games you can join are listed", "on the left: pick one.");
                showInput = world; placeholder = "Password (optional)";
                Show(_primary, world, "Host");
                Show(_secondary, true, JoinByCodeLabel);
            }
            if (!_primary.gameObject.activeSelf || connecting || inGame || _addressMode || sel2 == null) _primary.interactable = true;
            if (!inGame && !connecting) Show(_mute, true, "Refresh");
            // The session-settings panel is the JOINER's window into the host's policy. The label used to be put
            // on the SHARED secondary button and only behind a saved-player condition (`sel2?.Saved != null`),
            // so a joiner never saw it; and the shared button's action was taken over by the panel, which cost
            // the host its "Join by address". The DEDICATED settings button carries the label now, and the
            // shared button keeps its own action.
            if (inGame && _settingsButton != null) Show(_settingsButton.GetComponent<Button>(), true, SessionSettingsPolicy.SettingsButtonLabel(_settingsOpen));
            RefreshSessionSettings(inGame);
            if (_input.gameObject.activeSelf != showInput) _input.gameObject.SetActive(showInput);
            if (_inputPlaceholder != null && _inputPlaceholder.text != placeholder) _inputPlaceholder.text = placeholder;
            _input.contentType = placeholder.StartsWith("Password") ? TMP_InputField.ContentType.Password : TMP_InputField.ContentType.Standard;
            if (_confirm.activeSelf && _askYes == null && !(inGame && Mp.Server != null && Selected() != null && (Selected().Saved != null || (Selected().P != null && !Selected().P.Me)))) _confirm.SetActive(false);   // the player left (or came back) meanwhile
            _notice.Edge = _messageGood && msg == _message ? NoticePaper.Good : NoticePaper.Problem;
            _msg.gameObject.SetActive(msg.Length > 0 && !_kick.gameObject.activeSelf && !_confirm.activeSelf);
            if (msg.Length > 0) _msg.text = msg;
            if (Session.PendingError != null) ShowJoinError(Session.PendingError);
            RefreshJoinError();
        }

        private static readonly Vector3[] _corners = new Vector3[4];
        private static float _cardRightSize;
        private static void Card(string name, string right, params string[] lines)
        {
            // "Not hosting" beside a name: at the band's full size it left the name six letters
            _cardRight.fontSize = right != null && right.Length > 8 ? _cardRightSize * .6f : _cardRightSize;
            _cardName.text = Esc(name); _cardRight.text = right;
            // the name stops short of the right-hand text (the ping): it shrinks, then ends in "…"
            float m = 0f;
            if (!string.IsNullOrEmpty(right))
            {
                var nr = (RectTransform)_cardName.transform; var rr = (RectTransform)_cardRight.transform;
                rr.GetWorldCorners(_corners);
                float textLeft = nr.InverseTransformPoint(_corners[2]).x - _cardRight.GetPreferredValues(right).x;   // right-aligned
                m = Mathf.Max(0f, nr.rect.xMax - textLeft + 30f);
            }
            _cardName.margin = new Vector4(0f, 0f, m, 0f);
            for (int i = 0; i < _cardLines.Count; i++) _cardLines[i].text = i < lines.Length ? lines[i] : "";
        }

        private static string Esc(string s) => (s ?? "").Replace("<", "‹").Replace(">", "›");
        private static string ChatKey() => Keys.Bound(inputscript.IN.multiplayerchat) ? "Enter / " + Keys.Name(inputscript.IN.multiplayerchat) : "Enter";
        private static string TalkKey() => (Voice.Setting == Voice.Mode.OpenMic ? "open mic" : Voice.Setting == Voice.Mode.Off ? "off" : "hold " + (Keys.Bound(inputscript.IN.voicechat) ? Keys.Name(inputscript.IN.voicechat) : "K")) +
                                            (Voice.Setting != Voice.Mode.Off && Voice.EveryoneKey > 0 ? ", everyone: hold " + Voice.EveryoneKeyName : "");
        private static string VoiceModeText() => Voice.Setting == Voice.Mode.PushToTalk ? "push to talk" : Voice.Setting == Voice.Mode.OpenMic ? "open mic" : "off (Settings → Revamp)";

        /// The button that opens the field for a join code or an address.
        private const string JoinByCodeLabel = "Join by code";

        /// A host joined by code is often no friend: Steam may not know their name yet.
        private static string KnownName(ulong steamId)
        {
            string name = Session.Persona(new CSteamID(steamId));
            return string.IsNullOrEmpty(name) || name == "[unknown]" ? "The host" : name;
        }

        // ---- actions
        internal static void Primary()
        {
            _message = "";
            try
            {
                var c = Mp.Client;
                if (c != null && !c.Ready) { Mp.Stop(); }
                else if (Session.InGame) { Session.Leave(); if (DataFromMenuScript.s != null && DataFromMenuScript.s.mainmenu) Close(); }
                else if (_addressMode)
                {
                    string addr = _input.text.Trim();
                    if (addr.Length == 0) { _message = "Enter a join code first."; }
                    else if (Mp.JoinByCode(addr)) { }
                    else if (JoinCode.LooksLikeCode(addr)) { _message = "That isn't a join code. Check it for a typo."; _input.SetTextWithoutNotify(addr); Refresh(); return; }
                    else { if (addr.IndexOf(':') < 0) addr += ":27070"; Session.LastJoinAddress = addr; Session.LastJoinSteamId = 0; Mp.Join(addr); }
                }
                else
                {
                    var e = Selected();
                    if (e != null && e.Hosts != null) { Session.LastJoinSteamId = e.SteamId; Session.LastJoinAddress = null; Mp.JoinFriend(e.SteamId, _input.text); }
                    else if (e == null) { string password = _input.text.Trim(); if (password.Length == 0) password = SessionSettingsDefaults.Password; Mp.Host(27070, password); _selAny = false; }
                }
            }
            catch (JoinErrorException je) { Plugin.Log.LogWarning("MpScreen: join can't start: " + je.Error.Code); Session.Failed(je.Error); }
            catch (Exception ex) { Plugin.Log.LogError("MpScreen: " + ex); _message = ex.Message; }
            _input.SetTextWithoutNotify("");
            Refresh();
        }

        internal static void Secondary()
        {
            // The shared button keeps its OWN action ("Join by address"): it used to be routed to the settings
            // panel, which is what took "Join by address" away. The dedicated settings button opens the panel.
            // The host, who has nobody to join, copies the join code with it.
            if (Mp.Server != null)
            {
                if (Mp.Server.Code == null) return;
                GUIUtility.systemCopyBuffer = Mp.Server.Code;
                _message = "Join code copied."; _messageGood = true;
                Refresh();
                return;
            }
            _addressMode = !_addressMode; _selAny = false; _message = "";
            _input.SetTextWithoutNotify("");
            Refresh();
            if (_addressMode) _input.ActivateInputField();
        }

        internal static void MuteOrRefresh()
        {
            if (!Session.InGame) { _friendsAt = -10f; AskGames(); Refresh(); return; }
            var e = Selected();
            if (e == null || e.P == null || e.P.Me || e.SteamId == 0) return;
            if (!Voice.Muted.Remove(e.SteamId)) Voice.Muted.Add(e.SteamId);
            Refresh();
        }

        internal static void AskKick()
        {
            var e = Selected();
            if (e == null || Mp.Server == null || (e.Saved == null && (e.P == null || e.P.Me))) return;
            _confirmText.text = e.Saved != null ? "Forget " + Esc(e.Name) + "?" : "Kick " + Esc(e.Name) + "?";
            _confirm.SetActive(true);
            _kick.gameObject.SetActive(false);
        }

        /// A yes/no question in the screen's confirm row (opened if closed).
        public static void Ask(string text, Action yes, Action no)
        {
            // in a world the screen lives in the pause menu, and closes with it (answering no): a join started with the
            // pause menu shut (a Steam invite, a test's `mp joinid`) got "no" before the question was ever seen
            // The question opens the pause menu first.
            bool inWorld = DataFromMenuScript.s != null && !DataFromMenuScript.s.mainmenu && mainscript.s != null;
            if (inWorld && !mainscript.s.pauseMenuOpen) { try { mainscript.s.OpenMenuWithEscape(); } catch (Exception e) { Plugin.Log.LogWarning("MpScreen.Ask: pause menu: " + e.Message); } }
            if (!IsOpen) Open();
            if (_confirm == null) { no?.Invoke(); return; }
            _askYes = yes; _askNo = no;
            _confirmText.text = Esc(text);
            _confirm.SetActive(true);
            _kick.gameObject.SetActive(false);
        }
        private static Action _askYes, _askNo;
        internal static string PendingQuestion => _askYes != null ? _confirmText?.text : null;

        /// Test (bridge `mp ask [yes|no]`): the open question's text, or answer it as the buttons do.
        public static string AskProbe(string answer)
        {
            string text = _askYes != null && _confirmText != null ? _confirmText.text : "";
            if (answer == "yes" && _askYes != null) Yes();
            else if (answer == "no" && _askYes != null) No();
            return "{\"open\":" + (text.Length > 0 ? "true" : "false") + ",\"text\":" + Json.Str(text) + "}";
        }

        internal static void Yes()
        {
            var a = _askYes; _askYes = null; _askNo = null;
            if (a == null) { DoKick(); return; }
            _confirm.SetActive(false);
            a();
            Refresh();
        }

        internal static void No()
        {
            var a = _askNo; _askYes = null; _askNo = null;
            _confirm.SetActive(false);
            a?.Invoke();
            Refresh();
        }

        private static void DoKick()
        {
            _confirm.SetActive(false);
            var e = Selected();
            if (e == null || Mp.Server == null) return;
            if (e.Saved != null) { if (PlayerSave.Forget(e.SteamId)) { _message = e.Name + " was forgotten."; _messageGood = true; _selAny = false; } }
            else if (e.P != null && Mp.Server.Kick(e.PlayerId)) { _message = e.Name + " was kicked."; _messageGood = true; _selAny = false; }
            Refresh();
        }

        /// Test: the pointer on session-settings row `row` (-1: off it), as SettingHover does; the note's text after.
        internal static string HoverSettingRow(int row)
        {
            if (_settingsNote == null) return null;
            _settingsNote.text = row >= 0 && row < SettingsHelp.Length ? SettingsHelp[row] : SettingsNote;
            return _settingsNote.text;
        }

        private sealed class SettingHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            public Action Enter, Exit;
            public void OnPointerEnter(PointerEventData eventData) => Enter?.Invoke();
            public void OnPointerExit(PointerEventData eventData) => Exit?.Invoke();
        }
    }

    /// Steam profile pictures as sprites (cached; Steam loads a picture it doesn't have yet in the background).
    public static class Avatars
    {
        private static readonly Dictionary<ulong, Sprite> _cache = new Dictionary<ulong, Sprite>();
        private static readonly Dictionary<ulong, float> _asked = new Dictionary<ulong, float>();

        public static Sprite Get(ulong steamId)
        {
            if (steamId == 0 || !SteamTransport.SteamReady) return null;
            if (_cache.TryGetValue(steamId, out var s)) return s;
            if (_asked.TryGetValue(steamId, out float at) && Time.unscaledTime - at < 1f) return null;
            _asked[steamId] = Time.unscaledTime;
            try
            {
                int h = SteamFriends.GetLargeFriendAvatar(new CSteamID(steamId));
                if (h <= 0) { if (h == 0) SteamFriends.RequestUserInformation(new CSteamID(steamId), false); return null; }   // -1: still loading
                if (!SteamUtils.GetImageSize(h, out uint w, out uint hh) || w == 0 || hh == 0) return null;
                var buf = new byte[w * hh * 4];
                if (!SteamUtils.GetImageRGBA(h, buf, buf.Length)) return null;
                // Steam's rows run top to bottom, a texture's bottom to top
                var flipped = new byte[buf.Length]; int row = (int)w * 4;
                for (int y = 0; y < hh; y++) Buffer.BlockCopy(buf, y * row, flipped, ((int)hh - 1 - y) * row, row);
                var tex = new Texture2D((int)w, (int)hh, TextureFormat.RGBA32, false);
                tex.LoadRawTextureData(flipped); tex.Apply(false, true);
                s = Sprite.Create(tex, new Rect(0, 0, w, hh), new Vector2(0.5f, 0.5f));
                _cache[steamId] = s;
                return s;
            }
            catch (Exception e) { Plugin.Log.LogWarning("avatar: " + e.Message); return null; }
        }
    }
}
