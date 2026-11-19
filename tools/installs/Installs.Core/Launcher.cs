using System.Diagnostics;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace TLDInstalls;

/// <summary>Starting, watching and stopping a copy's game. Steam must be running (the game signs in through it).
/// Linux: through Proton in the copy's own prefix, the way Steam starts it (Steam Linux Runtime entry point → proton
/// waitforexitandrun), as tools/game.py does for the tests. Windows: the copy's TheLongDrive.exe itself (steam_appid.txt
/// next to it), with data in UserData or, for clean copies, profile/Documents/TheLongDrive.</summary>
public static class Launcher
{
    public static bool IsRunning(CopyInfo c) => GamePids(c).Count > 0;

    static List<int> GamePids(CopyInfo c)
    {
        if (Env.Windows) return PidsAt(c.Exe);
        if (c.Compat == null) return new();
        return Procs.All().Where(p => p.IsGame && p.InPrefix(c.Compat)).Select(p => p.Pid).ToList();
    }

    /// <summary>Windows: the games running from this exe.</summary>
    internal static List<int> PidsAt(string exe) => WindowsGames().Where(g => SamePath(g.Path, exe)).Select(g => g.Pid).ToList();

    static bool SamePath(string? a, string b) => a != null && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>Windows: every running TheLongDrive.exe and its path.</summary>
    static List<(int Pid, string? Path)> WindowsGames()
    {
        var l = new List<(int, string?)>();
        foreach (var p in Process.GetProcessesByName("TheLongDrive"))
        {
            string? path = null;
            try { path = p.MainModule?.FileName; } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            l.Add((p.Id, path));
        }
        return l;
    }

    /// <summary>Any game of The Long Drive running on this machine (a copy's or Steam's own).</summary>
    public static bool AnyGame() => Env.Windows ? WindowsGames().Count > 0 : Procs.All().Any(p => p.IsGame);

    /// <summary>Linux: a test run holds the machines (tools/mplib.py's lock): a second game would spoil it.</summary>
    public static string? TestRunHolding()
    {
        if (Env.Windows) return null;
        var lockFile = Path.Combine(Env.CacheDir, "machines.lock");
        if (!File.Exists(lockFile)) return null;
        try
        {
            // .NET takes an flock for FileShare.None on Linux: it fails while the test tools hold theirs
            using var f = new FileStream(lockFile, FileMode.Open, FileAccess.Read, FileShare.None);
            return null;
        }
        catch (IOException)
        {
            try { return File.ReadAllText(lockFile).Trim() is { Length: > 0 } t ? t : "a test run"; } catch (IOException) { return "a test run"; }
        }
    }

