using System;
using System.Collections.Generic;
using TLDRevamp.Net;

/// Join codes offline: made and read back, typed sloppily, typed wrong, and what counts as a code rather than an address.
static class JoinCodeTest
{
    static int _pass, _fail;
    static void Check(string what, bool ok) { if (ok) _pass++; else { _fail++; Console.WriteLine("FAIL  " + what); } }
    const ulong First = 76561197960265729UL, Last = 76561197960265728UL + uint.MaxValue;

    static int Main()
    {
        var rnd = new Random(7);
        bool same = true, shape = true;
        for (int i = 0; i < 20000; i++)
        {
            ulong id = i == 0 ? First : i == 1 ? Last : First + (ulong)(rnd.NextDouble() * (uint.MaxValue - 2));
            uint secret = i == 2 ? 0 : i == 3 ? JoinCode.MaxSecret - 1 : (uint)rnd.Next((int)JoinCode.MaxSecret);
            string code = JoinCode.Make(id, secret);
            shape &= code.Length == 14 && code[4] == '-' && code[9] == '-' && code.IndexOfAny("ILOU".ToCharArray()) < 0;
            same &= JoinCode.TryRead(code, out ulong back, out uint s) && back == id && s == secret;
        }
        Check("20000 codes read back to their host and secret", same);
        Check("all are XXXX-XXXX-XXXX without I, L, O, U", shape);

        const ulong Id = 76561190000000001UL + 10000000000UL;   // a made-up account
        string c = JoinCode.Make(Id, 0x1A0B1);
        Check("lower case, spaces and no dashes", JoinCode.TryRead("  " + c.ToLowerInvariant().Replace("-", " ") + "\n", out ulong a, out _) && a == Id
            && JoinCode.TryRead(c.Replace("-", ""), out a, out _) && a == Id);
        string withDigits = null;
        for (uint s = 0; withDigits == null; s++) { var t = JoinCode.Make(Id, s); if (t.Contains("0") && t.Contains("1")) withDigits = t; }
        Check("O read as 0, I and L as 1", JoinCode.TryRead(withDigits.Replace('0', 'o').Replace('1', 'l'), out a, out _) && a == Id && JoinCode.TryRead(withDigits.Replace('0', 'O').Replace('1', 'I'), out a, out _) && a == Id);

        int typos = 0, caught = 0;
        const string digits = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
        for (uint s = 0; s < 40; s++)
        {
            string t = JoinCode.Make(Id, s * 7919);
            for (int i = 0; i < t.Length; i++)
                if (t[i] != '-') foreach (char d in digits) if (d != t[i]) { typos++; if (!JoinCode.TryRead(t.Substring(0, i) + d + t.Substring(i + 1), out _, out _)) caught++; }
        }
        Check("one wrong letter is caught in 99% of cases (" + caught + "/" + typos + ")", caught > typos * 0.99);
        foreach (var bad in new[] { null, "", "   ", "K7QF", c + "0", c.Substring(1), "K7QF-2M9X-4T*D", "127.0.0.1:27070", "UUUU-UUUU-UUUU" })
            Check("no code: " + (bad ?? "null"), !JoinCode.TryRead(bad, out ulong z, out _) && z == 0);

        Check("a new secret each time, in range", Fresh());
        Check("another session's code looks different", JoinCode.Make(Id, 1).Substring(0, 9) != JoinCode.Make(Id, 2).Substring(0, 9));
        Check("the ticket differs per secret and is one", JoinCode.Ticket(1) != JoinCode.Ticket(2) && JoinCode.IsTicket(JoinCode.Ticket(1)) && JoinCode.Ticket(JoinCode.MaxSecret - 1).Length < 40);
        Check("a password is no ticket", !JoinCode.IsTicket("") && !JoinCode.IsTicket(null) && !JoinCode.IsTicket("hunter2"));

        foreach (var addr in new[] { "198.51.100.7", "203.0.113.5:27070", "play.example.net", "localhost", "[::1]:27070", "", null }) Check("not taken for a code: " + addr, !JoinCode.LooksLikeCode(addr));
        foreach (var typed in new[] { c, "K7QF-2M9X", "abcd" }) Check("taken for a code: " + typed, JoinCode.LooksLikeCode(typed));
        Check("only a player's account can be joined", !JoinCode.Joinable(0) && !JoinCode.Joinable(First - 1) && JoinCode.Joinable(First) && JoinCode.Joinable(Last) && !JoinCode.Joinable(Last + 1));
        bool threw = false; try { JoinCode.Make(0, 1); } catch (ArgumentException) { threw = true; }
        Check("no code without an account", threw);

        Console.WriteLine($"JoinCodeTest: {_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    static bool Fresh()
    {
        var seen = new HashSet<uint>();
        for (int i = 0; i < 200; i++) { uint s = JoinCode.NewSecret(); if (s >= JoinCode.MaxSecret) return false; seen.Add(s); }
        return seen.Count > 190;
    }
}
