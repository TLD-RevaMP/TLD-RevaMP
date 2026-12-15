using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using TLDRevamp.Multiplayer;
using UnityEngine;
using UnityEngine.Networking;

namespace TLDRevamp.Net
{
    public static partial class ModsScreen
    {
        /// The mods' pictures (docs/plans/MOD-MENU-IMAGES.md): the catalog's icons and screenshots, fetched when something
        /// on screen asks for them, checked against the catalog's hash, kept on disk (ModImageCache) and drawn from there.
        /// - Fetching: two at a time, each stopped past the catalog's size; a failed address tries the catalog's mirror
        ///   once; a picture that fails is not asked for again this game run.
        /// - Decoding: off the main thread, by Unity's texture download (DownloadHandlerTexture) reading the kept file;
        ///   the bytes are checked and written on a worker thread.
        /// - Textures: icons and the strip's thumbnails are scaled down on the GPU to small textures; a screenshot's
        ///   full picture is a mipmapped render texture (sharp at any size it is shown), at most MaxFull of them at once.
        /// - Everything is freed when the Mods list closes (Release); the files stay.
        internal static class ModImages
        {
            internal const int MaxFull = 3, IconSide = 256, ThumbWidth = 384, ThumbHeight = 216, MaxFetches = 2, MaxDecodes = 2;
            private enum State { Waiting, Fetching, Storing, Kept, Decoding, Ready, Failed }

            private sealed class Pic
            {
                internal string Hash, Url, Mirror, Name; internal long Size; internal bool Icon;
                internal int MaxBytes, MaxSide; internal long MaxPixels;
                internal State State; internal bool Stale;          // unhashed icon kept more than a week: fetched again first
                internal Texture2D Small;                            // the icon, or the screenshot's thumbnail
                internal RenderTexture Full;                         // the screenshot, mipmapped (screenshots only)
                internal float FullAsked = -1f;                      // when the full picture was last asked for
                internal float Started;                              // when its fetch started (TestDelay)
                internal bool TriedMirror;
                internal UnityWebRequest Request; internal ModCatalog.LimitedDownload Data;
                internal Task<string> Store;
                internal string File;
            }

            private static readonly Dictionary<string, Pic> Pics = new Dictionary<string, Pic>(StringComparer.Ordinal);
            private static readonly HashSet<string> FailedThisRun = new HashSet<string>(StringComparer.Ordinal);
            private static readonly List<Pic> Fetching = new List<Pic>(), Decoding = new List<Pic>();
            private static readonly Queue<Pic> FetchQueue = new Queue<Pic>(), DecodeQueue = new Queue<Pic>();
            private static ModImageCache _cache;
            /// Tests only (bridge mods view slow=<s>): a fetch counts as done no sooner than this many seconds after it
            /// started, as on a slow connection. 0 in play.
            internal static float TestDelay;
            /// The main thread's share of the work (Poll), for the bridge: the most one frame cost, the total, frames.
            private static readonly System.Diagnostics.Stopwatch Clock = new System.Diagnostics.Stopwatch();
            private static double _maxFrameMs, _totalMs; private static int _busyFrames;
            /// changes when a picture arrives or fails, so what shows them draws again; IconVersion only for icons (the
            /// list's rows are made again for it, not for every screenshot)
            internal static int Version, IconVersion;

            private static ModImageCache Cache => _cache ?? (_cache = new ModImageCache(Path.Combine(BepInEx.Paths.CachePath, "tldrevamp-modimages")));

            /// The row's picture for this mod: its icon once it is here. loading: it has one that isn't here yet (the row
            /// keeps its square plain meanwhile, so letters don't flash before every picture).
            internal static Texture Icon(ModCatalog.Mod m, out bool loading)
            {
                loading = false;
                if (m?.Icon == null || DedicatedServer.Enabled) return null;
                var p = Get(m.IconHash, m.Icon, ModCatalog.MirrorUrl(ModCatalog.Current?.ImageMirror, m.IconHash), m.IconSize, true, m.Name ?? m.Id);
                loading = p.State != State.Failed && p.State != State.Ready;
                return p.Small;
            }

