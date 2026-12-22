using System.Diagnostics;
using System.Text;

namespace TLDInstalls;

/// <summary>Windows: turning <see cref="SteamLaunch"/> on or off for the user, without them pasting anything. Steam keeps The
/// Long Drive's launch option in userdata/ID/config/localconfig.vdf and writes that file when it closes, so Steam is closed,
/// the one value is changed (the rest of the file is left byte for byte; a backup is kept next to it), and Steam is started
/// again. Arguments already in the launch option stay, after %command%. Steam's Play button still starts Steam's own game.</summary>
public static class SteamSetup
{
    static readonly string[] AppPath = ["UserLocalConfigStore", "Software", "Valve", "Steam", "apps", Steam.AppId];

    /// <summary>The launch option that starts copies through <paramref name="exe"/>, keeping <paramref name="current"/>'s game
    /// arguments; null with <paramref name="problem"/> when the current one can't be kept (another program around %command%).</summary>
    public static string? Compose(string exe, string? current, out string? problem)
    {
        problem = null;
        if (string.IsNullOrWhiteSpace(current)) return SteamLaunch.OptionLine(exe);
        LaunchOptions o;
        try { o = LaunchOptions.Parse(current); }
        catch (UserError e) { problem = $"The Long Drive's launch option in Steam can't be read ({e.Message}): change it by hand"; return null; }
        if (SteamLaunch.TargetOf(current) != null || o.Wrapper.Count == 0 && o.Variables.Count == 0)
        {
            // ours (perhaps from another folder) or plain game arguments: TLD Copies goes in front, the arguments stay
            var args = o.Args;
            return SteamLaunch.OptionLine(exe) + (args.Count > 0 ? " " + Join(args) : "");
        }
        problem = $"The Long Drive's launch option in Steam already runs something else ({current}): change it by hand";
        return null;
    }

    /// <summary>The launch option without TLD Copies: only the game arguments that were kept after %command% ("" for none).</summary>
    public static string Without(string? current)
    {
        if (SteamLaunch.TargetOf(current) == null) return current ?? "";
        return Join(LaunchOptions.Parse(current).Args);
    }

    /// <summary>Words into one Windows command line (Steam passes the launch option to the program as it is): double quotes
    /// around words with spaces or quotes, as Windows reads them back.</summary>
    static string Join(IEnumerable<string> words) => string.Join(" ", words.Select(w =>
        w.Length > 0 && !w.Any(ch => char.IsWhiteSpace(ch) || ch == '"') ? w : "\"" + w.Replace("\"", "\\\"") + "\""));

    /// <summary>Turn starting through Steam on (<paramref name="on"/>) or off: closes Steam, changes the launch option, starts
    /// Steam again. Refused while Steam runs a game.</summary>
    public static void Set(bool on, Action<string> log, string? exe = null)
    {
        if (!Env.Windows) throw new UserError("starting copies through Steam is for Windows only");
        exe ??= SteamLaunch.WindowExe() ?? throw new UserError("TLDCopies.exe isn't next to this program, so Steam couldn't start it");
        var user = SteamLaunch.ActiveUser() ?? throw new UserError("Steam isn't running or nobody is signed in: start Steam and sign in first");
        var root = Steam.Roots().FirstOrDefault(r => File.Exists(ConfigFile(r, user)))
                   ?? throw new UserError($"couldn't find Steam's settings for the signed-in account ({user})");
        var file = ConfigFile(root, user);
        var current = SteamLaunch.CurrentOption([root]);
        string target;
        if (on)
            target = Compose(exe, current, out var problem) ?? throw new UserError(problem!);
        else
            target = Without(current);
        if ((current ?? "") == target) { log(on ? "Steam already starts copies through TLD Copies" : "Steam's launch option doesn't start TLD Copies: nothing to turn off"); return; }
        if (SteamLaunch.RunningAppId() is { } app && app != "0") throw new UserError("Steam is running a game: close it first (Steam has to restart)");
        if (Launcher.AnyGame()) throw new UserError("The Long Drive is running: close it first (Steam has to restart)");

        var steamExe = Path.Combine(root, "steam.exe");
        var pid = MainSteamPid();
        bool window = Process.GetProcessesByName("steamwebhelper").Any(p => { try { return p.MainWindowTitle == "Steam"; } catch (InvalidOperationException) { return false; } });
        if (pid is { } id)
        {
            log("Closing Steam (it saves its settings when it closes)…");
            using (Process.Start(new ProcessStartInfo(steamExe, "-shutdown") { UseShellExecute = false })) { }
            if (!WaitExit(id, TimeSpan.FromSeconds(60))) throw new UserError("Steam didn't close within 60 s: nothing was changed");
        }
        var text = File.ReadAllText(file);
        File.Copy(file, file + ".tldcopies-backup", overwrite: true);
        var edited = VdfEdit.Set(text, AppPath, "LaunchOptions", target);
        var tmp = file + ".tldcopies-tmp";
        File.WriteAllText(tmp, edited, new UTF8Encoding(false));
        File.Move(tmp, file, overwrite: true);
        log(on ? $"The Long Drive's launch option in Steam: {target}" : $"The Long Drive's launch option in Steam: {(target.Length > 0 ? target : "(none)")}");
        log("Starting Steam again…");
        using (Process.Start(new ProcessStartInfo(steamExe, window ? "" : "-silent") { UseShellExecute = true, WorkingDirectory = root })) { }
        var until = DateTime.UtcNow.AddSeconds(90);
        while (DateTime.UtcNow < until && SteamLaunch.ActiveUser() == null) Thread.Sleep(1000);
        if (SteamLaunch.ActiveUser() == null) { log("  Steam isn't signed in yet: the change takes effect once it is"); return; }
        var now = SteamLaunch.CurrentOption([root]);
        if ((now ?? "") != target) throw new UserError($"Steam started with a different launch option ({now ?? "none"}): set it by hand (backup: {file}.tldcopies-backup)");
        log(on ? "Done: copies started from TLD Copies get Steam's overlay; Play in Steam still starts Steam's own game"
               : "Done: copies start directly again (no Steam overlay)");
    }

