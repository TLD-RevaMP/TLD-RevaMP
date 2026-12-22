using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TLDRevamp
{
    /// Every control on screen, for tools/uisweep.py (bridge `uisweep list|click <id>|state|guard`): what it is, whether
    /// something else covers it, and what the whole screen says before and after a click, so a button that does nothing
    /// shows. Under `guard` a click never leaves the game: opening a web page or quitting is written down instead.
    public static class UiSweep
    {
        
        static string F0(float f) => f.ToString("F0", System.Globalization.CultureInfo.InvariantCulture);
        static readonly List<string> Caught = new List<string>();
        static string _guard;

        public static string Run(string arg)
        {
            var a = arg.Trim().Split(' ');
            switch (a[0])
            {
                case "guard": return Guard();
                case "list": return List();
                case "click": return Click(int.Parse(a[1]), a.Length > 2 ? a[2] : null);
                case "state": return State();
                case "cut": return Cut();
                default: return "{\"error\":\"uisweep list | click <id> [value] | state | cut | guard\"}";
            }
        }

        static string Guard()
        {
            if (_guard != null) return "{\"guard\":" + Json.Str(_guard) + "}";
            var h = new Harmony("tldrevamp.dev.uisweep");
            var sb = new StringBuilder();
            void Hold(string name, Action patch)
            {
                try { patch(); sb.Append(name).Append(" held; "); }
                catch (Exception e) { sb.Append(name).Append(" NOT held (").Append(e.Message).Append("); "); }
            }
            Hold("OpenURL", () => h.Patch(GameLookups.Method(typeof(Application), nameof(Application.OpenURL), new[] { typeof(string) }), new HarmonyMethod(typeof(UiSweep), nameof(HoldUrl))));
            Hold("Quit", () => h.Patch(GameLookups.Method(typeof(Application), nameof(Application.Quit), new Type[0]), new HarmonyMethod(typeof(UiSweep), nameof(HoldQuit))));
            Hold("Quit", () => h.Patch(GameLookups.Method(typeof(Application), nameof(Application.Quit), new[] { typeof(int) }), new HarmonyMethod(typeof(UiSweep), nameof(HoldQuit))));
            return "{\"guard\":" + Json.Str(_guard = sb.ToString()) + "}";
        }
        [HarmonyPrefix] static bool HoldUrl(string __0) { Caught.Add("url " + __0); return false; }
        [HarmonyPrefix] static bool HoldQuit() { Caught.Add("quit"); return false; }

        static IEnumerable<Selectable> Shown()
        {
            foreach (var s in Selectable.allSelectablesArray)
                if (s != null && s.gameObject.activeInHierarchy && s.GetComponentInParent<Canvas>() != null && !(s is Scrollbar)) yield return s;
        }

        static string Label(Transform t)
        {
            foreach (var x in t.GetComponentsInChildren<TMP_Text>(false)) if (!string.IsNullOrWhiteSpace(x.text)) return x.text;
            foreach (var x in t.GetComponentsInChildren<Text>(false)) if (!string.IsNullOrWhiteSpace(x.text)) return x.text;
            // a toggle or dropdown says what it is beside itself
            if (t.parent != null) foreach (var x in t.parent.GetComponentsInChildren<TMP_Text>(false)) if (!string.IsNullOrWhiteSpace(x.text)) return "~" + x.text;
            return "";
        }

        static string Value(Selectable s)
        {
            switch (s)
            {
                case Toggle t: return t.isOn ? "on" : "off";
                case Slider l: return l.value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                case TMP_Dropdown d: return d.value + "/" + d.options.Count;
                case Dropdown d: return d.value + "/" + d.options.Count;
                case TMP_InputField f: return f.text;
                case InputField f: return f.text;
                default: return "";
            }
        }

        static string List()
        {
            Canvas.ForceUpdateCanvases();
            var sb = new StringBuilder("{\"screen\":\"" + Screen.width + "x" + Screen.height + "\",\"items\":[");
            var hits = new List<RaycastResult>();
            bool first = true;
            foreach (var s in Shown())
            {
                var rt = s.transform as RectTransform; if (rt == null) continue;
                var canvas = s.GetComponentInParent<Canvas>().rootCanvas;
                var cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
                var p = RectTransformUtility.WorldToScreenPoint(cam, rt.TransformPoint(rt.rect.center));
                bool on = p.x >= 0 && p.y >= 0 && p.x <= Screen.width && p.y <= Screen.height;
                // scrolled out of its list
                bool clipped = false;
                foreach (var m in s.GetComponentsInParent<RectMask2D>()) clipped |= !RectTransformUtility.RectangleContainsScreenPoint((RectTransform)m.transform, p, cam);
                foreach (var m in s.GetComponentsInParent<Mask>()) clipped |= !RectTransformUtility.RectangleContainsScreenPoint((RectTransform)m.transform, p, cam);
                string cover = "";
                if (on && !clipped && EventSystem.current != null)
                {
                    hits.Clear();
                    EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = p }, hits);
                    if (hits.Count == 0) cover = "nothing takes the pointer";
                    else if (!hits[0].gameObject.transform.IsChildOf(s.transform) && !s.transform.IsChildOf(hits[0].gameObject.transform)) cover = UiLab.PathOf(hits[0].gameObject.transform);
                }
                if (!first) sb.Append(','); first = false;
                sb.Append("{\"id\":").Append(s.gameObject.GetInstanceID()).Append(",\"kind\":\"").Append(s.GetType().Name).Append("\",\"path\":").Append(Json.Str(UiLab.PathOf(s.transform)))
                  .Append(",\"label\":").Append(Json.Str(Label(s.transform))).Append(",\"value\":").Append(Json.Str(Value(s))).Append(",\"can\":").Append(s.IsInteractable() ? "true" : "false")
                  .Append(",\"on\":").Append(on ? "true" : "false").Append(",\"clipped\":").Append(clipped ? "true" : "false").Append(",\"cover\":").Append(Json.Str(cover))
                  .Append(",\"x\":").Append(F0(p.x)).Append(",\"y\":").Append(F0(p.y)).Append('}');
            }
            return sb.Append("]}").ToString();
        }

        /// As the mouse does it: down, up, click on the control. value: a dropdown's option or a slider's place (0..1).
        static string Click(int id, string value)
        {
            Selectable s = null;
            foreach (var x in Shown()) if (x.gameObject.GetInstanceID() == id) { s = x; break; }
            if (s == null) return "{\"error\":\"gone\"}";
            Caught.Clear();
            string was = Value(s);
            if (value != null && s is TMP_Dropdown d) d.value = int.Parse(value);
            else if (value != null && s is Slider l) l.value = Mathf.Lerp(l.minValue, l.maxValue, float.Parse(value, System.Globalization.CultureInfo.InvariantCulture));
            else
            {
                var ev = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left, clickCount = 1 };
                ExecuteEvents.Execute(s.gameObject, ev, ExecuteEvents.pointerDownHandler);
                ExecuteEvents.Execute(s.gameObject, ev, ExecuteEvents.pointerUpHandler);
                ExecuteEvents.Execute(s.gameObject, ev, ExecuteEvents.pointerClickHandler);
            }
            return "{\"was\":" + Json.Str(was) + ",\"now\":" + Json.Str(s != null ? Value(s) : "gone") + "}";
        }

        /// Texts a player can't read in full: cut by their own box, running out of it, over the screen's edge, or smaller than
        /// 11 pixels on a 1080-line screen. "dots": ended in "…" on purpose or not, for a person to judge.
        static string Cut()
        {
            Canvas.ForceUpdateCanvases();
            var sb = new StringBuilder("{\"cut\":["); bool first = true;
            foreach (var t in UnityEngine.Object.FindObjectsOfType<TMP_Text>())
            {
                if (!t.isActiveAndEnabled || string.IsNullOrWhiteSpace(t.text) || t.color.a < .05f || t.canvas == null) continue;
                t.ForceMeshUpdate();
                var root = t.canvas.rootCanvas; var cam = root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera;
                var b = t.textBounds; var r = t.rectTransform.rect;
                Vector2 lo = RectTransformUtility.WorldToScreenPoint(cam, t.transform.TransformPoint(b.min)), hi = RectTransformUtility.WorldToScreenPoint(cam, t.transform.TransformPoint(b.max));
                bool hidden = false;   // scrolled out of its list
                foreach (var m in t.GetComponentsInParent<RectMask2D>()) hidden |= !RectTransformUtility.RectangleContainsScreenPoint((RectTransform)m.transform, (lo + hi) / 2f, cam);
                foreach (var m in t.GetComponentsInParent<Mask>()) hidden |= !RectTransformUtility.RectangleContainsScreenPoint((RectTransform)m.transform, (lo + hi) / 2f, cam);
                if (hidden) continue;
                string why = "";
                if (t.isTextTruncated || t.maxVisibleLines < 99 && t.textInfo.lineCount > t.maxVisibleLines) why += "dots ";
                if (b.size.x > r.width + 3f && t.overflowMode == TextOverflowModes.Overflow) why += "wider than its box by " + F0(b.size.x - r.width) + " ";
                if (b.size.y > r.height + t.fontSize * .6f && t.overflowMode == TextOverflowModes.Overflow) why += "taller than its box by " + F0(b.size.y - r.height) + " ";
                if (lo.x < -2f || lo.y < -2f || hi.x > Screen.width + 2f || hi.y > Screen.height + 2f) why += "over the screen's edge ";
                float px = t.fontSize * Mathf.Abs(t.transform.lossyScale.y) * (root.renderMode == RenderMode.ScreenSpaceOverlay ? 1f : root.scaleFactor / Mathf.Max(1e-6f, root.transform.lossyScale.y)) * 1080f / Screen.height;
                if (px < 11f) why += "tiny ";
                if (why.Length == 0) continue;
                if (!first) sb.Append(','); first = false;
                sb.Append("{\"path\":").Append(Json.Str(UiLab.PathOf(t.transform))).Append(",\"why\":").Append(Json.Str(why.Trim())).Append(",\"px\":").Append(F0(px)).Append(",\"text\":").Append(Json.Str(t.text)).Append('}');
            }
            return sb.Append("]}").ToString();
        }

        /// What the screen says: every shown text and control's value, and what `guard` caught since the last click.
        static string State()
        {
            var sb = new StringBuilder("{\"texts\":[");
            bool first = true;
            void Add(string t) { if (!first) sb.Append(','); first = false; sb.Append(Json.Str(t)); }
            foreach (var t in UnityEngine.Object.FindObjectsOfType<TMP_Text>()) if (t.isActiveAndEnabled && !string.IsNullOrWhiteSpace(t.text)) Add(t.text + "#" + ColorUtility.ToHtmlStringRGBA(t.color));
            foreach (var t in UnityEngine.Object.FindObjectsOfType<Text>()) if (t.isActiveAndEnabled && !string.IsNullOrWhiteSpace(t.text)) Add(t.text);
            foreach (var s in Shown()) Add(UiLab.PathOf(s.transform) + "=" + Value(s) + (s.IsInteractable() ? "" : " off"));
            foreach (var i in UnityEngine.Object.FindObjectsOfType<RawImage>()) if (i.isActiveAndEnabled && i.texture != null) Add("picture " + i.texture.GetInstanceID());
            foreach (var i in UnityEngine.Object.FindObjectsOfType<ScrollRect>()) if (i.content != null) Add("scroll " + UiLab.PathOf(i.transform) + " " + F0(i.content.anchoredPosition.y));
            sb.Append("],\"caught\":["); first = true;
            foreach (var c in Caught) Add(c);
            return sb.Append("]}").ToString();
        }
    }
}