            /// A screenshot's thumbnail for the strip, once it is here (null meanwhile, or after it failed: Failed says).
            internal static Texture Thumb(ModCatalog.Screenshot s) => s == null || DedicatedServer.Enabled ? null : Get(s).Small;

            /// A screenshot's full picture, once it is here. Asking keeps it (the least recently asked for go first when
            /// more than MaxFull are held); asking again after it went decodes it again from the kept file.
            internal static Texture Full(ModCatalog.Screenshot s)
            {
                if (s == null || DedicatedServer.Enabled) return null;
                var p = Get(s);
                p.FullAsked = Time.unscaledTime;
                if (p.Full != null && !p.Full.IsCreated()) { UnityEngine.Object.Destroy(p.Full); p.Full = null; }   // the GPU lost it
                if (p.Full == null && p.State == State.Ready) { p.State = State.Kept; DecodeQueue.Enqueue(p); }
                return p.Full;
            }

            internal static bool Failed(ModCatalog.Screenshot s) => s != null && FailedThisRun.Contains(Key(s.Hash, s.Url));
            internal static bool Failed(ModCatalog.Mod m) => m?.Icon != null && FailedThisRun.Contains(Key(m.IconHash, m.Icon));

            private static Pic Get(ModCatalog.Screenshot s) => Get(s.Hash, s.Url, ModCatalog.MirrorUrl(ModCatalog.Current?.ImageMirror, s.Hash), s.Size, false, s.Caption);
            private static string Key(string hash, string url) => ModCatalog.HashOf(hash) ?? "url:" + url;

            private static Pic Get(string hash, string url, string mirror, long size, bool icon, string name)
            {
                string key = Key(hash, url);
                if (Pics.TryGetValue(key, out var p)) return p;
                p = new Pic
                {
                    Hash = ModCatalog.HashOf(hash), Url = url, Mirror = mirror, Size = size, Icon = icon, Name = name,
                    MaxBytes = icon ? ModCatalog.MaxIconBytes : ModCatalog.MaxScreenshotBytes,
                    MaxSide = icon ? ModCatalog.MaxIconSide : ModCatalog.MaxScreenshotSide,
                    MaxPixels = icon ? (long)ModCatalog.MaxIconSide * ModCatalog.MaxIconSide : ModCatalog.MaxScreenshotPixels,
                };
                p.File = Cache.PathFor(p.Hash, url);
                Pics[key] = p;
                if (FailedThisRun.Contains(key)) { p.State = State.Failed; return p; }
                if (Cache.Has(p.Hash, url, size, out bool fresh))
                {
                    if (fresh) { p.State = State.Kept; DecodeQueue.Enqueue(p); return p; }
                    p.Stale = true;   // fetched again; if that fails, the kept one is used
                }
                FetchQueue.Enqueue(p);
                return p;
            }

            /// Every frame while the Mods list is open: starts and finishes fetches, checks and decodes.
            internal static void Poll()
            {
                bool busy = Fetching.Count + Decoding.Count + FetchQueue.Count + DecodeQueue.Count > 0;
                Clock.Restart();
                try
                {
                    for (int i = Fetching.Count - 1; i >= 0; i--) PollFetch(Fetching[i]);
                    while (Fetching.Count < MaxFetches && FetchQueue.Count > 0) StartFetch(FetchQueue.Dequeue(), false);
                    foreach (var p in Pics.Values)
                        if (p.State == State.Storing && p.Store != null && p.Store.IsCompleted) Stored(p);
                    for (int i = Decoding.Count - 1; i >= 0; i--) PollDecode(Decoding[i]);
                    while (Decoding.Count < MaxDecodes && DecodeQueue.Count > 0) StartDecode(DecodeQueue.Dequeue());
                    LimitFull();
                }
                catch (Exception e) { Diagnostics.QuietErrors.Once("ModImages.Poll", e); }
                Clock.Stop();
                if (busy || Clock.Elapsed.TotalMilliseconds > 0.2)
                {
                    double ms = Clock.Elapsed.TotalMilliseconds;
                    _totalMs += ms; _busyFrames++; if (ms > _maxFrameMs) _maxFrameMs = ms;
                }
            }

