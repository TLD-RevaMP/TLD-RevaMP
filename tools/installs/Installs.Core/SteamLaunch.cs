using System.Diagnostics;
using System.Text.Json;

namespace TLDInstalls;

/// <summary>Windows: starting a copy through Steam, so Steam's overlay (Shift+Tab) works in it. Steam only puts its overlay
/// into a game it starts itself, and the overlay carries into processes that game starts. So The Long Drive's launch option
/// in Steam is set once to <c>"…\TLDCopies.exe" --steam %command%</c>; a launch then leaves a request (<see cref="Request"/>)
/// and asks Steam to start the game, Steam starts TLD Copies with the request's copy, and TLD Copies starts that copy and
/// stays until it closes (Steam counts it as The Long Drive running: status, playtime, overlay). Pressing Play in Steam with
/// no request starts Steam's own game as before.</summary>
public static class SteamLaunch
{
    /// <summary>The argument Steam's launch option gives TLDCopies.exe (then %command%: Steam's own game and its arguments).</summary>
    public const string Arg = "--steam";

    /// <summary>A request older than this is stale (Steam never started, or started much later): ignored and removed.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(2);

    /// <summary>How long a launch waits for the copy's game to appear after asking Steam.</summary>
    public static TimeSpan WaitForGame = TimeSpan.FromSeconds(90);

    public sealed record Request(string Root, string Copy, List<string> Args, string? Options, DateTime At);

    /// <summary>Where the request and the log live (the cache folder); tests set their own.</summary>
    public static string? Folder;
    static string Dir => Folder ?? Env.CacheDir;
    public static string RequestFile => Path.Combine(Dir, "steam-launch.json");
    /// <summary>What the Steam side did with the last request (read by the waiting launch when no game appears).</summary>
    public static string LogFile => Path.Combine(Dir, "steam-launch.log");

    /// <summary>The launch option line for The Long Drive in Steam: the TLDCopies.exe at <paramref name="exe"/>.</summary>
    public static string OptionLine(string exe) => $"\"{exe}\" {Arg} %command%";

    /// <summary>TLDCopies.exe next to this program (the window or tld-installs), or null when it isn't there.</summary>
    public static string? WindowExe(string? baseDir = null)
    {
        var f = Path.Combine(baseDir ?? AppContext.BaseDirectory, "TLDCopies.exe");
        return File.Exists(f) ? f : null;
    }

    // ---- what Steam has

