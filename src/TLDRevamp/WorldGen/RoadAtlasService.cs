using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading;
using HarmonyLib;
using TLDRevamp.Multiplayer;
using UnityEngine;

namespace TLDRevamp.WorldGen
{
    /// The road atlas for mods (MpApi's RoadAtlas, API 9): any road chunk's road links and their courses, from the seed.
    ///
    /// Which links a chunk has comes from the game's own road generator, run on PureRoads' shadow copy (never drawn or
    /// placed) with every same-world fix on it (ChunkLinks, MainRoadOnlyRoads): on the main thread, at most BudgetMs a
    /// frame, nearest chunk first. Each link's course is then laid on a worker thread by RoadAtlasPath, the game's road
    /// builder without heights. Nothing here touches the live generator or the world.
    ///
    /// Not done: a terrain that replaces the game's road builder (Biomes' RoadRoute: hairpins on its main road) gets the
    /// game's course here, not its own; old 2023 terrain and image maps have no atlas (Available false).
    ///
    /// Runtime switches (bridge `set`): TLDRevamp.WorldGen.RoadAtlasService.BudgetMs / .MaxChunks / .MaxPending.
    /// Diagnostics: bridge `call TLDRevamp.WorldGen.RoadAtlasService.Stats`, `.Check` (the atlas against the live
    /// generator's own roads around the player), `.Want <i> <j> <ring>` (queue the chunks around one).
    public sealed class RoadAtlasService : RoadAtlas.IBackend
    {
        public static float BudgetMs = 1f;
        public static int MaxChunks = 240, MaxPending = 600;
        public static long Topologies, Paths, Evicted, Dropped, Errors;
        public static double TopologyMs, MaxTopologyMs, PathMs, MaxPathMs;
        public static string LastError = "";

        private static readonly RoadAtlasService I = new RoadAtlasService();
        public static void Install() { RoadAtlas.Backend = I; }

        private static readonly AccessTools.FieldRef<roadGenScript, int> Octaves = GameLookups.FieldRefAccess<roadGenScript, int>(typeof(roadGenScript), "octaves");
        private static readonly AccessTools.FieldRef<roadGenScript, double> Persistence = GameLookups.FieldRefAccess<roadGenScript, double>(typeof(roadGenScript), "persistence");
        private static readonly AccessTools.FieldRef<roadGenScript, double> Lacunarity = GameLookups.FieldRefAccess<roadGenScript, double>(typeof(roadGenScript), "lacunarity");
        private static readonly AccessTools.FieldRef<roadGenScript, double> Ampl = GameLookups.FieldRefAccess<roadGenScript, double>(typeof(roadGenScript), "ampl");
        private static readonly AccessTools.FieldRef<roadGenScript, double> Freq = GameLookups.FieldRefAccess<roadGenScript, double>(typeof(roadGenScript), "freq");
        private static readonly AccessTools.FieldRef<roadGenScript, double> MarginMin = GameLookups.FieldRefAccess<roadGenScript, double>(typeof(roadGenScript), "startEndNoiseMarginMin");
        private static readonly AccessTools.FieldRef<roadGenScript, double> MarginMax = GameLookups.FieldRefAccess<roadGenScript, double>(typeof(roadGenScript), "startEndNoiseMarginMax");

        // the world the chunks belong to
        private static string _key;
        private static int _world;
        private static roadGenScript _real;
        private static RoadAtlasPath.Noise _noise;
        private static double _size = 10000.0;
        private static bool _available, _side;

        private static readonly ConcurrentDictionary<long, RoadChunk> Ready = new ConcurrentDictionary<long, RoadChunk>();
        private static readonly object Lock = new object();
        private static readonly HashSet<long> Pending = new HashSet<long>();     // asked, not made yet (under Lock)
        private static readonly HashSet<long> Working = new HashSet<long>();     // on a worker (under Lock)
        private static readonly ConcurrentQueue<(int, int, int)> Finished = new ConcurrentQueue<(int, int, int)>();

        private static long Key(int i, int j) => ((long)i << 32) ^ (uint)j;

        // ------------------------------------------------------------------ RoadAtlas.IBackend (any thread)

        public bool Available => _available;
        public double ChunkSize => _size;
        public int World => _world;
        public bool HasSideRoads => _side;

        public RoadChunk Chunk(int i, int j)
        {
            if (!_available) return null;
            long k = Key(i, j);
            if (Ready.TryGetValue(k, out var c)) return c;
            lock (Lock)
            {
                if (!Working.Contains(k) && Pending.Count < MaxPending) Pending.Add(k);
            }
            return null;
        }

        // ------------------------------------------------------------------ the frame (main thread)