            /// For the bridge (mods images bench=<file>): what the old way, ImageConversion.LoadImage on the main thread
            /// (with mipmaps, as the icons were), costs for that kept picture; and the loader's own main-thread numbers
            /// since the last ask (reset=true clears them).
            internal static string Bench(string file, bool reset)
            {
                string old = "";
                if (!string.IsNullOrEmpty(file) && System.IO.File.Exists(file))
                {
                    var bytes = System.IO.File.ReadAllBytes(file);
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                    bool ok = ImageConversion.LoadImage(tex, bytes, true);
                    sw.Stop();
                    old = "LoadImage " + (ok ? tex.width + "x" + tex.height : "failed") + ": " + sw.Elapsed.TotalMilliseconds.ToString("F1") + " ms on the main thread; ";
                    UnityEngine.Object.Destroy(tex);
                }
                string mine = "loader on the main thread: max " + _maxFrameMs.ToString("F2") + " ms in one frame, " + _totalMs.ToString("F1") + " ms over " + _busyFrames + " frames";
                if (reset) { _maxFrameMs = 0; _totalMs = 0; _busyFrames = 0; }
                return old + mine;
            }

            private static void StartFetch(Pic p, bool mirror)
            {
                string url = mirror ? p.Mirror : p.Url;
                try
                {
                    p.State = State.Fetching;
                    p.Data = new ModCatalog.LimitedDownload(p.MaxBytes);
                    // a plain GET: no query, cookies or headers of ours (the catalog's addresses carry none either)
                    p.Request = new UnityWebRequest(url, "GET", p.Data, null) { timeout = 20, redirectLimit = 4 };
                    p.Request.SendWebRequest();
                    p.Started = Time.unscaledTime;
                    Fetching.Add(p);
                }
                catch (Exception e) { FetchFailed(p, e.Message); }
            }

            private static void PollFetch(Pic p)
            {
                if (p.Data.Exceeded) p.Request.Abort();
                if (!p.Request.isDone || TestDelay > 0f && Time.unscaledTime < p.Started + TestDelay) return;
                Fetching.Remove(p);
                string error = p.Data.Exceeded ? "larger than " + p.MaxBytes / 1024 + " KB" : p.Request.result != UnityWebRequest.Result.Success ? p.Request.error ?? "failed" : null;
                byte[] bytes = error == null ? p.Data.Bytes : null;
                p.Request.Dispose(); p.Request = null; p.Data = null;
                if (error != null) { FetchFailed(p, error); return; }
                // checked (hash, size, pixels) and written on a worker thread: hashing a screenshot is a few ms
                p.State = State.Storing;
                var cache = Cache; string hash = p.Hash, url = p.Url; long size = p.Size; int maxBytes = p.MaxBytes, maxSide = p.MaxSide; long maxPixels = p.MaxPixels;
                p.Store = Task.Run(() => cache.Store(bytes, hash, url, size, maxBytes, maxSide, maxPixels));
            }

            private static void Stored(Pic p)
            {
                string reason = p.Store.IsFaulted ? p.Store.Exception?.GetBaseException().Message : p.Store.Result;
                p.Store = null;
                if (reason != null) { FetchFailed(p, reason); return; }
                p.Stale = false; p.State = State.Kept; DecodeQueue.Enqueue(p);
            }

            /// Its own address failed: the mirror once, then a kept stale copy, then nothing (letters / "no picture").
            private static void FetchFailed(Pic p, string why)
            {
                Plugin.Log.LogInfo("Mod picture " + (p.Name ?? "") + ": " + (p.TriedMirror ? p.Mirror : p.Url) + ": " + why);
                if (!p.TriedMirror && p.Mirror != null) { p.TriedMirror = true; StartFetch(p, true); return; }
                if (p.Stale && System.IO.File.Exists(p.File)) { p.State = State.Kept; DecodeQueue.Enqueue(p); return; }
                Fail(p);
            }

            private static void Fail(Pic p)
            {
                p.State = State.Failed; FailedThisRun.Add(Key(p.Hash, p.Url)); Version++; if (p.Icon) IconVersion++;
            }

