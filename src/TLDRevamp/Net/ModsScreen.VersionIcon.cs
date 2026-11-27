using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TLDRevamp.Net
{
    public static partial class ModsScreen
    {
        /// The Versions button's picture (asked 2026-11-27): a bold V inside an arrow that circles back, drawn here
        /// once as a white mask (tinted black where it's used) so there is no image file to ship. Shapes are in a 470-unit box,
        /// y down: a ring with a gap at the lower left, a chevron at its left end pointing down, and the V's two strokes.
        private static Texture2D _versionIcon;

        internal static Texture2D VersionIcon()
        {
            if (_versionIcon != null) return _versionIcon;
            const int size = 128, sub = 4;
            const float box = 470f, cx = 274f, cy = 237f, ringIn = 146f, ringOut = 184f;
            // the gap: from just below left (205°) to the lower left (240°), angles counter-clockwise with y up
            const float gapFrom = 205f, gapTo = 240f;
            Vector2[][] polys =
            {
                // the chevron: two 38-wide arms at 45°, at the ring's left end; each runs half its width past
                // the corner (118, 328) so the two make a sharp point
                Quad(new Vector2(20f, 230f), new Vector2(131.4f, 341.4f), 38f),
                Quad(new Vector2(216f, 230f), new Vector2(104.6f, 341.4f), 38f),
                // the V: two strokes meeting in a flat foot
                new[] { new Vector2(209f, 180f), new Vector2(262f, 180f), new Vector2(294f, 291f), new Vector2(294f, 340f), new Vector2(269f, 340f) },
                new[] { new Vector2(379f, 180f), new Vector2(326f, 180f), new Vector2(294f, 291f), new Vector2(294f, 340f), new Vector2(319f, 340f) },
            };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int hits = 0;
                    for (int sy = 0; sy < sub; sy++)
                        for (int sx = 0; sx < sub; sx++)
                        {
                            var p = new Vector2((x + (sx + .5f) / sub) / size * box, (size - 1 - y + (sy + .5f) / sub) / size * box);
                            float dx = p.x - cx, dy = p.y - cy, r = Mathf.Sqrt(dx * dx + dy * dy);
                            bool on = false;
                            if (r >= ringIn && r <= ringOut)
                            {
                                float a = Mathf.Atan2(-dy, dx) * Mathf.Rad2Deg; if (a < 0f) a += 360f;
                                on = a < gapFrom || a > gapTo;
                            }
                            for (int i = 0; !on && i < polys.Length; i++) on = Inside(polys[i], p);
                            if (on) hits++;
                        }
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(255 * hits / (sub * sub)));
                }
            _versionIcon = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "TLDRevampVersionIcon", wrapMode = TextureWrapMode.Clamp };
            _versionIcon.SetPixels32(px); _versionIcon.Apply(true, true);
            return _versionIcon;
        }

        /// A button that shows a picture in place of its label. The label stays (hidden) so the bridge's press=<id>:<label>
        /// still finds it.
        private static void Picture(Button b, Texture2D picture, Color colour)
        {
            var label = b.GetComponentInChildren<TextMeshProUGUI>(true); if (label != null) label.enabled = false;
            var go = new GameObject("Picture", typeof(RectTransform), typeof(RawImage));
            var rt = (RectTransform)go.transform; rt.SetParent(b.transform, false);
            rt.anchorMin = rt.anchorMax = new Vector2(.5f, .5f); rt.sizeDelta = new Vector2(46f, 46f); rt.anchoredPosition = Vector2.zero;
            var img = go.GetComponent<RawImage>(); img.texture = picture; img.color = colour; img.raycastTarget = false;
        }

        /// A bar of this width from a to b, square at both ends.
        private static Vector2[] Quad(Vector2 a, Vector2 b, float width)
        {
            var n = new Vector2(-(b - a).y, (b - a).x).normalized * (width / 2f);
            return new[] { a + n, b + n, b - n, a - n };
        }

        /// Inside a convex polygon (either winding).
        private static bool Inside(Vector2[] poly, Vector2 p)
        {
            int sign = 0;
            for (int i = 0; i < poly.Length; i++)
            {
                Vector2 a = poly[i], b = poly[(i + 1) % poly.Length];
                float c = (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
                if (c == 0f) continue;
                int s = c > 0f ? 1 : -1;
                if (sign == 0) sign = s; else if (s != sign) return false;
            }
            return true;
        }
    }
}
