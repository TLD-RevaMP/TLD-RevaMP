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

        /// A button that is its picture on a flat square face: the game buttons' own middle and edge colours, without
        /// their bevel, which at this size runs over the picture (asked 2026-11-29). The label stays (hidden) so the
        /// bridge's press=<id>:<label> still finds it.
        private static readonly Color PictureFace = new Color32(0xBC, 0xB4, 0x8C, 0xFF), PictureEdge = new Color32(0x68, 0x60, 0x4A, 0xFF);
        private static void Picture(Button b, Texture2D picture, Color colour)
        {
            var label = b.GetComponentInChildren<TextMeshProUGUI>(true); if (label != null) label.enabled = false;
            var face = b.GetComponent<Image>();
            if (face != null)
            {
                face.sprite = null; face.type = Image.Type.Simple; face.color = PictureFace;
                var edge = face.gameObject.AddComponent<UnityEngine.UI.Outline>(); edge.effectColor = PictureEdge; edge.effectDistance = new Vector2(2f, -2f);
            }
            var go = new GameObject("Picture", typeof(RectTransform), typeof(RawImage));
            var rt = (RectTransform)go.transform; rt.SetParent(b.transform, false);
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = new Vector2(5f, 5f); rt.offsetMax = new Vector2(-5f, -5f);
            var img = go.GetComponent<RawImage>(); img.texture = picture; img.color = colour; img.raycastTarget = false;
        }
    }
}