    /// <summary>The signed-in Steam account (HKCU\Software\Valve\Steam\ActiveProcess ActiveUser); tests replace it.</summary>
    public static Func<string?> ActiveUser = () =>
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess");
            return k?.GetValue("ActiveUser") is int id && id != 0 ? ((uint)id).ToString() : null;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
    };

    /// <summary>The app Steam says is running (HKCU\Software\Valve\Steam RunningAppID, 0 for none); tests replace it.</summary>
    public static Func<string?> RunningAppId = () =>
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            return k?.GetValue("RunningAppID")?.ToString();
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
    };

    /// <summary>The Long Drive's launch option for the signed-in account (userdata/ID/config/localconfig.vdf, which Steam
    /// saves when the option is changed), or null when there is none or it can't be read.</summary>
    public static string? CurrentOption(IEnumerable<string>? roots = null)
    {
        if (ActiveUser() is not { } user) return null;
        foreach (var root in roots ?? Steam.Roots())
        {
            var file = Path.Combine(root, "userdata", user, "config", "localconfig.vdf");
            DateTime stamp;
            try { if (!File.Exists(file)) continue; stamp = File.GetLastWriteTimeUtc(file); }
            catch (IOException) { continue; }
            lock (_cacheLock)
                if (_cache is { } k && k.File == file && k.Stamp == stamp) return k.Option;   // the window asks every few seconds
            var vdf = Vdf.Load(file);
            if (vdf == null) continue;
            var app = vdf.Block("UserLocalConfigStore")?.Block("Software")?.Block("Valve")?.Block("Steam")?.Block("apps")?.Block(Steam.AppId);
            var option = app?["LaunchOptions"] is { Length: > 0 } o ? o : null;
            lock (_cacheLock) _cache = (file, stamp, option);
            return option;
        }
        return null;
    }

    static readonly object _cacheLock = new();
    static (string File, DateTime Stamp, string? Option)? _cache;

    /// <summary>The program a launch option starts (its first word, quotes removed) when it is TLD Copies with <see cref="Arg"/>
    /// before %command%; else null.</summary>
    public static string? TargetOf(string? option)
    {
        if (string.IsNullOrWhiteSpace(option)) return null;
        LaunchOptions o;
        try { o = LaunchOptions.Parse(option); }
        catch (UserError) { return null; }
        if (o.Wrapper.Count != 2 || o.Wrapper[1] != Arg) return null;
        // the option is a Windows path: split at '\' too (Path.GetFileName doesn't on Linux, where the tests also run)
        var name = o.Wrapper[0][(o.Wrapper[0].LastIndexOfAny(['\\', '/']) + 1)..];
        return name.Equals("TLDCopies.exe", StringComparison.OrdinalIgnoreCase) ? o.Wrapper[0] : null;
    }

    /// <summary>Is Steam set up to start copies (its launch option names a TLDCopies.exe that exists)? <paramref name="why"/>
    /// says what is missing.</summary>
    public static bool Ready(out string why, string? option = null, bool readOption = true)
    {
        if (!Env.Windows) { why = "only on Windows"; return false; }
        option = readOption ? CurrentOption() : option;
        if (TargetOf(option) is not { } exe) { why = option == null ? "The Long Drive has no launch option in Steam" : "The Long Drive's launch option in Steam doesn't start TLD Copies"; return false; }
        if (!File.Exists(exe)) { why = $"Steam's launch option starts {exe}, which isn't there any more"; return false; }
        why = "";
        return true;
    }

    // ---- the request

    public static void Write(Request r)
    {
        Directory.CreateDirectory(Dir);
        var tmp = RequestFile + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(r));
        File.Move(tmp, RequestFile, overwrite: true);
    }

    /// <summary>The waiting request, removed so it starts only once; null when there is none, it is unreadable or stale.</summary>
    public static Request? Take(DateTime? now = null)
    {
        Request? r;
        try
        {
            if (!File.Exists(RequestFile)) return null;
            r = JsonSerializer.Deserialize<Request>(File.ReadAllText(RequestFile));
            File.Delete(RequestFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
        if (r == null || string.IsNullOrEmpty(r.Copy)) return null;
        var age = (now ?? DateTime.UtcNow) - r.At;
        return age < TimeSpan.FromSeconds(-5) || age > MaxAge ? null : r;
    }

    /// <summary>Withdraw a request Steam didn't take: true when it was still waiting.</summary>
    public static bool Withdraw()
    {
        try { if (!File.Exists(RequestFile)) return false; File.Delete(RequestFile); return true; }
        catch (IOException) { return false; }
    }

    // ---- the Steam side: TLDCopies.exe --steam %command%

    /// <summary>Started by Steam: start the requested copy, or with none Steam's own game (<paramref name="steamCommand"/>,
    /// %command%), and stay until the game closes. Returns the exit code for Steam.</summary>
    public static int RunFromSteam(IReadOnlyList<string> steamCommand)
    {
        var log = new List<string>();
        void Log(string s) { log.Add(s); }
        try
        {
            if (Take() is { } r)
            {
                Log($"{DateTime.Now:HH:mm:ss} Steam started '{r.Copy}'");
                var store = new Store(r.Root);
                var c = store.Need(r.Copy);
                var p = Launcher.LaunchFromSteam(store, c, Log, r.Args, r.Options);
                Flush(log);
                p.WaitForExit();
                return 0;
            }
            if (steamCommand.Count == 0) { Log("Steam started TLD Copies without its game (%command% missing in the launch option)"); return 1; }
            Log($"{DateTime.Now:HH:mm:ss} no copy asked for: Steam's own game");
            var psi = new ProcessStartInfo(steamCommand[0]) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(steamCommand[0]) ?? "" };
            foreach (var a in steamCommand.Skip(1)) psi.ArgumentList.Add(a);
            Flush(log);
            using var g = Process.Start(psi)!;
            g.WaitForExit();
            return g.ExitCode;
        }
        catch (Exception e) when (e is UserError or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log("failed: " + e.Message);
            return 1;
        }
        finally { Flush(log); }
    }

    static void Flush(List<string> log)
    {
        if (log.Count == 0) return;
        try { Directory.CreateDirectory(Dir); File.AppendAllLines(LogFile, log); } catch (IOException) { }
        log.Clear();
    }

    /// <summary>The Steam side's lines written since <paramref name="since"/> (to explain a launch that didn't come up).</summary>
    public static string? LogSince(DateTime since)
    {
        try { return File.Exists(LogFile) && File.GetLastWriteTimeUtc(LogFile) >= since ? File.ReadLines(LogFile).LastOrDefault() : null; }
        catch (IOException) { return null; }
    }
}
