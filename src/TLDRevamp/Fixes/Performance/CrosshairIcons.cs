using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace TLDRevamp.Fixes
{
    /// mainscript.CrossHairStuff works out the crosshair icons by switching them: off, on again, one picture and then
    /// another over it, several times a frame while the player looks at something usable. Unity rebuilds the interface for
    /// each change, also when the end is what it was before.
    ///
    /// The switches are only noted while the method runs (it reads its own notes back), and what each icon has at the end is
    /// passed on if it is a change.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.CrosshairIcons.Enabled
    [HarmonyPatch(typeof(mainscript), "CrossHairStuff")]
    public static class CrosshairIcons
    {
        public static bool Enabled = true;
        public static int Patched;
        private static bool _noting;
        private static readonly List<(GameObject Icon, bool On)> Wanted = new List<(GameObject, bool)>();
        private static readonly List<(Image Image, Sprite Picture)> Pictures = new List<(Image, Sprite)>();

        /// First, so the calls are still the game's own (TelemetryHooks counts SetActive with a transpiler too).
        [HarmonyTranspiler, HarmonyPriority(Priority.First)]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            new GamePatch(nameof(CrosshairIcons), instructions)
                .Calls(GameLookups.Method(typeof(GameObject), nameof(GameObject.SetActive)), GameLookups.Method(typeof(CrosshairIcons), nameof(Set)), -1)
                .Calls(GameLookups.PropertyGetter(typeof(GameObject), nameof(GameObject.activeSelf)), GameLookups.Method(typeof(CrosshairIcons), nameof(Get)), -1)
                .Calls(GameLookups.PropertySetter(typeof(Image), nameof(Image.sprite)), GameLookups.Method(typeof(CrosshairIcons), nameof(Draw)), -1)
                .Result(ref Patched);

        [HarmonyPrefix]
        private static void Prefix() => _noting = Enabled;

        [HarmonyFinalizer]
        private static void Finalizer()
        {
            _noting = false;
            foreach (var (image, picture) in Pictures) if (image != null) image.sprite = picture;   // Unity ignores the same one
            Pictures.Clear();
            foreach (var (icon, on) in Wanted) if (icon != null && icon.activeSelf != on) icon.SetActive(on);
            Wanted.Clear();
        }

        public static void Set(GameObject icon, bool on)
        {
            if (!_noting) { icon.SetActive(on); return; }
            int at = Find(icon);
            if (at < 0) Wanted.Add((icon, on)); else Wanted[at] = (icon, on);
        }

        public static bool Get(GameObject icon)
        {
            int at = _noting ? Find(icon) : -1;
            return at < 0 ? icon.activeSelf : Wanted[at].On;
        }

        public static void Draw(Image image, Sprite picture)
        {
            if (!_noting) { image.sprite = picture; return; }
            for (int i = 0; i < Pictures.Count; i++) if (ReferenceEquals(Pictures[i].Image, image)) { Pictures[i] = (image, picture); return; }
            Pictures.Add((image, picture));
        }

        private static int Find(GameObject icon)
        {
            for (int i = 0; i < Wanted.Count; i++) if (ReferenceEquals(Wanted[i].Icon, icon)) return i;
            return -1;
        }
    }
}
