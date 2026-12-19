using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace TLDRevamp.Net
{
    /// Format 1 is the live list of installable releases and their DLL hashes.
    /// No Unity or filesystem writes here: these checks also run in the offline tests.
    public static partial class ModCatalog
    {
        // The browser and its catalog are on dev; main does not have the catalog yet.
        public const string DefaultUrl = "https://raw.githubusercontent.com/TLD-RevaMP/TLD-RevaMP/refs/heads/dev/packaging/mods.json";
        /// The defaults before the repository moved to the TLD-RevaMP organisation: main at first, dev as 0.69.1 shipped
        /// it, then refs/heads/dev. BepInEx saved the default into every cfg, and these answer only through GitHub's
        /// redirect, so a cfg that still has one reads the catalog at today's address (CatalogAddress, Plugin.Awake).
        internal static readonly string[] OldDefaultUrls =
        {
            "https://raw.githubusercontent.com/Normal99/TLD-RevaMP/main/packaging/mods.json",
            "https://raw.githubusercontent.com/Normal99/TLD-RevaMP/dev/packaging/mods.json",
            "https://raw.githubusercontent.com/Normal99/TLD-RevaMP/refs/heads/dev/packaging/mods.json",
        };

        /// The address to read for a saved one: an older default becomes today's; anything else (a test catalog, a file
        /// URI, someone's own catalog) stays as it is.
        internal static string CatalogAddress(string saved) => saved != null && Array.IndexOf(OldDefaultUrls, saved) >= 0 ? DefaultUrl : saved;
        public const int MaxCatalogBytes = 1 << 20;
        [DataContract] public sealed class Catalog
        {
            [DataMember(Name = "format")] public int Format;
            [DataMember(Name = "mods")] public List<Mod> Mods;
            /// optional: an https folder holding every catalog picture by its sha256 (tldrevamp.com), asked once when a
            /// picture can't be had from its own address; the hash check means it can serve nothing else
            [DataMember(Name = "imageMirror")] public string ImageMirror;
            /// optional: the folder the mods' relative picture paths are read against (ending in /): an https address, or
            /// a path relative to the catalog's own address. Without it they are read against the catalog's address. The
            /// one place that says where the pictures are kept (ImageRoot).
            [DataMember(Name = "imageBase")] public string ImageBase;
        }
        [DataContract] public sealed class Mod
        {
            [DataMember(Name = "id")] public string Id;
            [DataMember(Name = "name")] public string Name;
            [DataMember(Name = "author")] public string Author;
            [DataMember(Name = "description")] public string Description;
            [DataMember(Name = "source")] public string Source;
            [DataMember(Name = "versions")] public List<Release> Versions;
            /// optional: short words the Mods list shows and searches (the launcher shows them too)
            [DataMember(Name = "tags")] public List<string> Tags;
            /// optional: an https picture (PNG or JPEG, at most 256 KB) the Mods list and the launcher show for the mod, or a
            /// path relative to the catalog's own address
            [DataMember(Name = "icon")] public string Icon;
            /// optional (mod sync): "bepinex" (the default) or "loader" (a TLD Loader mod, BepInEx/TLDLoaderMods)
            [DataMember(Name = "kind")] public string Kind;
            /// optional (mod sync): "both" (the default), "client" or "server"; any other value reads as "both"
            [DataMember(Name = "side")] public string Side;
            /// optional, together: the icon's hash and size; with them it is checked and kept by its hash (ModImages)
            [DataMember(Name = "iconSha256")] public string IconHash;
            [DataMember(Name = "iconSize")] public long IconSize;
            /// optional: pictures of the mod in the game, shown on its card in the Mods list (at most MaxScreenshots)
            [DataMember(Name = "screenshots")] public List<Screenshot> Screenshots;
        }
        [DataContract] public sealed class Screenshot
        {
            [DataMember(Name = "url")] public string Url;
            [DataMember(Name = "sha256")] public string Hash;
            [DataMember(Name = "size")] public long Size;
            [DataMember(Name = "caption")] public string Caption;
        }
        [DataContract] public sealed class Release
        {
            [DataMember(Name = "version")] public string Version;
            [DataMember(Name = "url")] public string Url;
            [DataMember(Name = "file")] public string File;
            [DataMember(Name = "sha256")] public string Hash;
            [DataMember(Name = "size")] public long Size;
            [DataMember(Name = "revamp")] public string Revamp;
            /// optional (mod sync): every file of the release, paths as in the zip (BepInEx/plugins/... or
            /// BepInEx/TLDLoaderMods/...). Absent: the release is the one DLL named by "file". Old games ignore this field,
            /// so a release with files also sets "revamp" to the first version that installs them.
            [DataMember(Name = "files")] public List<CatalogFile> Files;
            /// Not from the catalog: a newer GitHub release of the mod nobody has checked (ModUnverified). Never read
            /// from a catalog file.
            [IgnoreDataMember] public bool Unverified;
        }
        [DataContract] public sealed class CatalogFile
        {
            [DataMember(Name = "path")] public string Path;
            [DataMember(Name = "sha256")] public string Hash;
            [DataMember(Name = "size")] public long Size;
        }

        public const int MaxReleaseFiles = 64;
        public const long MaxReleaseBytes = 64L << 20;
        /// What a release's files may be: code, Unity asset bundles, pictures, sound, video and plain text. Never
        /// programs, scripts, native libraries or shortcuts.
        internal static readonly string[] FileTypes = { ".dll", ".bundle", ".assets", ".png", ".jpg", ".jpeg", ".ogg", ".wav", ".webm", ".json", ".txt", ".cfg" };
        internal static readonly string[] FileRoots = { "BepInEx/plugins/", "BepInEx/TLDLoaderMods/" };

        public static bool Sha256Hex(string s) => s != null && Regex.IsMatch(s, @"\A[0-9a-f]{64}\z");

        /// Why a path can't be one of a mod's files, or null. The path is relative to where it is installed (a plugin
        /// folder or TLDLoaderMods); root: also require one of FileRoots in front (a catalog release's zip path).
        public static string FilePathProblem(string path, bool root = false)
        {
            if (string.IsNullOrEmpty(path) || path.Length > 200) return "Invalid file path.";
            if (root)
            {
                string r = Array.Find(FileRoots, x => path.StartsWith(x, StringComparison.Ordinal));
                if (r == null || path.Length == r.Length) return "Files must be under BepInEx/plugins or BepInEx/TLDLoaderMods.";
                path = path.Substring(r.Length);
            }
            if (!SafeEntry(path) || path.EndsWith("/", StringComparison.Ordinal)) return "Unsafe file path.";
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            return Array.IndexOf(FileTypes, ext) < 0 ? "File type " + (ext.Length > 0 ? ext : "(none)") + " is not allowed." : null;
        }

        /// Why a release's file list is refused, or null (none listed is fine).
        public static string FilesProblem(List<CatalogFile> files)
        {
            if (files == null || files.Count == 0) return null;
            if (files.Count > MaxReleaseFiles) return "Too many files.";
            long total = 0; var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in files)
            {
                if (f == null) return "Invalid file entry.";
                string p = FilePathProblem(f.Path, root: true);
                if (p != null) return p;
                if (!seen.Add(f.Path)) return "Duplicate file path.";
                if (!Sha256Hex((f.Hash ?? "").ToLowerInvariant())) return "Invalid file hash.";
                if (f.Size <= 0 || f.Size > MaxReleaseBytes - total) return "Files exceed the size limit.";
                total += f.Size;
            }
            return null;
        }

        public static bool ReleaseUrl(string url)
        {
            if (url == null || !Regex.IsMatch(url,
                @"\Ahttps://github\.com/[A-Za-z0-9_-]+/[A-Za-z0-9_.-]+/releases/download/[^/\s?#\\]+/[^/\s?#\\]+\z") ||
                !Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Host != "github.com" || u.Port != 443 || u.UserInfo.Length != 0) return false;
            // Check the original path too: Uri normalizes dot segments before exposing AbsolutePath.
            return SafeEntry(Uri.UnescapeDataString(url.Substring("https://github.com/".Length)));
        }

        /// How far the current catalog can be trusted (mod sync labels mods "Official" only from a Signed catalog read from
        /// DefaultUrl). Set together with Current, and None whenever there is no catalog.
        ///   None: no catalog. Local: read from a file address (tests). Https: fetched over https:// with redirects off
        ///   and Unity's default certificate check, no valid signature (the level before signing). Signed: its exact bytes
        ///   carry a maintainer's Ed25519 signature (&lt;the address read&gt;.sig), whatever the host.
        internal enum CatalogTrust { None, Local, Https, Signed }
        internal static CatalogTrust Trust;

        /// Are these catalog bytes signed by one of <paramref name="keys"/> (the maintainers' keys, Updater.UpdateKeys)?
        /// <paramref name="sigHex"/>: the .sig file's text. Bad input is simply not signed.
        internal static bool SignedBy(byte[] json, string sigHex, IList<byte[]> keys)
        {
            if (json == null || json.Length == 0 || json.Length > MaxCatalogBytes || keys == null) return false;
            var sig = Updater.Ed25519.Hex(sigHex);
            if (sig == null || sig.Length != 64) return false;
            foreach (var k in keys) if (Updater.Ed25519.Verify(k, json, sig)) return true;
            return false;
        }

        /// The trust of catalog bytes read from <paramref name="url"/> (a signature first: it makes the host irrelevant).
        internal static CatalogTrust TrustOf(string url, byte[] json, string sigHex, IList<byte[]> keys)
        {
            if (SignedBy(json, sigHex, keys)) return CatalogTrust.Signed;
            if (url != null && url.StartsWith("https://", StringComparison.Ordinal)) return CatalogTrust.Https;
            if (url != null && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.IsFile) return CatalogTrust.Local;
            return CatalogTrust.None;
        }

        /// May a catalog of this trust be used? With RequireSignedCatalog only a Signed one.
        internal static bool Accepted(CatalogTrust trust, bool requireSigned) => trust != CatalogTrust.None && (!requireSigned || trust == CatalogTrust.Signed);

        public static bool SourceUrl(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) &&
            u.Scheme == "https" && u.UserInfo.Length == 0;

        /// The pictures' limits: an icon (as it always was), a screenshot, and how many screenshots a mod may have.
        public const int MaxIconBytes = 256 * 1024, MaxScreenshotBytes = 1024 * 1024, MaxScreenshots = 6, MaxCaption = 80;
        /// Largest side and pixel count of a screenshot (2560x1440); an icon is at most MaxIconSide either way.
        public const int MaxScreenshotSide = 2560, MaxScreenshotPixels = 2560 * 1440, MaxIconSide = 2048, MinPictureSide = 8;

        /// A picture's address as the catalog gives it, made absolute: an https address, or a path relative to the
        /// catalog's own address (https, or a file URI for a local test catalog). Nothing that could carry an id or a
        /// token: no query, fragment or user info. Null when it is none of these.
        public static string ImageUrl(string url, string catalog)
        {
            if (string.IsNullOrEmpty(url) || url.IndexOfAny(new[] { '?', '#', '\\' }) >= 0 || url.Length > 400) return null;
            if (Uri.TryCreate(url, UriKind.Absolute, out var abs))
                return abs.Scheme == "https" && abs.UserInfo.Length == 0 && abs.Host.Length > 0 && abs.IsDefaultPort ? abs.AbsoluteUri : null;
            if (catalog == null || !SafeEntry(url) || !Uri.TryCreate(catalog, UriKind.Absolute, out var root) ||
                root.Scheme != "https" && !root.IsFile) return null;
            if (!Uri.TryCreate(root, url, out var full) || full.Scheme != root.Scheme || full.Query.Length != 0) return null;
            return full.AbsoluteUri;
        }

        /// A sha256 as 64 lower-case hex digits, or null.
        public static string HashOf(string hash)
        {
            string h = (hash ?? "").Trim().ToLowerInvariant();
            return Regex.IsMatch(h, @"\A[0-9a-f]{64}\z") ? h : null;
        }

        /// The folder relative picture paths are read against: the catalog's imageBase made absolute (ImageUrl, so https
        /// or a path from the catalog's own address, and it must end in /), else the catalog's own address; null for none.
        public static string ImageRoot(string imageBase, string catalog)
        {
            if (string.IsNullOrEmpty(imageBase)) return catalog;
            string root = imageBase.EndsWith("/", StringComparison.Ordinal) ? ImageUrl(imageBase, catalog) : null;
            return root != null && root.EndsWith("/", StringComparison.Ordinal) ? root : null;
        }

        /// The mirror's address for a picture by its hash, or null without a (valid) mirror.
        public static string MirrorUrl(string mirror, string hash) =>
            mirror != null && HashOf(hash) != null ? mirror + HashOf(hash) : null;

        /// releaseUrl: which download addresses a release may have (default: GitHub release assets, ReleaseUrl); a
        /// third-party mirror list is read with mod sync's own address check instead (ModSync.ParseMirror).
        public static Catalog Parse(byte[] data, Func<string, bool> releaseUrl = null) => Parse(data, null, releaseUrl);

        /// <paramref name="address"/>: where the catalog came from; pictures' relative paths are read against it.
        public static Catalog Parse(byte[] data, string address, Func<string, bool> releaseUrl = null)
        {
            releaseUrl = releaseUrl ?? ReleaseUrl;
            if (data == null || data.Length == 0 || data.Length > MaxCatalogBytes) throw new InvalidDataException("Catalog size limit exceeded or empty catalog.");
            Catalog c;
            using (var s = new MemoryStream(data, false))
                c = (Catalog)new DataContractJsonSerializer(typeof(Catalog)).ReadObject(s);
            if (c == null || c.Format != 1 || c.Mods == null) throw new InvalidDataException("Unsupported mod catalog format (expected 1).");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            c.Mods.RemoveAll(m => m == null || string.IsNullOrEmpty(m.Id) || !ids.Add(m.Id) || m.Versions == null);
            // pictures' relative paths: against imageBase when the catalog gives one, else against the catalog itself
            string pictures = ImageRoot(c.ImageBase, address);
            c.ImageBase = string.IsNullOrEmpty(c.ImageBase) ? null : pictures;
            foreach (var m in c.Mods)
            {
                m.Versions.RemoveAll(v => v == null || !releaseUrl(v.Url) || FilesProblem(v.Files) != null);
                foreach (var v in m.Versions)
                    if (v.Files != null) foreach (var f in v.Files) f.Hash = f.Hash.ToLowerInvariant();
                if (!SourceUrl(m.Source)) m.Source = null;
                m.Icon = ImageUrl(m.Icon, pictures);
                m.IconHash = m.Icon != null && m.IconSize > 0 && m.IconSize <= MaxIconBytes ? HashOf(m.IconHash) : null;
                if (m.IconHash == null) m.IconSize = 0;
                // screenshots: each with a good address, hash and size, a short caption, at most MaxScreenshots, none twice
                var shots = new List<Screenshot>();
                foreach (var p in m.Screenshots ?? new List<Screenshot>())
                {
                    if (p == null || shots.Count >= MaxScreenshots) continue;
                    p.Url = ImageUrl(p.Url, pictures); p.Hash = HashOf(p.Hash);
                    if (p.Url == null || p.Hash == null || p.Size <= 0 || p.Size > MaxScreenshotBytes || shots.Exists(x => x.Hash == p.Hash)) continue;
                    string caption = Regex.Replace(p.Caption ?? "", @"\s+", " ").Trim();
                    p.Caption = caption.Length > MaxCaption ? caption.Substring(0, MaxCaption) : caption;
                    shots.Add(p);
                }
                m.Screenshots = shots;
                // tags: at most six short words, none empty, each once
                var tags = new List<string>();
                foreach (var t in m.Tags ?? new List<string>())
                {
                    string tag = (t ?? "").Trim();
                    if (tag.Length > 0 && tag.Length <= 24 && !tags.Contains(tag) && tags.Count < 6) tags.Add(tag);
                }
                m.Tags = tags;
            }
            c.Mods.RemoveAll(m => m.Versions.Count == 0);
            // the mirror: an https folder (ending in /) with nothing that could carry an id
            string mirror = c.ImageMirror;
            c.ImageMirror = mirror != null && mirror.EndsWith("/", StringComparison.Ordinal) && ImageUrl(mirror, null) == mirror ? mirror : null;
            return c;
        }

        /// <paramref name="revamp"/>: this RevaMP's version; a release whose "revamp" is newer needs a newer RevaMP (its API).
        public static string ApprovalReason(Mod m, Release v, int maxBytes, Func<string, bool> validId, string revamp = null)
        {
            if (m == null || v == null || !validId(m.Id)) return "Invalid mod id.";
            if (!ModFiles.SafeVersion(v.Version)) return "Invalid mod version.";
            if (!ReleaseUrl(v.Url)) return "Only GitHub release assets are allowed.";
            if (v.Size <= 0 || v.Size > maxBytes) return "Download exceeds the size limit.";
            if (!string.IsNullOrEmpty(v.File) && (!SafeEntry(v.File) || !v.File.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))) return "Invalid DLL path in archive.";
            string hash = (v.Hash ?? "").ToLowerInvariant();
            if (!Regex.IsMatch(hash, @"\A[0-9a-f]{64}\z")) return "Invalid catalog hash.";
            // a release of several files installs through mod sync's content store (not built yet); this one-DLL
            // install would leave its other files out
            if (v.Files != null && v.Files.Count > 0) return "Needs a newer RevaMP.";
            if (revamp != null && !string.IsNullOrEmpty(v.Revamp) && Version.TryParse(v.Revamp, out var need) &&
                Version.TryParse(revamp, out var have) && need > have) return "Needs RevaMP " + v.Revamp + ".";
            return null;
        }

        public static Release Offered(Mod m, int maxBytes, Func<string, bool> validId, string revamp = null) =>
            m.Versions.Find(v => ApprovalReason(m, v, maxBytes, validId, revamp) == null) ?? m.Versions[0];

        /// The version an installed mod can be updated to: the newest valid one, if it is newer than the installed one.
        /// <paramref name="kept"/>: the older version the player chose to stay on (the Versions list); while that is the
        /// installed one, nothing is offered.
        public static Release UpdateTo(Mod m, string installed, int maxBytes, Func<string, bool> validId, string revamp = null, string kept = null)
        {
            if (installed == null || m.Versions.Count == 0 || kept != null && kept == installed) return null;
            var v = Offered(m, maxBytes, validId, revamp);
            return ApprovalReason(m, v, maxBytes, validId, revamp) == null && Newer(v.Version, installed) ? v : null;
        }

        /// Installing this version from the Versions list keeps it: it is older than the one Install would take.
        public static bool KeepsOlder(Mod m, Release chosen, int maxBytes, Func<string, bool> validId, string revamp = null)
        {
            if (m?.Versions == null || m.Versions.Count == 0 || chosen == null) return false;
            var offered = Offered(m, maxBytes, validId, revamp);
            return offered != chosen && ApprovalReason(m, offered, maxBytes, validId, revamp) == null && Newer(offered.Version, chosen.Version);
        }

        public static bool Newer(string offered, string installed) =>
            System.Version.TryParse(offered, out var a) && System.Version.TryParse(installed, out var b) ? a > b : offered != installed;

        // Backslashes, rooted paths and dot segments are refused on every OS, including harmless-looking directories.
        public static bool SafeEntry(string path)
        {
            if (string.IsNullOrEmpty(path) || path[0] == '/' || path.Contains("\\") || path.Contains(":")) return false;
            foreach (var p in path.TrimEnd('/').Split('/'))
            {
                if (p.Length == 0 || p.EndsWith(".", StringComparison.Ordinal) || p.EndsWith(" ", StringComparison.Ordinal)) return false;
                foreach (char c in p) if (char.IsControl(c)) return false;
            }
            return true;
        }

        public static string Sha256(byte[] bytes)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        internal sealed class LimitedBuffer : IDisposable
        {
            private readonly MemoryStream _data = new MemoryStream();
            private readonly int _limit;
            internal bool Exceeded { get; private set; }
            internal long Length => _data.Length;
            internal byte[] Bytes => _data.ToArray();
            internal LimitedBuffer(int limit) { _limit = limit; }
            internal void ContentLength(ulong length) { if (length > (ulong)_limit) Exceeded = true; }
            internal bool Add(byte[] data, int length)
            {
                if (Exceeded || data == null || length < 0 || length > data.Length || length > _limit - _data.Length) { Exceeded = true; return false; }
                _data.Write(data, 0, length); return true;
            }
            public void Dispose() => _data.Dispose();
        }

        public static byte[] Verify(Mod m, Release v, byte[] download, int maxBytes, Func<string, bool> validId)
        {
            string reason = ApprovalReason(m, v, maxBytes, validId);
            if (reason != null) throw new InvalidDataException(reason);
            if (download == null || download.Length == 0 || download.Length > maxBytes || download.LongLength != v.Size)
                throw new InvalidDataException("Download size differs from the catalog or exceeds the limit.");
            byte[] dll = download;
            if (!string.IsNullOrEmpty(v.File))
            {
                using (var stream = new MemoryStream(download, false))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    ZipArchiveEntry selected = null;
                    long total = 0;
                    foreach (var entry in zip.Entries)
                    {
                        if (!SafeEntry(entry.FullName)) throw new InvalidDataException("Unsafe archive path.");
                        if (entry.Length > maxBytes - total) throw new InvalidDataException("Archive uncompressed size exceeds the limit.");
                        total += entry.Length;
                        if (entry.FullName == v.File)
                        {
                            if (selected != null) throw new InvalidDataException("Duplicate DLL entry.");
                            selected = entry;
                        }
                        else if (entry.FullName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Archive contains another DLL.");
                    }
                    if (selected == null || selected.Length == 0) throw new InvalidDataException("Catalog DLL is missing from the archive.");
                    using (var input = selected.Open())
                    using (var output = new MemoryStream())
                    {
                        var buffer = new byte[8192]; int n;
                        while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            if (output.Length + n > maxBytes || output.Length + n > selected.Length) throw new InvalidDataException("DLL uncompressed size exceeds the limit.");
                            output.Write(buffer, 0, n);
                        }
                        if (output.Length != selected.Length) throw new InvalidDataException("Truncated archive DLL.");
                        dll = output.ToArray();
                    }
                }
            }
            if (dll.Length > maxBytes || Sha256(dll) != v.Hash.ToLowerInvariant()) throw new InvalidDataException("DLL hash differs from the catalog file; refused.");
            return dll;
        }
    }
}
