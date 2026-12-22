using UnityEngine;

namespace TLDRevamp.Net
{
    /// The Save/Load screen's note card stretches with the screen's height, its five lines of text don't: on 16:10 (a Steam
    /// Deck) and 4:3 the printed rules ran through the words (2026-12-22). In RevaMP's copies of that screen the card keeps
    /// the height it has on 16:9, against the field below it. On a wider screen than 16:9 it stays as the game has it.
    public sealed class CardHeight : MonoBehaviour
    {
        private const float DesignH = 1080f;
        private RectTransform _card, _parent;
        private Vector2 _min, _max, _offMin, _offMax;

        internal static void Keep(Transform card)
        {
            if (card == null || !(card.parent is RectTransform parent)) return;
            var c = (RectTransform)card;
            if (c.anchorMin.y == c.anchorMax.y) return;   // doesn't stretch
            var k = card.gameObject.AddComponent<CardHeight>();
            k._card = c; k._parent = parent; k._min = c.anchorMin; k._max = c.anchorMax; k._offMin = c.offsetMin; k._offMax = c.offsetMax;
            k.Apply();
        }

        private void OnEnable() => Apply();

        private void Apply()
        {
            if (_card == null) return;
            Vector2 max = _max, offMax = _offMax;
            if (_parent.rect.height > DesignH + 1f)
            {
                max.y = _min.y;
                offMax.y = _offMax.y + (_max.y - _min.y) * DesignH;   // its top edge, as far above the bottom one as on 16:9
            }
            _card.anchorMin = _min; _card.anchorMax = max; _card.offsetMin = _offMin; _card.offsetMax = offMax;
        }
    }
}
