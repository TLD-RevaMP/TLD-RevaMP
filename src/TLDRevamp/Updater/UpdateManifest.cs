using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;

#pragma warning disable 0649   // DataContract fields: set by the serializer

namespace TLDRevamp.Updater
{
    /// The signed update manifest (docs/plans/AUTO-UPDATE-PLAN.md, "Source and trust"): one entry for the newest RevaMP
    /// release. Only its exact bytes are signed (update.json.sig, Ed25519, hex), so it is parsed only after the signature
    /// checks out. Shared by the plugin (the check), the preloader (the swap) and tools/unit/UpdaterTest; no Unity here.
    [DataContract] internal sealed class UpdateManifest
    {
        public const int MaxBytes = 64 * 1024, MaxZip = 32 << 20;
        [DataMember(Name = "format")] public int Format;
        /// grows with every manifest; a lower one than the player has seen is refused (an old signed manifest replayed)
        [DataMember(Name = "seq")] public long Seq;
        [DataMember(Name = "issued")] public string Issued;
        [DataMember(Name = "release")] public Release Newest;
        [DataMember(Name = "withdrawn")] public List<string> Withdrawn;

        [DataContract] internal sealed class Release
        {
            [DataMember(Name = "version")] public string Version;
            [DataMember(Name = "protocol")] public int Protocol;
            [DataMember(Name = "savesChanged")] public bool SavesChanged;
            [DataMember(Name = "zip")] public string Zip;
            [DataMember(Name = "size")] public long Size;
            [DataMember(Name = "sha256")] public string Sha256;
            [DataMember(Name = "files")] public List<FileEntry> Files;
            [DataMember(Name = "notes")] public string Notes;
        }

        [DataContract] internal sealed class FileEntry
        {
            [DataMember(Name = "path")] public string Path;
            [DataMember(Name = "sha256")] public string Sha256;
        }

        static readonly Regex Hash = new Regex(@"\A[0-9a-f]{64}\z"), Numbers = new Regex(@"\A\d{1,4}\.\d{1,4}\.\d{1,4}\z");

        /// Is <paramref name="data"/> signed by one of <paramref name="keys"/>? <paramref name="sigHex"/>: update.json.sig's text.
        internal static bool Signed(byte[] data, string sigHex, IEnumerable<byte[]> keys)
        {
            if (data == null || data.Length == 0 || data.Length > MaxBytes) return false;
            var sig = Ed25519.Hex(sigHex);
            if (sig == null || sig.Length != 64) return false;
            foreach (var k in keys) if (Ed25519.Verify(k, data, sig)) return true;
            return false;
        }

        /// Parses a manifest whose signature was already checked, and refuses anything outside the rules. <paramref name="allowFileZip"/>:
        /// a file:// zip, only for a manifest that itself came from a file (tests); players' manifests name GitHub release assets.
        internal static UpdateManifest Parse(byte[] data, bool allowFileZip = false)
        {
            if (data == null || data.Length == 0 || data.Length > MaxBytes) throw new InvalidDataException("manifest size");
            UpdateManifest m;
            using (var s = new MemoryStream(data, false))
                m = (UpdateManifest)new DataContractJsonSerializer(typeof(UpdateManifest)).ReadObject(s);
            if (m == null || m.Format != 1) throw new InvalidDataException("unsupported manifest format (expected 1)");
            if (m.Seq < 1) throw new InvalidDataException("bad seq");
            var r = m.Newest ?? throw new InvalidDataException("no release");
            if (r.Version == null || !Numbers.IsMatch(r.Version)) throw new InvalidDataException("bad version");
            if (r.Size <= 0 || r.Size > MaxZip) throw new InvalidDataException("bad zip size");
            r.Sha256 = (r.Sha256 ?? "").ToLowerInvariant();
            if (!Hash.IsMatch(r.Sha256)) throw new InvalidDataException("bad zip hash");
            if (!ZipUrl(r.Zip, allowFileZip)) throw new InvalidDataException("zip must be a GitHub release asset");
            if (r.Files == null || r.Files.Count == 0) throw new InvalidDataException("no files");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in r.Files)
            {
                if (f == null || !UpdateSwap.Allowed(f.Path)) throw new InvalidDataException("file not allowed: " + f?.Path);
                if (!seen.Add(f.Path)) throw new InvalidDataException("file twice: " + f.Path);
                f.Sha256 = (f.Sha256 ?? "").ToLowerInvariant();
                if (!Hash.IsMatch(f.Sha256)) throw new InvalidDataException("bad file hash: " + f.Path);
            }
            if (r.Notes != null && r.Notes.Length > 2000) r.Notes = r.Notes.Substring(0, 2000);
            m.Withdrawn = m.Withdrawn ?? new List<string>();
            return m;
        }

