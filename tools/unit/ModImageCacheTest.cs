using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TLDRevamp.Net;

/// The Mods list's picture cache (src/TLDRevamp/Net/ModImageCache.cs): kept by hash, checked before it is kept, held
/// under its size cap with the least recently used going first, and pictures' sizes read from their headers.
static class ModImageCacheTest
{
    static int fails;
    static void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) fails++; }

    /// A PNG's signature and IHDR (all the check reads), padded to `length` bytes.
    static byte[] Png(int w, int h, int length = 64)
    {
        var b = new byte[Math.Max(length, 33)];
        new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(b, 0);
        b[16] = (byte)(w >> 24); b[17] = (byte)(w >> 16); b[18] = (byte)(w >> 8); b[19] = (byte)w;
        b[20] = (byte)(h >> 24); b[21] = (byte)(h >> 16); b[22] = (byte)(h >> 8); b[23] = (byte)h;
        for (int i = 33; i < b.Length; i++) b[i] = (byte)(i * 7);
        return b;
    }

    /// A JPEG's start: SOI, an APP0 and a DHT segment, then the frame (SOF0 or, progressive, SOF2) with its size.
    static byte[] Jpeg(int w, int h, byte sof = 0xC0, int length = 80)
    {
        var l = new List<byte> { 0xFF, 0xD8, 0xFF, 0xE0, 0, 16 };
        l.AddRange(new byte[14]);
        l.AddRange(new byte[] { 0xFF, 0xFF, 0xC4, 0, 4, 0, 0 });   // a fill byte, then a DHT (C4: not a frame)
        l.AddRange(new byte[] { 0xFF, sof, 0, 11, 8, (byte)(h >> 8), (byte)h, (byte)(w >> 8), (byte)w, 1, 1, 0x11, 0 });
        while (l.Count < length) l.Add(0x42);
        return l.ToArray();
    }

    static int Main()
    {
        int w, h;
        Check("PNG size from IHDR", ModImageCache.PixelSize(Png(1920, 1080), out w, out h) && w == 1920 && h == 1080);
        Check("JPEG size from SOF0, past APP0, a fill byte and DHT", ModImageCache.PixelSize(Jpeg(1280, 720), out w, out h) && w == 1280 && h == 720);
        Check("JPEG size from a progressive SOF2", ModImageCache.PixelSize(Jpeg(2560, 1440, 0xC2), out w, out h) && w == 2560 && h == 1440);
        Check("a JPEG cut before its frame has no size", !ModImageCache.PixelSize(Jpeg(1280, 720).Take(26).ToArray(), out _, out _));
        Check("a JPEG whose data starts before any frame has no size", !ModImageCache.PixelSize(new byte[] { 0xFF, 0xD8, 0xFF, 0xDA, 0, 2, 0, 0 }, out _, out _));
        Check("garbage has no size", !ModImageCache.PixelSize(new byte[] { 1, 2, 3, 4, 5 }, out _, out _) && !ModImageCache.PixelSize(null, out _, out _));
        Check("PNG and JPEG are pictures, GIF is not", ModImageCache.LooksLikeImage(Png(8, 8)) && ModImageCache.LooksLikeImage(Jpeg(8, 8)) &&
            !ModImageCache.LooksLikeImage(System.Text.Encoding.ASCII.GetBytes("GIF89a......")));

        const int maxBytes = ModCatalog.MaxScreenshotBytes, side = ModCatalog.MaxScreenshotSide; const long pixels = ModCatalog.MaxScreenshotPixels;
        var shot = Jpeg(1920, 1080, 0xC0, 5000); string hash = ModCatalog.Sha256(shot);
        Check("a good screenshot passes", ModImageCache.Check(shot, hash, shot.Length, maxBytes, side, pixels) == null);
        Check("the hash may be upper-case in the catalog", ModImageCache.Check(shot, hash.ToUpperInvariant(), shot.Length, maxBytes, side, pixels) == null);
        Check("another file under the same name is refused", ModImageCache.Check(Jpeg(1920, 1080, 0xC0, 5001).Take(5000).Select((b, i) => i == 4999 ? (byte)1 : b).ToArray(), hash, 5000, maxBytes, side, pixels) == "sha256 differs from the catalog");
        Check("a size other than the catalog's is refused", ModImageCache.Check(shot, hash, shot.Length + 1, maxBytes, side, pixels) == "size differs from the catalog");
        Check("too many bytes are refused", ModImageCache.Check(new byte[maxBytes + 1], null, 0, maxBytes, side, pixels).StartsWith("larger than"));
        var huge = Png(20000, 20000);
        Check("a small file holding a huge picture is refused before decoding", ModImageCache.Check(huge, ModCatalog.Sha256(huge), huge.Length, maxBytes, side, pixels) == "20000x20000 px is outside the limits");
        var square = Png(2560, 2560);
        Check("2560x2560 is within each side but over the pixel count", ModImageCache.Check(square, null, 0, maxBytes, side, pixels) != null);
        Check("a tiny picture is refused", ModImageCache.Check(Png(4, 4), null, 0, maxBytes, side, pixels) != null);
        Check("an empty download is refused", ModImageCache.Check(new byte[0], null, 0, maxBytes, side, pixels) == "empty");
        Check("a GIF is refused", ModImageCache.Check(System.Text.Encoding.ASCII.GetBytes("GIF89a" + new string('x', 40)), null, 0, maxBytes, side, pixels) == "not a PNG or JPEG");

        string root = Path.Combine(Path.GetTempPath(), "modimagecache-" + Guid.NewGuid().ToString("N"));
        try
        {
            var cache = new ModImageCache(root, 12000);
            Check("nothing kept at first", !cache.Has(hash, "https://example.com/1.jpg", shot.Length, out _));
            Check("a good picture is kept", cache.Store(shot, hash, "https://example.com/1.jpg", shot.Length, maxBytes, side, pixels) == null);
            Check("kept by its hash, whatever its address, and fresh", cache.Has(hash, "https://mirror.example/" + hash, shot.Length, out bool fresh) && fresh &&
                File.Exists(Path.Combine(root, hash + ".img")));
            Check("a refused picture is not kept", cache.Store(shot, hash, "x", shot.Length + 1, maxBytes, side, pixels) != null && Directory.GetFiles(root).Length == 1);
            Check("no .part file is left", Directory.GetFiles(root, "*.part").Length == 0);
            File.WriteAllBytes(cache.PathFor(hash, null), new byte[10]);
            Check("a kept file of the wrong size is removed, not used", !cache.Has(hash, null, shot.Length, out _) && !File.Exists(cache.PathFor(hash, null)));

            // an icon without a hash: kept by its address, stale after a week
            var icon = Png(256, 256, 900);
            Check("an unhashed icon is kept by its address", cache.Store(icon, null, "https://example.com/icon.png", 0, ModCatalog.MaxIconBytes, ModCatalog.MaxIconSide, (long)ModCatalog.MaxIconSide * ModCatalog.MaxIconSide) == null &&
                cache.Has(null, "https://example.com/icon.png", 0, out fresh) && fresh && !cache.Has(null, "https://example.com/other.png", 0, out _));
            File.SetLastWriteTimeUtc(cache.PathFor(null, "https://example.com/icon.png"), DateTime.UtcNow - TimeSpan.FromDays(8));
            Check("after a week it is still there but stale", cache.Has(null, "https://example.com/icon.png", 0, out fresh) && !fresh);
            cache.Touch(null, "https://example.com/icon.png");
            Check("using it does not make it fresh again", cache.Has(null, "https://example.com/icon.png", 0, out fresh) && !fresh);

            // the size cap: 12000 bytes; five 5000-byte pictures, used in a known order
            var hashes = new List<string>();
            for (int i = 0; i < 5; i++)
            {
                var b = Jpeg(1280, 720, 0xC0, 5000); b[4000] = (byte)i; string hh = ModCatalog.Sha256(b); hashes.Add(hh);
                cache.Store(b, hh, "u", b.Length, maxBytes, side, pixels);
                File.SetLastWriteTimeUtc(cache.PathFor(hh, null), DateTime.UtcNow - TimeSpan.FromMinutes(50 - i));
            }
            cache.Touch(hashes[0], null);   // the oldest, used just now
            string stray = Path.Combine(root, "x.img.1234.part"); File.WriteAllBytes(stray, new byte[3]); File.SetLastWriteTimeUtc(stray, DateTime.UtcNow - TimeSpan.FromHours(2));
            string recent = Path.Combine(root, "y.img.5678.part"); File.WriteAllBytes(recent, new byte[3]);
            var keep = new HashSet<string> { cache.PathFor(hashes[1], null) };
            int removed = cache.Prune(keep);
            bool Kept(int i) => File.Exists(cache.PathFor(hashes[i], null));
            Check("prune keeps the folder under its cap, least recently used first, never one shown now",
                Kept(0) && Kept(1) && !Kept(2) && !Kept(3) && !Kept(4) && !File.Exists(cache.PathFor(null, "https://example.com/icon.png")));
            Check("prune removes an old .part, not one being written", !File.Exists(stray) && File.Exists(recent) && removed == 5);
            long total = new DirectoryInfo(root).GetFiles("*.img").Sum(f => f.Length);
            Check("the folder is under the cap after", total <= 12000);
            Check("prune of a missing folder does nothing", new ModImageCache(Path.Combine(root, "none")).Prune() == 0);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }

        Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
        return fails == 0 ? 0 : 1;
    }
}
