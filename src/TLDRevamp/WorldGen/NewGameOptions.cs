using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TLDRevamp.WorldGen
{
    /// RevaMP's check boxes on the new-game screen: Hardcore and Starting fuel (WorldOptions), copies of the game's own
    /// Peaceful box. NewGameLayout places them in a second column beside the game's boxes.
    internal static class NewGameOptions
    {
        public const string HardcoreName = "ToggleRevampHardcore", FuelName = "ToggleRevampStartingFuel";
        public static readonly string[] Names = { HardcoreName, FuelName };

        private static Toggle _hardcore, _fuel;

        /// The boxes are there and show the picks. Cheap when they are: called with every layout check.
        public static void Ensure(Transform content)
        {
            if (_hardcore == null || _hardcore.transform.parent != content) _hardcore = Make(content, HardcoreName, "Hardcore", v => WorldOptions.NewHardcore = v);
            if (_fuel == null || _fuel.transform.parent != content) _fuel = Make(content, FuelName, "Starting fuel", v => WorldOptions.NewStartingFuel = v);
            Show(_hardcore, WorldOptions.NewHardcore);
            Show(_fuel, WorldOptions.NewStartingFuel);
        }

        private static void Show(Toggle t, bool on) { if (t != null && t.isOn != on) t.SetIsOnWithoutNotify(on); }

        private static Toggle Make(Transform content, string name, string label, Action<bool> picked)
        {
            var have = content.Find(name);
            if (have != null) return have.GetComponent<Toggle>();
            var src = content.Find("TogglePeaceful");
            if (src == null || src.GetComponent<Toggle>() == null) return null;
            var go = UnityEngine.Object.Instantiate(src.gameObject, content, false);
            go.name = name;
            // the game's scripts on the copy would write the Peaceful setting and its word
            foreach (var c in go.GetComponentsInChildren<togglesetting>(true)) UnityEngine.Object.DestroyImmediate(c);
            foreach (var c in go.GetComponentsInChildren<languagetext>(true))
            {
                if (ls.l != null) { ls.l.texts.Remove(c); ls.l.tmps.Remove(c); }
                UnityEngine.Object.DestroyImmediate(c);
            }
            var text = Label(go.transform);
            if (text != null) text.text = label;
            var toggle = go.GetComponent<Toggle>();
            toggle.onValueChanged = new Toggle.ToggleEvent();   // ours only
            toggle.interactable = true;
            toggle.onValueChanged.AddListener(v => picked(v));
            go.SetActive(true);
            return toggle;
        }

        internal static TextMeshProUGUI Label(Transform toggle) => toggle.GetComponentInChildren<TextMeshProUGUI>(true);
    }
}
