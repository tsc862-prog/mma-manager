using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using MmaManager.Wpf.Mvvm;
using MmaManager.Wpf.ViewModels;

namespace MmaManager.Wpf.Shell;

/// <summary>A toast in the desktop's notification corner (auto-expires).</summary>
public sealed class Toast
{
    public required string Glyph { get; init; }
    public required string Title { get; init; }
    public string Body { get; init; } = "";
    public ICommand? ClickCommand { get; internal set; }
    public ICommand? DismissCommand { get; internal set; }
}

/// <summary>
/// One installed "app" on the desktop shell: an id, a launcher face (glyph +
/// title), a default floating size, and a factory for its screen — the same
/// UserControls the sidebar shell hosts as tabs.
/// </summary>
public sealed class AppSpec
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Glyph { get; init; }
    public required Func<Control> Create { get; init; }
    /// <summary>World-research app (blue accent) vs your-promotion app (org accent).</summary>
    public bool IsWorld { get; init; }
    public double W { get; init; } = 1180;
    public double H { get; init; } = 720;

    /// <summary>
    /// The most a first-open window grows to on a big desk (a comfortable reading size, not the whole screen).
    /// W and H stay the floor: a small desk opens it as it always has.
    /// </summary>
    public double MaxW { get; init; } = 1760;
    public double MaxH { get; init; } = 1120;

    /// <summary>The app's own accent colour (title-bar identity, taskbar underline).</summary>
    public string Accent { get; init; } = "#E8B23A";

    /// <summary>Opens floating in the middle of the desk (the briefing), even in harness renders.</summary>
    public bool Centered { get; init; }
}

/// <summary>A running app window on the desktop: position, size, stacking, state.</summary>
public sealed class OpenWindow : ObservableObject
{
    public OpenWindow(AppSpec spec, Control content)
    {
        Spec = spec;
        Content = content;
        _w = spec.W;
        _h = spec.H;
        AccentBrush = Freeze(spec.Accent);
    }

    public AppSpec Spec { get; }
    public Control Content { get; }
    public string Title => Spec.Title;
    public string Glyph => Spec.Glyph;
    public bool IsWorld => Spec.IsWorld;

    /// <summary>The app's accent, frozen once per window.</summary>
    public System.Windows.Media.Brush AccentBrush { get; }

