using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;

namespace TLDRevamp.Net
{
    /// Mod sync (docs/plans/MOD-SYNC-PLAN.md): the host's list of every mod it runs, how a joiner labels each one
    /// (Official RevaMP, Third party or not available) and what it has to download. The host sends hashes and download
    /// sources, never files. No Unity, file system or network here: tools/unit/ModSyncTest runs it offline.
    ///
    /// Not wired into the join yet: M3 sends this list in place of ModsNeeded's body, together with the prompt and the
    /// protocol bump. Until then nothing calls it, so joins behave as before.
    public static class ModSync
    {
        public const byte Format = 2;   // ModsNeeded's body was format 1 (identities and problem lines)
        public const int MaxMods = 256, MaxFilesPerMod = ModCatalog.MaxReleaseFiles, MaxFiles = 1024, MaxText = 64, MaxUrl = 512;
        public const long MaxModBytes = ModCatalog.MaxReleaseBytes, MaxJoinBytes = 256L << 20;

        /// Where a mod's files are installed: BepInEx/plugins, or BepInEx/TLDLoaderMods for a TLD Loader mod.
        public enum Kind : byte { BepInEx = 0, Loader = 1 }
        /// Who needs the mod. Only Both is used today: every player has the same mods. Client and Server are kept for
        /// later; an unknown value reads as Both, so an older game refuses a difference instead of letting it in.
        public enum Side : byte { Both = 0, Client = 1, Server = 2 }

        /// A mod's download source as the host states it: RevaMP's catalog, a third-party mirror list (an https
        /// address), or none (installed by hand and in no list).
        public const string FromCatalog = "catalog", NoSource = "none";

        public sealed class File { public string Path, Sha256; public long Size; }
        public sealed class Mod
        {
            public string Id, Name, Version, Source;
            public Kind Kind;
            public Side Side;
            public readonly List<File> Files = new List<File>();
            public long Bytes { get { long n = 0; foreach (var f in Files) n += f.Size; return n; } }
        }
        public sealed class HostList
        {
            public string Host;
            public readonly List<Mod> Mods = new List<Mod>();
        }

        // ------------------------------------------------------------------ the wire

        public static void Write(NetWriter w, HostList list)
        {
            w.U8(Format); w.Str(list.Host);
            w.VarU32((uint)list.Mods.Count);
            foreach (var m in list.Mods)
            {
                w.Str(m.Id); w.Str(m.Name); w.Str(m.Version); w.U8((byte)m.Kind); w.U8((byte)m.Side); w.Str(m.Source);
                w.VarU32((uint)m.Files.Count);
                foreach (var f in m.Files) { w.Str(f.Path); w.Str(f.Sha256); w.U64((ulong)f.Size); }
            }
        }

        /// The list, or null with r.Bad set: every count, length, path, hash, size and source is checked before use.
        public static HostList Read(NetReader r)
        {
            if (r.U8() != Format) { r.Bad = true; return null; }
            var list = new HostList { Host = Text(r, 256) };
            uint n = r.VarU32();
            if (r.Bad || n > MaxMods) { r.Bad = true; return null; }
            int files = 0;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (uint i = 0; i < n && !r.Bad; i++)
            {
                var m = new Mod { Id = Text(r, MaxText), Name = Text(r, MaxText), Version = Text(r, MaxText) };
                byte kind = r.U8(), side = r.U8();
                m.Source = Text(r, MaxUrl);
                if (r.Bad || m.Id.Length == 0 || kind > (byte)Kind.Loader || SourceProblem(m.Source) != null ||
                    !ids.Add((kind == (byte)Kind.Loader ? "L:" : "B:") + m.Id)) { r.Bad = true; break; }
                m.Kind = (Kind)kind;
                m.Side = side <= (byte)Side.Server ? (Side)side : Side.Both;
                uint nf = r.VarU32();
                if (r.Bad || nf == 0 || nf > MaxFilesPerMod || (files += (int)nf) > MaxFiles) { r.Bad = true; break; }
                long bytes = 0;
                var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (uint j = 0; j < nf && !r.Bad; j++)
                {
                    var f = new File { Path = Text(r, 200), Sha256 = Text(r, 64) };
                    ulong size = r.U64();
                    if (r.Bad || ModCatalog.FilePathProblem(f.Path) != null || !paths.Add(f.Path) || !ModCatalog.Sha256Hex(f.Sha256) ||
                        size == 0 || size > (ulong)(MaxModBytes - bytes)) { r.Bad = true; break; }
                    f.Size = (long)size; bytes += f.Size;
                    m.Files.Add(f);
                }
                list.Mods.Add(m);
            }
            if (r.Bad || r.Remaining != 0) { r.Bad = true; return null; }
            return list;
        }

