using System.IO;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// Unity keeps a picture made in code until it is destroyed, and the game let three kinds go without that, so they
    /// piled up in memory (a world load collects the pause and save pictures; a removed car's mirror stayed):
    ///  - the pause menu's: a new 320x180 one for every pause (mainscript.ActuallyTakeScreenShot);
    ///  - the save menu's: every save's picture, read from the disk each time the list is made; only the sprites around them
    ///    were destroyed (newSaveScreenScript.ReadFiles). For an autosave without a picture that was the shared "no image"
    ///    sprite, which was then gone for the others;
    ///  - a mirror's: its picture and material when its car streams out (mirrorscript.OnDestroy).
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.PictureLeaks.Enabled
    [HarmonyPatch]
    public static class PictureLeaks
    {
        public static bool Enabled = true;
        public static long Freed;

        [HarmonyPatch(typeof(mainscript), nameof(mainscript.ActuallyTakeScreenShot)), HarmonyPrefix]
        private static void BeforePause(mainscript __instance, out (Texture2D Picture, Sprite Sprite) __state) =>
            __state = (__instance.menuBackGroundSaveSprite, __instance.menu.menuBackGroundImage.sprite);

        [HarmonyPatch(typeof(mainscript), nameof(mainscript.ActuallyTakeScreenShot)), HarmonyPostfix]
        private static void AfterPause(mainscript __instance, (Texture2D Picture, Sprite Sprite) __state)
        {
            var (picture, sprite) = __state;
            if (!Enabled || picture == null || __instance.menuBackGroundSaveSprite == picture) return;
            // only the sprite made from that picture: the first one is the game's own
            if (sprite != null && sprite.texture == picture && __instance.menu.menuBackGroundImage.sprite != sprite) Object.Destroy(sprite);
            Free(picture);
        }

        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.ReadFiles)), HarmonyPrefix]
        private static void BeforeSaveList(newSaveScreenScript __instance)
        {
            if (!Enabled) return;
            var shared = __instance.spriteNoImage;
            foreach (var save in __instance.LSaveReferences) FreePicture(save, shared);
            foreach (var save in __instance.AutoSaveReferences)
            {
                FreePicture(save, shared);
                if (save != null && save.sprite == shared) save.sprite = null;   // the game destroys what is here
            }
        }

        private static void FreePicture(newSaveScreenScript.savereference save, Sprite shared)
        {
            if (save != null && save.sprite != null && save.sprite != shared) Free(save.sprite.texture);
        }

        // For a save or side file without a picture the game made a small texture before it saw that there is no file, and
        // left it. The same answer (no sprite) without it.
        [HarmonyPatch(typeof(pathscript), nameof(pathscript.LoadImage), new[] { typeof(string), typeof(Sprite) },
            new[] { ArgumentType.Normal, ArgumentType.Out }), HarmonyPrefix]
        private static bool NoPictureFile(string _path, ref Sprite _sprite, ref bool __result)
        {
            if (!Enabled || File.Exists(_path)) return true;
            _sprite = null;
            __result = false;
            return false;
        }

        // Only a started mirror (FStart: makes its picture and material and lists it) owns them. A copy of a mirror object
        // that was never started carries the original's, and a mod's can carry its prefab's: those are not ours to free.
        // Asked before the game takes the mirror out of the list; ReferenceEquals: the scene may be going down.
        [HarmonyPatch(typeof(mirrorscript), "OnDestroy"), HarmonyPrefix]
        private static void BeforeMirrorGone(mirrorscript __instance, out bool __state) =>
            __state = !ReferenceEquals(mainscript.s, null) && mainscript.s.Mirrors.Contains(__instance.M);

        [HarmonyPatch(typeof(mirrorscript), "OnDestroy"), HarmonyPostfix]
        private static void MirrorGone(mirrorscript __instance, bool __state)
        {
            var mirror = __instance.M;
            if (!Enabled || !__state || mirror == null) return;
            if (mirror.C != null && mirror.C.targetTexture == mirror.rt) mirror.C.targetTexture = null;
            Free(mirror.rt);
            if (mirror.mat != null) Object.Destroy(mirror.mat);
        }

        private static void Free(Texture picture)
        {
            if (picture == null) return;
            Object.Destroy(picture);
            Freed++;
        }
    }
}