            private static void StartDecode(Pic p)
            {
                if (p.State != State.Kept) return;
                try
                {
                    p.State = State.Decoding;
                    Cache.Touch(p.Hash, p.Url);
                    // nonReadable: the picture goes to the GPU only, with no copy kept in memory
                    p.Request = UnityWebRequestTexture.GetTexture(new Uri(p.File).AbsoluteUri, true);
                    p.Request.SendWebRequest();
                    Decoding.Add(p);
                }
                catch (Exception e) { Plugin.Log.LogInfo("Mod picture " + p.Name + ": " + e.Message); Fail(p); }
            }

            private static void PollDecode(Pic p)
            {
                if (!p.Request.isDone) return;
                Decoding.Remove(p);
                Texture2D tex = null;
                try
                {
                    if (p.Request.result == UnityWebRequest.Result.Success) tex = DownloadHandlerTexture.GetContent(p.Request);
                    if (tex == null || tex.width < ModCatalog.MinPictureSide || tex.height < ModCatalog.MinPictureSide)
                    {
                        Plugin.Log.LogInfo("Mod picture " + p.Name + ": the kept file could not be read (" + (p.Request.error ?? "no picture") + ")");
                        try { System.IO.File.Delete(p.File); } catch (Exception e) { Diagnostics.QuietErrors.Once("ModImages.Delete", e); }
                        Fail(p); return;
                    }
                    tex.wrapMode = TextureWrapMode.Clamp; tex.filterMode = FilterMode.Bilinear;
                    if (p.Small == null)
                        p.Small = p.Icon ? Shrink(tex, IconSide, IconSide, "TLDRevampModIcon") : Shrink(tex, ThumbWidth, ThumbHeight, "TLDRevampModThumb");
                    if (!p.Icon && p.FullAsked >= 0f && p.Full == null) p.Full = Mipmapped(tex);
                    p.State = State.Ready; Version++; if (p.Icon) IconVersion++;
                }
                catch (Exception e) { Plugin.Log.LogInfo("Mod picture " + p.Name + ": " + e.Message); Fail(p); }
                finally
                {
                    if (tex != null) UnityEngine.Object.Destroy(tex);
                    p.Request?.Dispose(); p.Request = null;
                }
            }

            /// No more than MaxFull full pictures: the ones asked for longest ago go (they decode again when asked for).
            private static void LimitFull()
            {
                int held = 0;
                foreach (var p in Pics.Values) if (p.Full != null) held++;
                while (held > MaxFull)
                {
                    Pic oldest = null;
                    foreach (var p in Pics.Values) if (p.Full != null && (oldest == null || p.FullAsked < oldest.FullAsked)) oldest = p;
                    UnityEngine.Object.Destroy(oldest.Full); oldest.Full = null; oldest.FullAsked = -1f; held--;
                }
            }

