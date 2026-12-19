namespace TLDRevamp.Fixes
{
    /// The rule of CrashJolt, without the game: how much of a car's one-frame speed change its crash damage may count.
    /// No Unity types, so tools/unit/CrashJoltTest.cs runs it offline.
    public static class CrashJoltRules
    {
        /// A crash's speed change can't be much more than the impact that caused it (a bounce adds to it, so Factor),
        /// plus a margin for the step it is measured over. v and the result in km/h (carscript.speed); impactMs is the
        /// strongest collision's relative speed in m/s in the window (0: none).
        public static float Counted(float v, float impactMs, float factor, float marginKmh)
        {
            if (!(v > 0f)) return v;
            float cap = (impactMs > 0f ? impactMs * 3.6f * factor : 0f) + marginKmh;
            return v > cap ? cap : v;
        }
    }
}
