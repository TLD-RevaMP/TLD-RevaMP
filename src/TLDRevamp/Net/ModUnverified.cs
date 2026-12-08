using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace TLDRevamp.Net
{
    /// Unverified versions (asked 2026-12-08: an "Unverified" toggle in a mod's Versions list, so players can take a
    /// mod's newer GitHub releases that the RevaMP catalog hasn't checked and listed yet).
    ///
    /// Only from the repository the catalog already takes that mod from, and only releases named like the mod's catalog
    /// ones: the newest catalog version's tag and asset name with its version swapped (TLD-Mods holds many mods, tagged
    /// "headunit-v0.4.0" etc.; a mod's own repository tags "v0.2.0"). So a stranger can't slip one in, and another mod
    /// of the same repository is never offered as this one. What the catalog adds - a size and a DLL hash checked by
    /// us - these don't have: the zip is only checked for being one safe archive with this mod's DLL in it.
    /// No Unity here: tools/unit/ModUnverifiedTest.
    public static class ModUnverified
    {
#pragma warning disable CS0649   // filled by the JSON reader
        [DataContract] private sealed class GhRelease
        {
            [DataMember(Name = "tag_name")] public string Tag;
            [DataMember(Name = "draft")] public bool Draft;
            [DataMember(Name = "prerelease")] public bool Prerelease;
            [DataMember(Name = "published_at")] public string Published;
            [DataMember(Name = "assets")] public List<GhAsset> Assets;
        }
        [DataContract] private sealed class GhAsset
        {
            [DataMember(Name = "name")] public string Name;
            [DataMember(Name = "size")] public long Size;
            [DataMember(Name = "browser_download_url")] public string Url;
        }
#pragma warning restore CS0649

        /// One unverified version: a release asset of the mod's repository that the catalog doesn't list.
        public sealed class Candidate
        {
            public ModCatalog.Release Release;   // Url, Size, Version, File (the catalog's DLL path); no Hash
            public DateTime Published;
            public bool Prerelease;
            public string Repo;
        }

        /// The text around a version inside a name ("headunit-v0.4.0" with "0.4.0" -> "headunit-v", ""); null if absent.
        public static bool Split(string name, string version, out string before, out string after)
        {
            before = after = null;
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(version)) return false;
            int i = name.LastIndexOf(version, StringComparison.Ordinal);
            if (i < 0) return false;
            before = name.Substring(0, i); after = name.Substring(i + version.Length);
            return true;
        }

        /// The version in a name made like the template, or null.
        public static string Match(string name, string before, string after)
        {
            if (name == null || before == null || after == null || name.Length <= before.Length + after.Length) return null;
            if (!name.StartsWith(before, StringComparison.Ordinal) || !name.EndsWith(after, StringComparison.Ordinal)) return null;
            string v = name.Substring(before.Length, name.Length - before.Length - after.Length);
            return ModFiles.SafeVersion(v) && Version.TryParse(v, out _) ? v : null;
        }

        /// The unverified versions of one catalog mod in its repository's GitHub releases JSON, newest first. Nothing
        /// unless the newest catalog version is a GitHub release asset whose tag and file name both carry its version.
        public static List<Candidate> Candidates(ModCatalog.Mod m, byte[] releasesJson, int maxBytes)
        {
            var list = new List<Candidate>();
            if (m?.Versions == null || m.Versions.Count == 0 || releasesJson == null || releasesJson.Length == 0) return list;
            var newest = m.Versions[0];
            string repo = ModList.Repo(newest.Url), key = ModList.AssetKey(newest.Url);
            if (repo == null || key == null || key.IndexOf('/') < 0) return list;
            string tag = key.Substring(0, key.IndexOf('/')), file = key.Substring(key.IndexOf('/') + 1);
            if (!Split(Uri.UnescapeDataString(tag), newest.Version, out var tagBefore, out var tagAfter) ||
                !Split(Uri.UnescapeDataString(file), newest.Version, out var fileBefore, out var fileAfter)) return list;
            var known = new HashSet<string>(StringComparer.Ordinal);
            foreach (var v in m.Versions) known.Add(v.Version);
            List<GhRelease> releases;
            try
            {
                using (var s = new MemoryStream(releasesJson, false))
                    releases = (List<GhRelease>)new DataContractJsonSerializer(typeof(List<GhRelease>)).ReadObject(s);
            }
            catch (Exception) { return list; }
            foreach (var r in releases ?? new List<GhRelease>())
            {
                if (r == null || r.Draft) continue;
                string version = Match(r.Tag, tagBefore, tagAfter);
                if (version == null || known.Contains(version)) continue;
                foreach (var a in r.Assets ?? new List<GhAsset>())
                {
                    if (a == null || Match(a.Name, fileBefore, fileAfter) != version) continue;
                    // the asset must be this repository's own release download, and no bigger than any mod may be
                    if (!ModCatalog.ReleaseUrl(a.Url) || !string.Equals(ModList.Repo(a.Url), repo, StringComparison.OrdinalIgnoreCase)) continue;
                    if (a.Size <= 0 || a.Size > maxBytes) continue;
                    DateTime.TryParse(r.Published, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at);
                    list.Add(new Candidate
                    {
                        Release = new ModCatalog.Release { Version = version, Url = a.Url, Size = a.Size, File = newest.File, Revamp = null, Unverified = true },
                        Published = at, Prerelease = r.Prerelease, Repo = repo,
                    });
                    known.Add(version);
                    break;
                }
            }
            list.Sort((x, y) => Version.Parse(y.Release.Version).CompareTo(Version.Parse(x.Release.Version)));
            return list;
        }

        /// The DLL of a downloaded unverified version: a zip with this mod's DLL at the catalog's path (or, if the catalog
        /// names none, its only DLL) and no other DLL, every entry a safe path, nothing bigger than the limit. There is no
        /// hash to check it against; the size must be the one GitHub listed.
        public static byte[] Extract(ModCatalog.Release v, byte[] download, int maxBytes)
        {
            if (v == null || !v.Unverified) throw new InvalidDataException("Not an unverified release.");
            if (!ModCatalog.ReleaseUrl(v.Url)) throw new InvalidDataException("Only GitHub release assets are allowed.");
            if (download == null || download.Length == 0 || download.Length > maxBytes || download.LongLength != v.Size)
                throw new InvalidDataException("Download size differs from GitHub's or exceeds the limit.");
            if (!v.Url.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                if (!v.Url.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Not a zip or a DLL.");
                return download;
            }
            using (var stream = new MemoryStream(download, false))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                ZipArchiveEntry selected = null;
                long total = 0;
                foreach (var entry in zip.Entries)
                {
                    if (!ModCatalog.SafeEntry(entry.FullName)) throw new InvalidDataException("Unsafe archive path.");
                    if (entry.Length > maxBytes - total) throw new InvalidDataException("Archive uncompressed size exceeds the limit.");
                    total += entry.Length;
                    if (!entry.FullName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) continue;
                    bool mine = string.IsNullOrEmpty(v.File) || entry.FullName == v.File;
                    if (!mine || selected != null) throw new InvalidDataException("Archive contains another DLL.");
                    selected = entry;
                }
                if (selected == null || selected.Length == 0) throw new InvalidDataException("The mod's DLL is missing from the archive.");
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
                    return output.ToArray();
                }
            }
        }
    }
}