        /// A string of at most max characters with no control characters; the encoded length is bounded before the
        /// string is allocated (as ModsNeeded does).
        private static string Text(NetReader r, int max)
        {
            int start = r.Pos; uint n = r.VarU32();
            if (r.Bad || n == 0 || n - 1 > (uint)max * 3 || n - 1 > r.Remaining) { r.Bad = true; return ""; }
            r.Pos = start;
            string value = r.Str();
            if (value == null || value.Length > max) { r.Bad = true; return ""; }
            foreach (char c in value) if (char.IsControl(c)) { r.Bad = true; break; }
            return value;
        }

        // ------------------------------------------------------------------ the joiner's mods, in Hello (protocol 65)

        public const int MaxHave = 1024;

        /// The joiner's mods for the host to compare: kind, id, version and DLL SHA-256 of each one it runs (not RevaMP's own).
        public static void WriteHave(NetWriter w, IList<Local> mods)
        {
            int n = Math.Min(mods.Count, MaxHave);
            w.U8(Format); w.VarU32((uint)n);
            for (int i = 0; i < n; i++)
            {
                var m = mods[i]; string sha = null;
                foreach (var h in m.Hashes) { sha = h; break; }
                w.U8((byte)m.Kind); w.Str(Cut(m.Id)); w.Str(Cut(m.Version)); w.Str(sha ?? "");
            }
        }

        static string Cut(string s) => string.IsNullOrEmpty(s) ? "?" : s.Length > MaxText ? s.Substring(0, MaxText) : s;

        /// Null with r.Bad when it can't be read.
        public static List<Local> ReadHave(NetReader r)
        {
            var list = new List<Local>();
            if (r.U8() != Format) { r.Bad = true; return null; }
            uint n = r.VarU32();
            if (r.Bad || n > MaxHave) { r.Bad = true; return null; }
            for (uint i = 0; i < n && !r.Bad; i++)
            {
                byte kind = r.U8();
                var l = new Local { Id = Text(r, MaxText), Version = Text(r, MaxText), Kind = kind == (byte)Kind.Loader ? Kind.Loader : Kind.BepInEx };
                int start = r.Pos; uint len = r.VarU32(); r.Pos = start;
                string sha = len == 1 ? r.Str() : Text(r, 64);   // "" (a mod whose DLL couldn't be read) or a hash
                if (r.Bad || kind > (byte)Kind.Loader || sha.Length > 0 && !ModCatalog.Sha256Hex(sha)) { r.Bad = true; break; }
                if (sha.Length > 0) l.Hashes.Add(sha);
                list.Add(l);
            }
            return r.Bad ? null : list;
        }

        /// Every plain BepInEx plugin must match too (Volkan 2026-12-15: no mod is optional; a hand-installed one is
        /// named file by file, so the joiner can get it from the host). ON. Off (tests): joins are refused as before
        /// mod sync (the multiplayer API's mods, TLD Loader mods per Mods.LoaderModsMustMatch); a differing plain plugin
        /// is only logged.
        public static bool StrictPlugins = true;

        /// Whether the host refuses: with StrictPlugins every difference counts, without it only the multiplayer API's
        /// own check (apiSame; TLD Loader mods keep their own check after it).
        public static bool Refuse(bool apiSame, Diff diff, bool strict) => strict ? !apiSame || diff == null || !diff.Same : !apiSame;

