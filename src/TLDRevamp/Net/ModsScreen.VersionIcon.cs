using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TLDRevamp.Net
{
    public static partial class ModsScreen
    {
        /// The Versions picture (asked 2026-11-27): the user's own icon, a V inside an arrow that circles back, shipped in
        /// the DLL (Assets/VersionsIcon.png) as a white mask and tinted the colour the game's grey labels come out
        /// ("All mods", "Close"): their font darkens #828282 to about #48423C.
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
        /// The circle with the V is what is centred on the button, not the picture: in VersionsIcon.png (256 px) the
        /// arrowhead pushes the circle's centre to x 146.5, y 127.5. The label stays (hidden) so the bridge's
        /// press=<id>:<label> still finds it.
        private const float PictureSize = 38f, CornersShare = .45f, IconCircleX = 146.5f / 256f;
        private static readonly Vector2 PictureShift = new Vector2((.5f - IconCircleX) * PictureSize, 0f);
        private static void Picture(Button b, Texture2D picture, Color colour)
        {
            var label = b.GetComponentInChildren<TextMeshProUGUI>(true); if (label != null) label.enabled = false;
            var face = b.GetComponent<Image>();
            if (face != null && face.sprite != null && face.type == Image.Type.Sliced && face.pixelsPerUnit > 0f)
            {
                var size = ((RectTransform)b.transform).sizeDelta; var border = face.sprite.border / face.pixelsPerUnit;
                float over = Mathf.Max((border.x + border.z) / (size.x * CornersShare), (border.y + border.w) / (size.y * CornersShare));
                if (over > 1f) face.pixelsPerUnitMultiplier *= over;
            }
            var go = new GameObject("Picture", typeof(RectTransform), typeof(RawImage));
            var rt = (RectTransform)go.transform; rt.SetParent(b.transform, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(.5f, .5f);
            rt.sizeDelta = new Vector2(PictureSize, PictureSize); rt.anchoredPosition = PictureShift;
            var img = go.GetComponent<RawImage>(); img.texture = picture; img.color = colour; img.raycastTarget = false;
        }
    }
}
