using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace TLDInstalls.App;

/// <summary>The window, in the RevaMP launcher's look: a title bar of our own, a bar on the left (Copies, New copy, Log)
/// and the page it picks. Copies has a card per copy (Launch/Stop and a ⋯ menu: Update, Open folder, Launch options,
/// Report a bug, Hide, Remove). All the work is TLDInstalls.Core's (the same as `tld-installs` on the command line).</summary>
public sealed class MainWindow : Window
{
    Store store = new();
    List<CopyInfo> copies = new();
    HashSet<string> running = new();
    HashSet<string> running2 = new();
    readonly string? sandboxie = SecondAccount.Sandboxie();
    List<Release> releases = new();
    SteamGame? steam;
    string? steamBuild;
    string? steamBranch;
    bool busy;
    bool fetchingSource;
    DateTime sourceChecked;
    readonly Dictionary<string, int> newer = new();
    /// <summary>Bug reports being typed, per copy: kept when the dialog closes without sending.</summary>
    readonly Dictionary<string, string> bugDrafts = new();

    readonly TextBlock rootText = new() { FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock steamText = new() { FontSize = 14, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock emptyText = new() { FontSize = 15, TextWrapping = TextWrapping.Wrap, IsVisible = false };
    /// <summary>The copies hidden from the cards (CopyInfo.Hidden), each with a way back; only there while there are any.</summary>
    readonly Button hiddenButton = new() { FontSize = 14, Padding = new Thickness(10, 4), VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    readonly TextBox nameBox = new() { Watermark = "e.g. release-0.68.5", FontSize = 15, Width = 360, HorizontalAlignment = HorizontalAlignment.Left };
    readonly ComboBox releaseBox = new() { Width = 360, FontSize = 14, PlaceholderText = "loading the releases…" };
    readonly RadioButton rbClean = new() { GroupName = "kind" }, rbVanilla = new() { GroupName = "kind" }, rbRelease = new() { GroupName = "kind", IsChecked = true },
                         rbDev = new() { GroupName = "kind" }, rbTest = new() { GroupName = "kind" }, rbSource = new() { GroupName = "kind" };
    readonly TextBox refBox = new() { Text = SourceBuild.DefaultRef, Watermark = "branch or commit SHA", IsEnabled = false, Width = 360, FontSize = 14,
                                      HorizontalAlignment = HorizontalAlignment.Left };
    /// <summary>A source copy built as the player edition: what a release gives players (TLDRevamp.PlayerEdition).</summary>
    readonly CheckBox playerBox = new() { Content = "Player build", FontSize = 14, IsEnabled = false,
                                          VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock estimateText = new() { FontSize = 14, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock sourceText = new() { FontSize = 14, TextWrapping = TextWrapping.Wrap };
    readonly Button makeButton = new() { Content = "Make copy", FontSize = 15, FontWeight = FontWeight.SemiBold, Padding = new Thickness(24, 8), MinWidth = 140,
                                         HorizontalAlignment = HorizontalAlignment.Left, HorizontalContentAlignment = HorizontalAlignment.Center };
    readonly TextBox logBox = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, FontSize = 14,
                                      FontFamily = new FontFamily("Cascadia Mono,Consolas,DejaVu Sans Mono,Liberation Mono,monospace") };
    /// <summary>The job: a line at the bottom of the left bar, above Settings (its steps go to the Log page).</summary>
    readonly TextBlock statusText = new() { FontSize = 14, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly ProgressBar progress = new() { IsIndeterminate = true, MinHeight = 4, Height = 4, IsVisible = false, CornerRadius = default };
    readonly StackPanel statusRow = new() { Spacing = 6, IsVisible = false, Margin = new Thickness(24, 8, 16, 8) };
    /// <summary>The left bar's width: narrower in a small window (a quarter of the screen), so the pages keep their room.</summary>
    readonly DockPanel sideDock = new() { Width = 250 };

    readonly ContentControl pageHost = new();
    readonly Control settingsPage, newPage, logPage;

    public MainWindow()
    {
        Title = "TLD Copies";
        // a quarter of the screen (what Windows gives a window snapped into a corner): 960x520 on a 1920x1080 screen
        MinWidth = 720; MinHeight = 480;
        var (w, h) = QuarterOfScreen();
        Width = w; Height = h;
        Res(this, BackgroundProperty, "Bg");
        // our own thin title bar instead of Windows' (TitleBar): Windows still resizes, snaps and moves the window
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaChromeHints = Avalonia.Platform.ExtendClientAreaChromeHints.NoChrome;
        ExtendClientAreaTitleBarHeightHint = BarHeight;

        settingsPage = SettingsPage();
        newPage = NewCopyPage();
        logPage = LogPage();
        var titleBar = TitleBar();
        var side = SideBar();
        var root = new DockPanel();
        DockPanel.SetDock(titleBar, Dock.Top);
        DockPanel.SetDock(side, Dock.Left);
        root.Children.Add(titleBar);
        root.Children.Add(side);
        root.Children.Add(pageHost);
        Content = root;
        Go(Page.Copy);
        // maximized, Windows puts the window's edges off screen: keep the bar and its buttons inside it
        // Avalonia sets OffScreenMargin after the state change (it is zero when the window isn't maximized), so follow both
        PropertyChanged += (_, e) =>
        {
            if (e.Property == ClientSizeProperty) sideDock.Width = ClientSize.Width < 1100 ? 210 : 250;
            if (e.Property == OffScreenMarginProperty || e.Property == WindowStateProperty)
                root.Margin = WindowState == WindowState.Maximized ? OffScreenMargin : default;
            if (e.Property != WindowStateProperty) return;
            maxButton.Content = WindowState == WindowState.Maximized ? Glyph.Restore : Glyph.Maximize;
            ToolTip.SetTip(maxButton, WindowState == WindowState.Maximized ? "Restore" : "Maximise");
        };

        makeButton.Classes.Add("accent");
        makeButton.Click += async (_, _) => await MakeClicked();
        foreach (var rb in new[] { rbClean, rbVanilla, rbRelease, rbDev, rbTest, rbSource }) rb.IsCheckedChanged += (_, _) => KindChanged();
        playerBox.IsCheckedChanged += (_, _) => KindChanged();
        if (Env.RepoDir == null)
            foreach (var rb in new[] { rbDev, rbTest }) { rb.IsEnabled = false; ToolTip.SetTip(rb, "built from a checkout of the repository: run TLD Copies from one"); }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += async (_, _) => { if (!busy) { Reload(); await RefreshSource(); } };
        timer.Start();
        Opened += async (_, _) => await Start();
    }

    /// <summary>Half the primary screen's work area (without the taskbar) each way, in the window's units.</summary>
    (double W, double H) QuarterOfScreen()
    {
        try
        {
            if (Screens.Primary is { } sc && sc.WorkingArea.Width > 0)
                return (Math.Max(MinWidth, sc.WorkingArea.Width / 2.0 / sc.Scaling), Math.Max(MinHeight, sc.WorkingArea.Height / 2.0 / sc.Scaling));
        }
        catch (Exception e) when (e is InvalidOperationException or NullReferenceException or PlatformNotSupportedException) { }
        return (960, 520);
    }

    // ---- small builders

    /// <summary>Segoe's glyphs (Windows 10 and 11).</summary>
    static class Glyph
    {
        public const string Settings = "";
        public const string Minimize = "", Maximize = "", Restore = "", Close = "";
        public const string Copies = "", Add = "", Document = "", Play = "", Stop = "", More = "";
    }

    static readonly FontFamily Icons = new("Segoe Fluent Icons,Segoe MDL2 Assets");

    static void Res(AvaloniaObject o, AvaloniaProperty p, string key)
    {
        if (o is IResourceHost h) o.Bind(p, h.GetResourceObservable(key));
    }

    static TextBlock Muted(string text, double size)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
        Res(t, TextBlock.ForegroundProperty, "Muted");
        return t;
    }

    static TextBlock Heading(string text)
    {
        var t = Muted(text.ToUpperInvariant(), 12);
        t.FontWeight = FontWeight.SemiBold; t.LetterSpacing = 0.6;
        return t;
    }

    static TextBlock Title1(string text) => new() { Text = text, FontSize = 22, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>A flat panel: the card colour, a 1 px line, square corners.</summary>
    static Border Card(Control child, Thickness? padding = null)
    {
        var b = new Border { Child = child, Padding = padding ?? new Thickness(18), BorderThickness = new Thickness(1) };
        Res(b, Border.BackgroundProperty, "Card"); Res(b, Border.BorderBrushProperty, "CardLine");
        return b;
    }

    /// <summary>A small square tag with a line round it, its text in the given colour.</summary>
    static Border Chip(string text, string colour)
    {
        var t = new TextBlock { Text = text, FontSize = 12 };
        Res(t, TextBlock.ForegroundProperty, colour);
        var b = new Border { Child = t, Padding = new Thickness(6, 1), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
        Res(b, Border.BorderBrushProperty, "CardLine");
        return b;
    }

    static Button Btn(string text, bool accent = false)
    {
        var b = new Button { Content = text, FontSize = 14, Padding = new Thickness(12, 6), MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (accent) b.Classes.Add("accent");
        return b;
    }

    static Button SmallButton(string text) => new() { Content = text, FontSize = 14, Padding = new Thickness(10, 4), VerticalAlignment = VerticalAlignment.Center };

    static StackPanel Row(double spacing = 8) => new() { Orientation = Orientation.Horizontal, Spacing = spacing };

    // ---- the title bar: a name, a drag area, the window buttons

    const double BarHeight = 40;
    readonly Button minButton = WindowButton(Glyph.Minimize), maxButton = WindowButton(Glyph.Maximize), closeButton = WindowButton(Glyph.Close);

    static Button WindowButton(string glyph)
    {
        var b = new Button
        {
            Content = glyph, Width = 46, Height = BarHeight, Padding = new Thickness(0), CornerRadius = default,
            FontFamily = Icons, FontSize = 10, Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        };
        b.Classes.Add("window");
        return b;
    }

    Control TitleBar()
    {
        var mark = new TextBlock { Text = Glyph.Copies, FontFamily = Icons, FontSize = 17, Margin = new Thickness(14, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
        Res(mark, TextBlock.ForegroundProperty, "Accent");
        var name = new TextBlock { Text = "TLD Copies", FontSize = 14, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var left = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent };
        left.Children.Add(mark); left.Children.Add(name);

        minButton.Click += (_, _) => WindowState = WindowState.Minimized;
        maxButton.Click += (_, _) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        closeButton.Click += (_, _) => Close();
        closeButton.Classes.Add("close");
        ToolTip.SetTip(minButton, "Minimise"); ToolTip.SetTip(maxButton, "Maximise"); ToolTip.SetTip(closeButton, "Close");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0) };
        buttons.Children.Add(minButton); buttons.Children.Add(maxButton); buttons.Children.Add(closeButton);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Height = BarHeight };
        var drag = new Border { Background = Brushes.Transparent };   // hit-testable: the empty bar moves the window
        Grid.SetColumn(left, 0); Grid.SetColumn(drag, 1); Grid.SetColumn(buttons, 2);
        grid.Children.Add(left); grid.Children.Add(drag); grid.Children.Add(buttons);

        var barBox = new Border { Child = grid, BorderThickness = new Thickness(0, 0, 0, 1) };
        Res(barBox, Border.BackgroundProperty, "Bar"); Res(barBox, Border.BorderBrushProperty, "CardLine");
        void Grab(object? _, Avalonia.Input.PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            else BeginMoveDrag(e);
        }
        drag.PointerPressed += Grab;
        left.PointerPressed += Grab;
        return barBox;
    }

    // ---- the bar on the left: New copy, a row per copy, then Settings and Log

    enum Page { Copy, New, Settings, Log }
    /// <summary>On the Log item while the log has a failure the Log page hasn't shown yet.</summary>
    readonly Border logDot = new() { Width = 8, Height = 8, IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
    readonly Dictionary<Page, (Button Button, Border Mark)> nav = new();
    readonly Dictionary<string, (Button Button, Border Mark)> copyNav = new();
    readonly StackPanel copyList = new();
    Page current;
    /// <summary>The copy whose page the Copy page shows.</summary>
    string? selected;

    /// <summary>A row of the left bar: the amber mark on its left edge when it is the page shown.</summary>
    (Button, Border) NavButton(Control content, double height, Action click)
    {
        var mark = new Border { Width = 4, IsVisible = false };
        Res(mark, Border.BackgroundProperty, "Accent");
        var inner = new DockPanel();
        DockPanel.SetDock(mark, Dock.Left);
        inner.Children.Add(mark);
        inner.Children.Add(new Border { Child = content, Padding = new Thickness(20, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center });
        var b = new Button
        {
            Content = inner, Height = height, Padding = new Thickness(0), CornerRadius = default, BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch, Background = Brushes.Transparent,
        };
        b.Click += (_, _) => click();
        return (b, mark);
    }

    Button Item(Page page, string glyph, string text)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        row.Children.Add(new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 19, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new TextBlock { Text = text, FontSize = 17, VerticalAlignment = VerticalAlignment.Center });
        if (page == Page.Log) { Res(logDot, Border.BackgroundProperty, "Warn"); row.Children.Add(logDot); }
        var (b, mark) = NavButton(row, 54, () => Go(page));
        nav[page] = (b, mark);
        return b;
    }

    /// <summary>A copy's row: its name, what is in it, a green dot while it runs.</summary>
    Button CopyItem(CopyInfo c)
    {
        bool on = running.Contains(c.Name) || running2.Contains(c.Name);
        var head = new DockPanel();
        if (on)
        {
            var dot = new Border { Width = 8, Height = 8, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            Res(dot, Border.BackgroundProperty, "Ok");
            ToolTip.SetTip(dot, running2.Contains(c.Name) ? "running on the 2nd account" : "running");
            DockPanel.SetDock(dot, Dock.Right);
            head.Children.Add(dot);
        }
        head.Children.Add(new TextBlock { Text = c.Name, FontSize = 16, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var sub = Muted(c.HasRevamp ? c.RevampVersion ?? c.KindLabel : c.KindLabel, 13);
        sub.TextWrapping = TextWrapping.NoWrap; sub.TextTrimming = TextTrimming.CharacterEllipsis;
        var text = new StackPanel { Spacing = 1 };
        text.Children.Add(head); text.Children.Add(sub);
        var (b, mark) = NavButton(text, 54, () => { if (!dragEnded) Go(Page.Copy, c.Name); });
        b.Tag = c.Name;
        if (c.Hidden) b.Opacity = 0.6;   // hidden but running: kept in the bar so it can be stopped
        copyNav[c.Name] = (b, mark);
        return b;
    }

    // ---- dragging a copy's row up or down: the order is saved in the copies folder (Store.SetOrder)

    int dragFrom = -1, dragTo = -1;
    double dragStartY;
    bool dragging;
    /// <summary>True from a drop until the click that ends it is over: the dropped row's click doesn't open its page.</summary>
    bool dragEnded;
    /// <summary>Where the dragged copy will land: an amber line between two rows.</summary>
    readonly Border dropLine = new() { Height = 2, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, IsVisible = false, ZIndex = 2 };

    void DragToReorder()
    {
        // tunnel + handled too: the row's Button takes the pointer on press, the list still sees every move
        copyList.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(copyList).Properties.IsLeftButtonPressed || busy) return;
            dragFrom = RowAt(e.GetPosition(copyList).Y);
            dragStartY = e.GetPosition(copyList).Y;
            dragTo = dragFrom;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);

        copyList.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (dragFrom < 0 || !e.GetCurrentPoint(copyList).Properties.IsLeftButtonPressed) return;
            var rows = copyList.Children;
            double h = rows[0].Bounds.Height, dy = e.GetPosition(copyList).Y - dragStartY;
            if (!dragging && Math.Abs(dy) < 6) return;
            if (!dragging)
            {
                dragging = true;
                // the dragged row is solid (the pressed button's grey is see-through) and drawn over the others
                if (rows[dragFrom] is Button { Content: Panel inner }) Res(inner, Panel.BackgroundProperty, "Card");
                rows[dragFrom].ZIndex = 1;
            }
            // only the dragged row moves, with the pointer; the others stay put and a line shows where it lands
            dy = Math.Clamp(dy, -dragFrom * h, (rows.Count - 1 - dragFrom) * h);
            dragTo = Math.Clamp((int)Math.Round(dragFrom + dy / h), 0, rows.Count - 1);
            rows[dragFrom].RenderTransform = new TranslateTransform(0, dy);
            dropLine.IsVisible = dragTo != dragFrom;
            dropLine.Margin = new Thickness(0, (dragTo > dragFrom ? rows[dragTo].Bounds.Bottom : rows[dragTo].Bounds.Top) - 1, 0, 0);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);

        void End(bool drop)
        {
            if (dragging)
            {
                dropLine.IsVisible = false;
                var rows = copyList.Children;
                if (drop && dragFrom != dragTo)
                {
                    var names = rows.Select(r => r.Tag as string).OfType<string>().ToList();
                    var moved = names[dragFrom];
                    names.RemoveAt(dragFrom);
                    names.Insert(dragTo, moved);
                    try { store.SetOrder(names); }
                    catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Log("✗ couldn't save the order of the copies: " + x.Message); }
                    // until the rows are made again, draw them in the new order (no frame of the old order in between)
                    double h = rows[0].Bounds.Height;
                    for (int i = 0; i < rows.Count; i++)
                    {
                        double y = i == dragFrom ? (dragTo - dragFrom) * h : dragFrom < i && i <= dragTo ? -h : dragTo <= i && i < dragFrom ? h : 0;
                        rows[i].RenderTransform = y == 0 ? null : new TranslateTransform(0, y);
                    }
                }
                else rows[dragFrom].RenderTransform = null;
                dragEnded = true;
                // after the row's own click, which comes next; the rows are made again in the saved order
                Dispatcher.UIThread.Post(() => { dragEnded = false; Reload(force: true); });
            }
            dragging = false; dragFrom = dragTo = -1;
        }
        copyList.AddHandler(PointerReleasedEvent, (_, _) => { if (dragFrom >= 0) End(drop: true); },
                            Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        copyList.AddHandler(PointerCaptureLostEvent, (_, _) => { if (dragging) End(drop: false); }, handledEventsToo: true);
    }

    int RowAt(double y)
    {
        var rows = copyList.Children;
        for (int i = 0; i < rows.Count; i++)
            if (y >= rows[i].Bounds.Top && y < rows[i].Bounds.Bottom) return i;
        return -1;
    }

    Control SideBar()
    {
        var top = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        top.Children.Add(Item(Page.New, Glyph.Add, "New copy"));
        var heading = Heading("Copies");
        heading.Margin = new Thickness(24, 14, 12, 6);
        top.Children.Add(heading);
        Res(emptyText, TextBlock.ForegroundProperty, "Muted");
        emptyText.FontSize = 14; emptyText.Margin = new Thickness(24, 4, 16, 4);
        hiddenButton.Margin = new Thickness(24, 8, 12, 8);
        hiddenButton.HorizontalAlignment = HorizontalAlignment.Left;
        ToolTip.SetTip(hiddenButton, "copies you hid: nothing in them was changed or deleted; pick one to show it again");
        DragToReorder();
        Res(dropLine, Border.BackgroundProperty, "Accent");
        var rowsAndLine = new Grid();
        rowsAndLine.Children.Add(copyList); rowsAndLine.Children.Add(dropLine);
        var listPanel = new StackPanel();
        listPanel.Children.Add(rowsAndLine); listPanel.Children.Add(emptyText); listPanel.Children.Add(hiddenButton);
        var list = new ScrollViewer { Content = listPanel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var bottom = new StackPanel { Margin = new Thickness(0, 6, 0, 10) };
        statusRow.Children.Add(statusText);
        statusRow.Children.Add(progress);
        bottom.Children.Add(statusRow);
        bottom.Children.Add(Item(Page.Settings, Glyph.Settings, "Settings"));
        bottom.Children.Add(Item(Page.Log, Glyph.Document, "Log"));
        var dock = sideDock;
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        dock.Children.Add(top);
        dock.Children.Add(bottom);
        dock.Children.Add(list);
        var side = new Border { Child = dock, BorderThickness = new Thickness(0, 0, 1, 0) };
        Res(side, Border.BackgroundProperty, "Side"); Res(side, Border.BorderBrushProperty, "CardLine");
        return side;
    }

    /// <summary>Show a page (for Copy: the selected copy's, or the given copy's) and mark its row in the left bar.</summary>
    void Go(Page page, string? copy = null)
    {
        if (copy != null) selected = copy;
        current = page;
        void Mark(Button b, Border mark, bool on)
        {
            mark.IsVisible = on;
            if (on) Res(b, BackgroundProperty, "Card"); else b.Background = Brushes.Transparent;
        }
        foreach (var (p, (b, mark)) in nav) Mark(b, mark, p == page);
        foreach (var (n, (b, mark)) in copyNav) Mark(b, mark, page == Page.Copy && n == selected);
        pageHost.Content = page switch
        {
            Page.New => newPage, Page.Settings => settingsPage, Page.Log => logPage,
            _ => copies.FirstOrDefault(c => c.Name == selected) is { } c ? CopyPage(c) : NoCopyPage(),
        };
        if (page == Page.Log) { logBox.CaretIndex = logBox.Text?.Length ?? 0; logDot.IsVisible = false; }
    }

    /// <summary>Open the Log page (the render mode's --log; a failed job opens it too).</summary>
    internal void ShowLog(bool show) { if (show) Go(Page.Log); }
    /// <summary>Open the New copy page (the render mode's --new).</summary>
    internal void SelectNew(bool source = false) { if (source) rbSource.IsChecked = true; Go(Page.New); }
    /// <summary>Open the Settings page (the render mode's --settings).</summary>
    internal void SelectSettings() => Go(Page.Settings);
    /// <summary>Where a copy's row is in the window, and the row's height (the render mode's --drag).</summary>
    internal (Point Centre, double Height)? RowForRender(int i) =>
        i >= 0 && i < copyList.Children.Count && copyList.Children[i] is var r && r.TranslatePoint(new Point(r.Bounds.Width / 2, r.Bounds.Height / 2), this) is { } p
            ? (p, r.Bounds.Height) : null;

    // ---- Settings: the copies folder, Steam's game and its overlay

    Control SettingsPage()
    {
        Res(steamText, TextBlock.ForegroundProperty, "Muted");
        Res(rootText, TextBlock.ForegroundProperty, "Text");
        var change = SmallButton("Change…");
        ToolTip.SetTip(change, "the folder new copies go in, and where the copies listed here are");
        change.Click += async (_, _) => await ChangeRoot();
        var folder = Row(12);
        folder.Children.Add(rootText); folder.Children.Add(change);
        var form = new StackPanel { Spacing = 8 };
        form.Children.Add(Heading("Copies folder"));
        form.Children.Add(folder);
        form.Children.Add(new Border { Height = 10 });
        form.Children.Add(Heading("Steam"));
        form.Children.Add(steamText);
        if (Env.Windows) form.Children.Add(OverlayRow());
        var page = new StackPanel { Margin = new Thickness(28, 20, 28, 24), Spacing = 14 };
        page.Children.Add(Title1("Settings"));
        page.Children.Add(Card(form, new Thickness(22)));
        return new ScrollViewer { Content = page, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    // ---- a copy's page: its name, Launch and ⋯ at the top, then what is in it, its build and its second account

    Control NoCopyPage()
    {
        var page = new StackPanel { Margin = new Thickness(28, 20, 28, 24), Spacing = 12 };
        page.Children.Add(Title1(copies.Count == 0 ? "No copies yet" : "Every copy is hidden"));
        page.Children.Add(Muted(copies.Count == 0
            ? "Clean for the game alone, vanilla without gameplay mods, a release, the newest dev built here, a dev build of this checkout, or the test copy the test tools run."
            : "Nothing in them was changed or deleted: show them again from Hidden copies in the bar on the left.", 13));
        if (copies.Count == 0)
        {
            var make = Btn("New copy", accent: true);
            make.HorizontalAlignment = HorizontalAlignment.Left;
            make.Click += (_, _) => Go(Page.New);
            page.Children.Add(make);
        }
        return page;
    }

    Control CopyPage(CopyInfo c)
    {
        bool isRunning = running.Contains(c.Name), on2 = running2.Contains(c.Name);

        // the top: name and tags, the version, Launch (or Stop) and ⋯
        var name = Row(10);
        name.Children.Add(Title1(c.Name));
        name.Children.Add(Chip(c.KindLabel, "Kind." + c.KindLabel));
        if (isRunning) name.Children.Add(Chip("Running", "Ok"));
        if (on2) name.Children.Add(Chip("Running on the 2nd account", "Ok"));
        var title = new StackPanel { Spacing = 4 };
        title.Children.Add(name);
        title.Children.Add(new TextBlock { Text = c.Kind == Kind.Clean ? "No BepInEx, no mods" : c.Kind == Kind.Vanilla ? "No gameplay mods" : $"TLD RevaMP {c.RevampVersion}", FontSize = 16, FontWeight = FontWeight.Medium });

        var launch = new Button { FontSize = 15, FontWeight = FontWeight.SemiBold, Padding = new Thickness(18, 8), MinWidth = 140, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var launchRow = Row();
        launchRow.Children.Add(new TextBlock { Text = isRunning ? Glyph.Stop : Glyph.Play, FontFamily = Icons, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
        launchRow.Children.Add(new TextBlock { Text = isRunning ? "Stop" : "Launch", VerticalAlignment = VerticalAlignment.Center });
        launch.Content = launchRow;
        if (!isRunning) launch.Classes.Add("accent");
        else ToolTip.SetTip(launch, "closes the game at once (it doesn't save)");
        launch.IsEnabled = !busy;
        launch.Click += async (_, _) => { if (isRunning) await Job($"Stopping {c.Name}", log => { TLDInstalls.Launcher.Stop(store, c, log); return Task.CompletedTask; }); else await Launch(c); };
        var more = new Button { Content = Glyph.More, FontFamily = Icons, FontSize = 15, Width = 38, Height = 38, Padding = new Thickness(0),
                                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(more, "Update, open the folder, launch options, report a bug, hide or remove");
        more.Flyout = CardMenu(c, isRunning, on2);
        var buttons = Row();
        buttons.VerticalAlignment = VerticalAlignment.Center;
        buttons.Children.Add(launch); buttons.Children.Add(more);
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(buttons, 1);
        top.Children.Add(title); top.Children.Add(buttons);

        // what is in it
        var about = new StackPanel { Spacing = 5 };
        about.Children.Add(Heading("About"));
        var src = c.Kind switch
        {
            Kind.Clean => "the game exactly as Steam has it; its own save folder",
            Kind.Release => $"release {c.RevampSource}, BepInEx {c.BepInEx}",
            Kind.Dev => $"dev build of commit {c.RevampSource}, BepInEx {c.BepInEx}",
            Kind.Test => $"test build of commit {c.RevampSource}, debug bridge on",
            Kind.Source => c.InstalledIdentity().Commit == c.Commit?.Sha
                ? $"{c.Commit?.Title}\n{c.Commit?.Date} · {c.SourceRef}" : c.SourceRef ?? SourceBuild.DefaultRef,
            _ => Env.Windows ? "Steam's game, BepInEx + save isolation only" : "the game exactly as Steam has it",
        };
        about.Children.Add(new TextBlock { Text = src, FontSize = 14, TextWrapping = TextWrapping.Wrap });
        if (c.HasRevamp) about.Children.Add(Muted(c.InstalledSourceLabel, 14));
        if (c.Kind == Kind.Source && newer.GetValueOrDefault(c.Name, c.NewerCommits ?? 0) is var n && n > 0)
            about.Children.Add(Muted($"{n} newer commit{(n == 1 ? "" : "s")} on {c.SourceRef}", 14));
        if (steamBuild != null && (c.GameBuildId != steamBuild || c.GameBranch != steamBranch))
        {
            var w = new TextBlock { Text = $"Steam has the {steamBranch ?? "unknown"} branch, build {steamBuild}: Update brings it over", FontSize = 14, TextWrapping = TextWrapping.Wrap };
            Res(w, TextBlock.ForegroundProperty, "Warn");
            about.Children.Add(w);
        }
        var size = Files.Human(c.SizeBytes) + (c.OwnBytes is { } o ? $" ({Files.Human(o)} of its own" + (c.Reflink ? ", the rest shared with Steam's)" : ")") : "");
        var when = c.LastLaunched is { } l ? $"last launched {l.ToLocalTime():d MMM yyyy, HH:mm}" : "never launched";
        about.Children.Add(Muted($"{c.GameLabel} · {size} · {when}", 14));
        about.Children.Add(Muted(Env.Windows ? c.Kind == Kind.Clean ? $"Saves: {c.UserData}; PlayerPrefs shared with Steam" : "Saves: its own UserData folder; registry settings per copy"
                               : c.Kind == Kind.Test && c.Compat != null && !c.Compat.StartsWith(c.Dir) ? "Saves: the tests' Proton prefix" : "Saves: its own Proton prefix", 14));
        if (!string.IsNullOrWhiteSpace(c.LaunchOptions))
        {
            var lo = Muted("Launch options: " + c.LaunchOptions, 14);
            lo.TextWrapping = TextWrapping.NoWrap; lo.TextTrimming = TextTrimming.CharacterEllipsis;
            ToolTip.SetTip(lo, c.LaunchOptions);
            about.Children.Add(lo);
        }

        var page = new StackPanel { Margin = new Thickness(24, 16, 24, 16), Spacing = 10 };
        var pad = new Thickness(18, 12);
        page.Children.Add(top);
        page.Children.Add(Card(about, pad));
        if (c.Kind == Kind.Source) page.Children.Add(Card(SourceControls(c, isRunning), pad));
        if (SecondAccount.Supported(c)) page.Children.Add(Card(SecondBox(c), pad));
        return new ScrollViewer { Content = page, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    /// <summary>A source copy's branch or commit, Build, and how it is built.</summary>
    Control SourceControls(CopyInfo c, bool isRunning)
    {
        bool free = !busy && !isRunning;
        var s = new StackPanel { Spacing = 6 };
        s.Children.Add(Heading("Build"));
        var row = Row();
        var reference = new TextBox { Text = c.SourceRef, Watermark = "branch or commit SHA", FontSize = 14, Width = 280, IsEnabled = free };
        var build = SmallButton("Build"); build.IsEnabled = free;
        ToolTip.SetTip(build, "fetches this branch or commit and builds it into the copy");
        build.Click += async (_, _) =>
        {
            var r = reference.Text?.Trim(); // read on the UI thread: the job runs on the thread pool
            await Job($"Building {c.Name}", log => new Builder(store, log).Build(c.Name, r));
        };
        row.Children.Add(reference); row.Children.Add(build);
        s.Children.Add(row);
        var auto = new CheckBox { Content = "Update to the newest commit before launching", IsChecked = c.UpdateBeforeLaunch, FontSize = 14, IsEnabled = free };
        auto.IsCheckedChanged += (_, _) => { c.UpdateBeforeLaunch = auto.IsChecked == true; c.Save(); };
        var player = new CheckBox { Content = "Player build", IsChecked = c.PlayerEdition, FontSize = 14, IsEnabled = free };
        ToolTip.SetTip(player, "what a release gives players, no developer settings, keys or overlays: built with RevampEdition=player at the next Build or launch; off: the full dev build");
        player.IsCheckedChanged += (_, _) => { c.PlayerEdition = player.IsChecked == true; c.Save(); };
        var ticks = new WrapPanel();
        auto.Margin = new Thickness(0, 0, 20, 0);
        ticks.Children.Add(auto); ticks.Children.Add(player);
        s.Children.Add(ticks);
        return s;
    }

    /// <summary>The card's ⋯ menu: everything but Launch.</summary>
    MenuFlyout CardMenu(CopyInfo c, bool isRunning, bool on2)
    {
        var menu = new MenuFlyout();
        MenuItem M(string header, Func<Task> act, bool enabled)
        {
            var m = new MenuItem { Header = header, IsEnabled = enabled };
            m.Click += async (_, _) => await act();
            return m;
        }
        bool free = !busy && !isRunning;
        var updateTip = c.Kind switch
        {
            Kind.Clean or Kind.Vanilla => "game files up to Steam's",
            Kind.Release => "game files up to Steam's, and the release again (or another one)",
            Kind.Source => "fetch the ref and build if its commit changed; game files up to Steam's",
            _ => "game files up to Steam's, and the checkout built again",
        };
        MenuItem update;
        if (c.Kind == Kind.Release && releases.Count > 0)
        {
            update = new MenuItem { Header = "Update", IsEnabled = free };
            update.Items.Add(M($"Keep {c.RevampVersion}", () => Update(c, null), true));
            update.Items.Add(new Separator());
            foreach (var r in releases.Take(10).Where(r => r.Version != c.RevampVersion))
                update.Items.Add(M($"Change to {r.Label}", () => Update(c, r.Version), true));
        }
        else update = M("Update", () => Update(c, null), free);
        ToolTip.SetTip(update, updateTip);
        menu.Items.Add(update);
        menu.Items.Add(M("Open folder", () => { OpenFolder(c.Dir); return Task.CompletedTask; }, true));
        var options = M("Launch options…", () => EditOptions(c), !busy);
        ToolTip.SetTip(options, "variables, a wrapper like gamemoderun %command%, and game arguments, as in Steam (used from the next launch)");
        menu.Items.Add(options);
        if (c.HasRevamp) menu.Items.Add(M($"Report a bug in {c.RevampVersion}…", () => ReportBug(c), !busy));
        menu.Items.Add(new Separator());
        var hide = M("Hide", () => { SetHidden(c, true); return Task.CompletedTask; }, free && !on2);
        ToolTip.SetTip(hide, "takes this card away without deleting anything (files, saves, settings stay); bring it back from Hidden in the bar on the left");
        menu.Items.Add(hide);
        menu.Items.Add(M("Remove…", () => Remove(c), free && !on2));
        return menu;
    }

    /// <summary>The same copy on a second Steam account, in a Sandboxie box (SecondAccount): start/stop and its monitor.</summary>
    Control SecondBox(CopyInfo c)
    {
        bool on = running2.Contains(c.Name);
        var s = new StackPanel { Spacing = 8 };
        s.Children.Add(Heading("Second Steam account"));
        if (SecondAccount.Behind(c) is { } behind)
        {
            var w = new TextBlock { FontSize = 14, TextWrapping = TextWrapping.Wrap,
                Text = $"Behind this copy: {behind}. " + (on ? "Stop it and launch it again to bring it up to date." : "Launching it on the 2nd account brings it up to date.") };
            Res(w, TextBlock.ForegroundProperty, "Warn");
            s.Children.Add(w);
        }
        if (sandboxie == null)
        {
            s.Children.Add(Muted("Install Sandboxie-Plus (sandboxie-plus.com) to run this copy a second time, on another Steam account.", 14));
            return s;
        }
        var row = Row();
        var launch = SmallButton(on ? "Stop" : "Launch on 2nd account");
        if (!on) launch.Classes.Add("accent");
        ToolTip.SetTip(launch, on ? "closes the second account's game at once (it doesn't save)"
            : $"mirrors this copy into its account2 folder and starts it in Sandboxie box {SecondAccount.Box} with that box's Steam (the first time, sign in there with the second account)");
        launch.IsEnabled = !busy;
        launch.Click += async (_, _) =>
        {
            if (on) await Job($"Stopping {c.Name} (2nd account)", log => { SecondAccount.Stop(c, log); return Task.CompletedTask; });
            else await Job($"Launching {c.Name} on the 2nd account", log => { SecondAccount.Launch(store, c, log, c.SecondMonitor); return Task.CompletedTask; });
        };
        row.Children.Add(launch);
        var monitor = new ComboBox { FontSize = 14, IsEnabled = !busy && !on, VerticalAlignment = VerticalAlignment.Center,
                                     ItemsSource = new[] { "Game's own screen", "Monitor 1", "Monitor 2", "Monitor 3", "Monitor 4" } };
        monitor.SelectedIndex = Math.Clamp(c.SecondMonitor, 0, 4);
        ToolTip.SetTip(monitor, "where the second game opens (borderless fullscreen)");
        monitor.SelectionChanged += (_, _) => { if (monitor.SelectedIndex >= 0 && monitor.SelectedIndex != c.SecondMonitor) { c.SecondMonitor = monitor.SelectedIndex; c.Save(); } };
        row.Children.Add(monitor);
        s.Children.Add(row);
        return s;
    }

    /// <summary>A bug in this copy's RevaMP version: typed here (the text is kept if the dialog closes), then the files
    /// for it are chosen and it is sent as an issue on the bug board (SendBug).</summary>
    async Task ReportBug(CopyInfo c)
    {
        var dlg = new Window { Title = "Report a bug in " + c.RevampVersion, Width = 560, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        Res(dlg, BackgroundProperty, "Card");
        var s = new StackPanel { Margin = new Thickness(20), Spacing = 12 };
        s.Children.Add(new TextBlock { Text = $"What's broken in {c.Name} ({c.RevampVersion})?", FontSize = 14, TextWrapping = TextWrapping.Wrap });
        var box = new TextBox
        {
            Watermark = "The first line becomes the title.", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            MinHeight = 120, MaxHeight = 260, FontSize = 14, Text = bugDrafts.GetValueOrDefault(c.Name, ""),
        };
        s.Children.Add(box);
        s.Children.Add(Muted(BugReportFiles.DescriptionNotice, 14));
        var next = Btn("Review bug report…", accent: true);
        ToolTip.SetTip(next, "choose files to keep privately, then send the description and build info to GitHub (Ctrl+Enter)");
        var cancel = Btn("Cancel");
        bool go = false;
        void Changed() => next.IsEnabled = !busy && !string.IsNullOrWhiteSpace(box.Text);
        Changed();
        box.TextChanged += (_, _) => Changed();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter && e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Control) && next.IsEnabled)
            { e.Handled = true; go = true; dlg.Close(); }
        };
        next.Click += (_, _) => { go = true; dlg.Close(); };
        cancel.Click += (_, _) => dlg.Close();
        var row = Row();
        row.HorizontalAlignment = HorizontalAlignment.Right;
        row.Children.Add(cancel); row.Children.Add(next);
        s.Children.Add(row);
        dlg.Content = s;
        dlg.Opened += (_, _) => { box.Focus(); box.CaretIndex = box.Text?.Length ?? 0; };
        await dlg.ShowDialog(this);
        bugDrafts[c.Name] = box.Text ?? "";
        if (go) await SendBug(c, box.Text ?? "");
    }

    // ---- New copy: a form in a card, as the launcher's Create page

    /// <summary>The branch box and Player build, shown while "Newest dev, built here" is picked.</summary>
    readonly WrapPanel sourceRow = new();

    Control NewCopyPage()
    {
        Res(sourceText, TextBlock.ForegroundProperty, "Muted");
        Res(estimateText, TextBlock.ForegroundProperty, "Muted");
        estimateText.VerticalAlignment = VerticalAlignment.Center;
        // the six kinds in two columns; under them only the choice's own box (the release, or the branch to build)
        var kinds = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto") };
        void Put(Control choice, int row, int col)
        {
            choice.Margin = new Thickness(0, 0, 16, 10);
            choice.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetRow(choice, row); Grid.SetColumn(choice, col);
            kinds.Children.Add(choice);
        }
        Put(Choice(rbClean, "Clean", "No BepInEx, no mods; its own saves"), 0, 0);
        Put(Choice(rbVanilla, "Vanilla", Env.Windows ? "No gameplay mods; BepInEx + own saves" : "The game alone, no mods"), 0, 1);
        Put(Choice(rbRelease, "Release", "BepInEx and a TLD RevaMP release"), 1, 0);
        Put(Choice(rbSource, "Newest dev, built here", "Builds a branch (needs Git and .NET)"), 1, 1);
        Put(Choice(rbDev, "Dev build", "This checkout as a dev build (bridge off)"), 2, 0);
        Put(Choice(rbTest, "Test", "This checkout's test build (bridge on)"), 2, 1);
        var source = sourceRow;
        ToolTip.SetTip(playerBox, "what a release gives players: no developer settings, keys or overlays");
        refBox.Margin = new Thickness(0, 0, 16, 4);
        source.Children.Add(refBox); source.Children.Add(playerBox);

        var make = new DockPanel();
        makeButton.Margin = new Thickness(0, 0, 16, 0);
        DockPanel.SetDock(makeButton, Dock.Left);
        var facts = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        estimateText.FontSize = 14; sourceText.FontSize = 14;
        facts.Children.Add(estimateText); facts.Children.Add(sourceText);
        make.Children.Add(makeButton); make.Children.Add(facts);

        var form = new StackPanel { Spacing = 8 };
        form.Children.Add(Heading("Name")); form.Children.Add(nameBox);
        form.Children.Add(new Border { Height = 4 });
        form.Children.Add(Heading("What goes in"));
        form.Children.Add(kinds);
        form.Children.Add(releaseBox);
        form.Children.Add(source);
        form.Children.Add(new Border { Height = 4 });
        form.Children.Add(make);

        var page = new StackPanel { Margin = new Thickness(24, 16, 24, 16), Spacing = 10 };
        page.Children.Add(Title1("New copy"));
        page.Children.Add(Card(form, new Thickness(18, 14)));
        return new ScrollViewer { Content = page, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    static Control Choice(RadioButton rb, string title, string sub)
    {
        var s = new StackPanel();
        s.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 15 });
        s.Children.Add(Muted(sub, 14));
        rb.Content = s;
        return rb;
    }

    // ---- Log

    Control LogPage()
    {
        var openRoot = SmallButton("Open the copies folder");
        openRoot.Click += (_, _) => OpenFolder(store.Root);
        Res(logBox, BackgroundProperty, "LogBg"); Res(logBox, BorderBrushProperty, "CardLine");
        logBox.Padding = new Thickness(12, 8);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(openRoot, Dock.Right);
        head.Children.Add(openRoot);
        head.Children.Add(Title1("Log"));
        var page = new DockPanel { Margin = new Thickness(28, 20, 28, 24) };
        DockPanel.SetDock(head, Dock.Top);
        page.Children.Add(head);
        page.Children.Add(logBox);
        return page;
    }

    // ---- state

    async Task Start()
    {
        Reload();
        if (Env.Windows && !TLDInstalls.Launcher.AnyGame())   // a swap left from a run this window didn't see end
            await Job("Checking the save folders", log => { Saves.ForThisMachine(store).Recover(log); return Task.CompletedTask; }, quiet: true);
        _ = LoadReleases();
        _ = Task.Run(Estimate);
        KindChanged();
    }

    async Task RefreshSource()
    {
        if (busy || fetchingSource || DateTime.UtcNow - sourceChecked < TimeSpan.FromMinutes(2)) return;
        fetchingSource = true;
        sourceChecked = DateTime.UtcNow;
        try
        {
            foreach (var c in store.List().Where(c => c.Kind == Kind.Source && !c.Hidden))
            {
                try { newer[c.Name] = await Task.Run(() => new SourceBuild(_ => { }).Newer(c)); }
                catch (UserError e) { Log("Source status: " + e.Message); }
            }
            Reload(force: true);
        }
        finally { fetchingSource = false; }
    }

    async Task LoadReleases()
    {
        try
        {
            var list = await Releases.List(log: Log);
            var cur = Releases.Current(list);
            Dispatcher.UIThread.Post(() =>
            {
                releases = list;
                releaseBox.ItemsSource = list.Select(r => r.Label + (r == cur && !r.Draft ? "  (what players install)" : "")).ToList();
                releaseBox.SelectedIndex = list.IndexOf(cur);
                releaseBox.PlaceholderText = null;
                KindChanged();
                Reload(force: true);
            });
        }
        catch (Exception e) when (e is UserError or HttpRequestException)
        {
            Dispatcher.UIThread.Post(() => { releaseBox.PlaceholderText = "no release list (offline?)"; Log("Release list: " + e.Message); });
        }
    }

    void Estimate()
    {
        string text;
        try
        {
            var (bytes, reflink) = new Builder(store, _ => { }).Estimate();
            text = reflink
                ? $"Game files: {Files.Human(bytes)}, shared with Steam's copy on this disk (reflink): a new copy takes only a few MB until Steam updates the game."
                : $"A full copy: about {Files.Human(bytes)} of game files" + (Env.Windows ? "." : ", plus its Proton prefix.");
        }
        catch (Exception e) when (e is UserError or IOException or UnauthorizedAccessException) { text = e.Message; }
        Dispatcher.UIThread.Post(() => estimateText.Text = text);
    }

    string signature = "";

    void Reload(bool force = false)
    {
        copies = store.List();
        running = copies.Where(TLDInstalls.Launcher.IsRunning).Select(c => c.Name).ToHashSet();
        running2 = copies.Where(c => SecondAccount.Supported(c) && SecondAccount.IsRunning(c)).Select(c => c.Name).ToHashSet();
        string? sourceError = null;
        try { steam ??= Steam.GameSource(); }
        catch (UserError e) { sourceError = e.Message; }
        (steamBuild, steamBranch) = steam != null ? Steam.BuildInfo(steam) : default;
        sourceText.Text = sourceError ?? (steam == null ? "Steam's game: not found" : null)
            ?? (Steam.Frozen ? $"The frozen game (TLD_GAME_SOURCE) is the {steamBranch ?? "unknown"} branch, build {steamBuild ?? "?"}: new copies are copies of it"
            : $"Steam has the {steamBranch ?? "unknown"} branch, build {steamBuild ?? "?"}: new copies are copies of it");
        rootText.Text = store.Root;
        var (ownBuild, ownBranch) = !Steam.Frozen ? (steamBuild, steamBranch) : Steam.FindGame() is { } own ? Steam.BuildInfo(own) : default;
        steamText.Text = steam == null ? "Steam's game: not found"
            : $"Steam's game: {ownBranch ?? "unknown"} branch, build {ownBuild ?? "?"} · Steam {(Steam.ClientRunning() ? "running" : "not running (start it to launch a copy)")}";
        if (Env.Windows) RefreshOverlay();
        var sig = string.Join("|", copies.Select(c => $"{c.Name}:{c.Kind}:{c.GameBranch}:{c.GameBuildId}:{c.Updated}:{c.LastLaunched}:{c.SizeBytes}:{running.Contains(c.Name)}:{running2.Contains(c.Name)}:{c.LaunchOptions}:{c.Hidden}:{(c.HasRevamp ? c.InstalledSourceLabel : "")}:{(SecondAccount.Supported(c) ? SecondAccount.Behind(c) : "")}")) + $"|{busy}|{steamBranch}|{steamBuild}|{releases.Count}";
        if (dragging) return;   // the rows stay as they are until the drop
        if (!force && sig == signature) return;
        signature = sig;
        copyList.Children.Clear();
        copyNav.Clear();
        // a hidden copy that is running keeps its row, so it can always be stopped
        var shown = copies.Where(c => !c.Hidden || running.Contains(c.Name) || running2.Contains(c.Name)).ToList();
        foreach (var c in shown) copyList.Children.Add(CopyItem(c));
        if (!shown.Any(c => c.Name == selected)) selected = shown.FirstOrDefault()?.Name;
        var hidden = copies.Where(c => c.Hidden).ToList();
        hiddenButton.IsVisible = hidden.Count > 0;
        hiddenButton.Content = $"Hidden copies ({hidden.Count}) ▾";
        hiddenButton.IsEnabled = !busy;
        var menu = new MenuFlyout();
        foreach (var c in hidden)
        {
            var item = new MenuItem { Header = $"Show {c.Name}  ·  {(c.HasRevamp ? "TLD RevaMP " + c.RevampVersion : c.KindLabel)}" + (c.LastLaunched is { } l ? $"  ·  last launched {l.ToLocalTime():d MMM yyyy}" : "") };
            item.Click += (_, _) => SetHidden(c, false);
            menu.Items.Add(item);
        }
        if (hidden.Count > 1)
        {
            menu.Items.Add(new Separator());
            var all = new MenuItem { Header = "Show all" };
            all.Click += (_, _) => { foreach (var c in hidden) SetHidden(c, false, reload: false); Reload(force: true); };
            menu.Items.Add(all);
        }
        hiddenButton.Flyout = menu;
        emptyText.Text = copies.Count == 0 ? "No copies yet" : "Every copy is hidden";
        emptyText.IsVisible = shown.Count == 0;
        hiddenButton.Content = $"Hidden ({hidden.Count}) ▾";
        Go(current);   // the page again, with what changed
    }

    void KindChanged()
    {
        releaseBox.IsEnabled = releaseBox.IsVisible = rbRelease.IsChecked == true;
        refBox.IsEnabled = playerBox.IsEnabled = rbSource.IsChecked == true;
        sourceRow.IsVisible = rbSource.IsChecked == true;   // the branch box and Player build together
        // a name to start from, while the box holds one of these suggestions (or nothing)
        var suggestions = new[] { "clean", "vanilla", "release", "dev", "test", "source", "player" }.Concat(releases.Select(r => "release-" + r.Version)).ToHashSet();
        if (nameBox.Text is { Length: > 0 } now && !suggestions.Any(x => now == x || now.StartsWith(x + "-"))) return;
        string baseName = rbSource.IsChecked == true ? (playerBox.IsChecked == true ? "player" : "source") : rbClean.IsChecked == true ? "clean" : rbVanilla.IsChecked == true ? "vanilla" : rbDev.IsChecked == true ? "dev" : rbTest.IsChecked == true ? "test"
                        : releaseBox.SelectedIndex >= 0 && releaseBox.SelectedIndex < releases.Count ? "release-" + releases[releaseBox.SelectedIndex].Version : "release";
        var name = baseName;
        for (int i = 2; store.Get(name) != null; i++) name = $"{baseName}-{i}";
        nameBox.Text = name;
    }

    void Log(string line)
    {
        void Add()
        {
            logBox.Text = (logBox.Text is { Length: > 0 } t ? t + "\n" : "") + $"{DateTime.Now:HH:mm:ss}  {line}";
            logBox.CaretIndex = logBox.Text.Length;
            if (line.TrimStart().StartsWith('✗') && current != Page.Log) logDot.IsVisible = true;
        }
        if (Dispatcher.UIThread.CheckAccess()) Add(); else Dispatcher.UIThread.Post(Add);
    }

    void Status(string text, bool failed = false)
    {
        statusText.Text = text;
        Res(statusText, TextBlock.ForegroundProperty, failed ? "Warn" : "Text");
        statusRow.IsVisible = text.Length > 0;
    }

    /// <summary>One job at a time: its steps go to the log, a failure is shown as it is (the Log page opens).</summary>
    async Task Job(string title, Func<Action<string>, Task> work, bool quiet = false)
    {
        if (busy) return;
        busy = true; Reload(force: true);
        makeButton.IsEnabled = false;
        if (!quiet) Status(title + "…");
        progress.IsVisible = true;
        if (!quiet) Log($"── {title}");
        bool failed = false;
        try
        {
            await Task.Run(() => work(Log));
            Status(quiet ? "" : title + ": done");
        }
        catch (UserError e) when (e.Message.Trim().Length > 0) { Log("✗ " + e.Message); Status(title + ": failed", failed = true); }
        catch (Exception e)
        {
            // Every failure says what it was: an exception with a blank message showed only "✗" before.
            Log("✗ " + Failure.Describe(e));
            Log("  (full details: " + Failure.Record(title, e) + ")");
            Status(title + ": failed", failed = true);
        }
        finally
        {
            busy = false; progress.IsVisible = false; makeButton.IsEnabled = true;
            newer.Clear(); sourceChecked = DateTime.MinValue;
            Reload(force: true);
        }
        if (failed) Go(Page.Log);
    }

    // ---- actions

    async Task MakeClicked()
    {
        var name = nameBox.Text?.Trim() ?? "";
        Kind kind = rbSource.IsChecked == true ? Kind.Source : rbClean.IsChecked == true ? Kind.Clean : rbVanilla.IsChecked == true ? Kind.Vanilla : rbDev.IsChecked == true ? Kind.Dev : rbTest.IsChecked == true ? Kind.Test : Kind.Release;
        string? version = kind == Kind.Release && releaseBox.SelectedIndex >= 0 && releaseBox.SelectedIndex < releases.Count ? releases[releaseBox.SelectedIndex].Version : null;
        if (kind == Kind.Release && version == null && releases.Count > 0) { Status("Choose a release first", failed: true); return; }
        var reference = kind == Kind.Source ? refBox.Text?.Trim() : null;
        bool player = kind == Kind.Source && playerBox.IsChecked == true;   // read on the UI thread
        await Job($"Making {name}", log => new Builder(store, log).Make(name, kind, version, reference, player));
        if (store.Get(name) != null && current == Page.New) Go(Page.Copy, name);   // made: its page
        nameBox.Text = ""; KindChanged();
    }

    /// <summary>For --render: make a vanilla copy through the New copy page, as a click would.</summary>
    internal Task MakeForRender(string name)
    {
        rbVanilla.IsChecked = true; nameBox.Text = name;
        return MakeClicked();
    }

    Task Update(CopyInfo c, string? version) => Job($"Updating {c.Name}", log => new Builder(store, log).Update(c.Name, version));

    async Task Launch(CopyInfo c)
    {
        await Job($"Launching {c.Name}", log =>
        {
            TLDInstalls.Launcher.Launch(store, c, log, onExit: () => Dispatcher.UIThread.Post(() =>
            {
                Log($"'{c.Name}' closed");
                Reload(force: true);
            }));
            return Task.CompletedTask;
        });
    }

    /// <summary>The copy's launch options, like Steam's Properties → Launch options: one line, checked as it is typed.</summary>
    internal Window OptionsDialog(CopyInfo c, Action<string?> saved)
    {
        var dlg = new Window { Title = $"Launch options: {c.Name}", Width = 620, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        Res(dlg, BackgroundProperty, "Card");
        var s = new StackPanel { Margin = new Thickness(22), Spacing = 12 };
        s.Children.Add(new TextBlock { Text = $"Launch options for '{c.Name}'", FontSize = 18, FontWeight = FontWeight.SemiBold });
        s.Children.Add(Muted("Written like Steam's. NAME=VALUE at the start sets a variable. " +
            (Env.Windows ? "Anything else goes to the game as arguments. (Wrappers around %command% work on Linux only.)"
                         : "Words before %command% wrap the game, words after it are the game's arguments; without %command% the whole line is arguments."), 13));
        var box = new TextBox { Text = c.LaunchOptions ?? "", Watermark = Env.Windows ? "-screen-fullscreen 0 -screen-width 1280" : "PROTON_LOG=1 gamemoderun %command% -screen-fullscreen 0",
                                FontFamily = new FontFamily("Cascadia Mono,Consolas,DejaVu Sans Mono,Liberation Mono,monospace"), FontSize = 14 };
        s.Children.Add(box);
        var examples = Muted(Env.Windows
            ? "Examples: -screen-fullscreen 0 · -screen-width 1920 -screen-height 1080 · -popupwindow · -force-d3d11"
            : "Examples: gamemoderun %command% · mangohud %command% · PROTON_LOG=1 %command% · WINEDLLOVERRIDES=\"dxgi=n,b\" %command% · -screen-fullscreen 0", 12);
        s.Children.Add(examples);
        var preview = Muted("", 14);
        var problem = new TextBlock { FontSize = 14, TextWrapping = TextWrapping.Wrap };
        Res(problem, TextBlock.ForegroundProperty, "Warn");
        s.Children.Add(preview); s.Children.Add(problem);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = Btn("Cancel"); cancel.Click += (_, _) => dlg.Close();
        var save = Btn("Save", accent: true);
        void Check()
        {
            try
            {
                var o = TLDInstalls.LaunchOptions.Parse(box.Text);
                if (Env.Windows && o.Wrapper.Count > 0) throw new UserError($"a wrapper around %command% ({o.Wrapper[0]}) works on Linux only");
                preview.Text = o.IsEmpty ? "No launch options: the game starts as it is." : "Starts with " + (c.HasRevamp && !Env.Windows && o.Variables.Any(kv => kv.Key == "WINEDLLOVERRIDES")
                    ? o.Describe() + " (winhttp=n,b is kept for BepInEx)" : o.Describe()) + (running.Contains(c.Name) ? ". Used from the next launch." : "");
                problem.Text = "";
                save.IsEnabled = true;
            }
            catch (UserError e)
            {
                problem.Text = e.Message.Replace("launch options: ", "");
                save.IsEnabled = false;
            }
            preview.IsVisible = save.IsEnabled; problem.IsVisible = !save.IsEnabled;
        }
        void Save()
        {
            if (!save.IsEnabled) return;
            saved(string.IsNullOrWhiteSpace(box.Text) ? null : box.Text.Trim());
            dlg.Close();
        }
        Check();
        box.TextChanged += (_, _) => Check();
        box.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { e.Handled = true; Save(); } };
        save.Click += (_, _) => Save();
        row.Children.Add(cancel); row.Children.Add(save);
        s.Children.Add(row);
        dlg.Content = s;
        dlg.Opened += (_, _) => { box.Focus(); box.CaretIndex = box.Text?.Length ?? 0; };
        return dlg;
    }

    /// <summary>For --render --options NAME: the copy's launch options dialog, shown without waiting for it.</summary>
    internal Window OptionsForRender(string name, string? text)
    {
        var c = store.Need(name);
        if (text != null) c.LaunchOptions = text;
        var dlg = OptionsDialog(c, _ => { });
        dlg.Show(this);
        return dlg;
    }

    async Task EditOptions(CopyInfo c)
    {
        await OptionsDialog(c, line =>
        {
            var now = store.Get(c.Name) ?? c;   // the copy as it is on disk now (a job may have saved it meanwhile)
            now.LaunchOptions = line;
            now.Save();
            Log(line == null ? $"'{c.Name}': launch options cleared" : $"'{c.Name}': launch options {line}");
            Reload(force: true);
        }).ShowDialog(this);
    }

    /// <summary>Hide a copy's card, or show it again: only its copy.json changes.</summary>
    void SetHidden(CopyInfo c, bool hidden, bool reload = true)
    {
        try
        {
            store.SetHidden(c.Name, hidden);
            Log(hidden ? $"'{c.Name}' hidden (nothing deleted; Hidden in the bar on the left brings it back)" : $"'{c.Name}' shown again");
        }
        catch (Exception e) when (e is UserError or IOException or UnauthorizedAccessException) { Log("✗ " + e.Message); }
        if (reload) Reload(force: true);
    }

    async Task Remove(CopyInfo c)
    {
        var what = $"This deletes {c.Dir}: its game files" + (Env.Windows ? " and its saves" : c.Compat != null && c.Compat.StartsWith(c.Dir) ? ", its Proton prefix and the saves in it" : "") +
                   (c.Compat != null && !c.Compat.StartsWith(c.Dir) ? $". The tests' prefix ({c.Compat}) stays." : ".");
        if (!await Confirm($"Remove '{c.Name}'?", what, "Remove")) return;
        await Job($"Removing {c.Name}", log => { new Builder(store, log).Remove(c.Name); return Task.CompletedTask; });
    }

    async Task SendBug(CopyInfo c, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var messages = new List<string>();
        var files = await Task.Run(() => BugReportFiles.Discover(c, messages.Add));
        var dlg = new Window { Title = "Report a bug", Width = 620, Height = 650, MinWidth = 420, MinHeight = 400, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        Res(dlg, BackgroundProperty, "Card");
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(22) };
        var intro = new StackPanel { Spacing = 10, Margin = new Thickness(0, 0, 0, 12) };
        intro.Children.Add(new TextBlock { Text = "Choose files for this bug (local zip, up to 100 MB)", FontSize = 18, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        intro.Children.Add(Muted(BugReportFiles.Notice, 14));
        intro.Children.Add(Muted(BugReportFiles.Contents, 14));
        intro.Children.Add(Muted(BugReportFiles.DescriptionNotice, 14));
        layout.Children.Add(intro);
        var list = new StackPanel { Spacing = 6 };
        var ticks = new List<(ReportFile File, CheckBox Tick)>();
        foreach (var file in files)
        {
            var tick = new CheckBox { Content = Muted(file.Label, 14), IsChecked = file.Selected, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            ticks.Add((file, tick)); list.Children.Add(tick);
        }
        if (files.Count == 0) list.Children.Add(Muted("No marks, report zips or play logs found. You can still send the bug description.", 14));
        foreach (var message in messages) list.Children.Add(Muted(message, 14));
        var scroll = new ScrollViewer { Content = list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetRow(scroll, 1); layout.Children.Add(scroll);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var cancel = Btn("Cancel"); cancel.Click += (_, _) => dlg.Close(false); row.Children.Add(cancel);
        var send = Btn("Keep files privately and send issue", accent: true); send.Click += (_, _) => dlg.Close(true); row.Children.Add(send);
        Grid.SetRow(row, 2); layout.Children.Add(row); dlg.Content = layout;
        if (!await dlg.ShowDialog<bool>(this)) return;
        var selected = ticks.Where(t => t.Tick.IsChecked == true).Select(t => t.File).ToList();
        string? url = null;
        await Job($"Sending a bug report for {c.RevampVersion}", async log =>
        {
            var telemetry = BugReportFiles.Pack(c, text, selected, log);
            if (telemetry != null) Dispatcher.UIThread.Post(() => OpenFolder(Path.GetDirectoryName(telemetry.Path)!));
            url = await BugReports.Send(c, text, log, telemetry);
        });
        if (url != null) { bugDrafts.Remove(c.Name); Reload(force: true); Status("Bug report sent: " + url); }
    }

    // ---- Steam's overlay: copies start through Steam once The Long Drive's launch option there starts TLD Copies

    readonly TextBlock overlayText = new() { FontSize = 14, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel overlayButtons = new() { Orientation = Orientation.Horizontal, Spacing = 8 };

    Control OverlayRow()
    {
        Res(overlayText, TextBlock.ForegroundProperty, "Muted");
        var copy = SmallButton("Copy the launch option");
        ToolTip.SetTip(copy, "then paste it in Steam: The Long Drive → Properties → General → Launch options");
        copy.Click += async (_, _) =>
        {
            if (SteamLaunch.WindowExe() is not { } exe) { Log("✗ TLDCopies.exe isn't next to this program, so Steam can't start it"); return; }
            if (Clipboard != null) await Clipboard.SetTextAsync(SteamLaunch.OptionLine(exe));
            Log("Copied: " + SteamLaunch.OptionLine(exe) + " — paste it in Steam as The Long Drive's launch option");
        };
        var open = SmallButton("Open in Steam");
        ToolTip.SetTip(open, "The Long Drive's properties in Steam, where the launch option goes");
        open.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo($"steam://gameproperties/{Steam.AppId}") { UseShellExecute = true })?.Dispose(); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Log("✗ couldn't open Steam: " + e.Message); }
        };
        var setUp = SmallButton("Set it up");
        setUp.Classes.Add("accent");
        ToolTip.SetTip(setUp, "sets The Long Drive's launch option in Steam for you: Steam closes and starts again");
        setUp.Click += async (_, _) =>
        {
            if (!await Confirm("Start copies through Steam?",
                    "Copies you launch here then get Steam's overlay (Shift+Tab), show as The Long Drive in Steam and count towards its playtime. " +
                    "Play in Steam still starts Steam's own game.\n\nSteam closes and starts again to save the change (close any game first). " +
                    "Its settings file is backed up first.", "Restart Steam and set it up")) return;
            await Job("Setting up Steam's overlay for copies", log => { SteamSetup.Set(true, log); return Task.CompletedTask; });
        };
        overlayOff.Click += async (_, _) =>
        {
            if (!await Confirm("Stop starting copies through Steam?",
                    "Copies then start directly again, without Steam's overlay. Any game arguments in the launch option stay.\n\nSteam closes and starts again to save the change.",
                    "Restart Steam and turn it off")) return;
            await Job("Turning off Steam's overlay for copies", log => { SteamSetup.Set(false, log); return Task.CompletedTask; });
        };
        ToolTip.SetTip(overlayOff, "removes TLD Copies from The Long Drive's launch option in Steam: Steam closes and starts again");
        overlayButtons.Children.Add(setUp);
        overlayButtons.Children.Add(copy);
        overlayButtons.Children.Add(open);
        var s = Row();
        s.Children.Add(overlayText);
        s.Children.Add(overlayButtons);
        s.Children.Add(overlayOff);
        return s;
    }

    readonly Button overlayOff = SmallButton("Turn off");

    void RefreshOverlay()
    {
        bool ready = SteamLaunch.Ready(out var why);
        var exe = SteamLaunch.WindowExe();
        overlayText.Text = ready ? "Steam overlay (Shift+Tab): on · copies start through Steam"
            : exe == null ? "Steam overlay (Shift+Tab): off · needs TLDCopies.exe next to this program"
            : $"Steam overlay (Shift+Tab): off · {why}";
        overlayButtons.IsVisible = !ready && exe != null;
        overlayOff.IsVisible = ready;
        foreach (var b in overlayButtons.Children.OfType<Button>().Append(overlayOff)) b.IsEnabled = !busy;
    }

    void OpenFolder(string dir)
    {
        try { Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Log("✗ couldn't open " + dir + ": " + e.Message); }
    }

    async Task ChangeRoot()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "The folder for the copies", AllowMultiple = false });
        if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } path) return;
        Env.SaveRoot(path);
        store = new Store(path);
        Log($"Copies folder: {path}");
        _ = Task.Run(Estimate);
        Reload(force: true);
    }

    async Task<bool> Confirm(string title, string text, string? yes)
    {
        var dlg = new Window { Title = title, Width = 460, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        Res(dlg, BackgroundProperty, "Card");
        var s = new StackPanel { Margin = new Thickness(22), Spacing = 14 };
        s.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeight.SemiBold });
        s.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 14 });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = Btn(yes == null ? "OK" : "Cancel");
        cancel.Click += (_, _) => dlg.Close(false);
        row.Children.Add(cancel);
        if (yes != null)
        {
            var ok = Btn(yes, accent: true);
            ok.Click += (_, _) => dlg.Close(true);
            row.Children.Add(ok);
        }
        s.Children.Add(row);
        dlg.Content = s;
        return await dlg.ShowDialog<bool>(this);
    }
}
