using System; using System.Collections.Generic; using TLDRevamp.Net;
static class P {
  static int fails = 0;
  static void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) fails++; }
  static Dictionary<string, string> A(params string[] kv) { var d = new Dictionary<string, string>(); for (int i = 0; i + 1 < kv.Length; i += 2) d[kv[i]] = kv[i + 1]; return d; }
  static string[] Jargon = { "protocol", "Steam end reason", "SHA", "hash", "commit", "Exception", "null", "{", "}", "DLL" };
  /// The example facts the doc's table is written with ("dotnet run -- --doc" prints it).
  static Dictionary<string, string> Example() => A("host", "0.69.6", "you", "0.69.5", "hostName", "client 1", "name", "client 2", "max", "16", "address", "203.0.113.5:27070", "mod", "(the landscape mod)", "command", "download_depot ...", "why", "Your Steam ID changed.");
  static string Doc() {
    var sb = new System.Text.StringBuilder();
    sb.Append("| Code | Title | What the player reads | What they can do | Host's chat |\n|---|---|---|---|---|\n");
    foreach (var code in JoinErrors.All) {
      var e = JoinErrors.Make(code, Example(), "(the host's own text)");
      sb.Append("| `" + code + "` | " + e.Title + " | " + e.What.Replace("|", "\\|") + " | " + e.Fix.Replace("|", "\\|") + " | " + (e.HostLine.Length > 0 ? e.HostLine : "-") + " |\n");
    }
    return sb.ToString();
  }
  static int Main(string[] args) {
    if (args.Length > 0 && args[0] == "--doc") { Console.Write(Doc()); return 0; }
    if (args.Length > 0 && args[0] == "--codes") { Console.Write("[\"" + string.Join("\",\"", JoinErrors.All) + "\"]"); return 0; }   // tools/joinerrors.py
    // every code: a title, what happened, a full stop, its own code; no jargon in the main text; titles short
    foreach (var code in JoinErrors.All) {
      var e = JoinErrors.Make(code, A("host", "0.69.6", "you", "0.69.5", "hostName", "client 1", "name", "client 2", "max", "16", "address", "203.0.113.5:27070", "mod", "Some Landscape", "command", "download_depot 1 2 3", "details", "Steam end reason 5003: x"));
      Check(code + ": has a title", e.Title.Length > 0 && e.Title.Length <= 32);
      Check(code + ": says what happened", e.What.Length > 0 && e.What.EndsWith(".") || e.What.EndsWith("\""));
      Check(code + ": code kept", e.Code == code);
      Check(code + ": the one-line text ends in the code", e.Text.EndsWith("(" + code + ")"));
      bool clean = true; foreach (var j in Jargon) if ((e.Title + " " + e.What + " " + e.Fix).IndexOf(j, StringComparison.OrdinalIgnoreCase) >= 0) clean = false;
      Check(code + ": no jargon in title/what/fix", clean);
      Check(code + ": a fix, except the generic refusal", code == JoinErrors.Refused || e.Fix.Length > 0);
      Check(code + ": short main text (<= 330 chars)", (e.What + " " + e.Fix).Length <= 330);
    }
    Check("codes are unique", new HashSet<string>(JoinErrors.All).Count == JoinErrors.All.Length);

    // versions: filled in, and the advice depends on who is older
    var older = JoinErrors.Make(JoinErrors.Version, A("host", "0.69.6", "you", "0.69.5-dev.abc1234"));
    Check("version: names both", older.What.Contains("0.69.6") && older.What.Contains("0.69.5-dev.abc1234"));
    Check("version, joiner older: update to the host's", older.Fix.StartsWith("Update TLD Revamp to 0.69.6") && older.Remedy == JoinErrors.Remedy.UpdateRevamp);
    var newer = JoinErrors.Make(JoinErrors.Version, A("host", "0.69.4", "you", "0.69.5"));
    Check("version, joiner newer: ask the host", newer.Fix.StartsWith("Ask the host to update TLD Revamp to 0.69.5") && newer.Remedy == JoinErrors.Remedy.None);
    Check("version: host line names both", older.HostLine.Contains("0.69.5-dev.abc1234") && older.HostLine.Contains("0.69.6"));
    Check("compare: 0.69.10 > 0.69.9", JoinErrors.CompareVersions("0.69.10", "0.69.9") == 1);
    Check("compare: dev label counts as its release", JoinErrors.CompareVersions("0.69.5-dev.x", "0.69.5") == 0);
    Check("compare: unreadable is 0", JoinErrors.CompareVersions("abc", "0.69.5") == 0);

    // the host's Hello check, through the catalog
    Check("hello: other release -> MP-VERSION", JoinErrors.FromHello(false, 64, "0.69.5", 65, "0.69.6").Code == JoinErrors.Version);
    var pb = JoinErrors.FromHello(false, 64, "0.69.6-dev.abc", 65, "0.69.6");
    Check("hello: same release, other protocol -> MP-BUILD with protocols in Details only", pb.Code == JoinErrors.Build && pb.Details.Contains("65") && !pb.What.Contains("65"));
    Check("hello: unreadable -> MP-REQUEST", JoinErrors.FromHello(true, 0, null, 65, "0.69.6").Code == JoinErrors.Request);
    Check("hello: same -> null", JoinErrors.FromHello(false, 65, "0.69.6", 65, "0.69.6") == null);
    var unk = JoinErrors.FromHello(false, 65, "0.69.6-dev.abc", 65, "0.69.6", sourceIdentity: false);
    Check("hello (unknown build): same release, other label -> MP-BUILD", unk != null && unk.Code == JoinErrors.Build);
    Check("hello: Details keep the old wording", JoinErrors.FromHello(false, 64, "0.69.5", 65, "0.69.6").Details.Contains("Both need the same version"));

    // Steam's end reasons
    Check("5005 not logged in -> MP-STEAM-OFFLINE", JoinErrors.FromSteamEnd(5005, "Cert failure: We're not logged into Steam", true, true, "1.2.3.4:27070", null, false).Code == JoinErrors.SteamOffline);
    Check("3001 offline mode -> MP-STEAM-OFFLINE", JoinErrors.FromSteamEnd(3001, "", true, false, null, "client 1", false).Code == JoinErrors.SteamOffline);
    var ip = JoinErrors.FromSteamEnd(5003, "Timed out attempting to connect", true, true, "203.0.113.5:27111", null, false);
    Check("IP timeout -> MP-NO-ANSWER naming the address and its port", ip.Code == JoinErrors.UnreachedAddress && ip.What.Contains("203.0.113.5:27111") && ip.Fix.Contains("UDP port 27111"));
    Check("IP timeout: Steam's reason only in Details", ip.Details.Contains("5003") && !ip.What.Contains("5003"));
    var fr = JoinErrors.FromSteamEnd(4001, "", true, false, null, "client 1", false);
    Check("friend unreached -> MP-UNREACHED naming the host", fr.Code == JoinErrors.Unreached && fr.What.Contains("client 1"));
    Check("NAT/firewall -> MP-BLOCKED", JoinErrors.FromSteamEnd(5009, "", true, false, null, null, false).Code == JoinErrors.Blocked);
    Check("ICE -> MP-BLOCKED", JoinErrors.FromSteamEnd(3006, "", true, false, null, null, false).Code == JoinErrors.Blocked);
    Check("host closed while joining -> MP-HOST-LEFT", JoinErrors.FromSteamEnd(1000, "closed", false, false, null, "client 1", false).Code == JoinErrors.HostLeft);
    Check("dropped while loading -> MP-LOST", JoinErrors.FromSteamEnd(4001, "", false, false, null, null, false).Code == JoinErrors.Lost);
    Check("dropped in the game -> MP-LOST-GAME", JoinErrors.FromSteamEnd(1000, "closed", false, false, null, null, true).Code == JoinErrors.LostInGame);
    Check("text says not logged in, no code -> offline", JoinErrors.FromSteamEnd(0, "We're not logged into Steam", true, false, null, null, false).Code == JoinErrors.SteamOffline);

    // an older host's texts (Reject without the appended part)
    Check("legacy: no password", JoinErrors.FromLegacy("This game has a password.", 1).Code == JoinErrors.PasswordNeeded);
    Check("legacy: wrong password", JoinErrors.FromLegacy("Wrong password.", 1).Code == JoinErrors.PasswordWrong);
    var full = JoinErrors.FromLegacy("The game is full (16 players).", 3);
    Check("legacy: full, with the number", full.Code == JoinErrors.Full && full.What.Contains("16 players"));
    Check("legacy: banned", JoinErrors.FromLegacy("You are banned from this server.", 2).Code == JoinErrors.Banned);
    Check("legacy: kicked, plain", JoinErrors.FromLegacy("You were kicked from this game.", 2).What == "The host removed you from this game.");
    Check("legacy: kicked with the admin's words", JoinErrors.FromLegacy("Go away", 2).What.Contains("\"Go away\""));
    var lv = JoinErrors.FromLegacy("The host plays TLD Revamp 0.69.5, you 0.69.6. Both need the same version.", 0);
    Check("legacy: version, both read back", lv.Code == JoinErrors.Version && lv.Arg("host") == "0.69.5" && lv.Arg("you") == "0.69.6" && lv.Fix.StartsWith("Ask the host"));
    Check("legacy: build check", JoinErrors.FromLegacy("The host plays TLD Revamp 0.69.5 at commit abc (DLL x), yours commit def (DLL y). Both need the same clean commit; for local changes, copy the same DLL to both.", 0).Code == JoinErrors.Build);
    Check("legacy: mods", JoinErrors.FromLegacy("Your mods differ from the host's: install X 1.0.", 0).Code == JoinErrors.Mods);
    Check("legacy: loader mods", JoinErrors.FromLegacy("Your TLD Loader mods (BepInEx/TLDLoaderMods) differ from the host's: install X. Both need the same ones.", 0).Code == JoinErrors.LoaderMods);
    Check("legacy: game version", JoinErrors.FromLegacy("You and the host have different versions of The Long Drive (the host a, you b), so ...", 0).Code == JoinErrors.GameVersion);
    Check("legacy: game files", JoinErrors.FromLegacy("Your game files differ from the host's (...)", 0).Code == JoinErrors.GameFiles);
    Check("legacy: world mods", JoinErrors.FromLegacy("Mods that change how the world is generated differ between you and the host (x).", 0).Code == JoinErrors.WorldMods);
    Check("legacy: already in", JoinErrors.FromLegacy("Your Steam account is already in this game.", 0).Code == JoinErrors.AlreadyIn);
    Check("legacy: identity", JoinErrors.FromLegacy("Your Steam ID doesn't match your connection.", 0).Code == JoinErrors.Identity);
    var odd = JoinErrors.FromLegacy("Something new", 0);
    Check("legacy: unknown text kept as the message", odd.Code == JoinErrors.Refused && odd.What == "Something new.");
    Check("legacy: the host's words in Details", lv.Details.Contains("The host said: The host plays"));

    // the wire: the appended part round-trips; an older host's Reject (nothing appended) reads as null
    var w = new NetWriter(); var src = JoinErrors.Make(JoinErrors.Version, A("host", "0.69.6", "you", "0.69.5"));
    w.U8(3); w.Str(src.Text); w.U8(0); JoinErrors.Write(w, src);
    var r = new NetReader(); r.Buf = w.Buf; r.Pos = 0; r.End = w.Len;
    r.U8(); string reason = r.Str(); r.U8();
    var back = JoinErrors.Read(r, reason);
    Check("wire: code and facts come back", back != null && back.Code == JoinErrors.Version && back.Arg("host") == "0.69.6" && back.Fix == src.Fix);
    var w2 = new NetWriter(); w2.U8(3); w2.Str("Wrong password."); w2.U8(1);
    var r2 = new NetReader(); r2.Buf = w2.Buf; r2.Pos = 0; r2.End = w2.Len; r2.U8(); r2.Str(); r2.U8();
    Check("wire: an older host appends nothing -> null", JoinErrors.Read(r2, "Wrong password.") == null);
    var w3 = new NetWriter(); w3.Str("MP-FROM-THE-FUTURE"); w3.VarU32(0);
    var r3 = new NetReader(); r3.Buf = w3.Buf; r3.Pos = 0; r3.End = w3.Len;
    var fut = JoinErrors.Read(r3, "A newer reason.");
    Check("wire: a newer host's code: its text shown, its code kept", fut != null && fut.Code == "MP-FROM-THE-FUTURE" && fut.What == "A newer reason.");
    var w4 = new NetWriter(); w4.Str("MP-FULL"); w4.VarU32(1000);
    var r4 = new NetReader(); r4.Buf = w4.Buf; r4.Pos = 0; r4.End = w4.Len;
    Check("wire: too many facts -> null", JoinErrors.Read(r4, "x") == null);
    var w5 = new NetWriter(); w5.Str("MP-KICKED"); w5.VarU32(1); w5.Str("reason"); w5.Str("bad\u0007bell");
    var r5 = new NetReader(); r5.Buf = w5.Buf; r5.Pos = 0; r5.End = w5.Len;
    Check("wire: control characters cleaned", JoinErrors.Read(r5, "x").What.Contains("bad bell"));
    var w6 = new NetWriter(); w6.Str("MP-KICKED"); w6.VarU32(2); w6.Str("reason");
    var r6 = new NetReader(); r6.Buf = w6.Buf; r6.Pos = 0; r6.End = w6.Len;
    Check("wire: cut short -> null", JoinErrors.Read(r6, "x") == null);
    var big = JoinErrors.Make(JoinErrors.Mods, A("details", new string('m', 5000)));
    var w7 = new NetWriter(); JoinErrors.Write(w7, big);
    var r7 = new NetReader(); r7.Buf = w7.Buf; r7.Pos = 0; r7.End = w7.Len;
    Check("wire: long details clipped", JoinErrors.Read(r7, "").Details.Length == JoinErrors.MaxArgText);

    // the mod download prompt's header (mod sync)
    var mh = JoinErrors.ModsHeader("client 1", 3);
    Check("mods header: host and count", mh.Code == JoinErrors.Mods && mh.What.StartsWith("client 1 plays with 3 mods you don't have"));
    Check("mods header: one mod", JoinErrors.ModsHeader("client 1", 1).What.Contains("1 mod you don't"));
    Check("mods header: no count, the general text", JoinErrors.ModsHeader("client 1", 0).What.Contains("yours differ"));
    // misc
    Check("port of an address", JoinErrors.PortOf("1.2.3.4:27111") == "27111" && JoinErrors.PortOf("1.2.3.4") == "" && JoinErrors.PortOf("[::1]:5") == "5");
    Check("a kick's own words", JoinErrors.Make(JoinErrors.Kicked, A("reason", "spawning cars")).What.Contains("spawning cars"));
    Check("bad address quoted", JoinErrors.Make(JoinErrors.BadAddress, A("address", "myserver.com")).What.Contains("\"myserver.com\""));
    // the doc's table is this catalog's (regenerate: dotnet run --project tools/unit/JoinErrorsTest.csproj -- --doc)
    string docPath = System.IO.Path.Combine("docs", "JOIN-ERRORS.md");
    string doc = System.IO.File.Exists(docPath) ? System.IO.File.ReadAllText(docPath).Replace("\r\n", "\n") : "";
    Check("docs/JOIN-ERRORS.md carries the catalog's table as the code makes it", doc.Contains(Doc()));
    Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
    return fails == 0 ? 0 : 1;
  }
}