    static string ConfigFile(string root, string user) => Path.Combine(root, "userdata", user, "config", "localconfig.vdf");

    /// <summary>The signed-in Steam client (HKCU\Software\Valve\Steam\ActiveProcess pid), not a sandboxed one.</summary>
    static int? MainSteamPid()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess");
            if (k?.GetValue("pid") is not int pid || pid == 0) return null;
            using var p = Process.GetProcessById(pid);
            return p.ProcessName.Equals("steam", StringComparison.OrdinalIgnoreCase) ? pid : null;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }

    static bool WaitExit(int pid, TimeSpan timeout)
    {
        try { using var p = Process.GetProcessById(pid); return p.WaitForExit(timeout); }
        catch (ArgumentException) { return true; }   // already gone
    }
}

/// <summary>Changing one value in a Steam KeyValues text file and leaving every other byte as it was (the same token rules as
/// <see cref="Vdf"/>). A missing key, or missing blocks on the way to it, are added in Steam's own layout (tabs).</summary>
public static class VdfEdit
{
    readonly record struct Tok(string Text, int Start, int End, bool Quoted);

    static List<Tok> Tokens(string t)
    {
        var l = new List<Tok>();
        int i = 0;
        while (i < t.Length)
        {
            char c = t[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '/' && i + 1 < t.Length && t[i + 1] == '/') { while (i < t.Length && t[i] != '\n') i++; continue; }
            if (c == '[') { while (i < t.Length && t[i] != ']') i++; i++; continue; }
            if (c is '{' or '}') { l.Add(new(c.ToString(), i, i + 1, false)); i++; continue; }
            int start = i;
            var sb = new StringBuilder();
            if (c == '"')
            {
                i++;
                while (i < t.Length && t[i] != '"')
                {
                    if (t[i] == '\\' && i + 1 < t.Length)
                    {
                        i++;
                        sb.Append(t[i] switch { 'n' => '\n', 't' => '\t', _ => t[i] });
                    }
                    else sb.Append(t[i]);
                    i++;
                }
                i++;
                l.Add(new(sb.ToString(), start, Math.Min(i, t.Length), true));
            }
            else
            {
                while (i < t.Length && !char.IsWhiteSpace(t[i]) && t[i] is not ('{' or '}' or '"')) sb.Append(t[i++]);
                l.Add(new(sb.ToString(), start, i, false));
            }
        }
        return l;
    }

    public static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    /// <summary><paramref name="text"/> with <paramref name="key"/> inside the block at <paramref name="path"/> set to
    /// <paramref name="value"/>.</summary>
    public static string Set(string text, IReadOnlyList<string> path, string key, string value)
    {
        var toks = Tokens(text);
        // close-brace token of the block matched at each depth of the path (first match wins, as Vdf.Block does for a
        // single key; Steam writes each key once)
        var close = new int?[path.Count];
        var stack = new List<string>();
        var matched = new List<bool>();   // is the open block at stack depth d on the path?
        Tok? found = null;
        for (int i = 0; i < toks.Count; i++)
        {
            var t = toks[i];
            if (t.Text == "}" && !t.Quoted)
            {
                if (stack.Count == 0) continue;
                int d = stack.Count - 1;
                if (matched[d] && close[d] == null) close[d] = i;
                stack.RemoveAt(d); matched.RemoveAt(d);
                continue;
            }
            if (i + 1 >= toks.Count) break;
            var next = toks[i + 1];
            bool onPath = matched.All(m => m) && stack.Count < path.Count;
            if (next.Text == "{" && !next.Quoted)
            {
                bool hit = onPath && close[stack.Count] == null && t.Text.Equals(path[stack.Count], StringComparison.OrdinalIgnoreCase);
                stack.Add(t.Text); matched.Add(hit);
                i++;
                continue;
            }
            // a key and its value
            if (found == null && stack.Count == path.Count && matched.All(m => m) && t.Text.Equals(key, StringComparison.OrdinalIgnoreCase) && next.Quoted)
                found = next;
            i++;
        }
        if (found is { } v) return text[..v.Start] + Quote(value) + text[v.End..];
        // the deepest block on the path that exists: add what is missing just before its closing brace
        int have = 0;
        while (have < path.Count && close[have] != null) have++;
        if (have == 0) throw new UserError($"Steam's settings file has no \"{path[0]}\" block");
        var at = toks[close[have - 1]!.Value].Start;
        int lineStart = text.LastIndexOf('\n', Math.Max(0, at - 1)) + 1;
        var indent = text[lineStart..at];
        if (indent.Trim().Length > 0) indent = "";   // the brace isn't alone on its line: no layout to copy
        string nl = text.Contains("\r\n") ? "\r\n" : "\n";
        var sb = new StringBuilder();
        string ind = indent + "\t";
        for (int d = have; d < path.Count; d++)
        {
            sb.Append(ind).Append(Quote(path[d])).Append(nl).Append(ind).Append('{').Append(nl);
            ind += "\t";
        }
        sb.Append(ind).Append(Quote(key)).Append("\t\t").Append(Quote(value)).Append(nl);
        for (int d = path.Count - 1; d >= have; d--)
        {
            ind = ind[..^1];
            sb.Append(ind).Append('}').Append(nl);
        }
        return text[..lineStart] + sb + text[lineStart..];
    }
}