    private static System.Windows.Media.Brush Freeze(string hex)
    {
        var b = new System.Windows.Media.SolidColorBrush(
            (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    private double _x, _y, _w, _h;
    public double X { get => _x; set => Set(ref _x, value); }
    public double Y { get => _y; set => Set(ref _y, value); }
    public double W { get => _w; set => Set(ref _w, Math.Max(360, value)); }
    public double H { get => _h; set => Set(ref _h, Math.Max(220, value)); }

    /// <summary>
    /// The size a centred panel had before a small desk squeezed it (null = not squeezed):
    /// it grows back to this, and this, not the squeezed size, is what gets remembered.
    /// </summary>
    public double? FullW { get; internal set; }
    public double? FullH { get; internal set; }
    public void Unsqueeze() { FullW = null; FullH = null; }
    internal double KeepW => FullW ?? W;
    internal double KeepH => FullH ?? H;

    /// <summary>Opened before the desk knew its size: the cascade slot to place it at once it does (null = placed).</summary>
    internal int? PendingPlace { get; set; }

    private int _z;
    public int Z { get => _z; set => Set(ref _z, value); }

    private bool _isActive;
    public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }

    private bool _isMinimized;
    public bool IsMinimized { get => _isMinimized; set => Set(ref _isMinimized, value); }

    private bool _isMaximized;   // apps open floating; maximize is a click away
    public bool IsMaximized { get => _isMaximized; set => Set(ref _isMaximized, value); }

    // Wired by the desktop when the window opens.
    public ICommand? CloseCommand { get; internal set; }
    public ICommand? MinimizeCommand { get; internal set; }
    public ICommand? MaximizeCommand { get; internal set; }
    internal Action<OpenWindow>? OnActivate { get; set; }

    /// <summary>Bring-to-front + focus (any mouse-down on the window).</summary>
    public void Activate() => OnActivate?.Invoke(this);
}

/// <summary>
/// The pseudo-OS shell: the desktop's installed apps (launcher icons + start
/// menu) and the windows currently running on it. Windows are singletons per
/// app — launching an open app restores and focuses it.
/// </summary>
public sealed class DesktopViewModel : ObservableObject
{
    private int _zCounter;

    public DesktopViewModel()
    {
        var apps = new AppSpec[]
        {
            new() { Id = "home", Title = "Dashboard", Glyph = "🏠", Accent = "#E8B23A", Create = () => new Views.HomeView() },
            new() { Id = "briefing", Title = "Briefing", Glyph = "📋", Accent = "#F2C46D", Create = () => new Views.BriefingView(), W = 1160, H = 780, Centered = true },
            new() { Id = "roster", Title = "Roster", Glyph = "🥊", Accent = "#D97B4F", Create = () => new Views.RosterView() },
            new() { Id = "book", Title = "Book Event", Glyph = "🎟", Accent = "#D64550", Create = () => new Views.BookingView(), W = 1420 },
            new() { Id = "planner", Title = "Planner", Glyph = "📅", Accent = "#5FB3C9", Create = () => new Views.PlannerView(), W = 1320, H = 820 },
            new() { Id = "contracts", Title = "Contracts", Glyph = "✍", Accent = "#C9A94F", Create = () => new Views.ContractsView(), W = 1380 },
            new() { Id = "finance", Title = "Finance", Glyph = "💰", Accent = "#57C97E", Create = () => new Views.FinanceView() },
            new() { Id = "media", Title = "Media", Glyph = "📡", Accent = "#B06BD8", Create = () => new Views.MediaView(), W = 1240, H = 760 },
            new() { Id = "org", Title = "HQ", Glyph = "🏛", Accent = "#9C93C9", Create = () => new Views.OrgView(), W = 1400 },
            new() { Id = "inbox", Title = "Inbox", Glyph = "✉", Accent = "#E0A23C", Create = () => new Views.InboxView(), W = 980, H = 640, MaxW = 1320 },
            new() { Id = "notes", Title = "Notes", Glyph = "📝", Accent = "#E2D276", Create = () => new Views.NotesView(), W = 1020, H = 660, MaxW = 1320 },
            new() { Id = "fighters", Title = "Fighters", Glyph = "📇", Accent = "#7FA6C9", IsWorld = true, Create = () => new Views.FightersView() },
            new() { Id = "fighter", Title = "Fighter Profile", Glyph = "👤", Accent = "#82AEE8", IsWorld = true, Create = () => new Views.FighterProfileView(), W = 1380 },
            new() { Id = "orgs", Title = "Organizations", Glyph = "🏢", Accent = "#A98FD9", IsWorld = true, Create = () => new Views.OrgsView(), W = 1420 },
            new() { Id = "rankings", Title = "Rankings", Glyph = "🏆", Accent = "#C9606B", IsWorld = true, Create = () => new Views.RankingsView() },
            new() { Id = "worldrankings", Title = "World Rankings", Glyph = "🌐", Accent = "#4C8DE0", IsWorld = true, Create = () => new Views.WorldRankingsView(), W = 1040, MaxW = 1320 },
            new() { Id = "events", Title = "Events", Glyph = "🎫", Accent = "#6FC4B4", IsWorld = true, Create = () => new Views.EventsView(), W = 1420 },
            new() { Id = "news", Title = "News", Glyph = "📰", Accent = "#4C8DE0", IsWorld = true, Create = () => new Views.NewsView() },
            new() { Id = "map", Title = "World Map", Glyph = "🗺", Accent = "#6FC4B4", IsWorld = true, Create = () => new Views.WorldMapView() },
            new() { Id = "camps", Title = "Camps", Glyph = "🏋", Accent = "#8FBF6E", IsWorld = true, Create = () => new Views.CampsView() },
        };
        foreach (var app in apps)
            (app.IsWorld ? WorldApps : PromotionApps).Add(app);
        _houseApps = PromotionApps.ToList();

        OpenCommand = new RelayCommand<AppSpec>(a => { if (a is not null) Open(a.Id); });
        TaskbarClickCommand = new RelayCommand<OpenWindow>(w =>
        {
            if (w is null) return;
            if (w.IsActive && !w.IsMinimized) w.IsMinimized = true;
            else Focus(w);
        });
    }

    /// <summary>The DataContext stamped on every launched screen (the shell's
    /// MainViewModel) — inside an app window the inherited context is the
    /// window state, not the game, so screens must be pointed home explicitly.</summary>
    public object? ScreenContext { get; set; }

    // The Story So Far: an Origins world's history. Installed only while one is loaded, so today's
    // desktop never shows it.
    private readonly AppSpec _story = new()
    {
        Id = "story", Title = "The Story So Far", Glyph = "📜", Accent = "#D9B26F", IsWorld = true,
        Create = () => new Views.StoryView(), W = 1240, H = 800,
    };

    /// <summary>Install or remove the Story So Far app (and close it when a modern world loads).</summary>
    public void ShowStoryApp(bool show)
    {
        bool has = WorldApps.Contains(_story);
        if (show && !has) WorldApps.Insert(0, _story);
        else if (!show && has)
        {
            WorldApps.Remove(_story);
            if (Windows.FirstOrDefault(w => w.Spec.Id == "story") is { } open) Close(open);
        }
    }

    // --- Watching from ringside (an Origins world with no house of the player's) ---------------------
    private readonly List<AppSpec> _houseApps;

    private readonly AppSpec _ringside = new()
    {
        Id = "ringside", Title = "Ringside", Glyph = "🔔", Accent = "#E8B23A",
        Create = () => new Views.RingsideView(), W = 1500, H = 860,
    };

    private readonly AppSpec _tryout = new()
    {
        Id = "tryout", Title = "Open Tryout", Glyph = "📣", Accent = "#E8B23A",
        Create = () => new Views.TryoutView(), W = 1040, H = 560, Centered = true,
    };

    /// <summary>Apps that make sense while watching: the player's notes (a shortlist of names to sign one day).</summary>
    private static readonly HashSet<string> WatchingApps = new() { "notes" };

    private bool _observing;
    /// <summary>True while the player has no promotion: Ringside replaces the house's apps.</summary>
    public bool Observing => _observing;

    /// <summary>"YOUR PROMOTION", or "RINGSIDE" while watching (the launcher's first section).</summary>
    public string PromotionSectionTitle => _observing ? "RINGSIDE" : "YOUR PROMOTION";

    /// <summary>
    /// Switch the launcher between watching (Ringside and the notes only; every app that needs a house of the
    /// player's is closed and taken off the desk) and running a house (the full set back, in its usual order).
    /// </summary>
    public void SetObserving(bool observing)
    {
        if (observing == _observing && PromotionApps.Contains(observing ? _ringside : _houseApps[0])) return;
        _observing = observing;
        var want = observing
            ? new[] { _ringside }.Concat(_houseApps.Where(a => WatchingApps.Contains(a.Id))).ToList()
            : _houseApps.ToList();
        // (The tryout panel goes too when he is back to watching: a ringside save loaded over a founded career.)
        foreach (var open in Windows.Where(w => !want.Contains(w.Spec) && !w.Spec.IsWorld && (observing || w.Spec != _tryout)).ToList()) Close(open);
        PromotionApps.Clear();
        foreach (var a in want) PromotionApps.Add(a);
        OnPropertyChanged(nameof(Observing));
        OnPropertyChanged(nameof(PromotionSectionTitle));
    }

    /// <summary>Is the free open tryout still on offer (set by the shell): its launcher stays on the desk while it is.</summary>
    public Func<bool>? TryoutOffered { get; set; }

    /// <summary>Put the Open Tryout app on the desk (a founded house's one free tryout is still to call) or take it off.</summary>
    public void ShowTryoutApp(bool show)
    {
        bool has = PromotionApps.Contains(_tryout);
        if (show && !has) PromotionApps.Insert(Math.Min(1, PromotionApps.Count), _tryout);
        else if (!show && has && !Windows.Any(w => w.Spec == _tryout)) PromotionApps.Remove(_tryout);
    }

    /// <summary>Launcher sections: your promotion's apps, then the world-research ones.</summary>
    public ObservableCollection<AppSpec> PromotionApps { get; } = new();
    public ObservableCollection<AppSpec> WorldApps { get; } = new();

    /// <summary>Running windows, in the order they were opened (the taskbar order).</summary>
    public ObservableCollection<OpenWindow> Windows { get; } = new();

    public ICommand OpenCommand { get; }
    public ICommand TaskbarClickCommand { get; }

    /// <summary>Launch (or restore) an app by id.</summary>
    public void Open(string id)
    {
        // While watching, the house's front page and its briefing are Ringside.
        if (_observing && id is "home" or "briefing") id = "ringside";
        BeforeOpen?.Invoke(id);
        if (Windows.FirstOrDefault(w => w.Spec.Id == id) is { } existing)
        {
            Focus(existing);
            return;
        }

        var spec = PromotionApps.Concat(WorldApps).FirstOrDefault(a => a.Id == id);
        if (spec is null) return;

        var content = spec.Create();
        if (ScreenContext is not null) content.DataContext = ScreenContext;
        int slot = Windows.Count % 8;
        var win = new OpenWindow(spec, content)
        {
            X = 46 + slot * 26,
            Y = 26 + slot * 24,
            // Harness renders keep apps full-bleed so screenshots review cleanly
            // (a centred app is a panel on the desk, not a full-bleed screen).
            // (--renderreadable opens them as a player gets them: floating.)
            IsMaximized = MainViewModel.HeadlessAutoBoot && !OpenAsPlayer && !spec.Centered,
        };
        if (spec.Centered && !Area.IsEmpty && Area.Width > 0)
        {
            win.W = Math.Min(spec.W, Area.Width - 16);
            win.H = Math.Min(spec.H, Area.Height - 16);
            win.X = Math.Max(8, (Area.Width - win.W) / 2);
            win.Y = Math.Max(8, (Area.Height - win.H) / 2);
        }
        // Reopen where it lived last time (never in harness renders — the
        // machine's remembered layout must not leak into screenshots).
        if (!MainViewModel.HeadlessAutoBoot && _layout.TryGetValue(id, out var last))
        {
            win.X = Math.Max(0, last.X);
            win.Y = Math.Max(0, last.Y);
            win.W = last.W;
            win.H = last.H;
            win.IsMaximized = last.Max;
        }
        else if (!spec.Centered && !win.IsMaximized)
        {
            // First open: a generous share of the desk. Before the desk has laid out its size is
            // unknown, so the window waits at its own size and is placed when the size arrives.
            if (HasArea(Area)) PlaceNew(win, slot, Area);
            else win.PendingPlace = slot;
        }
        FitToArea(win);
        win.CloseCommand = new RelayCommand(() => Close(win));
        win.MinimizeCommand = new RelayCommand(() => win.IsMinimized = true);
        win.MaximizeCommand = new RelayCommand(() => { win.IsMaximized = !win.IsMaximized; Focus(win); });
        win.OnActivate = Focus;
        Windows.Add(win);
        Focus(win);
    }

    /// <summary>Harness only: open apps floating, the way a player first gets them (renders otherwise maximise them).</summary>
    internal static bool OpenAsPlayer;

    /// <summary>Called with an app's id each time it is opened or brought back (lets a screen refresh first).</summary>
    public Action<string>? BeforeOpen { get; set; }

    /// <summary>The desk's current size (set by the main window); empty until it has laid out.</summary>
    public System.Windows.Size Area
    {
        get => _area;
        set
        {
            _area = value;
            // Same floor as FitToArea: a desk this small (minimised, mid-layout) moves nothing.
            if (!HasArea(value)) return;
            // Apps opened before the desk knew its size take their first-open place now.
            foreach (var w in Windows.Where(w => w.PendingPlace is not null).ToList())
            {
                if (!w.IsMaximized) { PlaceNew(w, w.PendingPlace!.Value, value); FitToArea(w); }
                w.PendingPlace = null;
            }
            // A centred panel (the briefing) stays whole when the desk shrinks under it (the
            // fight-night bar arriving, a smaller window) and grows back to the size it had
            // when the desk grows again. The squeezed size is never what gets remembered.
            foreach (var w in Windows.Where(w => w.Spec.Centered && !w.IsMaximized))
            {
                double wantW = w.KeepW, wantH = w.KeepH;
                double fitW = Math.Min(wantW, value.Width - 16), fitH = Math.Min(wantH, value.Height - 16);
                if (fitW == w.W && fitH == w.H && w.X + w.W <= value.Width - 8 && w.Y + w.H <= value.Height - 8) continue;
                bool squeezed = fitW < wantW || fitH < wantH;
                w.W = fitW;
                w.H = fitH;
                w.FullW = squeezed ? wantW : null;
                w.FullH = squeezed ? wantH : null;
                w.Y = Math.Max(8, Math.Min(w.Y, value.Height - w.H - 8));
                w.X = Math.Max(8, Math.Min(w.X, value.Width - w.W - 8));
            }
            // A floating app that the desk no longer holds (a bigger text size, a smaller main window)
            // slides back onto it, and only shrinks if it is bigger than the whole desk.
            foreach (var w in Windows.Where(w => !w.Spec.Centered && !w.IsMaximized && w.PendingPlace is null))
            {
                if (w.X + w.W <= value.Width && w.Y + w.H <= value.Height) continue;
                w.X = Math.Max(0, Math.Min(w.X, value.Width - w.W - 8));
                w.Y = Math.Max(0, Math.Min(w.Y, value.Height - w.H - 8));
                FitToArea(w);
            }
        }
    }
    private System.Windows.Size _area = System.Windows.Size.Empty;

    /// <summary>The desktop icons' two columns down the left of the desk (MainWindow's icon panel, with its margin).</summary>
    private const double IconsWidth = 214;

    private static bool HasArea(System.Windows.Size a) => !a.IsEmpty && a.Width >= 640 && a.Height >= 420;

    /// <summary>
    /// A first-open window's place on a desk with room to spare: about four fifths of the desk's width
    /// and nearly all its height, never smaller than the app's own size nor bigger than its reading
    /// maximum, centred and lightly cascaded (the desktop icons on the left stay in reach on a wide desk).
    /// Where the desk has no room to grow it (a 1366 x 768 screen) nothing changes: the app's own size at
    /// the old cascade spot, then FitToArea as before.
    /// </summary>
    internal static void PlaceNew(OpenWindow win, int slot, System.Windows.Size area)
    {
        var spec = win.Spec;
        double w = Math.Min(Math.Max(spec.W, Math.Round(area.Width * 0.8)), spec.MaxW);
        double h = Math.Min(Math.Max(spec.H, area.Height - 40), spec.MaxH);
        if (w <= spec.W && h <= spec.H) return;
        win.W = w;
        win.H = h;
        // Clear of the desktop icons when the desk is wide enough, else centred. (A cascaded window
        // that would spill off the right or bottom is trimmed by FitToArea.)
        double x = IconsWidth + w + 8 <= area.Width ? Math.Max(IconsWidth, Math.Round((area.Width - w) / 2)) : Math.Round((area.Width - w) / 2);
        win.X = Math.Max(8, x + slot * 26);
        win.Y = Math.Max(8, Math.Min(Math.Round((area.Height - h) / 2), 20) + slot * 24);
    }

    /// <summary>
    /// Keep a floating window on the desk: a 1420-wide app opened on a 1366
    /// screen (or a layout remembered from a bigger monitor) shrinks to fit
    /// instead of running off the edge.
    /// </summary>
    public void FitToArea(OpenWindow win)
    {
        if (Area.IsEmpty || Area.Width <= 0 || Area.Height <= 0) return;
        const double edge = 8;
        win.W = Math.Min(win.W, Area.Width - win.X - edge);
        if (win.W < 640) { win.X = Math.Max(0, Area.Width - 640 - edge); win.W = Math.Min(640, Area.Width - edge); }
        win.H = Math.Min(win.H, Area.Height - win.Y - edge);
        if (win.H < 420) { win.Y = Math.Max(0, Area.Height - 420 - edge); win.H = Math.Min(420, Area.Height - edge); }
    }

    /// <summary>The sidebar shell's tab indexes, spoken as desktop apps — so every
    /// internal navigation works identically under either shell.</summary>
    public void OpenForTab(int tab)
    {
        string? id = tab switch
        {
            Tab.Home => "home",
            Tab.MyRoster => "roster",
            Tab.BookEvent => "book",
            Tab.Contracts => "contracts",
            Tab.Finance => "finance",
            Tab.Media => "media",
            Tab.Org => "org",
            Tab.Inbox => "inbox",
            Tab.Notes => "notes",
            Tab.Orgs => "orgs",
            Tab.Fighters => "fighters",
            Tab.Fighter => "fighter",
            Tab.Rankings => "rankings",
            Tab.WorldRankings => "worldrankings",
            Tab.Events => "events",
            Tab.News => "news",
            Tab.WorldMap => "map",
            Tab.Camps => "camps",
            Tab.Planner => "planner",
            Tab.Briefing => "briefing",
            _ => null,
        };
        if (id is not null) Open(id);
    }

    public void Close(OpenWindow w)
    {
        _layout[w.Spec.Id] = new WindowRect(w.X, w.Y, w.KeepW, w.KeepH, w.IsMaximized);
        Windows.Remove(w);
        // The tryout's launcher outlives its window only while the tryout is still to call (closed with the X too).
        if (w.Spec == _tryout) ShowTryoutApp(TryoutOffered?.Invoke() ?? false);
        if (w.IsActive && Windows.Count > 0)
            Focus(Windows.OrderByDescending(x => x.Z).First());
    }

    // --- Window-layout memory (per app, persisted across sessions) -----------
    private sealed record WindowRect(double X, double Y, double W, double H, bool Max);

    private static readonly string LayoutPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MmaManager", "desktop-layout.json");

    private readonly Dictionary<string, WindowRect> _layout = LoadLayout();

    private static Dictionary<string, WindowRect> LoadLayout()
    {
        try
        {
            if (File.Exists(LayoutPath))
                return JsonSerializer.Deserialize<Dictionary<string, WindowRect>>(File.ReadAllText(LayoutPath)) ?? new();
        }
        catch { /* a broken layout file must never block the shell */ }
        return new();
    }

    /// <summary>Write the remembered layouts (open windows included) to disk.</summary>
    public void SaveLayout()
    {
        try
        {
            foreach (var w in Windows)
                _layout[w.Spec.Id] = new WindowRect(w.X, w.Y, w.KeepW, w.KeepH, w.IsMaximized);
            Directory.CreateDirectory(Path.GetDirectoryName(LayoutPath)!);
            File.WriteAllText(LayoutPath, JsonSerializer.Serialize(_layout));
        }
        catch { }
    }

    // --- Toasts (the notification corner) ------------------------------------
    public ObservableCollection<Toast> Toasts { get; } = new();

    /// <summary>Pop a notification; it expires on its own, or opens something on click.</summary>
    public void Notify(string glyph, string title, string body = "", Action? onClick = null)
    {
        var toast = new Toast { Glyph = glyph, Title = title, Body = body };
        toast.DismissCommand = new RelayCommand(() => Toasts.Remove(toast));
        toast.ClickCommand = new RelayCommand(() => { onClick?.Invoke(); Toasts.Remove(toast); });
        Toasts.Add(toast);
        while (Toasts.Count > 3) Toasts.RemoveAt(0);   // never a wall of toast
        if (!MainViewModel.HeadlessAutoBoot)
            try { System.Media.SystemSounds.Asterisk.Play(); } catch { }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
        timer.Tick += (_, _) => { timer.Stop(); Toasts.Remove(toast); };
        timer.Start();
    }

    /// <summary>Bring to front, un-minimize, and mark active.</summary>
    public void Focus(OpenWindow w)
    {
        w.IsMinimized = false;
        w.Z = ++_zCounter;
        foreach (var other in Windows) other.IsActive = other == w;
    }
}
