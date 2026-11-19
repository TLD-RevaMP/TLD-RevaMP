using Xunit;

namespace TLDInstalls.Tests;

/// <summary>Starting copies through Steam (SteamLaunch): the launch option, Steam's saved settings, the request and the
/// Steam side. Nothing here starts Steam or a game.</summary>
public sealed class SteamLaunchTests : IDisposable
{
    readonly string tmp = Directory.CreateTempSubdirectory("tld-copies-steamlaunch-test").FullName;
    readonly Func<string?> activeUser = SteamLaunch.ActiveUser, runningApp = SteamLaunch.RunningAppId;

    public SteamLaunchTests() { SteamLaunch.Folder = Path.Combine(tmp, "cache"); }

    public void Dispose()
    {
        SteamLaunch.Folder = null;
        SteamLaunch.ActiveUser = activeUser;
        SteamLaunch.RunningAppId = runningApp;
        Directory.Delete(tmp, true);
    }

    string FakeExe()
    {
        var dir = Path.Combine(tmp, "tools dir");
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(dir, "TLDCopies.exe");
        File.WriteAllText(exe, "");
        return exe;
    }

    [Fact]
    public void TheLaunchOptionNamesTldCopiesBeforeSteamsCommand()
    {
        var exe = @"D:\Games\The Long Drive\tools\TLDCopies\TLDCopies.exe";
        var line = SteamLaunch.OptionLine(exe);
        Assert.Equal($"\"{exe}\" --steam %command%", line);
        Assert.Equal(exe, SteamLaunch.TargetOf(line));
        Assert.Null(SteamLaunch.TargetOf(null));
        Assert.Null(SteamLaunch.TargetOf(""));
        Assert.Null(SteamLaunch.TargetOf("-screen-fullscreen 0"));                       // plain game arguments
        Assert.Null(SteamLaunch.TargetOf($"\"{exe}\" %command%"));                        // not asked to start a copy
        Assert.Null(SteamLaunch.TargetOf($"\"{exe}\" --steam"));                          // no %command%: Play couldn't start Steam's game
        Assert.Null(SteamLaunch.TargetOf("\"C:\\tools\\tld-installs.exe\" run player-2 -- %command%"));
        Assert.Null(SteamLaunch.TargetOf("\"C:\\other\\Launcher.exe\" --steam %command%"));
        Assert.Null(SteamLaunch.TargetOf("\"C:\\unclosed --steam %command%"));
    }

    [Fact]
    public void ReadsTheLaunchOptionSteamSavedForTheSignedInAccount()
    {
        var root = Path.Combine(tmp, "Steam");
        var exe = @"C:\T\TLDCopies.exe";
        void Account(string id, string option)
        {
            var cfg = Path.Combine(root, "userdata", id, "config");
            Directory.CreateDirectory(cfg);
            // as Steam writes it: backslashes and quotes escaped
            var escaped = option.Replace("\\", "\\\\").Replace("\"", "\\\"");
            File.WriteAllText(Path.Combine(cfg, "localconfig.vdf"),
                $"\"UserLocalConfigStore\"\n{{\n\t\"Software\"\n\t{{\n\t\t\"Valve\"\n\t\t{{\n\t\t\t\"Steam\"\n\t\t\t{{\n\t\t\t\t\"apps\"\n\t\t\t\t{{\n" +
                $"\t\t\t\t\t\"1017180\"\n\t\t\t\t\t{{\n\t\t\t\t\t\t\"LastPlayed\"\t\t\"1795065600\"\n\t\t\t\t\t\t\"LaunchOptions\"\t\t\"{escaped}\"\n\t\t\t\t\t}}\n" +
                "\t\t\t\t}\n\t\t\t}\n\t\t}\n\t}\n}\n");
        }
        Account("111", SteamLaunch.OptionLine(exe));
        Account("222", "-screen-fullscreen 0");
        SteamLaunch.ActiveUser = () => "111";
        Assert.Equal(SteamLaunch.OptionLine(exe), SteamLaunch.CurrentOption([root]));
        Assert.Equal(exe, SteamLaunch.TargetOf(SteamLaunch.CurrentOption([root])));
        SteamLaunch.ActiveUser = () => "222";
        Assert.Equal("-screen-fullscreen 0", SteamLaunch.CurrentOption([root]));
        SteamLaunch.ActiveUser = () => "333";
        Assert.Null(SteamLaunch.CurrentOption([root]));
        SteamLaunch.ActiveUser = () => null;   // Steam isn't signed in
        Assert.Null(SteamLaunch.CurrentOption([root]));
    }