        internal static bool ZipUrl(string url, bool allowFile)
        {
            if (url == null) return false;
            if (allowFile && url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return Uri.TryCreate(url, UriKind.Absolute, out var f) && f.IsFile;
            return Regex.IsMatch(url, @"\Ahttps://github\.com/[A-Za-z0-9_-]+/[A-Za-z0-9_.-]+/releases/download/[^/\s?#\\]+/[^/\s?#\\]+\z")
                   && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Host == "github.com" && u.Port == 443 && u.UserInfo.Length == 0
                   && !url.Contains("/../") && !url.Contains("/./");
        }

        /// The numbers of a version ("0.69.6", "0.69.6-dev.abc"), or null.
        internal static Version Numeric(string v)
        {
            if (v == null) return null;
            int dash = v.IndexOf('-');
            return Version.TryParse(dash < 0 ? v : v.Substring(0, dash), out var n) ? n : null;
        }

        /// Is <paramref name="offered"/> newer than the running <paramref name="running"/>? Unreadable versions never are.
        internal static bool Newer(string offered, string running)
        {
            var a = Numeric(offered); var b = Numeric(running);
            return a != null && b != null && a > b;
        }
    }

    /// The maintainers' public keys (docs/plans/AUTO-UPDATE-PLAN.md, "Key handling"): compiled in, so nothing on disk or
    /// on the network can add one. Empty until the maintainers make their keys (M3); until then only a build made with
    /// -p:UpdaterTestKey=&lt;hex&gt; (tools/updater_test.py) trusts anything at all, and release packaging never sets that.
    internal static class UpdateKeys
    {
        /// Who may sign a release: one line per key, "who (role)" and the PUBLIC key (64 hex digits) from
        /// tools/updatekey.py create (docs/RELEASE-KEYS.md). The private halves never come near the repository.
        /// tools/fixrelease.py refuses a release while this list is empty; UpdaterTest checks every entry is a valid key.
        internal static readonly string[][] Maintainers =
        {
            new[] { "Normal99 (release)", "da300767ad096e1826eab0783cbf84cdc82abe848d31695df0301f0ee9529d11" },
            // new[] { "YujiroX2 (release)",  "<64 hex digits>" },
            // new[] { "Normal99 (recovery, kept offline)", "<64 hex digits>" },
        };

        internal static List<byte[]> Trusted()
        {
            var keys = new List<byte[]>();
            foreach (var m in Maintainers) { var k = Ed25519.Hex(m[1]); if (k != null && Ed25519.ValidPublicKey(k)) keys.Add(k); }
            foreach (var a in typeof(UpdateKeys).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false))
            {
                var meta = (System.Reflection.AssemblyMetadataAttribute)a;
                if (meta.Key != "UpdaterTestKey") continue;
                var k = Ed25519.Hex(meta.Value);
                if (k != null && k.Length == 32) keys.Add(k);
            }
            return keys;
        }

        /// a test key is compiled into this build (the log says so, so a test build can't pass as a release)
        internal static bool HasTestKey
        {
            get
            {
                foreach (var a in typeof(UpdateKeys).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false))
                    if (((System.Reflection.AssemblyMetadataAttribute)a).Key == "UpdaterTestKey") return true;
                return false;
            }
        }
    }
}