        public static void Tick()
        {
            while (Finished.TryDequeue(out var f)) if (f.Item3 == _world) RoadAtlas.RaiseChunkReady(f.Item1, f.Item2);
            var map = menuhandler.s != null ? menuhandler.s.currentMainMap : null;
            var real = map != null && map.roadGens != null && map.roadGens.Count > 0 ? map.roadGens[0] : null;
            bool usable = real != null && Fixes.PureRoads.Usable(real) && mainscript.s != null && mainscript.s.player != null;
            string key = usable ? KeyOf(real) : null;
            if (key != _key) NewWorld(real, key, usable);
            if (!_available) return;
            bool idle;
            lock (Lock) idle = Pending.Count == 0;
            if (idle) { EvictFar(); return; }
            var sw = Stopwatch.StartNew();
            var player = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            RoadAtlas.ChunkAt(player.x, player.z, out int pi, out int pj);
            while (sw.Elapsed.TotalMilliseconds < BudgetMs)
            {
                long next = 0; bool any = false; long best = long.MaxValue;
                lock (Lock)
                {
                    foreach (var k in Pending)
                    {
                        int i = (int)(k >> 32), j = (int)k;
                        long d = Math.Max(Math.Abs((long)i - pi), Math.Abs((long)j - pj));
                        if (d < best) { best = d; next = k; any = true; }
                    }
                    if (!any) break;
                    Pending.Remove(next);
                    Working.Add(next);
                }
                Topology((int)(next >> 32), (int)next);
            }
            EvictFar();
        }

        private static string KeyOf(roadGenScript g) => string.Join("|", g.GetInstanceID().ToString(CultureInfo.InvariantCulture),
            g.mapSetting.seed.ToString(CultureInfo.InvariantCulture), g.hasMainRoad ? "M" : "m", g.hasSideRoad ? "S" : "s",
            g.chunkSize.ToString("R", CultureInfo.InvariantCulture), MainRoadOnlyRoads.Enabled ? "O" : "o");

        private static void NewWorld(roadGenScript real, string key, bool usable)
        {
            lock (Lock)
            {
                Pending.Clear(); Working.Clear();
                Ready.Clear();
                _world++;
            }
            _key = key;
            _real = usable ? real : null;
            _available = usable;
            if (!usable) return;
            _size = real.chunkSize;
            _side = real.hasSideRoad;
            _noise = new RoadAtlasPath.Noise
            {
                Octaves = Octaves(real), Persistence = Persistence(real), Lacunarity = Lacunarity(real), Ampl = Ampl(real),
                Freq = Freq(real), MarginMin = MarginMin(real), MarginMax = MarginMax(real)
            };
        }

        /// A link to lay on the worker: its ends' positions and ids, its kind.
        private struct Link { public double Ax, Az, Bx, Bz; public long From, To; public RoadKind Kind; }

        /// Chunk (i, j)'s links from the shadow (main thread), then their courses on a worker.
        private static void Topology(int i, int j)
        {
            var sw = Stopwatch.StartNew();
            var cpos = new Vector3d(i * _size, 0.0, j * _size);
            RoadChunk chunk; List<Link> links;
            try
            {
                var g = Fixes.PureRoads.FinishedShadow(_real, cpos);
                chunk = new RoadChunk { I = i, J = j, World = _world };
                links = new List<Link>();
                if (g != null && g.chunks.TryGetValue(cpos, out var dc))
                {
                    chunk.Nodes = new RoadNode[dc.dots.Count];
                    for (int d = 0; d < dc.dots.Count; d++)
                    {
                        var p = dc.dots[d].pos;
                        chunk.Nodes[d] = new RoadNode { Id = RoadAtlas.NodeId(i, j, d), X = p.x, Y = p.y, Z = p.z };
                    }
                    // the main road always runs through a main-road chunk's south and north dots (UpdDotChunk puts them
                    // first and last); the rest of its path is the chunk's main links
                    if (g.hasMainRoad && i == 0 && chunk.Nodes.Length > 0)
                    {
                        chunk.Nodes[0].OnMainRoad = true;
                        chunk.Nodes[chunk.Nodes.Length - 1].OnMainRoad = true;
                    }
                    foreach (var r in dc.roads)
                    {
                        if (r == null || !g.chunks.TryGetValue(r.chunk1, out var c1) || !g.chunks.TryGetValue(r.chunk2, out var c2)) continue;
                        if (r.id1 < 0 || r.id1 >= c1.dots.Count || r.id2 < 0 || r.id2 >= c2.dots.Count) continue;
                        var a = c1.dots[r.id1].pos; var b = c2.dots[r.id2].pos;
                        Index(r.chunk1, out int i1, out int j1); Index(r.chunk2, out int i2, out int j2);
                        var kind = r.roadType == roadGenScript.roadTypeEmu.mainRoad ? RoadKind.Main : r.roadType == roadGenScript.roadTypeEmu.sideRoad ? RoadKind.Side : RoadKind.SideEmpty;
                        links.Add(new Link { Ax = a.x, Az = a.z, Bx = b.x, Bz = b.z, From = RoadAtlas.NodeId(i1, j1, r.id1), To = RoadAtlas.NodeId(i2, j2, r.id2), Kind = kind });
                        if (kind == RoadKind.Main)
                        {
                            if (i1 == i && j1 == j) chunk.Nodes[r.id1].OnMainRoad = true;
                            if (i2 == i && j2 == j) chunk.Nodes[r.id2].OnMainRoad = true;
                        }
                    }
                }
                else chunk.Nodes = new RoadNode[0];
            }
            catch (Exception e)
            {
                Errors++; LastError = "topology " + i + "," + j + ": " + e.Message;
                lock (Lock) Working.Remove(Key(i, j));
                return;
            }
            double ms = sw.Elapsed.TotalMilliseconds;
            Topologies++; TopologyMs += ms; if (ms > MaxTopologyMs) MaxTopologyMs = ms;
            int world = _world; var noise = _noise;
            ThreadPool.QueueUserWorkItem(_ => Lay(chunk, links, noise, world));
        }

