using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TLDRevamp.Net
{
    /// A mod's card (docs/plans/MOD-MENU-IMAGES.md): clicking a row's picture, name or text opens it over the list, made
    /// like the Versions and Settings cards (the Save/Load index card on a darker backdrop, the game's buttons and font).
    /// It shows what the mod looks like before it is installed: the catalog's screenshots (a big picture, the game's
    /// arrow buttons and a strip of thumbnails), the whole description, the numbers, and the row's own main button.
    /// Clicking the big picture fills the screen with it. Left/Right change the picture, Esc steps back.
    public static partial class ModsScreen
    {
        private static GameObject _detail, _enlarged;
        private static ModCatalog.Mod _detailFor;
        private static int _shot;
        private static TextMeshProUGUI _detailTitle, _detailText, _detailMeta, _detailCaption, _detailStatus, _enlargedCaption;
        private static RawImage _detailPicture, _enlargedPicture;
        private static RectTransform _detailFrame, _enlargedFrame;
        private static Button _detailPrimary, _detailPrev, _detailNext, _enlargedPrev, _enlargedNext;
        private static readonly List<RawImage> DetailThumbs = new List<RawImage>();
        private static readonly List<UnityEngine.UI.Outline> DetailThumbEdges = new List<UnityEngine.UI.Outline>();
        private static Button _arrowTemplate;
        private static bool _arrowLogged;
        private static RowState _detailState;
        private static string _detailShown;

        /// The rows' screenshot (look option B, for Volkan to choose): the first screenshot beside the row's text too.
        internal static bool RowShots;
        /// The rows' screenshots drawn now, filled as they arrive (DetailTick) without making the rows again.
        private static readonly List<KeyValuePair<RawImage, ModCatalog.Screenshot>> RowThumbs = new List<KeyValuePair<RawImage, ModCatalog.Screenshot>>();

        internal static bool DetailOpen => _detail != null && _detail.activeSelf;

        // the card's layout, on the 1920x1080 frame: the picture on the left, the text on the right
        private const float CardW = 1600f, CardH = 940f, Side = 50f, FrameW = 896f, FrameH = 504f, FrameTop = 120f,
            ArrowRow = 70f, StripCell = 140f, StripGap = 11f, ColumnGap = 40f;
        // the Save/Load backdrop's grey, solid: the picture's frame before the picture is in (and its letterbox)
        private static readonly Color FrameGrey = new Color32(0x32, 0x32, 0x32, 0xFF);
        // the Versions rows' brown edge (asked 2026-11-26), round the thumbnail shown now
        private static readonly Color Edge = new Color32(0x8A, 0x73, 0x45, 0xFF);

        private static void BuildDetail(Transform save)
        {
            _arrowTemplate = save.Find("ButtonUp")?.GetComponent<Button>();
            DetailThumbs.Clear(); DetailThumbEdges.Clear();
            _detail = new GameObject("ModCard", typeof(RectTransform));
            _detail.transform.SetParent(_list.transform, false); Stretch(_detail.transform);
            Backdrop(_detail.transform, new Color(0f, 0f, 0f, .55f));
            var card = (RectTransform)new GameObject("Card", typeof(RectTransform), typeof(Image)).transform;
            card.SetParent(_detail.transform, false); card.anchorMin = card.anchorMax = card.pivot = new Vector2(.5f, .5f);
            card.sizeDelta = new Vector2(CardW, CardH);
            var cImg = card.GetComponent<Image>(); cImg.sprite = _paper; cImg.type = Image.Type.Sliced; cImg.color = Paper;

            _detailTitle = NewText(card, _paperStyle, 50f, Ink, TextAlignmentOptions.MidlineLeft, "Title");
            Band(_detailTitle.rectTransform, Side, Side, 24f, 70f);

            // the big picture: a fixed frame from the start, the picture letterboxed inside it when it is in
            _detailFrame = (RectTransform)new GameObject("Picture", typeof(RectTransform), typeof(Image), typeof(Button)).transform;
            _detailFrame.SetParent(card, false); TopLeft(_detailFrame, Side, FrameTop, FrameW, FrameH);
            _detailFrame.GetComponent<Image>().color = FrameGrey;
            var frameButton = _detailFrame.GetComponent<Button>(); frameButton.transition = Selectable.Transition.None;
            frameButton.navigation = new Navigation { mode = Navigation.Mode.None };
            frameButton.onClick.AddListener(() => { if (Shots().Count > 0) Enlarge(true); });
            _detailPicture = new GameObject("Shot", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            _detailPicture.transform.SetParent(_detailFrame, false); _detailPicture.raycastTarget = false;
            _detailStatus = NewText(_detailFrame, _whiteStyle, 34f, new Color(1f, 1f, 1f, .8f), TextAlignmentOptions.Center, "Status");
            Stretch(_detailStatus.transform); _detailStatus.fontStyle = FontStyles.Bold;

            // under it: the game's arrows either side of the caption and the count
            float rowTop = FrameTop + FrameH + 12f;
            _detailPrev = Arrow(card, true, () => Step(-1)); TopLeft((RectTransform)_detailPrev.transform, Side, rowTop, ArrowRow, ArrowRow);
            _detailNext = Arrow(card, false, () => Step(1)); TopLeft((RectTransform)_detailNext.transform, Side + FrameW - ArrowRow, rowTop, ArrowRow, ArrowRow);
            _detailCaption = NewText(card, _paperStyle, 28f, Body, TextAlignmentOptions.Center, "Caption");
            TopLeft(_detailCaption.rectTransform, Side + ArrowRow + 16f, rowTop, FrameW - 2f * (ArrowRow + 16f), ArrowRow);

            // the strip: one thumbnail per screenshot, the one shown edged in the Versions rows' brown
            float stripTop = rowTop + ArrowRow + 14f, stripH = StripCell * 9f / 16f;
            for (int i = 0; i < ModCatalog.MaxScreenshots; i++)
            {
                int at = i;
                var cell = (RectTransform)new GameObject("Thumb " + (i + 1), typeof(RectTransform), typeof(Image), typeof(Button)).transform;
                cell.SetParent(card, false); TopLeft(cell, Side + i * (StripCell + StripGap), stripTop, StripCell, stripH);
                cell.GetComponent<Image>().color = FrameGrey;
                var edge = cell.gameObject.AddComponent<UnityEngine.UI.Outline>(); edge.effectColor = Edge; edge.effectDistance = new Vector2(3f, -3f);
                var b = cell.GetComponent<Button>(); b.transition = Selectable.Transition.None; b.navigation = new Navigation { mode = Navigation.Mode.None };
                b.onClick.AddListener(() => { _shot = at; _detailShown = null; });
                var raw = new GameObject("Picture", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
                raw.transform.SetParent(cell, false); Stretch(raw.transform); raw.raycastTarget = false;
                DetailThumbs.Add(raw); DetailThumbEdges.Add(edge);
            }

            // the text column: the whole description, then the numbers
            float colLeft = Side + FrameW + ColumnGap;
            _detailText = NewText(card, _paperStyle, 30f, Body, TextAlignmentOptions.TopLeft, "Description");
            TopLeft(_detailText.rectTransform, colLeft, FrameTop, CardW - colLeft - Side, 420f);
            _detailText.enableWordWrapping = true; _detailText.enableAutoSizing = true; _detailText.fontSizeMax = 30f; _detailText.fontSizeMin = 20f;
            _detailMeta = NewText(card, _paperStyle, 25f, Faded, TextAlignmentOptions.TopLeft, "Numbers");
            TopLeft(_detailMeta.rectTransform, colLeft, FrameTop + 440f, CardW - colLeft - Side, 200f);
            _detailMeta.enableWordWrapping = true;

            // the row's main button and Close, bottom right as on the Settings card
            var close = NewButton(card, "Close", ButtonGrey, 55f, CloseDetail);
            var cr = (RectTransform)close.transform; cr.anchorMin = cr.anchorMax = cr.pivot = new Vector2(1f, 0f);
            cr.anchoredPosition = new Vector2(-Side, 36f); cr.sizeDelta = new Vector2(300f, 88f);
            _detailPrimary = NewButton(card, "Install", ButtonGreen, 55f, () =>
            {
                if (_detailState.PrimaryDo == null) return;
                _detailState.PrimaryDo(); _shown = null; _detailShown = null; RefreshList();
            });
            var pr = (RectTransform)_detailPrimary.transform; pr.anchorMin = pr.anchorMax = pr.pivot = new Vector2(1f, 0f);
            pr.anchoredPosition = new Vector2(-Side - 300f - 20f, 36f); pr.sizeDelta = new Vector2(300f, 88f);
            _detail.SetActive(false);

            // the enlarged picture: the whole screen, darker, the arrows beside it and the caption under it
            _enlarged = new GameObject("ModPicture", typeof(RectTransform));
            _enlarged.transform.SetParent(_list.transform, false); Stretch(_enlarged.transform);
            // nearly opaque: the game blends its UI in linear colour, where 85% black still showed the card at ~40%
            Backdrop(_enlarged.transform, new Color(0f, 0f, 0f, .95f));
            var back = _enlarged.transform.GetChild(0).gameObject.AddComponent<Button>();   // a click beside the picture steps back
            back.transition = Selectable.Transition.None; back.navigation = new Navigation { mode = Navigation.Mode.None };
            back.onClick.AddListener(() => Enlarge(false));
            _enlargedFrame = (RectTransform)new GameObject("Frame", typeof(RectTransform)).transform;
            _enlargedFrame.SetParent(_enlarged.transform, false);
            _enlargedFrame.anchorMin = _enlargedFrame.anchorMax = _enlargedFrame.pivot = new Vector2(.5f, .5f);
            _enlargedFrame.sizeDelta = new Vector2(1600f, 900f); _enlargedFrame.anchoredPosition = new Vector2(0f, 40f);
            _enlargedPicture = new GameObject("Shot", typeof(RectTransform), typeof(RawImage), typeof(Button)).GetComponent<RawImage>();
            _enlargedPicture.transform.SetParent(_enlargedFrame, false);
            var shrink = _enlargedPicture.GetComponent<Button>(); shrink.transition = Selectable.Transition.None;
            shrink.navigation = new Navigation { mode = Navigation.Mode.None }; shrink.onClick.AddListener(() => Enlarge(false));
            _enlargedPrev = Arrow(_enlarged.transform, true, () => Step(-1));
            _enlargedNext = Arrow(_enlarged.transform, false, () => Step(1));
            foreach (var (b, x) in new[] { (_enlargedPrev, -870f), (_enlargedNext, 870f) })
            {
                var r = (RectTransform)b.transform; r.anchorMin = r.anchorMax = r.pivot = new Vector2(.5f, .5f);
                r.sizeDelta = new Vector2(84f, 84f); r.anchoredPosition = new Vector2(x, 40f); Corners(b, r.sizeDelta);
            }
            _enlargedCaption = NewText(_enlarged.transform, _whiteStyle, 34f, Color.white, TextAlignmentOptions.Center, "Caption");
            var ec = _enlargedCaption.rectTransform; ec.anchorMin = ec.anchorMax = ec.pivot = new Vector2(.5f, 0f);
            ec.sizeDelta = new Vector2(1600f, 60f); ec.anchoredPosition = new Vector2(0f, 24f); _enlargedCaption.fontStyle = FontStyles.Bold;
            _enlarged.SetActive(false);
            _detail.AddComponent<DetailKeys>();
        }

        /// One of the game's own arrow buttons (the Save/Load screen's page-up arrow) turned to point left or right.
        private static Button Arrow(Transform parent, bool left, Action onClick)
        {
            Button b;
            if (_arrowTemplate != null)
            {
                b = UnityEngine.Object.Instantiate(_arrowTemplate, parent, false);
                Quiet(b.gameObject);
                b.onClick = new Button.ButtonClickedEvent();
                foreach (var t in b.GetComponentsInChildren<TextMeshProUGUI>(true)) t.gameObject.SetActive(false);
                // The arrow is the game's own glyph (a legacy Text "ButtonUpText" holding an up triangle on the face): only
                // it is turned, so the face keeps the game's light from the right like every other button.
                var face = b.GetComponent<Graphic>();
                Graphic arrow = null;
                foreach (var g in b.GetComponentsInChildren<Graphic>(true))
                    if (g != face && !(g is TextMeshProUGUI)) { arrow = g; break; }
                if (arrow != null)
                {
                    var ar = arrow.rectTransform; var size = ar.rect.size;
                    // about the face's centre, whatever the glyph's own anchors and pivot, at the size it had
                    ar.anchorMin = ar.anchorMax = ar.pivot = new Vector2(.5f, .5f); ar.anchoredPosition = Vector2.zero; ar.sizeDelta = size;
                    ar.localEulerAngles = new Vector3(0f, 0f, left ? 90f : -90f);
                }
                if (!_arrowLogged)
                {
                    _arrowLogged = true;
                    var parts = new List<string>();
                    foreach (var g in b.GetComponentsInChildren<Graphic>(true))
                        parts.Add(g.name + ":" + g.GetType().Name + (g is Image im && im.sprite != null ? "(" + im.sprite.name + ")" : ""));
                    Plugin.Log.LogInfo("Mods card: arrow button from Save/Load ButtonUp: " + string.Join(", ", parts) + (arrow != null ? "; turned " + arrow.name : "; no glyph found"));
                }
            }
            else b = NewButton(parent, left ? "<" : ">", ButtonGrey, 40f, () => { });   // no Save/Load arrow to copy (never seen)
            b.name = left ? "Previous" : "Next";
            b.navigation = new Navigation { mode = Navigation.Mode.None };
            b.onClick.AddListener(() => onClick());
            return b;
        }

        private static List<ModCatalog.Screenshot> Shots() => _detailFor?.Screenshots ?? new List<ModCatalog.Screenshot>();

        internal static void OpenDetail(ModCatalog.Mod m)
        {
            if (m == null || _detail == null) return;
            _detailFor = m; _shot = 0; _detailShown = null;
            _detail.transform.SetAsLastSibling(); _detail.SetActive(true); _enlarged.SetActive(false);
            RefreshDetail();
        }

        private static void CloseDetail()
        {
            if (_enlarged != null) _enlarged.SetActive(false);
            if (_detail != null) _detail.SetActive(false);
            _detailFor = null;
        }

        private static void Enlarge(bool on)
        {
            if (on) { _enlarged.transform.SetAsLastSibling(); _enlarged.SetActive(true); }
            else _enlarged.SetActive(false);
            _detailShown = null;
        }

        private static void Step(int by)
        {
            int n = Shots().Count;
            if (n == 0) return;
            _shot = ((_shot + by) % n + n) % n; _detailShown = null;
        }

        /// The card's words and main button, from the same checks as the mod's row (RefreshList calls it).
        private static void RefreshDetail()
        {
            if (!DetailOpen || _detailFor == null) return;
            var m = _detailFor;
            _detailState = Describe(m, ModList.ForMod(m, ModStatsFetch.Stats));
            _detailTitle.text = _detailState.Head;
            _detailText.text = Esc(string.IsNullOrEmpty(m.Description) ? "No description." : m.Description) +
                (string.IsNullOrEmpty(_detailState.Note) ? "" : "\n\n" + Esc(_detailState.Note));
            _detailMeta.text = _detailState.Meta.Replace("     ·     ", "  ·  ");   // tags first, as on the row
            SetButton(_detailPrimary, _detailState.Primary, _detailState.PrimaryColour, _detailState.PrimaryOn);
        }

        /// Every frame while the list is open: the card's pictures as they arrive and as the player pages (no rebuild),
        /// and the rows' screenshots (option B).
        private static void DetailTick()
        {
            for (int i = RowThumbs.Count - 1; i >= 0; i--)
            {
                var r = RowThumbs[i];
                if (r.Key == null) { RowThumbs.RemoveAt(i); continue; }
                var t = ModImages.Thumb(r.Value);
                // an empty RawImage draws white: hidden until its picture is in (the box's grey shows meanwhile)
                if (r.Key.texture != t || r.Key.enabled != (t != null)) { r.Key.texture = t; r.Key.enabled = t != null; Fit(r.Key, t, (RectTransform)r.Key.transform.parent); }
            }
            if (!DetailOpen || _detailFor == null) return;
            var shots = Shots();
            int n = shots.Count;
            if (_shot >= n) _shot = 0;
            var shot = n > 0 ? shots[_shot] : null;
            // the picture shown and the ones either side are asked for every frame: those three stay decoded
            var full = ModImages.Full(shot);
            if (n > 1) { ModImages.Full(shots[(_shot + 1) % n]); ModImages.Full(shots[(_shot + n - 1) % n]); }
            string key = _shot + "|" + n + "|" + (full != null ? full.GetInstanceID() : 0) + "|" + _enlarged.activeSelf + "|" + ModImages.Version;
            if (key == _detailShown) return;
            _detailShown = key;

            _detailPicture.texture = full; _detailPicture.enabled = full != null;
            Fit(_detailPicture, full, _detailFrame);
            _detailStatus.text = n == 0 ? "No pictures yet" : full != null ? "" : ModImages.Failed(shot) ? "Picture could not be loaded" : "Loading picture...";
            string caption = n == 0 ? "" : (n > 1 ? (_shot + 1) + " / " + n : "") + (string.IsNullOrEmpty(shot.Caption) ? "" : (n > 1 ? "   ·   " : "") + Esc(shot.Caption));
            _detailCaption.text = caption;
            _detailPrev.gameObject.SetActive(n > 1); _detailNext.gameObject.SetActive(n > 1);
            for (int i = 0; i < DetailThumbs.Count; i++)
            {
                var cell = DetailThumbs[i].transform.parent.gameObject;
                cell.SetActive(i < n && n > 1);
                if (i >= n) continue;
                var t = ModImages.Thumb(shots[i]);
                DetailThumbs[i].texture = t; DetailThumbs[i].enabled = t != null;
                Fit(DetailThumbs[i], t, (RectTransform)cell.transform);
                DetailThumbEdges[i].enabled = i == _shot;
            }
            if (_enlarged.activeSelf)
            {
                _enlargedPicture.texture = full; _enlargedPicture.enabled = full != null;
                Fit(_enlargedPicture, full, _enlargedFrame);
                _enlargedCaption.text = full == null && shot != null && !ModImages.Failed(shot) ? "Loading picture..." : caption;
                _enlargedPrev.gameObject.SetActive(n > 1); _enlargedNext.gameObject.SetActive(n > 1);
            }
        }

        /// The picture as large as fits its box, centred, its shape kept (the box's grey shows round it).
        private static void Fit(RawImage img, Texture tex, RectTransform box)
        {
            var r = (RectTransform)img.transform;
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(.5f, .5f); r.anchoredPosition = Vector2.zero;
            if (tex == null) { r.sizeDelta = box.sizeDelta; return; }
            float k = Mathf.Min(box.sizeDelta.x / tex.width, box.sizeDelta.y / tex.height);
            r.sizeDelta = new Vector2(tex.width * k, tex.height * k);
        }

        /// Left/Right page the pictures, Esc closes the enlarged picture, then the card (never while typing in search).
        private sealed class DetailKeys : MonoBehaviour
        {
            private void Update()
            {
                if (!DetailOpen || _search != null && _search.isFocused || _versions != null && _versions.activeSelf || _dialog != null && _dialog.activeSelf) return;
                if (Input.GetKeyDown(KeyCode.LeftArrow)) Step(-1);
                else if (Input.GetKeyDown(KeyCode.RightArrow)) Step(1);
                else if (Input.GetKeyDown(KeyCode.Escape)) { if (_enlarged.activeSelf) Enlarge(false); else CloseDetail(); }
            }
        }

        /// For the bridge (mods view detail=... gallery=...): the open card as text.
        private static string DetailView(string detail, string gallery)
        {
            if (detail == "close") CloseDetail();
            else if (detail != null)
            {
                var m = ModBrowser.Items().Find(x => x.Id == detail);
                if (m == null) return "no mod " + detail;
                OpenDetail(m);
            }
            if (gallery != null && DetailOpen)
            {
                if (gallery == "next") Step(1);
                else if (gallery == "prev") Step(-1);
                else if (gallery == "enlarge") Enlarge(true);
                else if (gallery == "shrink") Enlarge(false);
                else if (gallery == "esc") { if (_enlarged.activeSelf) Enlarge(false); else CloseDetail(); }
                else if (gallery == "primary") _detailPrimary.onClick.Invoke();
                else if (int.TryParse(gallery, out int at) && at >= 1 && at <= Shots().Count) { _shot = at - 1; _detailShown = null; }
            }
            if (!DetailOpen) return "card: closed";
            DetailTick();
            var shots = Shots();
            var sb = new StringBuilder("card: ").Append(_detailFor.Id).Append(" | title=").Append(_detailTitle.text)
                .Append(" | picture ").Append(shots.Count == 0 ? 0 : _shot + 1).Append(" of ").Append(shots.Count)
                .Append(" | status=").Append(_detailStatus.text).Append(" | caption=").Append(_detailCaption.text)
                .Append(" | shown=").Append(_detailPicture.texture != null ? _detailPicture.texture.width + "x" + _detailPicture.texture.height : "none")
                .Append(" | enlarged=").Append(_enlarged.activeSelf).Append(" | primary=").Append(_detailPrimary.GetComponentInChildren<TextMeshProUGUI>(true).text)
                .Append(_detailPrimary.interactable ? " [on]" : " [off]");
            for (int i = 0; i < shots.Count; i++)
                sb.Append("\n  shot ").Append(i + 1).Append(": ").Append(ModImages.Thumb(shots[i]) != null ? "thumb" : ModImages.Failed(shots[i]) ? "failed" : "loading");
            return sb.ToString();
        }
    }
}
