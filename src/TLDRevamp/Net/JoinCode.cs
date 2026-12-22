using System;
using System.Text;

namespace TLDRevamp.Net
{
    /// Join codes (asked 2026-12-22): "K7QF-2M9X-4TRD" lets anyone join, Steam friend or not. The host's Multiplayer card
    /// shows it, a joiner enters it where an address goes.
    ///
    /// No server of ours looks codes up: the code itself holds the host's Steam account number (32 bits; Steam's relay
    /// connects by it, friends or not) and a secret of 20 bits that is new every time someone hosts. A check of 8 bits
    /// finds typing errors. 60 bits = 12 letters and digits without the ones that look alike (Crockford's base 32; O is
    /// read as 0, I and L as 1). The account number is mixed with the secret, so a host's codes don't look alike; that
    /// hides nothing from someone who knows this file, and a Steam account number is no secret.
    ///
    /// The secret travels in the Hello where the password goes (Ticket). The host lets a right one in without the
    /// password and refuses a wrong one (JoinErrors.CodeOld), with or without a password. Wrong ones are counted: after
    /// MaxWrong of them the host gets a new code, so the secret can't be found by trying.
    ///
    /// No game, Unity or Steam types: tools/unit/JoinCodeTest.cs runs it offline.
    public static class JoinCode
    {
        const string Digits = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
        const int Length = 12;
        const ulong Individual = 76561197960265728UL;   // a public individual account's Steam ID is this plus its account number
        const string TicketPrefix = "join-code:";
        public const uint MaxSecret = 1u << 20;
        public const int MaxWrong = 50;

        public static string Make(ulong steamId, uint secret)
        {
            if (!Joinable(steamId) || secret >= MaxSecret) throw new ArgumentException("join code: not a player's Steam ID, or a bad secret");
            ulong body = (ulong)((uint)(steamId - Individual) ^ Mix(secret)) << 20 | secret;
            ulong all = body << 8 | Check(body);
            var sb = new StringBuilder();
            for (int i = 0; i < Length; i++)
            {
                if (i > 0 && i % 4 == 0) sb.Append('-');
                sb.Append(Digits[(int)(all >> (5 * (Length - 1 - i)) & 31)]);
            }
            return sb.ToString();
        }

        /// The host and the secret of a typed code: any case, with or without dashes and spaces. False: no code, or a typo.
        public static bool TryRead(string text, out ulong steamId, out uint secret)
        {
            steamId = 0; secret = 0;
            ulong all = 0; int n = 0;
            foreach (char typed in text ?? "")
            {
                if (typed == '-' || char.IsWhiteSpace(typed)) continue;
                char c = char.ToUpperInvariant(typed);
                if (c == 'O') c = '0'; else if (c == 'I' || c == 'L') c = '1';
                int v = Digits.IndexOf(c);
                if (v < 0 || ++n > Length) return false;
                all = all << 5 | (uint)v;
            }
            if (n != Length) return false;
            ulong body = all >> 8;
            if (Check(body) != (uint)(all & 255)) return false;
            secret = (uint)(body & (MaxSecret - 1));
            steamId = Individual + ((uint)(body >> 20) ^ Mix(secret));
            return true;
        }

        /// Typed as a code rather than an address (for the message when it can't be read): an address has a dot or a colon.
        public static bool LooksLikeCode(string text) =>
            !string.IsNullOrWhiteSpace(text) && text.IndexOf('.') < 0 && text.IndexOf(':') < 0 && !text.Trim().Equals("localhost", StringComparison.OrdinalIgnoreCase);

        public static bool Joinable(ulong steamId) => steamId > Individual && steamId - Individual <= uint.MaxValue;

        public static uint NewSecret()
        {
            var b = new byte[4];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) rng.GetBytes(b);
            return BitConverter.ToUInt32(b, 0) & (MaxSecret - 1);
        }

        /// What a joiner's Hello carries in the password's place.
        public static string Ticket(uint secret) => TicketPrefix + secret.ToString("x5");
        public static bool IsTicket(string password) => password != null && password.StartsWith(TicketPrefix, StringComparison.Ordinal);

        static uint Mix(uint x)
        {
            x += 0x9E3779B9u; x = (x ^ x >> 16) * 0x85EBCA6Bu; x = (x ^ x >> 13) * 0xC2B2AE35u;
            return x ^ x >> 16;
        }
        static uint Check(ulong body) => Mix((uint)body ^ Mix((uint)(body >> 32) + 7u)) >> 24;
    }
}
