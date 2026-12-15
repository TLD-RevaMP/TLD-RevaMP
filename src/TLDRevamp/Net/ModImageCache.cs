using System;
using System.Collections.Generic;
using System.IO;

namespace TLDRevamp.Net
{
    /// The Mods list's pictures on disk (docs/plans/MOD-MENU-IMAGES.md): one file per picture, named by its sha256, so a
    /// kept picture is never fetched again and can't be another picture. A picture without a hash (an icon the catalog
    /// gives no sha256 for) is kept by its address instead and fetched again after Fresh. The folder is held under Cap
    /// bytes: the least recently used files go first. No Unity here: the offline tests run it, and the loader calls
    /// Store from a worker thread.
    internal sealed class ModImageCache
    {
        internal const long DefaultCap = 48L * 1024 * 1024;
        /// how long a picture kept by its address counts as fresh (a hashed one never goes stale)
        internal static readonly TimeSpan Fresh = TimeSpan.FromDays(7);
        private readonly string _dir;
        private readonly long _cap;
        internal string Folder => _dir;

        internal ModImageCache(string dir, long cap = DefaultCap) { _dir = dir; _cap = cap; }

        /// The file for a picture: its hash, or for an unhashed one "u" and the hash of its address.
        internal string PathFor(string hash, string url) =>
            Path.Combine(_dir, (ModCatalog.HashOf(hash) ?? "u" + ModCatalog.Sha256(System.Text.Encoding.UTF8.GetBytes(url ?? "")).Substring(0, 40)) + ".img");

        /// Whether the picture is kept: a hashed one of its exact size; an unhashed one at all (fresh says whether it was
        /// fetched less than Fresh ago). A kept file of the wrong size is removed.
        internal bool Has(string hash, string url, long size, out bool fresh)
        {
            fresh = false;
            string file = PathFor(hash, url);
            try
            {
                var info = new FileInfo(file);
                if (!info.Exists) return false;
                if (ModCatalog.HashOf(hash) != null)
                {
                    if (info.Length != size) { File.Delete(file); return false; }
                    fresh = true; return true;
                }
                fresh = DateTime.UtcNow - info.LastWriteTimeUtc < Fresh;
                return info.Length > 0;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        /// Marks a hashed picture used now (the size cap removes the least recently used first). An unhashed one keeps
        /// the time it was fetched: that is how its freshness is told.
        internal void Touch(string hash, string url)
        {
            if (ModCatalog.HashOf(hash) == null) return;
            try { File.SetLastWriteTimeUtc(PathFor(hash, url), DateTime.UtcNow); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// Why these bytes are not the picture the catalog names, or null: the size and hash it gives (when it gives
        /// them), a PNG or JPEG by its first bytes, and its pixels from its header within the limits (read before any
        /// decoder sees it: a small file can hold a huge picture).
        internal static string Check(byte[] bytes, string hash, long size, int maxBytes, int maxSide, long maxPixels)
        {
            if (bytes == null || bytes.Length == 0) return "empty";
            if (bytes.Length > maxBytes) return "larger than " + maxBytes / 1024 + " KB";
            if (ModCatalog.HashOf(hash) != null)
            {
                if (bytes.LongLength != size) return "size differs from the catalog";
                if (ModCatalog.Sha256(bytes) != ModCatalog.HashOf(hash)) return "sha256 differs from the catalog";
            }
            if (!LooksLikeImage(bytes)) return "not a PNG or JPEG";
            if (!PixelSize(bytes, out int w, out int h)) return "picture size unreadable";
            if (w < ModCatalog.MinPictureSide || h < ModCatalog.MinPictureSide || w > maxSide || h > maxSide || (long)w * h > maxPixels)
                return w + "x" + h + " px is outside the limits";
            return null;
        }

        /// Checks the bytes (Check) and keeps them: written beside, then moved into place, so a half-written file is
        /// never read as a picture. Returns why not, or null.
        internal string Store(byte[] bytes, string hash, string url, long size, int maxBytes, int maxSide, long maxPixels)
        {
            string reason = Check(bytes, hash, size, maxBytes, maxSide, maxPixels);
            if (reason != null) return reason;
            string file = PathFor(hash, url), part = file + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".part";
            try
            {
                Directory.CreateDirectory(_dir);
                File.WriteAllBytes(part, bytes);
                if (File.Exists(file)) File.Delete(file);
                File.Move(part, file);
                return null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                try { if (File.Exists(part)) File.Delete(part); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                return "could not keep it: " + e.Message;
            }
        }

        /// Holds the folder under the cap: least recently used first, never one in `keep` (shown now); left-over
        /// .part files of earlier runs go. Returns how many files were removed.
        internal int Prune(ICollection<string> keep = null)
        {
            int removed = 0;
            try
            {
                if (!Directory.Exists(_dir)) return 0;
                var files = new List<FileInfo>();
                long total = 0;
                foreach (var f in new DirectoryInfo(_dir).GetFiles())
                {
                    if (f.Name.EndsWith(".part", StringComparison.Ordinal))
                    {
                        if (DateTime.UtcNow - f.LastWriteTimeUtc > TimeSpan.FromHours(1)) { f.Delete(); removed++; }
                        continue;
                    }
                    if (!f.Name.EndsWith(".img", StringComparison.Ordinal)) continue;
                    files.Add(f); total += f.Length;
                }
                files.Sort((a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));
                foreach (var f in files)
                {
                    if (total <= _cap) break;
                    if (keep != null && keep.Contains(f.FullName)) continue;
                    total -= f.Length; f.Delete(); removed++;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return removed;
        }

        /// PNG or JPEG by its first bytes (what Unity's decoder reads).
        internal static bool LooksLikeImage(byte[] b) => b != null &&
            (b.Length >= 8 && b[0] == 0x89 && b[1] == (byte)'P' && b[2] == (byte)'N' && b[3] == (byte)'G' ||
             b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF);

        /// A PNG's or JPEG's width and height from its header (PNG: IHDR; JPEG: the first start-of-frame marker).
        internal static bool PixelSize(byte[] b, out int width, out int height)
        {
            width = height = 0;
            if (b == null) return false;
            if (b.Length >= 24 && b[0] == 0x89 && b[1] == (byte)'P' && b[12] == (byte)'I' && b[13] == (byte)'H' && b[14] == (byte)'D' && b[15] == (byte)'R')
            {
                width = b[16] << 24 | b[17] << 16 | b[18] << 8 | b[19];
                height = b[20] << 24 | b[21] << 16 | b[22] << 8 | b[23];
                return width > 0 && height > 0;
            }
            if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8) return false;
            int i = 2;
            while (i + 3 < b.Length)
            {
                if (b[i] != 0xFF) return false;
                byte marker = b[i + 1];
                if (marker == 0xFF) { i++; continue; }                       // fill byte
                if (marker == 0xD8 || marker >= 0xD0 && marker <= 0xD7 || marker == 0x01) { i += 2; continue; }   // no length
                if (marker == 0xD9 || marker == 0xDA) return false;           // end, or the picture's data before any frame
                int length = b[i + 2] << 8 | b[i + 3];
                if (length < 2) return false;
                // start of frame: every SOFn but DHT (C4), JPG (C8) and DAC (CC)
                if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                {
                    if (i + 8 >= b.Length) return false;
                    height = b[i + 5] << 8 | b[i + 6];
                    width = b[i + 7] << 8 | b[i + 8];
                    return width > 0 && height > 0;
                }
                i += 2 + length;
            }
            return false;
        }
    }
}