        /// Worker thread: every link's course, then the chunk is ready.
        private static void Lay(RoadChunk chunk, List<Link> links, RoadAtlasPath.Noise noise, int world)
        {
            long k = Key(chunk.I, chunk.J);
            try
            {
                var sw = Stopwatch.StartNew();
                var arr = new RoadLink[links.Count];
                for (int n = 0; n < links.Count; n++)
                {
                    var l = links[n];
                    var path = RoadAtlasPath.Follow(l.Ax, l.Az, l.Bx, l.Bz, noise, NoiseS3D.Noise, out double len);
                    arr[n] = new RoadLink { From = l.From, To = l.To, Kind = l.Kind, Length = len, Path = path, Coarse = RoadAtlasPath.Thin(path, 15.0) };
                }
                chunk.Links = arr;
                double ms = sw.Elapsed.TotalMilliseconds;
                Interlocked.Increment(ref Paths);
                lock (Lock)
                {
                    PathMs += ms; if (ms > MaxPathMs) MaxPathMs = ms;
                    Working.Remove(k);
                    if (world != _world) return;   // the world changed meanwhile: not this one's
                    Ready[k] = chunk;
                }
                Finished.Enqueue((chunk.I, chunk.J, world));
            }
            catch (Exception e)
            {
                Interlocked.Increment(ref Errors); LastError = "paths " + chunk.I + "," + chunk.J + ": " + e.Message;
                lock (Lock) Working.Remove(k);
            }
        }

        private static void Index(Vector3d c, out int i, out int j)
        {
            i = (int)Math.Round(c.x / _size);
            j = (int)Math.Round(c.z / _size);
        }

        /// Over MaxChunks: drop the ready chunks farthest from the player (made again when asked).
        private static void EvictFar()
        {
            if (Ready.Count <= MaxChunks || mainscript.s?.player == null) return;
            var p = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            RoadAtlas.ChunkAt(p.x, p.z, out int pi, out int pj);
            var all = new List<(long d, long k)>();
            foreach (var kv in Ready) all.Add((Math.Max(Math.Abs((long)kv.Value.I - pi), Math.Abs((long)kv.Value.J - pj)), kv.Key));
            all.Sort((a, b) => b.d.CompareTo(a.d));
            for (int n = 0; n < all.Count && Ready.Count > MaxChunks; n++)
                if (Ready.TryRemove(all[n].k, out _)) Evicted++;
        }

        // ------------------------------------------------------------------ diagnostics (bridge `call`)

        public static string Stats()
        {
            int pending, working;
            lock (Lock) { pending = Pending.Count; working = Working.Count; }
            var ic = CultureInfo.InvariantCulture;
            return "{\"available\":" + (_available ? "true" : "false") + ",\"world\":" + _world + ",\"side\":" + (_side ? "true" : "false") +
                   ",\"ready\":" + Ready.Count + ",\"pending\":" + pending + ",\"working\":" + working + ",\"topologies\":" + Topologies +
                   ",\"paths\":" + Paths + ",\"evicted\":" + Evicted + ",\"errors\":" + Errors +
                   ",\"topologyMsMean\":" + (Topologies > 0 ? TopologyMs / Topologies : 0).ToString("F3", ic) + ",\"topologyMsMax\":" + MaxTopologyMs.ToString("F3", ic) +
                   ",\"pathMsMean\":" + (Paths > 0 ? PathMs / Paths : 0).ToString("F3", ic) + ",\"pathMsMax\":" + MaxPathMs.ToString("F3", ic) +
                   ",\"lastError\":\"" + LastError.Replace("\\", "/").Replace("\"", "'") + "\"}";
        }