            /// The picture scaled down on the GPU to fit w x h (never up), halving first so no pixel is skipped, into a
            /// small texture of its own.
            private static Texture2D Shrink(Texture src, int w, int h, string name)
            {
                float k = Mathf.Min(1f, Mathf.Min((float)w / src.width, (float)h / src.height));
                int tw = Mathf.Max(1, Mathf.RoundToInt(src.width * k)), th = Mathf.Max(1, Mathf.RoundToInt(src.height * k));
                Texture cur = src; RenderTexture tmp = null;
                int cw = src.width, ch = src.height;
                while (cw / 2 >= tw && ch / 2 >= th && (cw > 2 * tw || ch > 2 * th))
                {
                    cw /= 2; ch /= 2;
                    var half = RenderTexture.GetTemporary(cw, ch, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
                    half.filterMode = FilterMode.Bilinear;
                    Graphics.Blit(cur, half);
                    if (tmp != null) RenderTexture.ReleaseTemporary(tmp);
                    cur = tmp = half;
                }
                var rt = RenderTexture.GetTemporary(tw, th, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
                Graphics.Blit(cur, rt);
                if (tmp != null) RenderTexture.ReleaseTemporary(tmp);
                // the same format as the render texture (sRGB or not), so the GPU can copy it straight across
                var small = new Texture2D(tw, th, TextureFormat.ARGB32, false, !rt.sRGB)
                { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                if ((SystemInfo.copyTextureSupport & UnityEngine.Rendering.CopyTextureSupport.RTToTexture) != 0)
                {
                    small.Apply(false, true);                 // on the GPU only, then filled there
                    Graphics.CopyTexture(rt, small);
                }
                else
                {
                    var was = RenderTexture.active; RenderTexture.active = rt;
                    small.ReadPixels(new Rect(0, 0, tw, th), 0, 0); small.Apply(false, true);
                    RenderTexture.active = was;
                }
                RenderTexture.ReleaseTemporary(rt);
                return small;
            }

            /// The full picture with its mipmaps made on the GPU: drawn smaller than it is (the card) it stays smooth.
            private static RenderTexture Mipmapped(Texture2D src)
            {
                var rt = new RenderTexture(src.width, src.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default)
                { name = "TLDRevampModScreenshot", useMipMap = true, autoGenerateMips = true, filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp, anisoLevel = 4 };
                rt.Create();
                Graphics.Blit(src, rt);
                return rt;
            }

            /// When the Mods list closes: every picture's texture is destroyed and every fetch and decode stopped (the
            /// kept files stay, so opening it again draws them from disk). Pictures that failed stay failed this run.
            internal static void Release()
            {
                foreach (var p in Pics.Values)
                {
                    if (p.Request != null) { p.Request.Abort(); p.Request.Dispose(); p.Request = null; }
                    if (p.Small != null) UnityEngine.Object.Destroy(p.Small);
                    if (p.Full != null) UnityEngine.Object.Destroy(p.Full);
                    p.Small = null; p.Full = null;
                }
                // a check still running on a worker thread finishes into the cache on its own; its result is not waited for
                Pics.Clear(); Fetching.Clear(); Decoding.Clear(); FetchQueue.Clear(); DecodeQueue.Clear();
                Version++; IconVersion++;
                // the folder held under its cap now that nothing reads it; the icons' folder of 0.69.5 and older goes
                var cache = Cache; string old = Path.Combine(BepInEx.Paths.CachePath, "tldrevamp-modicons");
                Task.Run(() =>
                {
                    try { cache.Prune(); if (Directory.Exists(old)) Directory.Delete(old, true); }
                    catch (Exception e) { Plugin.Log.LogInfo("Mod pictures: tidying the cache: " + e.Message); }
                });
            }

            /// For the bridge (mods images): every texture of the Mods list's pictures alive in the game now, whoever holds
            /// it (after Release this must be none), counted by name.
            internal static string Live()
            {
                int small = 0, full = 0, all2d = 0, allRt = 0; long bytes = 0;
                foreach (var t in Resources.FindObjectsOfTypeAll<Texture>())
                {
                    if (t is Texture2D) all2d++; else if (t is RenderTexture) allRt++;   // a decoded picture left behind has no name
                    if (t == null || t.name == null || !t.name.StartsWith("TLDRevampMod", StringComparison.Ordinal) || t.name == "TLDRevampModCard" || t.name == "TLDRevampModRow") continue;
                    if (t is RenderTexture) { full++; bytes += (long)t.width * t.height * 16 / 3; }
                    else if (t is Texture2D) { small++; bytes += (long)t.width * t.height * 4; }
                }
                return "live picture textures: " + small + " small, " + full + " full, ~" + bytes / 1024 + " KB; all textures in the game: " +
                    all2d + " 2D, " + allRt + " render";
            }

            /// For the bridge (mods view): what is held now.
            internal static string Describe()
            {
                int small = 0, full = 0, failed = 0, busy = 0; long bytes = 0;
                foreach (var p in Pics.Values)
                {
                    if (p.Small != null) { small++; bytes += (long)p.Small.width * p.Small.height * 4; }
                    if (p.Full != null) { full++; bytes += (long)p.Full.width * p.Full.height * 4 * 4 / 3; }
                    if (p.State == State.Failed) failed++;
                    if (p.State != State.Ready && p.State != State.Failed) busy++;
                }
                return "pictures " + Pics.Count + ", fetching " + Fetching.Count + ", decoding " + Decoding.Count + ", small " + small + ", full " + full + ", loading " + busy + ", failed " + failed +
                    " (" + FailedThisRun.Count + " this run), textures ~" + (bytes / 1024) + " KB, cache " + Cache.Folder;
            }
        }
    }
}
