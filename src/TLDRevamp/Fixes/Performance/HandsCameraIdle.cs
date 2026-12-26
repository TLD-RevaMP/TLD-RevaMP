using HarmonyLib;

namespace TLDRevamp.Fixes
{
    /// The game stacks four full-screen cameras: sky, distant terrain, the world, and on top fpscontroller.mainCam, which
    /// draws one layer, UI2 (the VR hands). Outside VR nothing on that layer is in front of it, but the camera still ran a
    /// whole screen's work every frame: its own buffers, lighting and post-processing layer, for an empty picture.
    ///
    /// Measured with D3D11 timestamps after each camera pass (GTX 1050 Ti Mobile, 2560x1440, Deferred, every graphics
    /// setting at its highest, standing in the desert, 51 frames): 1.2 ms of the graphics card's 23.5 ms a frame.
    ///
    /// The camera component is now off outside VR and the game's stereo 3D modes. Its object, transform and field of view
    /// stay (the game aims and looks with them). fpscontroller.SetAllCamFov switches the camera on with player.Cam every
    /// frame, so it is back in the next frame when VR or a 3D mode is switched on, or with Enabled = false.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.HandsCameraIdle.Enabled
    [HarmonyPatch(typeof(fpscontroller), nameof(fpscontroller.SetAllCamFov), new System.Type[0])]
    public static class HandsCameraIdle
    {
        public static bool Enabled = true;
        public static long Skipped;

        [HarmonyPostfix]
        private static void Postfix(fpscontroller __instance)
        {
            if (!Enabled || __instance.mainCam == null || !__instance.mainCam.enabled) return;
            if (mainscript.IsVR() || settingsscript.s.S.IStereo3D != 0) return;
            __instance.mainCam.enabled = false;
            Skipped++;
        }
    }
}
