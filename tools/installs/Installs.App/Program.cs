using Avalonia;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;

namespace TLDInstalls.App;

static class Program
{
    /// <summary>TLDCopies: the window. `TLDCopies --render out.png [--dark|--light] [--width W --height H] [--wait S]
    /// [--make NAME] [--drag FROM TO [--frames DIR]] [--log] [--new] [--settings] [--options NAME [--line TEXT]]` draws it without a display into a PNG (to look at the layout; --make
    /// first makes a vanilla copy through the New copy page; --log opens the Log page, --new [source] the New copy page (with Newest dev picked); --options draws a copy's launch options
    /// dialog instead, with TEXT typed in).</summary>
    [STAThread]
    public static int Main(string[] args)
    {
        // started by Steam (The Long Drive's launch option): start the requested copy, or Steam's own game, and stay until it closes
        if (args.Length > 0 && args[0] == SteamLaunch.Arg) return SteamLaunch.RunFromSteam(args.Skip(1).ToList());
        var i = Array.IndexOf(args, "--render");
        if (i >= 0 && i + 1 < args.Length) return Render(args[i + 1], args);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();

    static int Render(string png, string[] args)
    {
        int Arg(string n, int d) => Array.IndexOf(args, n) is var j and >= 0 && j + 1 < args.Length ? int.Parse(args[j + 1]) : d;
        AppBuilder.Configure<App>().UseSkia().WithInterFont()
                  .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        if (args.Contains("--dark")) Avalonia.Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
        if (args.Contains("--light")) Avalonia.Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
        var w = new MainWindow { Width = Arg("--width", 960), Height = Arg("--height", 520) };
        w.Show();
        if (Array.IndexOf(args, "--make") is var m and >= 0 && m + 1 < args.Length) _ = w.MakeForRender(args[m + 1]);
        if (args.Contains("--log")) w.ShowLog(true);
        if (Array.IndexOf(args, "--new") is var nw and >= 0) w.SelectNew(source: nw + 1 < args.Length && args[nw + 1] == "source");
        if (args.Contains("--settings")) w.SelectSettings();
        Avalonia.Controls.Window shot = w;
        if (Array.IndexOf(args, "--options") is var o and >= 0 && o + 1 < args.Length)
            shot = w.OptionsForRender(args[o + 1], Array.IndexOf(args, "--line") is var l and >= 0 && l + 1 < args.Length ? args[l + 1] : null);
        // let the background loads (copies, sizes, releases) finish
        void Pump(double seconds)
        {
            var until = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(50); }
        }
        // --drag FROM TO: drag the FROM-th copy's row in the left bar to place TO with the mouse, as a user would
        if (Array.IndexOf(args, "--drag") is var g and >= 0 && g + 2 < args.Length)
        {
            Pump(2);
            int from = int.Parse(args[g + 1]), to = int.Parse(args[g + 2]);
            if (w.RowForRender(from) is not var (start, h)) throw new InvalidOperationException($"no copy row {from}");
            var left = Avalonia.Input.RawInputModifiers.LeftMouseButton;
            w.MouseDown(start, Avalonia.Input.MouseButton.Left);
            // --frames DIR: a picture after every step of the drag (to see how the rows move)
            var frames = Array.IndexOf(args, "--frames") is var fr and >= 0 && fr + 1 < args.Length ? args[fr + 1] : null;
            if (frames != null) Directory.CreateDirectory(frames);
            for (int k = 1; k <= 20; k++)
            {
                w.MouseMove(start + new Avalonia.Point(0, (to - from) * h * k / 20), left);
                Pump(0.05);
                if (frames != null) w.CaptureRenderedFrame()?.Save(Path.Combine(frames, $"frame{k:00}.png"));
            }
            w.MouseUp(start + new Avalonia.Point(0, (to - from) * h), Avalonia.Input.MouseButton.Left, left);
        }
        Pump(Arg("--wait", 6));
        shot.CaptureRenderedFrame()?.Save(png);
        return 0;
    }
}