        /// Queue the (2ring+1)^2 chunks around chunk (i, j).
        public static string Want(int i, int j, int ring)
        {
            int n = 0;
            for (int a = -ring; a <= ring; a++) for (int b = -ring; b <= ring; b++) if (I.Chunk(i + a, j + b) == null) n++;
            return n + " queued or on their way";
        }

        /// The atlas against the live generator: every generated road of every live chunk that has all its links (its
        /// own roads and its links up and right), against the atlas's link with the same two dots in the same chunk:
        /// the same links (none missing, none extra, same kind), and the live road's bones' distance to the atlas's
        /// course (worst), and the lengths. Asks for the atlas chunks it lacks: call again once they are ready.
        public static string Check()
        {
            if (!_available) return "{\"error\":\"no atlas for this world\"}";
            var real = _real;
            int chunks = 0, waiting = 0, links = 0, missing = 0, extra = 0, kindDiffer = 0, generated = 0;
            double worst = 0, worstLen = 0; string worstAt = "";
            foreach (var kv in real.chunks)
            {
                var dc = kv.Value;
                if (dc == null || !dc.insideConnected || (real.hasSideRoad && !(dc.outsideUConnected && dc.outsideRConnected))) continue;
                Index(kv.Key, out int i, out int j);
                var ac = I.Chunk(i, j);
                if (ac == null) { waiting++; continue; }
                chunks++;
                var byEnds = new Dictionary<(long, long), RoadLink>();
                foreach (var l in ac.Links) byEnds[(l.From, l.To)] = l;
                var seen = new HashSet<(long, long)>();
                foreach (var r in dc.roads)
                {
                    if (r == null) continue;
                    Index(r.chunk1, out int i1, out int j1); Index(r.chunk2, out int i2, out int j2);
                    var ends = (RoadAtlas.NodeId(i1, j1, r.id1), RoadAtlas.NodeId(i2, j2, r.id2));
                    links++;
                    if (!byEnds.TryGetValue(ends, out var al)) { missing++; continue; }
                    seen.Add(ends);
                    var kind = r.roadType == roadGenScript.roadTypeEmu.mainRoad ? RoadKind.Main : r.roadType == roadGenScript.roadTypeEmu.sideRoad ? RoadKind.Side : RoadKind.SideEmpty;
                    if (kind != al.Kind) kindDiffer++;
                    if (!r.generated || r.roadElements == null) continue;
                    generated++;
                    double liveLen = 0; Vector3d? last = null;
                    foreach (var el in r.roadElements)
                        foreach (var b in el.bonePos)
                        {
                            double d = Math.Sqrt(PathDist2(al.Path, b.x, b.z));
                            if (d > worst) { worst = d; worstAt = b.x.ToString("F0", CultureInfo.InvariantCulture) + "," + b.z.ToString("F0", CultureInfo.InvariantCulture); }
                            if (last.HasValue && !(last.Value.x == b.x && last.Value.z == b.z)) liveLen += Math.Sqrt((b.x - last.Value.x) * (b.x - last.Value.x) + (b.z - last.Value.z) * (b.z - last.Value.z));
                            last = b;
                        }
                    if (liveLen > 0) worstLen = Math.Max(worstLen, Math.Abs(al.Length - liveLen) / liveLen);
                }
                foreach (var l in ac.Links) if (!seen.Contains((l.From, l.To))) extra++;
            }
            var ic = CultureInfo.InvariantCulture;
            return "{\"chunks\":" + chunks + ",\"waiting\":" + waiting + ",\"links\":" + links + ",\"missing\":" + missing + ",\"extra\":" + extra +
                   ",\"kindDiffer\":" + kindDiffer + ",\"generated\":" + generated + ",\"worstBoneM\":" + worst.ToString("F3", ic) + ",\"worstAt\":\"" + worstAt +
                   "\",\"worstLengthFrac\":" + worstLen.ToString("F5", ic) + "}";
        }

        private static double PathDist2(double[] xz, double x, double z)
        {
            double best = double.MaxValue;
            for (int k = 2; k < xz.Length; k += 2)
                best = Math.Min(best, RoadAtlasPath.SegDist2(x, z, xz[k - 2], xz[k - 1], xz[k], xz[k + 1]));
            return xz.Length == 2 ? (xz[0] - x) * (xz[0] - x) + (xz[1] - z) * (xz[1] - z) : best;
        }
    }
}
