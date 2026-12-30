namespace TLDRevamp.Fixes
{
    /// How long LoadFreeze may hold a loading world. While the loading picture is up it waits as long as something still
    /// comes (terrain, roads, buildings, saved items, vehicles getting their ground): given up StallS after the last
    /// change, and at MaxS in any case. Without the picture: at `plainMaxS`, as before.
    public sealed class LoadWait
    {
        public static float StallS = 10f, MaxS = 120f;
        private int _left = -1;
        private float _changed;

        public void Reset() { _left = -1; _changed = 0; }

        /// `left`: how much is still to come. True: stop waiting.
        public bool GiveUp(float now, float first, int left, bool picture, float plainMaxS)
        {
            if (_left < 0 || left != _left) { _left = left; _changed = now; }
            if (!picture) return now - first > plainMaxS;
            return now - first > MaxS || now - _changed > StallS;
        }
    }
}
