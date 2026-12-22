using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TLDRevamp.Net
{
    /// The game browser: outside a session the Multiplayer screen lists games, one line each, where it shows the players'
    /// pictures during one. Friends' games (rich presence) and public ones (LobbyDirectory) are one list; picking a line
    /// fills the note card on the right, and Join works as it does for a friend. RevaMP games only.
    public static partial class MpScreen
    {
        private const float RowH = 104f, AskEveryS = 30f;
        private const int MaxRows = 100;

        private sealed class Row { public GameObject Go; public Button B; public Image Paper, Edge, Picture; public TextMeshProUGUI Name, Info, Ping, Tag, Initials; public ulong Id; }
        private static readonly List<Row> _rowsUi = new List<Row>();
        private static GameObject _browser; private static RectTransform _rowsParent;
        private static TMP_InputField _search; private static Button _onlyJoinable; private static TextMeshProUGUI _browserNote;
        private static int _show; private static readonly string[] ShowNames = { "Show: all", "Show: joinable", "Show: friends" }; private static float _askedAt = -AskEveryS;

        private static void BuildBrowser(Transform t)
        {
            _rowsUi.Clear();
            _browser = new GameObject("TLDRevampGames", typeof(RectTransform));
            _browser.transform.SetParent(t, false);
            var frame = (RectTransform)_browser.transform; frame.anchorMin = new Vector2(.5f, 0f); frame.anchorMax = new Vector2(.5f, 1f); frame.pivot = new Vector2(.5f, .5f);
            frame.sizeDelta = new Vector2(1920f, 0f); frame.anchoredPosition = Vector2.zero;

            _search = UnityEngine.Object.Instantiate(_input.gameObject, frame, false).GetComponent<TMP_InputField>();
            _search.name = "TLDRevampSearch";
            _search.onValueChanged = new TMP_InputField.OnChangeEvent(); _search.onSelect = new TMP_InputField.SelectionEvent(); _search.onDeselect = new TMP_InputField.SelectionEvent();
            _search.onEndEdit = new TMP_InputField.SubmitEvent(); _search.onSubmit = new TMP_InputField.SubmitEvent();
            _search.contentType = TMP_InputField.ContentType.Standard; _search.characterLimit = 32; _search.SetTextWithoutNotify("");
            if (_search.placeholder is TMP_Text ph) { ph.gameObject.SetActive(true); ph.text = "Search by host..."; ph.fontStyle = FontStyles.Italic; }
            _search.onValueChanged.AddListener(_ => Refresh());
            _search.gameObject.SetActive(true);
            ModsScreen.TopLeft((RectTransform)_search.transform, 80f, 122f, 520f, 80f);

            _onlyJoinable = UnityEngine.Object.Instantiate(_primary.gameObject, frame, false).GetComponent<Button>();
            _onlyJoinable.name = "TLDRevampOnlyJoinable"; _onlyJoinable.onClick = new Button.ButtonClickedEvent();
            _onlyJoinable.onClick.AddListener(() => { _show = (_show + 1) % ShowNames.Length; Refresh(); });
            _onlyJoinable.gameObject.SetActive(true); _onlyJoinable.interactable = true;
            ModsScreen.TopLeft((RectTransform)_onlyJoinable.transform, 620f, 120f, 420f, 84f);

            var list = (RectTransform)new GameObject("List", typeof(RectTransform)).transform; list.SetParent(frame, false);
            list.anchorMin = Vector2.zero; list.anchorMax = Vector2.one; list.offsetMin = new Vector2(80f, 135f); list.offsetMax = new Vector2(-540f, -222f);
            _rowsParent = ModsScreen.ScrollColumn(list, 10f);

            _browserNote = ModsScreen.NewText(list, _cardLines[0], 34f, Color.white, TextAlignmentOptions.Center, "Nothing");
            _browserNote.fontStyle = FontStyles.Bold; _browserNote.enableWordWrapping = true;
            var nr = _browserNote.rectTransform; nr.anchorMin = new Vector2(0f, 1f); nr.anchorMax = Vector2.one; nr.pivot = new Vector2(.5f, 1f); nr.offsetMin = new Vector2(100f, -300f); nr.offsetMax = new Vector2(-100f, -60f);
            _browser.SetActive(false);
        }

        /// Friends who host or play, and public games: friends first, then what can be joined, by ping.
        private static void CollectGames()
        {
            if (Time.unscaledTime - _askedAt > AskEveryS) AskGames();
            LobbyDirectory.CheckTimeout();
            string search = _search != null ? _search.text.Trim() : "";
            var byId = new Dictionary<ulong, Entry>();
            foreach (var e in _entries) byId[e.SteamId] = e;   // the friends, collected before
            foreach (var l in LobbyInfo.Arrange(LobbyDirectory.Found, Protocol.Version, Plugin.Version, DevHooks.SameAccount?.Invoke() ?? false ? 0 : Mp.MySteamId()))
            {
                var h = new Session.Hosted { Protocol = l.Protocol, Locked = l.Locked, Players = l.Players, Max = l.Max, Version = l.Version, Hardcore = l.Hardcore, Mods = l.Mods, PingMs = l.PingMs, Public = true };
                if (GameMode.FromCode(l.Mode, out var m)) { h.HasMode = true; h.Mode = m; }
                if (!byId.TryGetValue(l.HostId, out var e)) _entries.Add(byId[l.HostId] = new Entry { SteamId = l.HostId, Name = l.HostName, Hosts = h });
                // A friend: Steam itself says whether they host and how (their presence). The listing only adds what the presence
                // doesn't have, because anyone can write any host's account into a listing.
                else if (e.Friend) { if (e.Hosts != null) { e.Hosts.Hardcore = l.Hardcore; e.Hosts.Mods = l.Mods; e.Hosts.PingMs = l.PingMs; e.Hosts.Public = true; } }
                else if (e.Hosts != null) e.Hosts = h;
            }
            _entries.RemoveAll(e => search.Length > 0 && (e.Name ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0 || _show == 1 && !CanJoin(e.Hosts) || _show == 2 && !e.Friend);
            _entries.Sort((a, b) =>
            {
                int c = Rank(a).CompareTo(Rank(b));
                if (c == 0) c = Ping(a).CompareTo(Ping(b));
                if (c == 0) c = (b.Hosts?.Players ?? 0).CompareTo(a.Hosts?.Players ?? 0);
                if (c == 0) c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                return c != 0 ? c : a.SteamId.CompareTo(b.SteamId);
            });
            if (_entries.Count > MaxRows) _entries.RemoveRange(MaxRows, _entries.Count - MaxRows);
        }

        private static bool CanJoin(Session.Hosted h) => h != null && h.Players < h.Max && JoinChecks.LobbyCompatible(h.Protocol, h.Version, Protocol.Version, Plugin.Version);
        private static int Rank(Entry e) => e.Hosts == null ? 4 : (CanJoin(e.Hosts) ? 0 : 2) + (e.Friend ? 0 : 1);
        private static int Ping(Entry e) => e.Hosts == null || e.Hosts.PingMs < 0 ? int.MaxValue : e.Hosts.PingMs;

        private static void AskGames() { _askedAt = Time.unscaledTime; LobbyDirectory.Request(); }

        private static void DrawBrowser(bool on)
        {
            if (_browser.activeSelf != on) _browser.SetActive(on);
            if (!on) return;
            Label(_onlyJoinable, ShowNames[_show]);
            for (int i = 0; i < Math.Max(_entries.Count, _rowsUi.Count); i++)
            {
                if (i >= _rowsUi.Count) _rowsUi.Add(NewRow());
                var r = _rowsUi[i];
                bool shown = i < _entries.Count;
                if (r.Go.activeSelf != shown) r.Go.SetActive(shown);
                if (shown) Fill(r, _entries[i]);
            }
            // friends who only play are lines too: the note goes under them
            int hosts = 0; foreach (var e in _entries) if (e.Hosts != null) hosts++;
            _browserNote.rectTransform.anchoredPosition = new Vector2(0f, -60f - Math.Min(3, _entries.Count) * (RowH + 10f));
            string note = hosts > 0 || _entries.Count > 3 ? "" : LobbyDirectory.Problem.Length > 0 ? LobbyDirectory.Problem : LobbyDirectory.Busy ? "Looking for games…"
                : _search.text.Trim().Length > 0 || _show == 1 ? "No game matches." : _show == 2 ? "None of your friends are hosting right now." : "No games right now. Host one, or join with a friend's code.";
            if (_browserNote.text != note) _browserNote.text = note;
        }

        private static void Fill(Row r, Entry e)
        {
            var h = e.Hosts; bool can = CanJoin(h), sel = IsSel(e);
            r.Id = e.SteamId;
            Set(r.Name, Esc(e.Name));
            Set(r.Info, h == null ? "Playing, not hosting" : string.Join("   ·   ", Facts(h)));
            Set(r.Ping, h == null || h.PingMs < 0 ? "" : h.PingMs + " ms");
            Set(r.Tag, e.Friend ? "Friend" : "");
            float tagRight = r.Ping.text.Length > 0 ? 170f : 24f;
            if (r.Tag.rectTransform.offsetMax.x != -tagRight) ModsScreen.Band(r.Tag.rectTransform, 850f, tagRight, 6f, 50f);
            float a = can ? 1f : .6f;
            r.Name.alpha = a; r.Info.alpha = a;
            r.Paper.color = sel ? new Color32(0xE6, 0xFF, 0xD2, 0xFF) : can ? new Color32(0xFF, 0xF3, 0xD0, 0xFF) : new Color32(0xD8, 0xCF, 0xB4, 0xFF);
            var edge = sel ? NoticePaper.Good : new Color(0f, 0f, 0f, 0f); if (r.Edge.color != edge) r.Edge.color = edge;
            // pictures of friends only: a stranger's would be asked from Steam for every line
            var av = e.Friend ? Avatars.Get(e.SteamId) : null;
            if (r.Picture.sprite != av) r.Picture.sprite = av;
            r.Picture.color = av != null ? new Color(1f, 1f, 1f, a) : TileColours[(int)(e.SteamId % (ulong)TileColours.Length)];
            Set(r.Initials, av != null ? "" : Esc(ModList.Initials(e.Name ?? "?")));
        }

        private static List<string> Facts(Session.Hosted h)
        {
            var f = new List<string> { h.Players + "/" + h.Max + (h.Players >= h.Max ? " full" : h.Max == 1 ? " player" : " players") };
            if (h.Locked) f.Add("Password");
            if (h.Hardcore) f.Add("Hardcore");
            if (h.Mods > 0) f.Add(h.Mods == 1 ? "1 mod" : h.Mods + " mods");
            f.Add(JoinChecks.LobbyCompatible(h.Protocol, h.Version, Protocol.Version, Plugin.Version) ? "RevaMP " + JoinChecks.BaseVersionOf(h.Version)
                : "<color=#B03030>needs RevaMP " + Esc(h.Version) + "</color>");
            return f;
        }

        private static readonly Color[] TileColours =
        {
            new Color32(0xC0, 0x81, 0x58, 0xFF), new Color32(0x86, 0x8E, 0x44, 0xFF), new Color32(0x3E, 0x7C, 0x7B, 0xFF), new Color32(0x7A, 0x5C, 0x8E, 0xFF), new Color32(0x4C, 0x6E, 0x9E, 0xFF),
        };

        private static void Set(TextMeshProUGUI t, string s) { if (t.text != s) t.text = s; }

        private static Row NewRow()
        {
            var go = new GameObject("Game", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            go.transform.SetParent(_rowsParent, false);
            go.GetComponent<LayoutElement>().preferredHeight = RowH; go.GetComponent<LayoutElement>().minHeight = RowH;
            var r = new Row { Go = go, B = go.GetComponent<Button>(), Paper = go.GetComponent<Image>() };
            r.Paper.sprite = _paper; r.Paper.type = Image.Type.Simple;
            r.B.targetGraphic = r.Paper; r.B.navigation = new Navigation { mode = Navigation.Mode.None };
            r.B.onClick.AddListener(() => SelectGame(r.Id));
            var rt = (RectTransform)go.transform;
            Image Piece(string name) { var g = new GameObject(name, typeof(RectTransform), typeof(Image)); g.transform.SetParent(rt, false); var i = g.GetComponent<Image>(); i.raycastTarget = false; return i; }
            r.Edge = Piece("Edge"); ModsScreen.TopLeft(r.Edge.rectTransform, 0f, 0f, 10f, RowH);
            r.Picture = Piece("Picture"); r.Picture.preserveAspect = true; ModsScreen.TopLeft(r.Picture.rectTransform, 22f, 10f, 84f, 84f);
            TextMeshProUGUI Words(string name, float size, TextAlignmentOptions al, float left, float right, float top, float height)
            {
                var x = ModsScreen.NewText(rt, _cardLines[0], size, new Color32(0x32, 0x32, 0x32, 0xFF), al, name);
                ModsScreen.Band(x.rectTransform, left, right, top, height); x.enableAutoSizing = true; x.fontSizeMax = size; x.fontSizeMin = 20f; return x;
            }
            r.Initials = ModsScreen.NewText(r.Picture.transform, _cardLines[0], 40f, Color.white, TextAlignmentOptions.Center, "Initials"); r.Initials.fontStyle = FontStyles.Bold;
            ModsScreen.TopLeft(r.Initials.rectTransform, 0f, 0f, 84f, 84f);
            r.Name = Words("Name", 40f, TextAlignmentOptions.MidlineLeft, 126f, 330f, 6f, 50f); r.Name.fontStyle = FontStyles.Bold;
            r.Info = Words("Info", 27f, TextAlignmentOptions.MidlineLeft, 126f, 24f, 56f, 40f);
            r.Picture.transform.SetAsLastSibling();   // the line's first text is its host's name
            r.Tag = Words("Tag", 28f, TextAlignmentOptions.MidlineRight, 900f, 170f, 6f, 50f); r.Tag.color = NoticePaper.Good; r.Tag.fontStyle = FontStyles.Bold;
            r.Ping = Words("Ping", 32f, TextAlignmentOptions.MidlineRight, 1100f, 24f, 6f, 50f); r.Ping.fontStyle = FontStyles.Bold;
            return r;
        }

        private static void SelectGame(ulong id)
        {
            var e = _entries.Find(x => x.SteamId == id);
            if (e == null) return;
            _selAny = true; _selSteam = id; _selPlayer = -1; _selSaved = false; _addressMode = false; _message = "";
            _input.SetTextWithoutNotify("");
            if (_askYes != null) No();
            _confirm.SetActive(false);
            Refresh();
            if (e.Hosts != null && e.Hosts.Locked) _input.ActivateInputField();
        }

        // ---- who can join: the host's choice, before hosting and while it runs
        internal static readonly string[] VisibilityNames = { "Private", "Friends only", "Public" };
        private static readonly string[] VisibilityHelp =
        {
            "Only people with your join code can join.", "Your Steam friends, and anyone with your join code.", "Everyone sees your game in the list.",
        };
        /// The same for the card before hosting, in its two lines.
        private static readonly string[][] VisibilityCard =
        {
            new[] { "Nobody sees it in the list:", "send your join code to play." }, new[] { "Your Steam friends see it here,", "others can use your join code." }, new[] { "Everyone sees it in the list.", "A password keeps strangers out." },
        };
        /// The choice for the next session; kept in the settings.
        public static Visibility HostVisibility = Visibility.FriendsOnly;

        private static void CycleVisibility()
        {
            HostVisibility = (Visibility)(((int)HostVisibility + 1) % VisibilityNames.Length);
            if (Mp.Server != null) Mp.Server.Visibility = HostVisibility;
            RevampSettings.Save();
            _message = VisibilityHelp[(int)HostVisibility]; _messageGood = true;
            Refresh();
        }
    }
}