        /// The list the host sends with a refusal. Strict: every mod. Otherwise the mods the join actually requires (a
        /// multiplayer API mod, identified by its DLL hash; TLD Loader mods while they must match) and the plain plugins
        /// the catalog has (offered, harmless to download); a plain plugin with no source is left out (only logged).
        public static HostList Sent(HostList full, ICollection<string> apiHashes, bool loader, bool strict)
        {
            if (strict) return full;
            var list = new HostList { Host = full.Host };
            foreach (var m in full.Mods)
            {
                bool api = m.Files.Exists(f => apiHashes.Contains(f.Sha256));
                if (api || m.Kind == Kind.Loader && loader || m.Kind == Kind.BepInEx && m.Source == FromCatalog) list.Mods.Add(m);
            }
            return list;
        }

        /// What differs between the host's list and the joiner's mods. No mod is optional: a host mod none of whose DLLs
        /// the joiner runs is missing; a joiner mod whose DLL is in no host mod is extra. loader: compare TLD Loader mods
        /// too (the host's Mods.LoaderModsMustMatch).
        public sealed class Diff { public int Missing; public readonly List<string> Extra = new List<string>(); public bool Same => Missing == 0 && Extra.Count == 0; }

        public static Diff Compare(HostList host, IList<Local> joiner, bool loader)
        {
            var d = new Diff();
            var theirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in joiner) if (loader || l.Kind != Kind.Loader) theirs.UnionWith(l.Hashes);
            var ours = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in host.Mods)
            {
                if (m.Side != Side.Both || !loader && m.Kind == Kind.Loader) continue;
                bool any = false, have = true;
                foreach (var f in m.Files)
                    if (f.Path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) { any = true; ours.Add(f.Sha256); if (!theirs.Contains(f.Sha256)) have = false; }
                if (any && !have) d.Missing++;
            }
            foreach (var l in joiner)
            {
                if (!loader && l.Kind == Kind.Loader) continue;
                bool known = false;
                foreach (var h in l.Hashes) if (ours.Contains(h)) known = true;
                if (!known) d.Extra.Add(l.Id + " " + l.Version);
            }
            return d;
        }

        // ------------------------------------------------------------------ download addresses

        public static string SourceProblem(string source) =>
            source == FromCatalog || source == NoSource ? null : MirrorUrlProblem(source);

        /// Why a third-party mirror address is refused, or null. https on the default port, a DNS name (no IP address,
        /// no local names), no user name, query or fragment: nothing about the player travels in it, and a host can't
        /// point a joiner's game at their own router. The same check runs on every redirect (M4).
        public static string MirrorUrlProblem(string url)
        {
            if (string.IsNullOrEmpty(url) || url.Length > MaxUrl) return "No mirror address.";
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != "https") return "The mirror address must start with https://.";
            if (u.UserInfo.Length != 0 || u.Query.Length != 0 || u.Fragment.Length != 0) return "The mirror address can't carry a user name, ? or #.";
            if (!u.IsDefaultPort) return "The mirror address can't name a port.";
            if (u.HostNameType != UriHostNameType.Dns) return "The mirror address must be a domain name, not an IP address.";
            string host = Domain(url);
            if (host == null || host.IndexOf('.') < 1 || host.EndsWith(".", StringComparison.Ordinal)) return "The mirror address must be a public domain name.";
            foreach (string local in LocalSuffixes)
                if (host == local.TrimStart('.') || host.EndsWith(local, StringComparison.Ordinal)) return "The mirror address can't be a local name.";
            return null;
        }

        /// Why a redirect's target is refused, or null: as a mirror address, except that a query is allowed. Hosts hand
        /// out signed, expiring download addresses that carry one (GitHub's release assets do); they come from the
        /// server, not from us, so they hold nothing about the player.
        public static string RedirectProblem(string url)
        {
            if (string.IsNullOrEmpty(url) || url.Length > 4096) return "No redirect address.";
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return "The redirect address doesn't parse.";
            string bare = u.GetComponents(UriComponents.SchemeAndServer | UriComponents.UserInfo | UriComponents.Path, UriFormat.UriEscaped);
            return u.Fragment.Length != 0 ? "The redirect address can't carry a #." : MirrorUrlProblem(bare);
        }

        private static readonly string[] LocalSuffixes = { ".localhost", ".local", ".lan", ".home", ".internal", ".intranet", ".corp", ".home.arpa", ".test", ".invalid", ".example" };

        /// The mirror's domain as the prompt shows it: lower case, non-Latin names in their ASCII (punycode) form, so a
        /// look-alike letter can't pass for another site. Null for an address that doesn't parse.
        public static string Domain(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return null;
            try { return u.IdnHost.ToLowerInvariant(); } catch (UriFormatException) { return null; }
        }

        /// An address a mirror's name must never resolve to (checked before connecting, M4): loopback, private,
        /// link-local, carrier-grade NAT, multicast, unspecified, and their IPv6 forms.
        public static bool PrivateAddress(IPAddress a)
        {
            if (a == null) return true;
            if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
            if (IPAddress.IsLoopback(a)) return true;
            byte[] b = a.GetAddressBytes();
            if (a.AddressFamily == AddressFamily.InterNetwork)
                return b[0] == 0 || b[0] == 10 || b[0] == 127 || (b[0] == 100 && (b[1] & 0xC0) == 64) || (b[0] == 169 && b[1] == 254) ||
                       (b[0] == 172 && (b[1] & 0xF0) == 16) || (b[0] == 192 && b[1] == 168) || b[0] >= 224;
            return a.Equals(IPAddress.IPv6Any) || a.IsIPv6LinkLocal || a.IsIPv6SiteLocal || a.IsIPv6Multicast || (b[0] & 0xFE) == 0xFC;
        }

        // ------------------------------------------------------------------ the host's side

        /// A mod running on the host, as it would be listed: its main DLL (path relative to BepInEx/plugins or
        /// BepInEx/TLDLoaderMods) and that DLL's hash.
        public sealed class Running { public string Id, Name, Version, Path, Sha256; public long Size; public Kind Kind; }

        /// The host's list: every mod it runs except RevaMP itself, none optional. A mod's source is the catalog when
        /// the catalog has its DLL, else the host's mirror when the mirror list has it, else none. With a list entry the
        /// mod's files are the whole release (asset bundles too); without one, just the DLL.
        public static HostList Build(string host, IList<Running> running, ModCatalog.Catalog catalog, ModCatalog.Catalog mirror, string mirrorUrl)
        {
            var list = new HostList { Host = host };
            bool hasMirror = mirror != null && MirrorUrlProblem(mirrorUrl) == null;
            foreach (var p in running)
            {
                if (p == null || ModActivation.Core(p.Id)) continue;
                var m = new Mod { Id = p.Id, Name = string.IsNullOrEmpty(p.Name) ? p.Id : p.Name, Version = p.Version ?? "", Kind = p.Kind, Side = Side.Both };
                var release = FindRelease(catalog, p.Sha256, out var cm);
                if (release != null) m.Source = FromCatalog;
                else if (hasMirror && (release = FindRelease(mirror, p.Sha256, out cm)) != null) m.Source = mirrorUrl;
                else m.Source = NoSource;
                if (cm != null) m.Side = SideOf(cm.Side);
                if (release?.Files != null && release.Files.Count > 0)
                    foreach (var f in release.Files) m.Files.Add(new File { Path = InstallPath(f.Path), Sha256 = f.Hash, Size = f.Size });
                else m.Files.Add(new File { Path = ListedPath(p, release), Sha256 = p.Sha256, Size = p.Size });
                list.Mods.Add(m);
            }
            return list;
        }

        /// Where a joiner puts a mod's DLL: where the host has it, except that the mod browser's own folder
        /// (TLDRevampMods/&lt;id&gt;-&lt;version&gt;.dll) is never used in a server's set: there the release's own path, or a
        /// folder named after the mod.
        public static string ListedPath(Running p, ModCatalog.Release release)
        {
            int slash = p.Path.IndexOf('/');
            if (slash < 0 || !string.Equals(p.Path.Substring(0, slash), "TLDRevampMods", StringComparison.OrdinalIgnoreCase)) return p.Path;
            if (!string.IsNullOrEmpty(release?.File)) return InstallPath(release.File);
            return p.Id + "/" + p.Path.Substring(p.Path.LastIndexOf('/') + 1);
        }

        /// A third-party mirror's list: the catalog's format, but its download addresses are its own (https, a public
        /// domain name, no query) instead of GitHub release assets. Its hashes are checked like the catalog's.
        public static ModCatalog.Catalog ParseMirror(byte[] data) => ModCatalog.Parse(data, u => MirrorUrlProblem(u) == null);

        /// The release in a mirror's list that holds every one of this mod's files (by hash), or null.
        public static ModCatalog.Release MirrorRelease(ModCatalog.Catalog mirror, Mod m)
        {
            if (mirror?.Mods == null) return null;
            foreach (var cm in mirror.Mods)
                foreach (var v in cm.Versions)
                {
                    var hashes = HashesOf(v);
                    if (m.Files.TrueForAll(f => hashes.Contains(f.Sha256))) return v;
                }
            return null;
        }

        /// The catalog release holding this DLL hash (its "sha256", or one of its files), or null.
        public static ModCatalog.Release FindRelease(ModCatalog.Catalog catalog, string sha256, out ModCatalog.Mod mod)
        {
            mod = null;
            if (catalog?.Mods == null || string.IsNullOrEmpty(sha256)) return null;
            foreach (var m in catalog.Mods)
                foreach (var v in m.Versions)
                    if (HashesOf(v).Contains(sha256)) { mod = m; return v; }
            return null;
        }

        /// Every hash a catalog release names: its DLL's and each of its listed files'.
        public static HashSet<string> HashesOf(ModCatalog.Release v)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(v.Hash)) set.Add(v.Hash);
            if (v.Files != null) foreach (var f in v.Files) set.Add(f.Hash);
            return set;
        }

        /// A zip path (BepInEx/plugins/X/x.dll) as installed (X/x.dll).
        public static string InstallPath(string zipPath)
        {
            foreach (string root in ModCatalog.FileRoots)
                if (zipPath.StartsWith(root, StringComparison.Ordinal)) return zipPath.Substring(root.Length);
            return zipPath;
        }

        public static Side SideOf(string s) => s == "client" ? Side.Client : s == "server" ? Side.Server : Side.Both;

        // ------------------------------------------------------------------ the joiner's side

        /// Whether a catalog of this trust can make a mod Official (docs/plans/MOD-SYNC-PLAN.md, "Official RevaMP or Third
        /// party"): signed by a RevaMP maintainer, from wherever it was read; or, until signing is required, read over HTTPS
        /// from RevaMP's own built-in address (never an address a host or a player named). Local test files never.
        internal static bool CatalogOfficial(ModCatalog.CatalogTrust trust, bool builtInAddress) =>
            trust == ModCatalog.CatalogTrust.Signed || trust == ModCatalog.CatalogTrust.Https && builtInAddress;

        public enum Label { Official, ThirdParty, Unavailable }

        /// How the joiner's game labels one of the host's mods. The host has no field that says "official": a mod is
        /// Official only when every one of its files is in a release of RevaMP's signed catalog. catalogSigned: the
        /// catalog came from the built-in address and its signature checked (the updater's key check); a catalog from
        /// another address, or one that wasn't checked, makes nothing Official.
        public sealed class Labelled
        {
            public Mod Mod;
            public Label Label;
            public string Domain, Name;
            public ModCatalog.Mod CatalogMod;
            public ModCatalog.Release Release;
        }

        /// The main menu's next step with a refusal waiting to be asked: wait for a fetch, or while the world's own menu
        /// still runs (the main-menu flag is set before the menu scene replaces the world: a card asked there went with
        /// the world, 2026-12-19); read the catalog once more when there is none (the fetch the refusal started ended
        /// with the world it began in); or ask.
        /// Where the rejoin after the restart goes: the refused join's own target (its host's Steam id, else its address).
        public static (ulong SteamId, string Address) RejoinTarget(ulong hostSteamId, string joinAddress) =>
            hostSteamId != 0 ? (hostSteamId, (string)null) : (0UL, string.IsNullOrEmpty(joinAddress) ? null : joinAddress);

        public enum Step { Wait, Refetch, Ask }
        public static Step MenuStep(bool fetching, bool haveCatalog, bool refetched, bool worldMenu = false) =>
            fetching || worldMenu ? Step.Wait : !haveCatalog && !refetched ? Step.Refetch : Step.Ask;

        public static Labelled LabelOf(Mod m, ModCatalog.Catalog catalog, bool catalogSigned)
        {
            var l = new Labelled { Mod = m, Name = m.Name };
            if (catalogSigned && catalog?.Mods != null)
                foreach (var cm in catalog.Mods)
                    foreach (var v in cm.Versions)
                    {
                        var hashes = HashesOf(v);
                        if (!m.Files.TrueForAll(f => hashes.Contains(f.Sha256)) || !m.Files.Exists(f => string.Equals(f.Sha256, v.Hash, StringComparison.OrdinalIgnoreCase))) continue;
                        l.Label = Label.Official; l.CatalogMod = cm; l.Release = v; l.Name = string.IsNullOrEmpty(cm.Name) ? m.Name : cm.Name;
                        return l;
                    }
            if (MirrorUrlProblem(m.Source) == null) { l.Label = Label.ThirdParty; l.Domain = Domain(m.Source); }
            else l.Label = Label.Unavailable;
            return l;
        }

        /// A mod this game has: in "My mods" (the plugin and Loader folders) or in the content store.
        public sealed class Local { public string Id, Version; public Kind Kind; public readonly HashSet<string> Hashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase); }

        public enum Need { Have, Get, Update }
        public sealed class Row { public Labelled Mod; public Need Need; public string YouHave; public long Bytes; }

        /// What joining needs: every mod of the host's that this game lacks in that exact form, labelled, with the bytes
        /// still to download. Extra mods of the joiner's are left out of the host's set, never removed.
        public sealed class Plan
        {
            public readonly List<Row> Rows = new List<Row>();   // the mods to get or update, in the host's order
            public readonly List<Row> Blocked = new List<Row>();   // of those, the ones with no download source
            public long Bytes;
            public bool AnyThirdParty => Rows.Exists(r => r.Mod.Label == Label.ThirdParty);
            public bool TooBig => Bytes > MaxJoinBytes;
            public bool CanDownload => Rows.Count > 0 && Blocked.Count == 0 && !TooBig;
        }

        /// stored: file hashes already in the content store (a friend joined before), never downloaded again.
        public static Plan PlanFor(HostList host, IList<Local> mine, ICollection<string> stored, ModCatalog.Catalog catalog, bool catalogSigned)
        {
            var plan = new Plan();
            var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in mine) have.UnionWith(l.Hashes);
            if (stored != null) have.UnionWith(stored);
            foreach (var m in host.Mods)
            {
                if (m.Side != Side.Both) continue;   // later: client-only mods are never compared, server-only ones never offered
                if (m.Files.TrueForAll(f => have.Contains(f.Sha256))) continue;
                Local local = null;
                foreach (var l in mine) if (l.Kind == m.Kind && l.Id == m.Id) { local = l; break; }
                var row = new Row { Mod = LabelOf(m, catalog, catalogSigned), Need = local == null ? Need.Get : Need.Update, YouHave = local?.Version };
                foreach (var f in m.Files) if (!have.Contains(f.Sha256)) row.Bytes += f.Size;
                plan.Rows.Add(row); plan.Bytes += row.Bytes;
                if (row.Mod.Label == Label.Unavailable) plan.Blocked.Add(row);
            }
            return plan;
        }

        // ------------------------------------------------------------------ a download's files

        /// The files of a downloaded release that the host's list names, by hash: every entry is read (safe names only,
        /// at most 256 entries and maxBytes unpacked, so a zip bomb stops early), and only entries whose SHA-256 is wanted
        /// are kept. A download that is itself one wanted file (no zip) is kept as it is.
        public static Dictionary<string, byte[]> FromDownload(byte[] data, ICollection<string> wanted, long maxBytes)
        {
            var got = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            if (data == null || data.LongLength == 0 || data.LongLength > maxBytes) throw new InvalidDataException("download empty or over the size limit");
            string whole = ModCatalog.Sha256(data);
            if (wanted.Contains(whole)) { got[whole] = data; return got; }
            using (var z = new ZipArchive(new MemoryStream(data, false), ZipArchiveMode.Read))
            {
                if (z.Entries.Count > 256) throw new InvalidDataException("too many files in the download");
                long total = 0;
                foreach (var e in z.Entries)
                {
                    if (e.FullName.EndsWith("/", StringComparison.Ordinal)) continue;   // a folder
                    if (!ModCatalog.SafeEntry(e.FullName)) throw new InvalidDataException("unsafe path in the download: " + e.FullName);
                    if (e.Length < 0 || e.Length > maxBytes - total) throw new InvalidDataException("the download unpacks to more than the size limit");
                    total += e.Length;
                    var bytes = new byte[e.Length];
                    using (var st = e.Open())
                    {
                        int at = 0, n;
                        while (at < bytes.Length && (n = st.Read(bytes, at, bytes.Length - at)) > 0) at += n;
                        if (at != bytes.Length || st.ReadByte() != -1) throw new InvalidDataException("a file in the download is not the size it says: " + e.FullName);
                    }
                    string sha = ModCatalog.Sha256(bytes);
                    if (wanted.Contains(sha)) got[sha] = bytes;
                }
            }
            return got;
        }

        // ------------------------------------------------------------------ the words the player reads

        /// The prompt's and the refusal's wording (docs/plans/MOD-SYNC-PLAN.md, "The joiner's prompt"): short, plain,
        /// the same on every screen that shows it.
        public static class Words
        {
            public static string Title(string host, int n) => host + " plays with " + n + (n == 1 ? " mod" : " mods") + " you don't have";
            public static string Row(Row r) => r.Mod.Name + " " + r.Mod.Mod.Version + (r.Need == Need.Update && !string.IsNullOrEmpty(r.YouHave) ? " (you have " + r.YouHave + ")" : "");
            public static string LabelText(Labelled l) => l.Label == Label.Official ? "Official RevaMP" : l.Label == Label.ThirdParty ? "Third party · " + l.Domain : "Not available";
            /// A refusal for mods that came while the player is in their own world: the question is on the main menu.
            public const string InWorld = "Go to the main menu: it offers to download them.";
            /// RevaMP's mod list couldn't be read (offline): its mods show as not available, which is not the host's doing.
            public const string CatalogUnread = "RevaMP's mod list couldn't be read, so its mods can't be downloaded now. Check your connection, then join again.";
            public static string Legend(string host, bool thirdParty = true) => "Official: checked by RevaMP." + (thirdParty ? " Third party: from a site " + host + " chose, not checked by us." : "");
            public static string Warning(string host) => "Third-party mods are someone else's code running on your PC. Install them only if you trust " + host + ".";
            public static string Set(string host) => "These are used only while you play with " + host + ". Your own mods and saves stay as they are.";

            /// A file a joiner has to get from the host person (a mod with no download source): its name, the folder it
            /// goes in, the mod's version, its size and SHA-256 (Volkan 2026-12-15: name the files so the joiner can ask).
            public sealed class HandFile { public string Name, Folder, Version, Sha256; public long Size; public string Path => Folder + Name; }

            public static List<HandFile> HandFiles(IEnumerable<Row> rows)
            {
                var list = new List<HandFile>();
                foreach (var r in rows)
                {
                    if (r.Mod.Label != Label.Unavailable) continue;
                    string root = r.Mod.Mod.Kind == Kind.Loader ? "BepInEx/TLDLoaderMods/" : "BepInEx/plugins/";
                    foreach (var f in r.Mod.Mod.Files)
                    {
                        int slash = f.Path.LastIndexOf('/');
                        list.Add(new HandFile { Name = f.Path.Substring(slash + 1), Folder = root + (slash < 0 ? "" : f.Path.Substring(0, slash + 1)),
                            Version = r.Mod.Mod.Version, Sha256 = f.Sha256, Size = f.Size });
                    }
                }
                return list;
            }

            /// The first 8 hex digits of the hash: enough to tell the right file from another one by eye.
            public static string Fingerprint(string sha256) => string.IsNullOrEmpty(sha256) ? "" : sha256.Substring(0, Math.Min(8, sha256.Length));

            public static string HandLine(HandFile f) => f.Name + " (" + (string.IsNullOrEmpty(f.Version) ? "" : f.Version + ", ") + Size(f.Size) + ", " + Fingerprint(f.Sha256) + ")";

            /// The refusal's words for files that can't be downloaded, in the join errors' style.
            public static string Unavailable(IList<HandFile> files, string host)
            {
                if (files.Count == 0) return "";
                if (files.Count == 1)
                    return host + " uses mods you don't have that can't be downloaded: " + HandLine(files[0]) + ". Ask " + host +
                           " to send you the file and put it in " + files[0].Folder + ", then join again.";
                var lines = new List<string> { host + " uses mods you don't have that can't be downloaded:" };
                foreach (var f in files) lines.Add("  " + HandLine(f) + " in " + f.Folder);
                lines.Add("Ask " + host + " to send you these files and put each in its folder, then join again.");
                return string.Join("\n", lines);
            }

            /// Copy list: every such file with its full path, version, exact size and full SHA-256.
            public static string CopyList(IList<HandFile> files)
            {
                var lines = new List<string>();
                foreach (var f in files) lines.Add(f.Path + "  " + (string.IsNullOrEmpty(f.Version) ? "-" : f.Version) + "  " + f.Size + " bytes  sha256 " + f.Sha256);
                return string.Join("\n", lines);
            }

            /// The Mods screen in a start that runs a server's set, and with one pending for the next start.
            public static string SetActive(string host) => "This start runs " + host + "'s mods. Your own mods are back the next time you start the game.";
            public static string SetPending(string host) => host + "'s mods are set for your next start, to join " + host + ". Use my own mods: the next start runs yours instead.";

            public static string TooBig(long bytes) => "These mods are " + Size(bytes) + ", more than the " + Size(MaxJoinBytes) + " one join may download.";

            /// The host's log line when a joiner lacks a mod with no download source: the files, by path.
            public static string HostLog(Mod m)
            {
                string root = m.Kind == Kind.Loader ? "BepInEx/TLDLoaderMods/" : "BepInEx/plugins/";
                var paths = new List<string>(); foreach (var f in m.Files) paths.Add(root + f.Path);
                return "a joiner needs files you installed by hand: " + string.Join(", ", paths) + " (" + m.Name + " " + m.Version + "): send them the files";
            }

            /// The host's chat line for the same: who, and the file names.
            public static string HostChat(string joiner, IList<string> fileNames) =>
                joiner + " needs " + (fileNames.Count == 1 ? "a file" : "files") + " you installed by hand: " + string.Join(", ", fileNames) + ". Send " + (fileNames.Count == 1 ? "it" : "them") + " to " + joiner + ".";

            public static string Size(long n) => n >= 1 << 20 ? (n / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB" : Math.Max(1, (n + 1023) / 1024) + " KB";
        }
    }
}
