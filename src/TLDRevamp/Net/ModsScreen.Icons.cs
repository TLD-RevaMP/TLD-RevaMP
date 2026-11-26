using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TLDRevamp.Multiplayer;
using UnityEngine;
using UnityEngine.Networking;

namespace TLDRevamp.Net
{
    public static partial class ModsScreen
    {
        /// The mods' pictures: the catalog's optional https "icon" (the same field the RevaMP launcher shows), fetched one
        /// at a time when a row asks for it and kept a week in BepInEx/cache/tldrevamp-modicons. Only small PNG or JPEG
        /// files are used; a mod without one, or whose picture can't be had, keeps its letters.
        internal static class ModIcons
        {
            internal const int MaxBytes = 256 * 1024, MaxSide = 2048;
            private static readonly TimeSpan Keep = TimeSpan.FromDays(7);
            private static readonly Dictionary<string, Texture2D> Loaded = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
            private static readonly HashSet<string> Done = new HashSet<string>(StringComparer.Ordinal);   // fetched (or failed) this run
            private static readonly Queue<string> Pending = new Queue<string>();
            private static UnityWebRequest _req;
            private static ModCatalog.LimitedDownload _data;
            private static string _url;
            /// changes when a picture arrives, so the list draws its rows again
            internal static int Version;

            private static string CacheFile(string url) =>
                Path.Combine(BepInEx.Paths.CachePath, "tldrevamp-modicons", ModCatalog.Sha256(Encoding.UTF8.GetBytes(url)).Substring(0, 32) + ".img");

            /// The picture for this mod now (a kept one straight away), or null; asks for it if it isn't fresh yet.
            internal static Texture2D For(ModCatalog.Mod m)
            {
                string url = m?.Icon;
                if (url == null || !ModCatalog.SourceUrl(url) || DedicatedServer.Enabled) return null;
                if (!Loaded.ContainsKey(url))
                {
                    Loaded[url] = null;
                    string file = CacheFile(url);
                    try
                    {
                        if (File.Exists(file))
                        {
                            Loaded[url] = Decode(File.ReadAllBytes(file));
                            if (Loaded[url] != null && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < Keep) Done.Add(url);
                        }
                    }
                    catch (Exception e) { Plugin.Log.LogInfo("Mod icon: kept file for " + url + ": " + e.Message); }
                }
                if (!Done.Contains(url) && !Pending.Contains(url) && url != _url) Pending.Enqueue(url);
                return Loaded[url];
            }

            internal static void Poll()
            {
                if (_req == null)
                {
                    if (Pending.Count == 0) return;
                    _url = Pending.Dequeue();
                    try
                    {
                        _data = new ModCatalog.LimitedDownload(MaxBytes);
                        _req = new UnityWebRequest(_url, "GET", _data, null) { timeout = 20, redirectLimit = 4 };
                        _req.SendWebRequest();
                    }
                    catch (Exception e) { Plugin.Log.LogInfo("Mod icon: " + _url + ": " + e.Message); Finish(); }
                    return;
                }
                if (_data.Exceeded) _req.Abort();
                if (!_req.isDone) return;
                try
                {
                    if (_data.Exceeded) Plugin.Log.LogInfo("Mod icon: " + _url + ": larger than " + MaxBytes / 1024 + " KB");
                    else if (_req.result != UnityWebRequest.Result.Success) Plugin.Log.LogInfo("Mod icon: " + _url + ": " + _req.error);
                    else
                    {
                        var bytes = _data.Bytes;
                        var tex = Decode(bytes);
                        if (tex == null) Plugin.Log.LogInfo("Mod icon: " + _url + ": not a PNG or JPEG of at most " + MaxSide + " px");
                        else
                        {
                            if (Loaded.TryGetValue(_url, out var old) && old != null) UnityEngine.Object.Destroy(old);
                            Loaded[_url] = tex; Version++;
                            string file = CacheFile(_url);
                            Directory.CreateDirectory(Path.GetDirectoryName(file));
                            File.WriteAllBytes(file, bytes);
                        }
                    }
                }
                catch (Exception e) { Plugin.Log.LogInfo("Mod icon: " + _url + ": " + e.Message); }
                finally { Finish(); }
            }

            private static void Finish()
            {
                if (_url != null) Done.Add(_url);
                _req?.Dispose(); _req = null; _data = null; _url = null;
            }

            /// PNG or JPEG by its first bytes (what Unity's decoder reads), no larger than MaxSide either way.
            internal static bool LooksLikeImage(byte[] b) => b != null &&
                (b.Length >= 8 && b[0] == 0x89 && b[1] == (byte)'P' && b[2] == (byte)'N' && b[3] == (byte)'G' ||
                 b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF);

            private static Texture2D Decode(byte[] bytes)
            {
                if (bytes == null || bytes.Length > MaxBytes || !LooksLikeImage(bytes)) return null;
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "TLDRevampModIcon", wrapMode = TextureWrapMode.Clamp };
                if (!ImageConversion.LoadImage(tex, bytes, true) || tex.width > MaxSide || tex.height > MaxSide || tex.width < 8 || tex.height < 8)
                { UnityEngine.Object.Destroy(tex); return null; }
                tex.filterMode = FilterMode.Trilinear; tex.anisoLevel = 4;
                return tex;
            }
        }
    }
}
