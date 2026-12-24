using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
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
    /// Places (RoadAtlas.Places): the map's building generators' candidates for a road chunk (the game's RandomPoints and
    /// SelectTypes on scratch chunks, main thread, in the same budget), each put to the nearest road of its kind in the
    /// 3 x 3 road chunks around on a worker (AlignPosToRoad's rule, flat). Checked in a game (PlacesCheck, three spots,
    /// 2026-12-20): ~96 % of the buildings the game placed have an atlas place of the same building within 60 m; the
    /// rest: two on another nearby road, two the game hadn't placed (yet).
    ///
    /// An add-on landscape that lays its roads itself gives their courses (TerrainSource.LinkCourse; planning one can take
    /// tens of ms, so those chunks are laid one after another on a thread of their own, below normal priority); old 2023 terrain and image maps have no atlas (Available false).
    ///
    /// Runtime switches (bridge `set`): TLDRevamp.WorldGen.RoadAtlasService.BudgetMs / .MaxChunks / .MaxPending.
    /// Diagnostics: bridge `call TLDRevamp.WorldGen.RoadAtlasService.Stats`, `.Check` (the atlas against the live
    /// generator's own roads around the player), `.Want <i> <j> <ring>` (queue the chunks around one).
    public sealed class RoadAtlasService : RoadAtlas.IBackend
    {
        public static float BudgetMs = 1f;
        public static int MaxChunks = 240, MaxPending = 600;
        public static long Topologies, Paths, Evicted, Dropped, Errors, DotSteps;
        /// Main-thread steps (a chunk's links, a place chunk's candidates) over 1 and 4 ms: a garbage collection or a first
        /// use lands in one now and then; a steady cost shows here as many.
        public static long StepsOver1, StepsOver4;
        public static double DotMs, MaxDotMs;
        public static double TopologyMs, MaxTopologyMs, PathMs, MaxPathMs;
        public static string LastError = "";

        private static readonly RoadAtlasService I = new RoadAtlasService();
        public static void Install()
        {
            RoadAtlas.Backend = I;
            // compiled now (at the main menu), not on a frame in the world: a first use cost 17 ms (2026-12-20)
            try
            {
                foreach (var m in new MethodInfo[] {
                             GameLookups.Method(typeof(poiGenScript.chunkClass), nameof(poiGenScript.chunkClass.SelectTypes)),
                             GameLookups.Method(typeof(poiGenScript), nameof(poiGenScript.RandomPoints)),
                             new Action<PlaceJob, (int, Vector3d, List<Vector3d>, List<int>, int)>(MakeCandidates).Method,
                             new Action<PlaceJob>(Scan).Method,
                             new Action<int, int, List<Cand>, List<RoadChunk>, int>(Align).Method,
                             new Action<int, int>(Topology).Method,
                             new Action<Stopwatch, int, int>(PlacesTick).Method })
                    if (m != null) System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(m.MethodHandle);
            }
            catch (Exception e) { LastError = "warm-up: " + e.Message; }
        }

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
        // places: asked for (under Lock), on a worker (under Lock), ready
        private static readonly HashSet<long> PlacesWanted = new HashSet<long>();
        private static readonly HashSet<long> PlacesWorking = new HashSet<long>();
        private static readonly ConcurrentDictionary<long, RoadPlaces> PlacesReady = new ConcurrentDictionary<long, RoadPlaces>();
        public static long PlaceChunks, PlaceCandidates;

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

        public RoadPlaces Places(int i, int j)
        {
            if (!_available) return null;
            long k = Key(i, j);
            if (PlacesReady.TryGetValue(k, out var p)) return p;
            lock (Lock)
            {
                if (PlacesWorking.Contains(k) || PlacesWanted.Count >= MaxPending) return null;
                PlacesWanted.Add(k);
            }
            for (int a = -1; a <= 1; a++) for (int b = -1; b <= 1; b++) Chunk(i + a, j + b);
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
            // a places job on its way (scanned, or being made into candidates) keeps it busy too: without that a job stopped
            // half way whenever nothing else was asked for (2026-12-20: signs waited for places for minutes)
            lock (Lock) idle = Pending.Count == 0 && PlacesWanted.Count == 0 && _making == null && Scanned.IsEmpty;
            if (idle) { EvictFar(); return; }
            var sw = Stopwatch.StartNew();
            var player = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            RoadAtlas.ChunkAt(player.x, player.z, out int pi, out int pj);
            PlacesTick(sw, pi, pj);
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
            double fm = sw.Elapsed.TotalMilliseconds; if (fm > MaxFrameMs) MaxFrameMs = fm;
        }

        /// The most main-thread milliseconds one frame spent here (the budget check is between steps, so a step's own length
        /// shows here).
        public static double MaxFrameMs;

        private static string KeyOf(roadGenScript g) => string.Join("|", g.GetInstanceID().ToString(CultureInfo.InvariantCulture),
            g.mapSetting.seed.ToString(CultureInfo.InvariantCulture), g.hasMainRoad ? "M" : "m", g.hasSideRoad ? "S" : "s",
            g.chunkSize.ToString("R", CultureInfo.InvariantCulture), MainRoadOnlyRoads.Enabled ? "O" : "o");

        private static void NewWorld(roadGenScript real, string key, bool usable)
        {
            lock (Lock)
            {
                Pending.Clear(); Working.Clear();
                Ready.Clear();
                PlacesWanted.Clear(); PlacesWorking.Clear(); PlacesReady.Clear();
                _making = null; while (Scanned.TryDequeue(out _)) { }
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
                // the dots it needs, one dot chunk a step (a chunk whose 3 x 3 were all new took up to 8.9 ms, 2026-12-20)
                if (!Fixes.PureRoads.ShadowDotsReady(_real, cpos))
                {
                    lock (Lock) { Working.Remove(Key(i, j)); Pending.Add(Key(i, j)); }
                    DotSteps++;
                    double dm = sw.Elapsed.TotalMilliseconds;
                    DotMs += dm; if (dm > MaxDotMs) MaxDotMs = dm;
                    if (dm > 1.0) StepsOver1++; if (dm > 4.0) StepsOver4++;
                    return;
                }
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
            if (ms > 1.0) StepsOver1++; if (ms > 4.0) StepsOver4++;
            int world = _world; var noise = _noise;
            if (AddonTerrain.HasCourses) LayInTurn(() => Lay(chunk, links, noise, world));
            else ThreadPool.QueueUserWorkItem(_ => Lay(chunk, links, noise, world));
        }

        private static readonly Queue<Action> Turn = new Queue<Action>();
        private static bool _turning;

        /// One chunk after another on one low-priority thread, which ends when there is nothing left.
        private static void LayInTurn(Action lay)
        {
            lock (Turn) { Turn.Enqueue(lay); if (_turning) return; _turning = true; }
            new Thread(() =>
            {
                while (true)
                {
                    Action next;
                    lock (Turn) { if (Turn.Count == 0) { _turning = false; return; } next = Turn.Dequeue(); }
                    next();
                }
            }) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal, Name = "TLDRevamp road courses" }.Start();
        }

        /// Courses an add-on landscape gave.
        public static long OwnCourses;

        /// The link's course: the add-on landscape's where it lays the road itself, else the game's.
        private static double[] Course(Link l, RoadAtlasPath.Noise noise, out double len)
        {
            var own = AddonTerrain.LinkCourse(l.Ax, l.Az, l.Bx, l.Bz);
            if (own == null) return RoadAtlasPath.Follow(l.Ax, l.Az, l.Bx, l.Bz, noise, NoiseS3D.Noise, out len);
            len = 0;
            for (int k = 2; k + 1 < own.Length; k += 2) { double dx = own[k] - own[k - 2], dz = own[k + 1] - own[k - 1]; len += Math.Sqrt(dx * dx + dz * dz); }
            Interlocked.Increment(ref OwnCourses);
            return own;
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
                    if (world != _world) { lock (Lock) Working.Remove(k); return; }   // (the world changed: no planning for nothing)
                    var path = Course(l, noise, out double len);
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
                if (Ready.TryRemove(all[n].k, out _)) { Evicted++; PlacesReady.TryRemove(all[n].k, out _); }
        }

        // ------------------------------------------------------------------ places

        /// A building candidate as the game's building generator makes it: its spot (before it is moved to a road), its
        /// building, which road it goes to (poiGenScript.alignToRoadEmu: 0 none, 1 any, 2 main, 3 side) and how far off.
        private struct Cand { public double X, Z, RoadDist; public int Building, Align; public string Name; }

        /// A road chunk's places on their way: its place chunks found on a worker (RandomPoints: plain arithmetic), then
        /// made into candidates on the main thread one place chunk at a time while the frame's budget lasts (the biome
        /// there and SelectTypes, which reads the buildings' prefabs), then put to their roads on a worker (Align).
        private sealed class PlaceJob
        {
            public int I, J, World;
            public List<Gen> Gens;
            public readonly List<(int gen, Vector3d centre, List<Vector3d> points, List<int> seeds, int chseed)> Chunks = new List<(int, Vector3d, List<Vector3d>, List<int>, int)>();
            public int Next;
            public readonly List<Cand> Cands = new List<Cand>();
        }
        /// A building generator's numbers, read on the main thread for the worker.
        private struct Gen { public poiGenScript P; public float ChunkSize, MinDist; public int MinCount, MaxCount, Seed; public bool Roads; }
        private static readonly ConcurrentQueue<PlaceJob> Scanned = new ConcurrentQueue<PlaceJob>();
        private static PlaceJob _making;
        private static readonly Dictionary<int, string> Names = new Dictionary<int, string>();
        public static double ScanMs, MaxScanMs, BiomeMs, MaxBiomeMs, SelectMs, MaxSelectMs;
        public static long PlaceChunkSteps;

        /// Main thread, in the frame's budget: road chunks whose places are asked for and whose 3 x 3 road chunks are
        /// ready go to a worker for their place chunks; scanned ones get their candidates here, a place chunk at a time.
        private static void PlacesTick(Stopwatch sw, int pi, int pj)
        {
            // first: candidates of the job being made, while the budget lasts
            while (sw.Elapsed.TotalMilliseconds < BudgetMs)
            {
                if (_making == null && !Scanned.TryDequeue(out _making)) break;
                var job = _making;
                if (job.World != _world) { lock (Lock) PlacesWorking.Remove(Key(job.I, job.J)); _making = null; continue; }
                if (job.Next < job.Chunks.Count)
                {
                    try { MakeCandidates(job, job.Chunks[job.Next]); }
                    catch (Exception e) { Errors++; LastError = "places " + job.I + "," + job.J + ": " + e.Message; }
                    job.Next++;
                    PlaceChunkSteps++;
                    continue;
                }
                // all made: to its roads
                _making = null;
                var nine = new List<RoadChunk>(9);
                for (int a = -1; a <= 1; a++) for (int b = -1; b <= 1; b++) if (Ready.TryGetValue(Key(job.I + a, job.J + b), out var rc)) nine.Add(rc);
                PlaceChunks++; PlaceCandidates += job.Cands.Count;
                var cands = job.Cands; int ji = job.I, jj = job.J, world = job.World;
                ThreadPool.QueueUserWorkItem(_ => Align(ji, jj, cands, nine, world));
            }
            // then: start the nearest wanted road chunk whose 3 x 3 is ready (a worker finds its place chunks)
            if (sw.Elapsed.TotalMilliseconds >= BudgetMs) return;
            long next = 0; bool any = false; long best = long.MaxValue;
            lock (Lock)
            {
                foreach (var k in PlacesWanted)
                {
                    int i = (int)(k >> 32), j = (int)k;
                    bool ready = true;
                    for (int a = -1; a <= 1 && ready; a++) for (int b = -1; b <= 1 && ready; b++) ready = Ready.ContainsKey(Key(i + a, j + b));
                    if (!ready) continue;
                    long d = Math.Max(Math.Abs((long)i - pi), Math.Abs((long)j - pj));
                    if (d < best) { best = d; next = k; any = true; }
                }
                if (!any) return;
                PlacesWanted.Remove(next);
                PlacesWorking.Add(next);
            }
            var nj = new PlaceJob { I = (int)(next >> 32), J = (int)next, World = _world, Gens = Gens() };
            ThreadPool.QueueUserWorkItem(_ => Scan(nj));
        }

        /// The map's building generators that work with this road generator (main thread).
        private static List<Gen> Gens()
        {
            var list = new List<Gen>();
            var map = menuhandler.s != null ? menuhandler.s.currentMainMap : null;
            if (map == null || map.poiGens == null) return list;
            foreach (var p in map.poiGens)
            {
                if (p == null || p.chunkSize <= 0f || p.mapSetting == null || (p.roadgen != null && p.roadgen != _real)) continue;
                list.Add(new Gen { P = p, ChunkSize = p.chunkSize, MinDist = p.minDistBetween, MinCount = p.minCount, MaxCount = p.maxCount, Seed = p.mapSetting.seed, Roads = p.roadAffects && p.roadgen != null });
            }
            return list;
        }

        /// Worker thread: the place chunks of every generator whose square comes within one chunk of road chunk (i, j)
        /// and that have a spot in it (the game's RandomPoints: a seeded Random and arithmetic).
        private static void Scan(PlaceJob job)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                double s = _size, x0 = (job.I - 0.5) * s, x1 = (job.I + 0.5) * s, z0 = (job.J - 0.5) * s, z1 = (job.J + 0.5) * s;
                for (int gi = 0; gi < job.Gens.Count; gi++)
                {
                    var g = job.Gens[gi];
                    double ps = g.ChunkSize;
                    for (long k = (long)Math.Floor(x0 / ps) - 1; k <= (long)Math.Ceiling(x1 / ps) + 1; k++)
                        for (long l = (long)Math.Floor(z0 / ps) - 1; l <= (long)Math.Ceiling(z1 / ps) + 1; l++)
                        {
                            var centre = new Vector3d(k * ps, 0.0, l * ps);
                            if (!poiGenScript.RandomPoints(g.MinCount, g.MaxCount, g.MinDist, centre, mainscript.GetChunkID(centre, g.ChunkSize), g.ChunkSize,
                                    g.Seed, out var points, out var seeds, out int chseed)) continue;
                            bool inside = false;
                            foreach (var pt in points) if (pt.x >= x0 && pt.x < x1 && pt.z >= z0 && pt.z < z1) { inside = true; break; }
                            if (inside) job.Chunks.Add((gi, centre, points, seeds, chseed));
                        }
                }
                double ms = sw.Elapsed.TotalMilliseconds;
                lock (Lock) { ScanMs += ms; if (ms > MaxScanMs) MaxScanMs = ms; }
                Scanned.Enqueue(job);
            }
            catch (Exception e)
            {
                Interlocked.Increment(ref Errors); LastError = "scan " + job.I + "," + job.J + ": " + e.Message;
                lock (Lock) PlacesWorking.Remove(Key(job.I, job.J));
            }
        }

        /// Main thread: one place chunk's candidates, as the game's GenChunk makes them (on a scratch chunk of ours: the
        /// live generator is never touched), those whose spot is in the job's road chunk.
        private static void MakeCandidates(PlaceJob job, (int gen, Vector3d centre, List<Vector3d> points, List<int> seeds, int chseed) pc)
        {
            var g = job.Gens[pc.gen];
            double s = _size, x0 = (job.I - 0.5) * s, x1 = (job.I + 0.5) * s, z0 = (job.J - 0.5) * s, z1 = (job.J + 0.5) * s;
            var t = Stopwatch.StartNew();
            int biome = g.P.terrainGen != null ? g.P.terrainGen.GetBiomeInt(pc.centre) : 0;
            double bm = t.Elapsed.TotalMilliseconds; BiomeMs += bm; if (bm > MaxBiomeMs) MaxBiomeMs = bm;
            t.Restart();
            var cc = new poiGenScript.chunkClass();
            cc.SelectTypes(g.P, pc.points, pc.seeds, pc.centre, pc.chseed, biome);
            if (cc.poiToPlace != null)
                foreach (var tp in cc.poiToPlace)
                {
                    if (!(tp.pos.x >= x0 && tp.pos.x < x1 && tp.pos.z >= z0 && tp.pos.z < z1)) continue;
                    if (!Names.TryGetValue(tp.tipus, out var name))
                    {
                        var prefab = itemdatabase.s.Building(tp.tipus);
                        Names[tp.tipus] = name = prefab != null ? prefab.name : tp.tipus.ToString(CultureInfo.InvariantCulture);
                    }
                    job.Cands.Add(new Cand { X = tp.pos.x, Z = tp.pos.z, Building = tp.tipus, RoadDist = tp.roadDist, Align = g.Roads ? (int)tp.roadType : 0, Name = name });
                }
            double sm = t.Elapsed.TotalMilliseconds; SelectMs += sm; if (sm > MaxSelectMs) MaxSelectMs = sm;
            if (bm + sm > 1.0) StepsOver1++; if (bm + sm > 4.0) StepsOver4++;
        }

        /// Worker thread: each candidate to the nearest road of its kind in the 3 x 3 road chunks around (the game's
        /// AlignPosToRoad: the road nearest the spot, then the point on it nearest the spot held within the link's
        /// span, 10 m short of its ends; the building its own distance off it, on the spot's side).
        private static void Align(int i, int j, List<Cand> cands, List<RoadChunk> nine, int world)
        {
            long key = Key(i, j);
            try
            {
                var links = new List<RoadLink>();
                var seen = new HashSet<(long, long)>();
                var ends = new Dictionary<(long, long), (double ax, double az, double bx, double bz)>();
                foreach (var c in nine)
                    foreach (var l in c.Links)
                        if (seen.Add((l.From, l.To))) { links.Add(l); ends[(l.From, l.To)] = (l.Path[0], l.Path[1], l.Path[l.Path.Length - 2], l.Path[l.Path.Length - 1]); }
                var outp = new RoadPlace[cands.Count];
                for (int n = 0; n < cands.Count; n++)
                {
                    var c = cands[n];
                    var pl = new RoadPlace { Building = c.Building, Name = c.Name, Kind = PlaceKind.Away, X = c.X, Z = c.Z };
                    if (c.Align != 0)
                    {
                        RoadLink best = null; double bd = double.MaxValue;
                        foreach (var l in links)
                        {
                            if (c.Align == 2 && l.Kind != RoadKind.Main) continue;
                            if (c.Align == 3 && l.Kind == RoadKind.Main) continue;
                            double d = Nearest(l.Path, c.X, c.Z, out _, out _, out _);
                            if (d < bd) { bd = d; best = l; }
                        }
                        if (best != null)
                        {
                            var e = ends[(best.From, best.To)];
                            double dx = e.bx - e.ax, dz = e.bz - e.az, len = Math.Sqrt(dx * dx + dz * dz);
                            double qx = c.X, qz = c.Z;
                            if (len > 1e-6)
                            {
                                dx /= len; dz /= len;
                                double mx = (e.ax + e.bx) * 0.5, mz = (e.az + e.bz) * 0.5;
                                double sAlong = (c.X - mx) * dx + (c.Z - mz) * dz, half = Math.Max(0.0, len * 0.5 - 10.0);
                                double clamped = Math.Max(-half, Math.Min(half, sAlong));
                                qx = c.X + dx * (clamped - sAlong); qz = c.Z + dz * (clamped - sAlong);
                            }
                            Nearest(best.Path, qx, qz, out double px, out double pz, out double along);
                            double ox = qx - px, oz = qz - pz, ol = Math.Sqrt(ox * ox + oz * oz);
                            if (ol > 1e-6) { px += ox / ol * c.RoadDist; pz += oz / ol * c.RoadDist; }
                            pl.Kind = best.Kind == RoadKind.Main ? PlaceKind.MainRoad : PlaceKind.SideRoad;
                            pl.X = px; pl.Z = pz; pl.From = best.From; pl.To = best.To; pl.Along = along;
                        }
                    }
                    outp[n] = pl;
                }
                var places = new RoadPlaces { I = i, J = j, World = world, All = outp };
                lock (Lock)
                {
                    PlacesWorking.Remove(key);
                    if (world != _world) return;
                    PlacesReady[key] = places;
                }
            }
            catch (Exception e)
            {
                Interlocked.Increment(ref Errors); LastError = "align " + i + "," + j + ": " + e.Message;
                lock (Lock) PlacesWorking.Remove(key);
            }
        }

        /// The distance from (x, z) to a course of x, z pairs; the nearest point on it and how far along it that is.
        private static double Nearest(double[] xz, double x, double z, out double px, out double pz, out double along)
        {
            double best = double.MaxValue, run = 0; px = xz[0]; pz = xz[1]; along = 0;
            for (int k = 2; k < xz.Length; k += 2)
            {
                double ax = xz[k - 2], az = xz[k - 1], bx = xz[k], bz = xz[k + 1];
                double dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz, seg = Math.Sqrt(l2);
                double t = l2 > 0 ? ((x - ax) * dx + (z - az) * dz) / l2 : 0;
                if (t < 0) t = 0; else if (t > 1) t = 1;
                double qx = ax + dx * t, qz = az + dz * t, d2 = (qx - x) * (qx - x) + (qz - z) * (qz - z);
                if (d2 < best) { best = d2; px = qx; pz = qz; along = run + seg * t; }
                run += seg;
            }
            if (xz.Length == 2) best = (xz[0] - x) * (xz[0] - x) + (xz[1] - z) * (xz[1] - z);
            return Math.Sqrt(best);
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
                   ",\"dotSteps\":" + DotSteps + ",\"dotMsMean\":" + (DotSteps > 0 ? DotMs / DotSteps : 0).ToString("F3", CultureInfo.InvariantCulture) + ",\"dotMsMax\":" + MaxDotMs.ToString("F3", CultureInfo.InvariantCulture) + ",\"stepsOver1ms\":" + StepsOver1 + ",\"stepsOver4ms\":" + StepsOver4 + ",\"topologyMsMean\":" + (Topologies > 0 ? TopologyMs / Topologies : 0).ToString("F3", ic) + ",\"topologyMsMax\":" + MaxTopologyMs.ToString("F3", ic) +
                   ",\"pathMsMean\":" + (Paths > 0 ? PathMs / Paths : 0).ToString("F3", ic) + ",\"pathMsMax\":" + MaxPathMs.ToString("F3", ic) +
                   ",\"placeChunks\":" + PlaceChunks + ",\"placesReady\":" + PlacesReady.Count + ",\"placeCandidates\":" + PlaceCandidates +
                   ",\"placeSteps\":" + PlaceChunkSteps + ",\"biomeMsMean\":" + (PlaceChunkSteps > 0 ? BiomeMs / PlaceChunkSteps : 0).ToString("F3", ic) + ",\"biomeMsMax\":" + MaxBiomeMs.ToString("F3", ic) +
                   ",\"selectMsMean\":" + (PlaceChunkSteps > 0 ? SelectMs / PlaceChunkSteps : 0).ToString("F3", ic) + ",\"selectMsMax\":" + MaxSelectMs.ToString("F3", ic) +
                   ",\"scanMsMean\":" + (PlaceChunks > 0 ? ScanMs / PlaceChunks : 0).ToString("F3", ic) + ",\"scanMsMax\":" + MaxScanMs.ToString("F3", ic) +
                   ",\"frameMsMax\":" + MaxFrameMs.ToString("F3", ic) +
                   ",\"lastError\":\"" + LastError.Replace("\\", "/").Replace("\"", "'") + "\"}";
        }

        /// The atlas's places against the buildings the live generator has placed within `radius` m of the player (only
        /// building generator chunks with every candidate placed): each placed building matched to an atlas place of the
        /// same building within 60 m (the game pushes a building out to its far distance on a sloped road; the atlas,
        /// without heights, puts it at its near one). The start house is the world's own, not a generated one. Asks for the places it lacks: call again once they are ready.
        public static string PlacesCheck(float radius)
        {
            if (!_available || mainscript.s?.player == null) return "{\"error\":\"no atlas for this world\"}";
            var map = menuhandler.s.currentMainMap;
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            var live = new List<(int id, double x, double z, bool aligned)>();
            foreach (var p in map.poiGens)
            {
                if (p == null || p.chunks == null) continue;
                foreach (var ch in p.chunks.Values)
                {
                    if (ch == null || ch.pois == null || (ch.poiToPlace != null && ch.poiToPlace.Count > 0)) continue;
                    foreach (var poi in ch.pois.Values)
                    {
                        if (poi == null || poi.id < 0 || poi.id == (int)itemdatabase.b.kezdohaz) continue;
                        double dx = poi.pos.x - me.x, dz = poi.pos.z - me.z;
                        if (dx * dx + dz * dz <= (double)radius * radius) live.Add((poi.id, poi.pos.x, poi.pos.z, poi.alignedToRoad));
                    }
                }
            }
            RoadAtlas.ChunkAt(me.x, me.z, out int pi, out int pj);
            var atlas = new List<RoadPlace>(); int waiting = 0;
            for (int a = -1; a <= 1; a++)
                for (int b = -1; b <= 1; b++)
                {
                    var pl = I.Places(pi + a, pj + b);
                    if (pl == null) { waiting++; continue; }
                    foreach (var x in pl.All) { double dx = x.X - me.x, dz = x.Z - me.z; if (dx * dx + dz * dz <= (double)radius * radius) atlas.Add(x); }
                }
            int matched = 0; double worst = 0; var used = new bool[atlas.Count]; var missed = new List<string>();
            foreach (var l in live)
            {
                int best = -1; double bd = 60.0;
                for (int n = 0; n < atlas.Count; n++)
                {
                    if (used[n] || atlas[n].Building != l.id) continue;
                    double d = Math.Sqrt((atlas[n].X - l.x) * (atlas[n].X - l.x) + (atlas[n].Z - l.z) * (atlas[n].Z - l.z));
                    if (d < bd) { bd = d; best = n; }
                }
                if (best >= 0) { used[best] = true; matched++; worst = Math.Max(worst, bd); }
                else if (missed.Count < 6) missed.Add(l.id + "@" + l.x.ToString("F0", CultureInfo.InvariantCulture) + "," + l.z.ToString("F0", CultureInfo.InvariantCulture) + (l.aligned ? "r" : "a"));
            }
            var extra = new List<string>();
            for (int n = 0; n < atlas.Count && extra.Count < 6; n++)
                if (!used[n]) extra.Add(atlas[n].Building + "@" + atlas[n].X.ToString("F0", CultureInfo.InvariantCulture) + "," + atlas[n].Z.ToString("F0", CultureInfo.InvariantCulture) + atlas[n].Kind.ToString()[0]);
            return "{\"waiting\":" + waiting + ",\"live\":" + live.Count + ",\"atlas\":" + atlas.Count + ",\"matched\":" + matched +
                   ",\"worstM\":" + worst.ToString("F1", CultureInfo.InvariantCulture) + ",\"liveUnmatched\":\"" + string.Join(" ", missed) +
                   "\",\"atlasUnmatched\":\"" + string.Join(" ", extra) + "\"}";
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
