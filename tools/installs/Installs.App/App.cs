using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace TLDInstalls.App;

/// <summary>The look of the RevaMP launcher: its amber accent with dark text on it, flat square panels, no button
/// animations, and a title bar of our own.</summary>
public sealed class App : Application
{
    public const string Amber = "#F2A33A";

    public override void Initialize()
    {
        var amber = Color.Parse(Amber);
        Styles.Add(new FluentTheme
        {
            Palettes =
            {
                [ThemeVariant.Light] = new ColorPaletteResources { Accent = amber },
                [ThemeVariant.Dark] = new ColorPaletteResources { Accent = amber },
            },
        });
        Styles.Add(WindowButtonStyles());
        Styles.Add(NoAnimations());
        RequestedThemeVariant = ThemeVariant.Default;   // light or dark, as the system is
        Resources.ThemeDictionaries[ThemeVariant.Light] = Palette(light: true);
        Resources.ThemeDictionaries[ThemeVariant.Dark] = Palette(light: false);
        // square corners everywhere: the Fluent theme's buttons, boxes, menus, pop-ups and tooltips read these
        Resources["ControlCornerRadius"] = new CornerRadius(0);
        Resources["OverlayCornerRadius"] = new CornerRadius(0);
        Resources["SliderThumbCornerRadius"] = new CornerRadius(0);
    }

    /// <summary>Buttons don't move or fade: no shrink when pressed, no colour transitions.</summary>
    static Styles NoAnimations()
    {
        Style S(Func<Selector?, Selector> sel, params Setter[] setters)
        {
            var s = new Style(sel);
            foreach (var x in setters) s.Setters.Add(x);
            return s;
        }
        return new Styles
        {
            S(x => x.Is<Avalonia.Controls.Primitives.TemplatedControl>(), new Setter(Avalonia.Animation.Animatable.TransitionsProperty, null)),
            S(x => x.Is<Button>().Class(":pressed"), new Setter(Visual.RenderTransformProperty, null)),
            S(x => x.Is<Avalonia.Controls.Primitives.ToggleButton>().Class(":pressed"), new Setter(Visual.RenderTransformProperty, null)),
            S(x => x.Is<Button>().Template().OfType<Avalonia.Controls.Presenters.ContentPresenter>(), new Setter(Avalonia.Animation.Animatable.TransitionsProperty, null)),
        };
    }

    /// <summary>The window's own colours (the Fluent theme does the controls): the launcher's, plus a colour per kind of copy.</summary>
    static ResourceDictionary Palette(bool light)
    {
        IBrush B(string hex) => new SolidColorBrush(Color.Parse(hex));
        // amber buttons carry dark text in both themes (white on amber is hard to read)
        var onAmber = B("#1A1B20");
        var d = light
            ? new ResourceDictionary
            {
                ["Bg"] = B("#F3F4F6"), ["Card"] = B("#FFFFFF"), ["CardLine"] = B("#E2E5EA"), ["Muted"] = B("#667085"), ["Text"] = B("#111827"),
                ["Bar"] = B("#E9EBEF"), ["Side"] = B("#ECEEF1"), ["WinHover"] = B("#DCDFE4"),
                ["LogBg"] = B("#F8F9FB"), ["Warn"] = B("#B42318"), ["Ok"] = B("#067647"),
                ["Kind.source"] = B("#B54708"), ["Kind.source, player build"] = B("#0E7090"),
                ["Kind.clean"] = B("#175CD3"), ["Kind.vanilla"] = B("#475467"), ["Kind.release"] = B("#067647"), ["Kind.dev build"] = B("#B54708"), ["Kind.test"] = B("#6941C6"),
            }
            : new ResourceDictionary
            {
                ["Bg"] = B("#161616"), ["Card"] = B("#252525"), ["CardLine"] = B("#333333"), ["Muted"] = B("#98A2B3"), ["Text"] = B("#F2F4F7"),
                ["Bar"] = B("#0F0F0F"), ["Side"] = B("#121212"), ["WinHover"] = B("#2A2A2A"),
                ["LogBg"] = B("#111111"), ["Warn"] = B("#F97066"), ["Ok"] = B("#47CD89"),
                ["Kind.source"] = B("#FDB022"), ["Kind.source, player build"] = B("#67E3F9"),
                ["Kind.clean"] = B("#84CAFF"), ["Kind.vanilla"] = B("#D0D5DD"), ["Kind.release"] = B("#47CD89"), ["Kind.dev build"] = B("#FDB022"), ["Kind.test"] = B("#BDB4FE"),
            };
        var accent = new ResourceDictionary
        {
            ["AccentButtonBackground"] = B(Amber), ["AccentButtonBackgroundPointerOver"] = B("#F6B455"), ["AccentButtonBackgroundPressed"] = B("#E3922B"),
            ["AccentButtonForeground"] = onAmber, ["AccentButtonForegroundPointerOver"] = onAmber, ["AccentButtonForegroundPressed"] = onAmber,
            ["AccentButtonBorderBrush"] = B(Amber), ["AccentButtonBorderBrushPointerOver"] = B("#F6B455"), ["AccentButtonBorderBrushPressed"] = B("#E3922B"),
            ["Accent"] = B(Amber),
        };
        foreach (var kv in accent) d[kv.Key] = kv.Value;
        return d;
    }

    /// <summary>The title bar's window buttons: flat, a soft grey on hover, red behind the close button (as Windows does).</summary>
    static Styles WindowButtonStyles()
    {
        Style Hover(string cls, string state, IBrush? fixedBrush, bool white)
        {
            var st = new Style(x => x.OfType<Button>().Class(cls).Class(state).Template().OfType<Avalonia.Controls.Presenters.ContentPresenter>());
            if (fixedBrush != null) st.Setters.Add(new Setter(Avalonia.Controls.Presenters.ContentPresenter.BackgroundProperty, fixedBrush));
            else st.Setters.Add(new Setter(Avalonia.Controls.Presenters.ContentPresenter.BackgroundProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("WinHover")));
            if (white) st.Setters.Add(new Setter(Avalonia.Controls.Presenters.ContentPresenter.ForegroundProperty, Brushes.White));
            return st;
        }
        var red = new SolidColorBrush(Color.Parse("#C42B1C"));
        return new Styles
        {
            Hover("window", ":pointerover", null, false), Hover("window", ":pressed", null, false),
            Hover("close", ":pointerover", red, true), Hover("close", ":pressed", red, true),
        };
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d) d.MainWindow = new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }
}