    /// <summary>Automated test launches must go through tools/game.py, which owns the dedicated copy,
    /// the dedicated prefix, the explicit bridge port and the launch-time compositor rules.  A direct
    /// Copies launch would bypass all of that, so it is refused.</summary>
    public static void RefuseAutomatedTestLaunch(IEnumerable<string>? args, LaunchOptions? options = null)
    {
        var keys = new[] { "TLD_TEST_COMPAT", "TLD_REMOTE_TEST_COMPAT", "TLD_BRIDGE_PORT", "TLD_REMOTE_BRIDGE_PORT" };
        options ??= LaunchOptions.None;
        args = (args ?? []).Concat(options.Wrapper).Concat(options.Args);
        if (keys.Any(k => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(k)))
            || options.Variables.Any(kv => keys.Contains(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
            || (args ?? []).Any(a => a.StartsWith("-tldbridge", StringComparison.OrdinalIgnoreCase)))
            throw new UserError("Automated tests must use tools/game.py with a dedicated game, prefix and explicit bridge port; direct Copies launch is disabled for tests.");
    }

    /// <summary>Start the copy's game with its launch options (or <paramref name="options"/> instead, for this launch only), then
    /// <paramref name="args"/>. Windows: returns once the game is up; <paramref name="onExit"/> runs when it closes. On Windows
    /// it goes through Steam when Steam is set up for it (<see cref="SteamLaunch"/>), so Steam's overlay works in the game;
    /// <paramref name="direct"/> starts it here regardless.</summary>
    public static Process? Launch(Store store, CopyInfo c, Action<string> log, bool force = false, IEnumerable<string>? args = null, Action? onExit = null, string? options = null, bool direct = false)
    {
        var opts = LaunchOptions.Parse(options ?? c.LaunchOptions);
        RefuseAutomatedTestLaunch(args, opts);
        opts.CheckWrapper();
        var running = IsRunning(c);
        RefuseRunning(c, running, force);
        if (!Steam.ClientRunning()) throw new UserError("Steam isn't running: start Steam first (the game signs in through it)");
        if (!force && TestRunHolding() is { } who) throw new UserError($"a test run is using this machine ({who}): wait for it, or launch with --force");
        var g = Steam.FindGame() ?? throw new UserError("couldn't find Steam's copy of the game (for Proton and the runtime)");
        if (c.Kind == Kind.Source && c.UpdateBeforeLaunch && !running)
            c = new Builder(store, log).Build(c.Name, force: false).GetAwaiter().GetResult();
        Builder.EnsureTelemetry(c, log);   // copies made before telemetry was on by default
        Process? p;
        if (Env.Windows) p = !direct && ThroughSteam(running, log) ? LaunchThroughSteam(store, c, log, args, onExit, opts, options) : LaunchWindows(store, c, log, args, onExit, force, opts);
        else { LaunchLinux(g, c, args, opts); p = null; }
        c.LastLaunched = DateTime.UtcNow;
        c.Save();
        log($"Started '{c.Name}' ({Builder.Describe(c)})" + (opts.IsEmpty ? "" : $"; launch options: {opts.Describe()}"));
        if (SecondAccount.Supported(c) && SecondAccount.IsRunning(c) && SecondAccount.Behind(c) is { } behind)
            log($"  warning: the second account's game is behind this copy ({behind}): stop it and launch it again on the 2nd account");
        return p;
    }

    /// <summary>Windows: should this launch go through Steam? Only when Steam's launch option starts TLD Copies, and Steam
    /// isn't already running The Long Drive (it starts a game once; a second copy then starts here, without the overlay).</summary>
    internal static bool ThroughSteam(bool alreadyRunning, Action<string> log, string? option = null, bool readOption = true)
    {
        if (alreadyRunning || !SteamLaunch.Ready(out _, option, readOption)) return false;
        if (SteamLaunch.RunningAppId() == Steam.AppId)
        {
            log("  Steam is already running The Long Drive: this copy starts directly, without Steam's overlay");
            return false;
        }
        return true;
    }

    /// <summary>Windows: leave the request, ask Steam to start the game (Steam starts TLD Copies, which starts this copy:
    /// <see cref="SteamLaunch.RunFromSteam"/>), then wait for the copy's game. When Steam doesn't take the request in time,
    /// the copy starts directly instead.</summary>
    static Process LaunchThroughSteam(Store store, CopyInfo c, Action<string> log, IEnumerable<string>? args, Action? onExit, LaunchOptions opts, string? options)
    {
        var t0 = DateTime.UtcNow;
        SteamLaunch.Write(new(store.Root, c.Name, (args ?? []).ToList(), options, t0));
        log("  through Steam, so its overlay (Shift+Tab) works in the game");
        using (Process.Start(new ProcessStartInfo($"steam://rungameid/{Steam.AppId}") { UseShellExecute = true })) { }
        while (DateTime.UtcNow - t0 < SteamLaunch.WaitForGame)
        {
            Thread.Sleep(500);
            foreach (var pid in PidsAt(c.Exe))
            {
                Process p;
                try { p = Process.GetProcessById(pid); } catch (ArgumentException) { continue; }
                int exited = 0;
                void Once() { if (Interlocked.Exchange(ref exited, 1) == 0) onExit?.Invoke(); }
                p.EnableRaisingEvents = true;
                p.Exited += (_, _) => Once();
                if (p.HasExited) Once();
                return p;
            }
            if (!File.Exists(SteamLaunch.RequestFile) && SteamLaunch.LogSince(t0) is { } last && last.StartsWith("failed: "))
                throw new UserError("Steam started TLD Copies, but the copy didn't start: " + last["failed: ".Length..]);
        }
        if (SteamLaunch.Withdraw())
        {
            log($"  Steam didn't start the game within {(int)SteamLaunch.WaitForGame.TotalSeconds} s: starting it directly (no Steam overlay)");
            return LaunchWindows(store, c, log, args, onExit, false, opts);
        }
        throw new UserError($"Steam took the launch but the game didn't appear in {(int)SteamLaunch.WaitForGame.TotalSeconds} s" +
                            (SteamLaunch.LogSince(t0) is { } l ? ": " + l : $" (see {SteamLaunch.LogFile})"));
    }

    /// <summary>Windows, in TLD Copies started by Steam: start the requested copy here (Steam's overlay comes with it).</summary>
    internal static Process LaunchFromSteam(Store store, CopyInfo c, Action<string> log, IEnumerable<string>? args, string? options)
    {
        var opts = LaunchOptions.Parse(options ?? c.LaunchOptions);
        RefuseAutomatedTestLaunch(args, opts);
        opts.CheckWrapper();
        var p = LaunchWindows(store, c, log, args, null, false, opts);
        log($"Started '{c.Name}' ({Builder.Describe(c)})" + (opts.IsEmpty ? "" : $"; launch options: {opts.Describe()}"));
        return p;
    }

    static void LaunchLinux(SteamGame g, CopyInfo c, IEnumerable<string>? args, LaunchOptions opts)
    {
        using var p = Process.Start(LinuxStartInfo(g, c, args, opts))!;
        p.WaitForExit();
    }

    internal static ProcessStartInfo LinuxStartInfo(SteamGame g, CopyInfo c, IEnumerable<string>? args, LaunchOptions opts)
    {
        var compat = c.Compat ?? throw new UserError($"'{c.Name}' has no Proton prefix in its copy.json");
        Directory.CreateDirectory(compat);
        string steam = g.SteamRoot, proton = Steam.Proton(g), slr = Steam.Runtime(g), gdir = c.GameDir;
        if (!File.Exists(Path.Combine(proton, "proton"))) throw new UserError($"no Proton at {proton} (set TLD_PROTON)");
        var env = new Dictionary<string, string?>
        {
            ["STEAM_COMPAT_DATA_PATH"] = compat, ["STEAM_COMPAT_CLIENT_INSTALL_PATH"] = steam, ["STEAM_COMPAT_INSTALL_PATH"] = gdir,
            ["STEAM_COMPAT_APP_ID"] = Steam.AppId, ["SteamAppId"] = Steam.AppId, ["SteamGameId"] = Steam.AppId,
            ["STEAM_COMPAT_LIBRARY_PATHS"] = Path.Combine(steam, "steamapps"), ["STEAM_COMPAT_TOOL_PATHS"] = proton + ":" + slr,
            ["STEAM_COMPAT_MOUNTS"] = $"{Path.Combine(steam, "steamapps", "common", "Steamworks Shared")}:{proton}:{slr}",
            ["STEAM_COMPAT_FLAGS"] = "search-cwd", ["STEAM_COMPAT_PROTON"] = "1", ["STEAM_COMPAT_SHADER_PATH"] = Path.Combine(steam, "steamapps", "shadercache", Steam.AppId),
            ["SteamClientLaunch"] = "1", ["SteamEnv"] = "1", ["SteamOverlayGameId"] = Steam.AppId,
            ["TLD_COPY_LOG"] = Path.Combine(compat, "launch.log"),
        };
        if (c.HasRevamp) env["WINEDLLOVERRIDES"] = "winhttp=n,b";   // BepInEx's doorstop
        // started from a shell without the desktop session (ssh): its display and bus, from the running Steam client
        if (Environment.GetEnvironmentVariable("DISPLAY") == null && Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") == null)
            foreach (var kv in SessionFromSteam()) env[kv.Key] = kv.Value;
        opts.ApplyEnv(env, keepDoorstop: c.HasRevamp);
        // setsid: the game outlives this program; its output goes to the prefix's launch.log. A wrapper goes around the
        // whole chain, as Steam's %command% does (gamemoderun/mangohud then exec the runtime)
        var psi = new ProcessStartInfo("setsid") { WorkingDirectory = gdir, UseShellExecute = false };
        foreach (var a in new[] { "-f", "sh", "-c", "exec \"$@\" >\"$TLD_COPY_LOG\" 2>&1 </dev/null", "sh" }.Concat(opts.Wrapper)
                     .Concat([Path.Combine(slr, "_v2-entry-point"), "--verb=waitforexitandrun", "--", Path.Combine(proton, "proton"), "waitforexitandrun", c.Exe]))
            psi.ArgumentList.Add(a);
        foreach (var a in opts.Args.Concat(args ?? [])) psi.ArgumentList.Add(a);
        foreach (var kv in env) psi.Environment[kv.Key] = kv.Value;
        return psi;
    }

    static Dictionary<string, string> SessionFromSteam()
    {
        var d = new Dictionary<string, string>();
        var steam = Procs.All().FirstOrDefault(p => p.Comm == "steam");
        if (steam == null) return d;
        try
        {
            foreach (var kv in File.ReadAllText($"/proc/{steam.Pid}/environ").Split('\0'))
                foreach (var k in new[] { "DISPLAY", "WAYLAND_DISPLAY", "XDG_RUNTIME_DIR", "XAUTHORITY", "DBUS_SESSION_BUS_ADDRESS", "XDG_SESSION_TYPE", "XDG_CURRENT_DESKTOP" })
                    if (kv.StartsWith(k + "=")) d[k] = kv[(k.Length + 1)..];
        }
        catch (IOException) { }
        return d;
    }

    internal static void RefuseRunning(CopyInfo c, bool running, bool force)
    {
        if (running && !force) throw new UserError($"'{c.Name}' is already running (use --force to start it again)");
    }

    internal static ProcessStartInfo WindowsStartInfo(CopyInfo c, IEnumerable<string?> runningPaths, IEnumerable<string>? args = null, bool force = false, LaunchOptions? opts = null)
    {
        RefuseRunning(c, runningPaths.Any(path => SamePath(path, c.Exe)), force);
        opts ??= LaunchOptions.None;
        if (opts.Wrapper.Count > 0) throw new UserError($"launch options: a wrapper around {LaunchOptions.Command} ({opts.Wrapper[0]}) works on Linux only; on Windows use game arguments and variables");
        var psi = new ProcessStartInfo(c.Exe) { WorkingDirectory = c.GameDir, UseShellExecute = false };
        foreach (var a in opts.Args.Concat(args ?? [])) psi.ArgumentList.Add(a);
        opts.ApplyEnv(psi.Environment, keepDoorstop: false);   // Windows loads BepInEx's winhttp.dll by itself
        psi.Environment["SteamAppId"] = Steam.AppId;
        psi.Environment["SteamGameId"] = Steam.AppId;
        if (c.Kind == Kind.Clean)
        {
            var profile = Path.GetFullPath(c.Profile);
            Directory.CreateDirectory(Path.Combine(profile, "Documents"));
            // Unity Mono resolves Personal from this process's profile; the real Documents folder stays its own.
            var root = Path.GetPathRoot(profile)!;
            psi.Environment["USERPROFILE"] = profile;
            psi.Environment["HOMEDRIVE"] = root.TrimEnd(Path.DirectorySeparatorChar);
            psi.Environment["HOMEPATH"] = profile[(root.Length - 1)..];
        }
        return psi;
    }

    static Process LaunchWindows(Store store, CopyInfo c, Action<string> log, IEnumerable<string>? args, Action? onExit, bool force, LaunchOptions opts)
    {
        // Serialize starting across windows/CLIs, before the process is visible in the process list.
        using var launchLock = WindowsLaunchLock(c);
        var psi = WindowsStartInfo(c, WindowsGames().Select(g => g.Path), args, force, opts);
        if (!AnyGame()) Saves.ForThisMachine(store).Recover(log);
        Builder.PrepareWindows(c, log).GetAwaiter().GetResult();
        File.WriteAllText(Path.Combine(c.GameDir, "steam_appid.txt"), Steam.AppId);
        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        p.Exited += (_, _) => onExit?.Invoke();
        try { p.Start(); }
        catch { p.Dispose(); throw; }
        return p;
    }

    internal static FileStream WindowsLaunchLock(CopyInfo c)
    {
        try { return new FileStream(Path.Combine(c.Dir, ".launch.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { throw new UserError($"'{c.Name}' is already being started"); }
    }

    /// <summary>Close the copy's game at once (the game doesn't save).</summary>
    public static int Stop(Store store, CopyInfo c, Action<string> log)
    {
        int n;
        if (Env.Windows)
        {
            n = 0;
            foreach (var pid in GamePids(c))
                try { Process.GetProcessById(pid).Kill(true); n++; } catch (ArgumentException) { }
            for (int i = 0; i < 30 && IsRunning(c); i++) Thread.Sleep(500);
            if (!AnyGame()) Saves.ForThisMachine(store).Recover(log);
        }
        else n = c.Compat != null ? Procs.KillPrefix(c.Compat) : 0;
        log(n > 0 ? $"Stopped '{c.Name}'" : $"'{c.Name}' wasn't running");
        return n;
    }

    // ---- what a started game reports

    public sealed record CheckResult(bool Started, string? Loaded, string? GameBuild, bool? LogBridge, bool BridgeAnswers, string Note);

    public static string PlayerLog(CopyInfo c) => Env.Windows
        ? Path.Combine(c.Kind == Kind.Clean ? c.Profile : Env.Home, "AppData", "LocalLow", "Genesz", "TheLongDrive", "Player.log")
        : Path.Combine(c.Compat ?? "", "pfx", "drive_c", "users", "steamuser", "AppData", "LocalLow", "Genesz", "TheLongDrive", "Player.log");

    /// <summary>Start the copy, wait for the main menu (the game's log, and RevaMP's "loaded" line in a modded copy), read the
    /// build it reports and whether the debug bridge answers, then close it.</summary>
    public static CheckResult Check(Store store, CopyInfo c, Action<string> log, int timeout = 300, bool force = false)
    {
        var t0 = DateTime.UtcNow;
        Launch(store, c, log, force, direct: true);
        try
        {
            string? loaded = null, build = null; bool? bridgeLine = null;
            bool menu = false;
            DateTime? up = null;
            while ((DateTime.UtcNow - t0).TotalSeconds < timeout)
            {
                Thread.Sleep(2000);
                if (!IsRunning(c) && (DateTime.UtcNow - t0).TotalSeconds > 60)
                    return new(false, loaded, build, bridgeLine, false, "the game isn't running (it closed or never started: see " + (c.Compat != null ? Path.Combine(c.Compat, "launch.log") : PlayerLog(c)) + ")");
                menu = menu || Fresh(PlayerLog(c), t0) is { } pl && pl.Contains("menuhandler START");   // the game's main menu
                if (c.HasRevamp && Fresh(c.LogFile, t0) is { } bl)
                {
                    // since the dev split (730d713) the developer tools plugin says "Bridge on …" / "bridge off" on a line of
                    // its own, after the plugin's "loaded" line; before, it ended that line
                    var m = Regex.Match(bl, @"TLD Revamp (\S+) loaded\..*?game build (\w+)\.");
                    if (m.Success) (loaded, build) = (m.Groups[1].Value, m.Groups[2].Value);
                    var b = Regex.Match(bl, @"\b[Bb]ridge (on|off)\b");
                    if (b.Success) bridgeLine = b.Groups[1].Value == "on";
                }
                bool ready = menu && (!c.HasRevamp || loaded != null);
                if (ready && up == null) { up = DateTime.UtcNow; log("  up after " + (int)(up.Value - t0).TotalSeconds + " s"); }
                if (up != null && (DateTime.UtcNow - up.Value).TotalSeconds >= 15)   // still in the menu a while later
                {
                    if (!IsRunning(c)) return new(false, loaded, build, bridgeLine, false, "it closed shortly after starting");
                    return new(true, loaded, build, bridgeLine, BridgeAnswers(Builder.BridgePort(c.GameDir)), "running");
                }
            }
            return new(false, loaded, build, bridgeLine, false, $"not up after {timeout} s");
        }
        finally { Stop(store, c, log); }
    }

    static string? Fresh(string file, DateTime since)
    {
        try
        {
            if (!File.Exists(file) || File.GetLastWriteTimeUtc(file) < since.AddSeconds(-2)) return null;
            using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return new StreamReader(f).ReadToEnd();
        }
        catch (IOException) { return null; }
    }

    /// <summary>Does a debug bridge answer on 127.0.0.1:27050 (RevaMP's test bridge, only in a test copy)?</summary>
    /// <summary>The copy's own bridge port answers (its config's [Debug] BridgePort: another program may hold 27050, as a
    /// test machine's second Steam does).</summary>
    public static bool BridgeAnswers(int port = 27050)
    {
        try
        {
            using var tcp = new TcpClient();
            if (!tcp.ConnectAsync("127.0.0.1", port).Wait(2000)) return false;
            using var s = tcp.GetStream();
            s.ReadTimeout = 5000;
            var w = new StreamWriter(s) { NewLine = "\n" }; w.WriteLine("ping"); w.Flush();
            return new StreamReader(s).ReadLine() is { Length: > 0 };
        }
        catch (Exception e) when (e is SocketException or IOException or AggregateException) { return false; }
    }
}