    [Fact]
    public void ARequestStartsOnceAndOnlyWhileFresh()
    {
        var now = DateTime.UtcNow;
        Assert.Null(SteamLaunch.Take());
        SteamLaunch.Write(new(Path.Combine(tmp, "copies"), "player-2", ["-screen-fullscreen", "0"], "-popupwindow", now));
        var r = SteamLaunch.Take(now.AddSeconds(3));
        Assert.NotNull(r);
        Assert.Equal("player-2", r!.Copy);
        Assert.Equal(new[] { "-screen-fullscreen", "0" }, r.Args);
        Assert.Equal("-popupwindow", r.Options);
        Assert.Null(SteamLaunch.Take(now.AddSeconds(4)));   // taken: a second Play in Steam starts Steam's own game

        SteamLaunch.Write(new(tmp, "old", [], null, now));
        Assert.Null(SteamLaunch.Take(now + SteamLaunch.MaxAge + TimeSpan.FromSeconds(1)));
        Assert.False(File.Exists(SteamLaunch.RequestFile));   // a stale one is removed, not left for later

        SteamLaunch.Write(new(tmp, "withdrawn", [], null, now));
        Assert.True(SteamLaunch.Withdraw());
        Assert.False(SteamLaunch.Withdraw());
        Assert.Null(SteamLaunch.Take(now));

        Directory.CreateDirectory(Path.GetDirectoryName(SteamLaunch.RequestFile)!);
        File.WriteAllText(SteamLaunch.RequestFile, "{ not json");
        Assert.Null(SteamLaunch.Take(now));
    }

    [Fact]
    public void LaunchesGoThroughSteamOnlyWhenItIsSetUpAndFree()
    {
        var exe = FakeExe();
        var line = SteamLaunch.OptionLine(exe);
        var log = new List<string>();
        SteamLaunch.RunningAppId = () => "0";
        Assert.False(Launcher.ThroughSteam(false, log.Add, null, readOption: false));
        Assert.False(Launcher.ThroughSteam(false, log.Add, "-screen-fullscreen 0", readOption: false));
        Assert.False(Launcher.ThroughSteam(false, log.Add, SteamLaunch.OptionLine(Path.Combine(tmp, "gone", "TLDCopies.exe")), readOption: false));
        Assert.False(Launcher.ThroughSteam(true, log.Add, line, readOption: false));   // a second start of a running copy
        Assert.Empty(log);
        Assert.Equal(OperatingSystem.IsWindows(), Launcher.ThroughSteam(false, log.Add, line, readOption: false));
        if (!OperatingSystem.IsWindows()) return;
        SteamLaunch.RunningAppId = () => Steam.AppId;   // Steam runs the game already: it wouldn't start a second one
        Assert.False(Launcher.ThroughSteam(false, log.Add, line, readOption: false));
        Assert.Contains(log, l => l.Contains("without Steam's overlay"));
    }

    [Fact]
    public void WithNoRequestSteamsOwnGameStartsAndItsExitCodeComesBack()
    {
        var cmd = OperatingSystem.IsWindows()
            ? new List<string> { Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c", "exit 7" }
            : ["/bin/sh", "-c", "exit 7"];
        Assert.Equal(7, SteamLaunch.RunFromSteam(cmd));
        Assert.Contains("Steam's own game", File.ReadAllText(SteamLaunch.LogFile));
        Assert.Equal(1, SteamLaunch.RunFromSteam([]));
    }

    [Fact]
    public void ARequestForAMissingCopyFailsWithAReasonTheLaunchCanShow()
    {
        var t0 = DateTime.UtcNow.AddSeconds(-1);
        SteamLaunch.Write(new(Path.Combine(tmp, "copies"), "nope", [], null, DateTime.UtcNow));
        Assert.Equal(1, SteamLaunch.RunFromSteam(["/not/run"]));
        Assert.False(File.Exists(SteamLaunch.RequestFile));
        var last = SteamLaunch.LogSince(t0);
        Assert.NotNull(last);
        Assert.StartsWith("failed: ", last);
        Assert.Contains("nope", last);
    }
}
