using System;

namespace TLDRevamp.Multiplayer
{
    /// The world's roads anywhere, worked out from the seed (API 9): every road link of a 10 km road chunk, its two ends
    /// and its course, without loading that part of the world. The same on every machine for the same world (it is the
    /// game's own road generator with TLD Revamp's same-world fixes, run on a copy that places nothing), so a map, a
    /// sign or a route planner shows every player the same roads. For a mod's far map (Head Unit), road signs, routes.
    ///
    /// Asking for a chunk that isn't ready yet queues it and returns null: ask again on a later frame (OnChunkReady
    /// says when). The work runs in a small budget per frame on the main thread (which links, from the generator) and
    /// on a worker thread (their courses); a mod's own use of the data belongs on its own worker too: the objects
    /// handed out are never changed after they are made, so any thread may read them.
    ///
    /// Without TLD Revamp, or in a world it can't work out (the old 2023 terrain, an image map), Available is false.
    public static class RoadAtlas
    {
        /// The atlas can answer for the world being played.
        public static bool Available => Backend != null && Backend.Available;
        /// The road chunks' size in metres (the game's: 10 km).
        public static double ChunkSize => Backend != null ? Backend.ChunkSize : 10000.0;
        /// Changes whenever the world changes (another save, a new game, the host's world): chunks of an older world
        /// are not this one's.
        public static int World => Backend != null ? Backend.World : 0;
        /// The world has side roads (crossroads worlds), not only the main road.
        public static bool HasSideRoads => Backend != null && Backend.HasSideRoads;

        /// Road chunk (i, j): the chunk whose middle is (i, j) × ChunkSize. Null while it isn't ready (asking queues it;
        /// the nearest to the player are made first).
        public static RoadChunk Chunk(int i, int j) => Backend?.Chunk(i, j);

        /// The buildings the game puts in road chunk (i, j) (those whose spot, before it is moved to its road, is in the
        /// chunk), and the road link each stands by. Null while not known: it needs the 3 x 3 road chunks around it
        /// (asking queues them).
        public static RoadPlaces Places(int i, int j) => Backend?.Places(i, j);

        /// The road chunk that holds global x, z.
        public static void ChunkAt(double x, double z, out int i, out int j)
        {
            double s = ChunkSize;
            i = (int)Math.Floor(x / s + 0.5);
            j = (int)Math.Floor(z / s + 0.5);
        }

        /// A road dot's id: its chunk and its number there (the same on every machine).
        public static long NodeId(int i, int j, int dot) => ((long)(i + (1 << 21)) << 30) | ((long)(j + (1 << 21)) << 8) | (uint)(dot & 0xFF);
        public static void NodeChunk(long id, out int i, out int j, out int dot)
        {
            i = (int)(id >> 30) - (1 << 21);
            j = (int)((id >> 8) & ((1 << 22) - 1)) - (1 << 21);
            dot = (int)(id & 0xFF);
        }

        /// Raised on the main thread when a chunk becomes ready (its i, j).
        public static event Action<int, int> OnChunkReady;

        internal interface IBackend
        {
            bool Available { get; }
            double ChunkSize { get; }
            int World { get; }
            bool HasSideRoads { get; }
            RoadChunk Chunk(int i, int j);
            RoadPlaces Places(int i, int j);
        }
        internal static IBackend Backend;
        internal static void RaiseChunkReady(int i, int j)
        {
            try { OnChunkReady?.Invoke(i, j); }
            catch (Exception e) { MpApi.Backend?.Log("mods: RoadAtlas.OnChunkReady handler threw: " + e); }
        }
    }

    public enum RoadKind : byte
    {
        /// The main road (Route 1: the one with the power poles).
        Main,
        /// A side road.
        Side,
        /// A side road the game builds the same way and puts buildings by the same way, of its "empty" kind (its own
        /// road piece).
        SideEmpty
    }

    /// One road chunk's dots and road links. Positions are global metres (x east, z north).
    public sealed class RoadChunk
    {
        public int I, J, World;
        /// This chunk's dots (road ends and junctions), in the game's order (Dot = index).
        public RoadNode[] Nodes;
        /// The links the game keeps in this chunk: those between its own dots, and those to the chunks above (+z) and
        /// right (+x). A link to the chunk below or left is in that chunk.
        public RoadLink[] Links;
    }

    public struct RoadNode
    {
        public long Id;
        public double X, Y, Z;
        /// The main road passes through it.
        public bool OnMainRoad;
    }

    public sealed class RoadLink
    {
        /// The dots it runs between (RoadAtlas.NodeId), in the game's own direction: a main road link runs south to north.
        public long From, To;
        public RoadKind Kind;
        /// Its length along its course (metres), as driven.
        public double Length;
        /// Its course: x, z pairs every ~10 m (the game's road bones, flat), from From's dot to To's.
        public double[] Path;
        /// The same course with only the points needed to stay within 15 m of it (maps).
        public double[] Coarse;
    }

    public enum PlaceKind : byte
    {
        /// Put by the main road.
        MainRoad,
        /// Put by a side road.
        SideRoad,
        /// Away from roads (where its spot is), or a road-side one that found no road of its kind.
        Away
    }

    /// One road chunk's buildings, as the game's building generators make them from the seed (every generator of the
    /// map that places by roads), each with the road link it stands by.
    public sealed class RoadPlaces
    {
        public int I, J, World;
        public RoadPlace[] All;
    }

    public struct RoadPlace
    {
        /// The game's building id (itemdatabase.b) and its prefab's name.
        public int Building;
        public string Name;
        public PlaceKind Kind;
        /// Where it stands (global metres; by a road: beside the road point it is put to, its own distance off it).
        public double X, Z;
        /// The link it stands by (RoadAtlas.NodeId of its two dots, as RoadLink.From / To), 0 for none; and how far along
        /// that link from From (metres along its course).
        public long From, To;
        public double Along;
    }
}

