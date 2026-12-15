using System.Net;
using System.Net.Sockets;

namespace TLDRevamp.Net
{
    /// What decides whether a join can work before anything of the world moves: the host's port, and the joiner's Hello.
    /// No game or Steam types, so tools/unit/JoinChecksTest.cs runs it offline.
    public static class JoinChecks
    {
        /// Another program (another game hosting, a second copy on this PC, a server still shutting down) already holds the
        /// UDP port. Steam's CreateListenSocketIP does not fail then: the first game holds [::]:port, the second one gets
        /// 0.0.0.0:port, both say they host, and an IPv4 joiner reaches whichever holds the IPv4 address. On one PC that
        /// was the other game (2026-10-18: two test hosts on 27180, joiners landed in the wrong world or were refused
        /// with "Both need the same version"). Checked by binding the port ourselves, IPv6 and IPv4, for a moment.
        public static bool PortTaken(ushort port)
        {
            return Taken(AddressFamily.InterNetworkV6, IPAddress.IPv6Any, port) || Taken(AddressFamily.InterNetwork, IPAddress.Any, port);
        }

        private static bool Taken(AddressFamily family, IPAddress any, ushort port)
        {
            try
            {
                using (var s = new Socket(family, SocketType.Dgram, ProtocolType.Udp))
                {
                    // exclusive, and IPv6 dual-stack as Steam's own: on Windows a plain probe binds right next to a dual-stack holder
                    try { s.ExclusiveAddressUse = true; } catch (SocketException) { } catch (System.NotSupportedException) { }
                    if (family == AddressFamily.InterNetworkV6) try { s.DualMode = true; } catch (SocketException) { } catch (System.NotSupportedException) { }
                    s.Bind(new IPEndPoint(any, port));
                }
                return false;
            }
            catch (SocketException e) { return e.SocketErrorCode == SocketError.AddressAlreadyInUse || e.SocketErrorCode == SocketError.AccessDenied; }   // anything else: no IPv6 here, say
        }

        public static string PortTakenReason(ushort port) =>
            "Port " + port + " is already in use by another program (another game hosting on it?). Close it or host on another port.";

        /// Why the host refuses a joiner's Hello, or null. The mod version first (what a player can fix: update), then the
        /// protocol (two builds of the same version: dev builds share a version number), then a message the host couldn't
        /// read. Before, all three said "The host plays TLD Revamp 0.69.1, you 0.69.1. Both need the same version."
        /// With the source identity (the host's own check, which lets a dev build's "-dev" label differ) the release is
        /// compared instead of the label: a 0.69.1 joiner at a 0.69.2 host was told "different builds of the same version",
        /// and two releases with the same protocol got the commit check's refusal instead of "Both need the same version".
        /// Two releases never pass the build check (one commit, or one identical DLL, has one label), so nothing that
        /// could join is refused here.
        public static string HelloRefusal(bool bad, ushort protocol, string mod, ushort hostProtocol, string hostVersion, bool sourceIdentity = false)
        {
            if (mod != null && (sourceIdentity ? BaseVersionOf(mod) != BaseVersionOf(hostVersion) : mod != hostVersion))
                return "The host plays TLD Revamp " + hostVersion + ", you " + mod + ". Both need the same version.";
            if (mod != null && protocol != hostProtocol)
                return "The host plays TLD Revamp " + hostVersion + " (network protocol " + hostProtocol + "), you " + mod + " (protocol " + protocol +
                       "): different builds of the same version. Both need the same build.";
            if (bad || mod == null)
                return "The host couldn't read your join request. It plays TLD Revamp " + hostVersion + " (network protocol " + hostProtocol + "); both need the same build.";
            return null;
        }

        /// The host's version from HelloRefusal's version refusal ("The host plays TLD Revamp X, you Y. Both need the same
        /// version."), or null for any other refusal: the updater offers X when it is newer (UpdateCheck.JoinRefused).
        public static string HostVersionOfRefusal(string refusal)
        {
            const string head = "The host plays TLD Revamp ", tail = ". Both need the same version.";
            if (refusal == null || !refusal.StartsWith(head, System.StringComparison.Ordinal) || !refusal.EndsWith(tail, System.StringComparison.Ordinal)) return null;
            string mid = refusal.Substring(head.Length, refusal.Length - head.Length - tail.Length);
            int comma = mid.IndexOf(", you ", System.StringComparison.Ordinal);
            return comma > 0 ? mid.Substring(0, comma) : null;
        }

        /// Can this game join a host the friends list shows? The same protocol and the same release (the Hello refuses any
        /// other release even with an unchanged protocol). A host that sent no version (an old one) is judged by protocol.
        public static bool LobbyCompatible(int hostProtocol, string hostVersion, int myProtocol, string myVersion) =>
            hostProtocol == myProtocol && (string.IsNullOrEmpty(hostVersion) || BaseVersionOf(hostVersion) == BaseVersionOf(myVersion));

        /// The release a version label belongs to: "0.69.2-dev.abcdef0" and "0.69.2" are both 0.69.2.
        internal static string BaseVersionOf(string version)
        {
            if (version == null) return "";
            int cut = version.IndexOfAny(new[] { '-', '+' });
            return cut < 0 ? version : version.Substring(0, cut);
        }

        /// What a joiner reads when Steam drops the connection. Never reached: the host's game never heard of this join
        /// (a friend stuck on "Connecting" until Steam gave up, 2026-10-26: the host's log had nothing). Steam's own end
        /// reason rides along, so a report says whether it was a timeout, no route or the other side closing.
        public static string LostReason(bool unreached, string steamEnd)
        {
            string why = string.IsNullOrEmpty(steamEnd) ? "" : " (Steam: " + steamEnd + ")";
            return unreached
                ? "Couldn't reach the host" + why + ". Check that they are still hosting and that both of you are online in Steam, then try again."
                : "Lost connection to the host" + why + ".";
        }
    }
}
