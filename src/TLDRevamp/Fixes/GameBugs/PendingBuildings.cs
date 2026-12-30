using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// Is a building still to come at this place (UnfreezeOnGround.GroundThere)? The game places a building once the
    /// roads around it are done (poiGenScript: a chunk's poiToPlace), and shows it near players (poiClass.pobj); until
    /// then its floor isn't there and what an item stands on in it is missing. Yes when, for any building generator: the
    /// chunk the place is in isn't made yet (its buildings aren't known), or a building within NearM of the place is
    /// waiting to be placed or isn't shown. No otherwise: the ground under an item there is the ground it will have.
    public static class PendingBuildings
    {
        public static double NearM = 60;
        public static long Asked, ChunkUnknown, Waiting, NotShown;

        internal static bool At(Vector3 unityPos)
        {
            Asked++;
            var map = menuhandler.s != null ? menuhandler.s.currentMainMap : null;
            if (map == null || map.poiGens == null) return true;
            var g = mainscript.GlobalFromUnityPos(unityPos);
            double near2 = NearM * NearM;
            foreach (var gen in map.poiGens)
            {
                if (gen == null || gen.chunks == null || gen.chunkSize <= 0f) continue;
                for (int cx = -1; cx <= 1; cx++)
                    for (int cy = -1; cy <= 1; cy++)
                    {
                        var key = mainscript.GetChunkPos(g, cx, cy, gen.chunkSize);
                        if (!gen.chunks.TryGetValue(key, out var ch) || ch == null)
                        {
                            if (cx == 0 && cy == 0) { ChunkUnknown++; return true; }
                            continue;
                        }
                        if (ch.poiToPlace != null)
                            foreach (var tp in ch.poiToPlace)
                                if (tp != null && Flat2(tp.pos, g) < near2) { Waiting++; return true; }
                        foreach (var poi in ch.pois.Values)
                            if (poi != null && Flat2(poi.pos, g) < near2 && (poi.pobj == null || !poi.pobj.gameObject.activeInHierarchy)) { NotShown++; return true; }
                    }
            }
            return false;
        }

        /// Buildings within `range` of the place (or as far as the game shows them) that aren't there yet, plus the
        /// place's own chunk when it isn't made.
        internal static int Left(Vector3 unityPos, float range)
        {
            var map = menuhandler.s != null ? menuhandler.s.currentMainMap : null;
            if (map == null || map.poiGens == null) return 0;
            var g = mainscript.GlobalFromUnityPos(unityPos);
            int left = 0;
            foreach (var gen in map.poiGens)
            {
                if (gen == null || !gen.isActiveAndEnabled || gen.chunks == null || gen.chunkSize <= 0f) continue;
                double r = System.Math.Min(range, gen.lodDistance), r2 = r * r;
                for (int cx = -1; cx <= 1; cx++)
                    for (int cy = -1; cy <= 1; cy++)
                    {
                        if (!gen.chunks.TryGetValue(mainscript.GetChunkPos(g, cx, cy, gen.chunkSize), out var ch) || ch == null)
                        {
                            if (cx == 0 && cy == 0) left++;
                            continue;
                        }
                        if (ch.poiToPlace != null)
                            foreach (var tp in ch.poiToPlace) if (tp != null && Flat2(tp.pos, g) < r2) left++;
                        foreach (var poi in ch.pois.Values)
                            if (poi != null && Flat2(poi.pos, g) < r2 && (poi.pobj == null || !poi.pobj.gameObject.activeInHierarchy)) left++;
                    }
            }
            return left;
        }

        /// Every building spot the generators still have to settle. A building shows only when all spots around it are
        /// (PureRoads.BeforeSpawn: the same buildings for everyone), so while these get fewer, the near ones are coming.
        internal static int Unsettled()
        {
            var map = menuhandler.s != null ? menuhandler.s.currentMainMap : null;
            if (map == null || map.poiGens == null) return 0;
            int n = 0;
            foreach (var gen in map.poiGens)
                if (gen != null && gen.isActiveAndEnabled && gen.chunks != null && gen.chunksNeeded != null)
                    foreach (var key in gen.chunksNeeded)
                        if (gen.chunks.TryGetValue(key, out var ch) && ch != null && ch.poiToPlace != null) n += ch.poiToPlace.Count;
            return n;
        }

        private static double Flat2(Vector3d a, Vector3d b) { double dx = a.x - b.x, dz = a.z - b.z; return dx * dx + dz * dz; }

        public static string Stats => "{\"asked\":" + Asked + ",\"chunkUnknown\":" + ChunkUnknown + ",\"waiting\":" + Waiting + ",\"notShown\":" + NotShown + "}";
    }
}
