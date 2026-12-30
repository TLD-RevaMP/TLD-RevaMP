using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

namespace TLDRevamp.Fixes
{
    /// SMAA keeps the edges it found and their weights in two full-screen pictures of their own, and the post-processing
    /// stack makes them in the format of the game's picture: 64 bits a pixel. The method is designed for 8 bits a channel
    /// (its reference code uses RG8 and RGBA8), and the values are between 0 and 1. They are now 32 bits a pixel: half the
    /// memory to write and read back.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.SmaaEdgeFormat.Enabled
    [HarmonyPatch(typeof(SubpixelMorphologicalAntialiasing), "Render")]
    public static class SmaaEdgeFormat
    {
        public static bool Enabled = true;
        public static int Patched;

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            new GamePatch(nameof(SmaaEdgeFormat), instructions)
                .Calls(GameLookups.PropertyGetter(typeof(PostProcessRenderContext), nameof(PostProcessRenderContext.sourceFormat)), GameLookups.Method(typeof(SmaaEdgeFormat), nameof(Format)), 2)
                .Result(ref Patched);

        public static RenderTextureFormat Format(PostProcessRenderContext context) => Enabled ? RenderTextureFormat.ARGB32 : context.sourceFormat;
    }
}
