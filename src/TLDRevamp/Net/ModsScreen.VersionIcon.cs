using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TLDRevamp.Net
{
    public static partial class ModsScreen
    {
        /// The Versions picture: a circle that is an arrow going back (anticlockwise), in the style of a "history" icon
        /// the user picked (2026-11-30): the arrowhead sits on the circle line at the upper left, so it doesn't add to
        /// the icon's width and the circle is centred in the picture. The V inside is not in the picture: it is the
        /// button's own text, in the game's button font and grey like "All mods" / "Installed" (asked 2026-11-30).
        /// Shipped in the DLL (Assets/VersionsIcon.png, drawn by test-scripts/modversions/draw_icon.py) as a white
        /// mask and tinted the colour the game's grey labels come out ("All mods", "Close"): their font darkens #828282
        /// to about #48423C.
        private const string VersionIconResource = "TLDRevamp.VersionsIcon.png";
        private static readonly Color VersionInk = new Color32(0x48, 0x42, 0x3C, 0xFF);
        private static Texture2D _versionIcon;
        private static bool _versionIconTried;

        internal static Texture2D VersionIcon()
        {
            if (_versionIcon != null || _versionIconTried) return _versionIcon;
            _versionIconTried = true;
            try
            {
                using (var s = typeof(ModsScreen).Assembly.GetManifestResourceStream(VersionIconResource))
                {
                    if (s == null) return null;
                    var ms = new MemoryStream(); s.CopyTo(ms);
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "TLDRevampVersionIcon", wrapMode = TextureWrapMode.Clamp };
                    if (!tex.LoadImage(ms.ToArray(), true)) { Object.Destroy(tex); return null; }
                    _versionIcon = tex;
                }
            }
            catch (System.Exception e) { Diagnostics.QuietErrors.Once("ModsScreen.VersionIcon", e); }
            return _versionIcon;
        }

        /// A button that is its picture on the game's own bevelled button face, like the buttons beside it (a flat face
        /// didn't match them, 2026-11-30). The face is the game's 9-slice sprite, whose corners are bigger than a 56 px
        /// square: Unity then squashes them into a lopsided bevel that runs over the picture, so the corners are drawn
        /// smaller (pixelsPerUnitMultiplier) until they fit in 45% of the button: edges about 6 px (asked: a little
        /// thinner than 8). The bevel is as wide on both sides; the game lights it from the right, so the left reads dark.
        /// The picture is centred on the button; a letter (optional) is a copy of the button's own text, so the game's
        /// font and look, centred by its shape inside the picture's circle. The label stays (hidden, first) so the
        /// bridge's press=<id>:<label> still finds it.
        /// The sprite has a see-through margin of about 2 px round the bevel; drawn smaller it shrinks too, so the
        /// button's visible edge came out 1 px past the full-size button above it ("don't line up", 2026-11-30): the
        /// button is pulled in by what the margin lost, and both visible right edges end on the same pixel.
        private const float PictureSize = 42f, CornersShare = .45f, LetterBox = 24f, LetterMax = 32f, SpriteMargin = 2f;
        private static void Picture(Button b, Texture2D picture, Color colour, string letter = null, Color letterColour = default)
        {
            var label = b.GetComponentInChildren<TextMeshProUGUI>(true); if (label != null) label.enabled = false;
            var face = b.GetComponent<Image>();
            if (face != null && face.sprite != null && face.type == Image.Type.Sliced && face.pixelsPerUnit > 0f)
            {
                var brt = (RectTransform)b.transform; var size = brt.sizeDelta; var border = face.sprite.border / face.pixelsPerUnit;
                float over = Mathf.Max((border.x + border.z) / (size.x * CornersShare), (border.y + border.w) / (size.y * CornersShare));
                if (over > 1f)
                {
                    float lost = SpriteMargin / face.pixelsPerUnit * (1f - 1f / over);
                    face.pixelsPerUnitMultiplier *= over;
                    // pulled in on every side about its own centre, whatever the pivot
                    brt.sizeDelta = size - new Vector2(2f * lost, 2f * lost);
                    brt.anchoredPosition += new Vector2((brt.pivot.x - .5f) * -2f * lost, (brt.pivot.y - .5f) * -2f * lost);
                }
            }
            var go = new GameObject("Picture", typeof(RectTransform), typeof(RawImage));
            var rt = (RectTransform)go.transform; rt.SetParent(b.transform, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(.5f, .5f);
            rt.sizeDelta = new Vector2(PictureSize, PictureSize); rt.anchoredPosition = Vector2.zero;
            var img = go.GetComponent<RawImage>(); img.texture = picture; img.color = colour; img.raycastTarget = false;
            if (letter == null || label == null) return;
            var t = Object.Instantiate(label.gameObject, b.transform, false).GetComponent<TextMeshProUGUI>();
            t.name = "Letter"; t.enabled = true; t.raycastTarget = false; t.text = letter; t.color = letterColour;
            t.enableAutoSizing = true; t.fontSizeMin = 10f; t.fontSizeMax = LetterMax; t.enableWordWrapping = false;
            t.alignment = TextAlignmentOptions.CenterGeoAligned;
            var lt = t.rectTransform; lt.anchorMin = lt.anchorMax = lt.pivot = new Vector2(.5f, .5f);
            lt.sizeDelta = new Vector2(LetterBox, LetterBox); lt.anchoredPosition = Vector2.zero;
        }
    }
}
