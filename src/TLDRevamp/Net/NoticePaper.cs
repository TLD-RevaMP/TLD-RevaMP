using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TLDRevamp.Net
{
    /// A message on a piece of the game's note paper: dark text, a coloured edge, as large as the text needs. The game's
    /// "Can't Save" text (orange on whatever is behind the menu) was hard to read, and a long one ran off the screen
    /// (asked 2026-12-22). The text wraps in its own box, shrinks to a size that can still be read, and the paper follows.
    public sealed class NoticePaper : MonoBehaviour
    {
        public static readonly Color Problem = new Color32(0xB0, 0x30, 0x30, 0xFF), Good = new Color32(0x2E, 0x7D, 0x32, 0xFF);
        private static readonly Color Ink = new Color32(0x32, 0x32, 0x32, 0xFF);
        private static readonly Color Paper = new Color32(0xFF, 0xF3, 0xD0, 0xFF);   // CardPlain is a white sheet, tinted like the Mods list's rows
        private const float PadX = 22f, PadY = 12f, EdgeW = 10f;

        private TextMeshProUGUI _text; private RectTransform _paper; private Image _edge;
        private string _shown; private Vector2 _box;

        /// style: a text of the note card (its plain material: the orange one has its own colours and outline).
        internal static NoticePaper Put(TextMeshProUGUI text, Sprite paper, TextMeshProUGUI style, float sizeMax, Color edge)
        {
            text.font = style.font; text.fontSharedMaterial = style.fontSharedMaterial; text.enableVertexGradient = false;
            text.color = Ink; text.fontStyle = FontStyles.Bold; text.richText = false;
            text.enableWordWrapping = true; text.enableAutoSizing = true; text.fontSizeMax = sizeMax; text.fontSizeMin = 20f;
            text.overflowMode = TextOverflowModes.Ellipsis; text.raycastTarget = false;
            text.margin = new Vector4(PadX + EdgeW, PadY, PadX, PadY);
            var go = new GameObject("TLDRevampNotice", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(text.transform.parent, false); go.transform.SetSiblingIndex(text.transform.GetSiblingIndex());
            var img = go.GetComponent<Image>(); img.sprite = paper; img.type = Image.Type.Simple; img.color = Paper; img.raycastTarget = false;
            var e = new GameObject("Edge", typeof(RectTransform), typeof(Image)); e.transform.SetParent(go.transform, false);
            var er = (RectTransform)e.transform; er.anchorMin = Vector2.zero; er.anchorMax = new Vector2(0f, 1f); er.pivot = new Vector2(0f, .5f);
            er.sizeDelta = new Vector2(EdgeW, 0f); er.anchoredPosition = Vector2.zero;
            var n = text.gameObject.AddComponent<NoticePaper>();
            n._text = text; n._paper = (RectTransform)go.transform; n._edge = e.GetComponent<Image>(); n._edge.raycastTarget = false;
            n.Edge = edge; go.SetActive(false);
            return n;
        }

        public Color Edge { set { if (_edge != null && _edge.color != value) _edge.color = value; } }

        private void OnEnable() { _shown = null; }
        private void OnDisable() { if (_paper != null) _paper.gameObject.SetActive(false); }

        private void LateUpdate()
        {
            var box = _text.rectTransform.rect.size;
            if (ReferenceEquals(_shown, _text.text) && box == _box) return;
            _shown = _text.text; _box = box;
            bool any = !string.IsNullOrWhiteSpace(_shown);
            if (_paper.gameObject.activeSelf != any) _paper.gameObject.SetActive(any);
            if (!any) return;
            _text.ForceMeshUpdate();
            var b = _text.textBounds;   // what the letters take, in the text's own space
            var t = _text.rectTransform;
            _paper.anchorMin = t.anchorMin; _paper.anchorMax = t.anchorMax; _paper.pivot = new Vector2(.5f, .5f); _paper.localScale = t.localScale;
            _paper.sizeDelta = new Vector2(Mathf.Min(box.x, b.size.x + 2f * PadX + EdgeW), Mathf.Min(box.y, b.size.y + 2f * PadY));
            _paper.position = t.TransformPoint(new Vector3(b.center.x - EdgeW / 2f, b.center.y, 0f));
        }
    }
}
