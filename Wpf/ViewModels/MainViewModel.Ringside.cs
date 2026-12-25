using System.Windows.Input;
using MmaManager.Core.Model;
using MmaManager.Core.Sim.Generation.Origins;
using MmaManager.Core.Sim.Living;
using MmaManager.Wpf.Mvvm;

namespace MmaManager.Wpf.ViewModels;

/// <summary>
/// Watching from ringside (Origins, no house of the player's: <see cref="World.HasPlayer"/> false) and the
/// step from the seats to running a house: the spectator's clock (week, month, three months, to the next chapter,
/// each stopping early on the sport's big moments and saying why), founding a promotion through
/// <see cref="PlayerFounding"/>, and the walk to its one free open tryout and its first night. The tick itself is
/// the sim's, unchanged (<see cref="WorldTick.AdvanceWeeksStoppingForPlayer"/>, a week at a time).
/// Today's world can be watched too (<c>WorldBuilder.Options.ModernObserver</c>): the same clock (week, month, three
/// months; no chapters), stopping early when a house opens, folds or is bought, and saying which belts changed hands.
/// A watcher of today's sport can found his own house too, on any day, through <see cref="ModernFounding"/>: the
/// founding window's today form, then the doors-open moment, and the desk turns from a watcher's to an owner's in place.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>The longest "to the next chapter" skip runs before it stops anyway (five years).</summary>
    public const int ChapterSkipWeeks = 52 * 5;

    /// <summary>The player has no promotion: the world is watched from ringside.</summary>
    public bool IsObserving => _world is { HasPlayer: false };

    /// <summary>Watching the young sport (Origins): the story's chapters, and a house of his own to found when he likes.</summary>
    public bool IsWatchingOrigins => _world is { HasPlayer: false, Mode: WorldMode.Origins };

    /// <summary>Watching today's sport: no chapters; a house of his own through <see cref="ModernFounding"/> when he likes.</summary>
    public bool IsWatchingToday => _world is { HasPlayer: false } w && w.Mode != WorldMode.Origins;

    /// <summary>What a three-month skip stops early for, in words (the taskbar's tooltip).</summary>
    public string QuarterTip => IsWatchingToday
        ? "Thirteen weeks; stops early if a house opens, folds or is bought"
        : "Thirteen weeks; stops early if a chapter turns or a house opens or folds";

    /// <summary>Whose read the scout number on a profile is: his scouts', or (watching) the public one.</summary>
    public string ScoutTip => IsObserving
        ? "The public read: what the sport can see of him from his record and his fights. Nobody scouts for you" + (IsWatchingToday ? "." : " yet.")
        : "Your scouts' read — the truth may differ until they're proven";

    /// <summary>What the player is told when something needs a house he doesn't have.</summary>
    internal string NoHouseLine => IsWatchingToday
        ? "You are watching from ringside: there is no promotion of yours to sign or book for. Found one from Ringside to sign or book fighters."
        : "You don't run a promotion yet: found one from Ringside to sign or book fighters.";

    /// <summary>Ringside: the observer's home.</summary>
    public RingsideViewModel Ringside { get; } = new();

    /// <summary>The founded house's one free open tryout.</summary>
    public TryoutViewModel Tryout { get; } = new();

    public ICommand AdvanceQuarterCommand { get; private set; } = null!;
    public ICommand AdvanceChapterCommand { get; private set; } = null!;
    public ICommand FoundPromotionCommand { get; private set; } = null!;

    /// <summary>
    /// Is an open tryout on offer today: the free founding one of a house he founded, or the recurring one any of his
    /// houses gets when it is short of men (a founding house of the sport only ever the second). The sim decides
    /// (<see cref="PlayerFounding.TryoutOptions"/>); the app is on the desk only while this holds or its window is open.
    /// </summary>
    private bool TryoutApplies =>
        _world is { Mode: WorldMode.Origins, HasPlayer: true } w && w.Get(w.PlayerPromotion) is { Defunct: false }
        && PlayerFounding.TryoutOptions(w, w.CurrentDate).Available;

    private void WireRingside()
    {
        AdvanceQuarterCommand = new RelayCommand(() => AdvanceWatching(13, toChapter: false), () => IsObserving && !IsSkipping);
        AdvanceChapterCommand = new RelayCommand(() => AdvanceWatching(ChapterSkipWeeks, toChapter: true), () => IsWatchingOrigins && !IsSkipping);
        FoundPromotionCommand = new RelayCommand(FoundPromotion, () => IsObserving && !IsSkipping);
        StopSkipCommand = new RelayCommand(() => _stopSkip = true, () => IsSkipping);
        Ringside.FoundCommand = FoundPromotionCommand;
        // The young sport's history lives in the Story So Far; today's lives in the news.
        Ringside.OpenStoryCommand = new RelayCommand(() => Desktop.Open(IsWatchingToday ? "news" : "story"));
        Ringside.OpenOrgsCommand = new RelayCommand(() => Desktop.Open("orgs"));
        Ringside.WatchNightCommand = new RelayCommand<int>(WatchNight);
        Tryout.OnChanged = () =>
        {
            RefreshAll();
            Autosave();
            StatusText = Tryout.Signed.Count == 0
                ? "The open tryout is done, and nobody signed. The free-agent market is where the fighters are."
                : Tryout.JustHeldFree
                    ? $"The open tryout signed {Tryout.Signed.Count} local men. Book your first night when you're ready."
                    : $"The open tryout signed {Tryout.Signed.Count} local {(Tryout.Signed.Count == 1 ? "man" : "men")}. Put them on your next card.";
        };
        Briefing.OpenTryout = () => { if (TryoutApplies) Desktop.Open("tryout"); };
        Tryout.BookCommand = new RelayCommand(() => { CloseTryout(); NavigateTo(Tab.BookEvent); });
        Tryout.LaterCommand = new RelayCommand(CloseTryout);
        Desktop.TryoutOffered = () => TryoutApplies;
        var before = Desktop.BeforeOpen;
        Desktop.BeforeOpen = id =>
        {
            before?.Invoke(id);
            if (_world is null) return;
            if (id == "ringside" && IsObserving) Ringside.Attach(_world);
            if (id == "tryout") Tryout.Attach(_world);
        };
    }

    private void CloseTryout()
    {
        if (Desktop.Windows.FirstOrDefault(w => w.Spec.Id == "tryout") is { } win) Desktop.Close(win);   // (Close re-checks the launcher)
    }

    // ------------------------------------------------------------------ the spectator's clock

    // --- a skip in progress (the window stays alive: the loop yields to the dispatcher between weeks)
    private bool _isSkipping, _stopSkip, _closingDown;
    /// <summary>A ringside skip is running: advancing, founding, saving, loading and New Game wait for it.</summary>
    public bool IsSkipping
    {
        get => _isSkipping;
        private set { if (Set(ref _isSkipping, value)) System.Windows.Input.CommandManager.InvalidateRequerySuggested(); }
    }
    private string _skipProgress = "";
    /// <summary>"Watching… March 1996  ·  23 weeks".</summary>
    public string SkipProgress { get => _skipProgress; private set => Set(ref _skipProgress, value); }
    /// <summary>Ends the running skip at the end of the current week.</summary>
    public ICommand StopSkipCommand { get; private set; } = null!;

    /// <summary>Harness hook: show the taskbar as it reads mid-skip (headless runs never yield, so it can't be caught live).</summary>
    internal void ShowSkipStateForHarness(string progress) { IsSkipping = true; SkipProgress = progress; }

    /// <summary>Harness hook: called after each week of a skip with the weeks done (lets a smoke run press Stop mid-skip).</summary>
    internal Action<int>? SkipProbe { get; set; }

    /// <summary>
    /// The window is closing: end any running skip where it stands (between two weeks, so the world is whole),
    /// keep that world in the autosave, and let the paused loop never touch the closed screens again.
    /// </summary>
    internal void EndSkipForClose()
    {
        if (!IsSkipping) return;
        _stopSkip = true;
        _closingDown = true;
        Autosave();
    }

    /// <summary>
    /// Run time from the seats, a week at a time, up to <paramref name="weeks"/>: stop at the end of any week in
    /// which a chapter fired or a house opened or folded, so he never skips past the moment he might want to step
    /// in. "To the next chapter" stops on those too, or after <see cref="ChapterSkipWeeks"/> with nothing.
    /// Ringside then says why the clock stopped. Every week is the sim's own single week, run on this (the UI)
    /// thread in order; between weeks the loop yields
    /// to the dispatcher so the window stays alive, shows progress and can be stopped (harness runs never yield).
    /// </summary>
    private async void AdvanceWatching(int weeks, bool toChapter)
    {
        if (_world is not { } w || !IsObserving || IsSkipping) return;
        if (NightBroken) { StatusText = NightBrokenLine; return; }
        if (toChapter && !IsWatchingOrigins) return;   // today's sport has no chapters to run to
        Moments.Reset();
        StatusText = "";
        var startedOn = w.CurrentDate;
        int chaptersBefore = w.Era.Chapters.Count;
        var liveBefore = w.Promotions.Values.Where(p => !p.Defunct).Select(p => p.Id).ToHashSet();
        int events = 0, fights = 0, ran = 0;
        List<string> moments = new();
        string? headline = null, detail = null;
        bool stoppedByHand = false;
        _stopSkip = false;
        IsSkipping = weeks > 1;
        try
        {
            while (ran < weeks)
            {
                var r = _tick.AdvanceWeeksStoppingForPlayer(w, 1);
                events += r.EventsRun; fights += r.Fights; ran++;
                if (BigMoments(w, chaptersBefore, liveBefore, moments, out headline, out detail)) break;
                SkipProbe?.Invoke(ran);
                if (_stopSkip) { stoppedByHand = ran < weeks; break; }
                if (IsSkipping)
                {
                    SkipProgress = $"Watching…  {w.CurrentDate:MMMM yyyy}  ·  {ran} week{(ran == 1 ? "" : "s")}";
                    if (!HeadlessAutoBoot) await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                    if (_closingDown || _world != w) return;   // the window closed (or the world went) while we waited
                    if (_stopSkip) { stoppedByHand = true; break; }
                }
            }
        }
        finally
        {
            if (!_closingDown) { IsSkipping = false; SkipProgress = ""; }
        }

        LastAdvance = $"Advanced to {w.CurrentDate:d MMM yyyy}: {events} night{(events == 1 ? "" : "s")}, {fights} fight{(fights == 1 ? "" : "s")}.";
        RefreshAll();
        Autosave();

        // Today's sport: the belts that changed hands over the span go in the banner (they never stop the clock).
        bool today = IsWatchingToday;
        string belts = today ? BeltsLine(w, startedOn) : "";
        if (today && detail is not null && belts.Length > 0) detail = belts + " " + detail;
        string quiet = today
            ? (belts.Length > 0 ? belts + " No house opened, folded or was bought." : "No belt changed hands, and no house opened, folded or was bought.")
            : "Nothing that changes the shape of the sport: no new chapter, no house opened or closed.";

        if (stoppedByHand && moments.Count == 0)
        {
            Ringside.Stop = new RingsideStop($"YOU STOPPED THE CLOCK  ·  {w.CurrentDate:d MMMM yyyy}  ·  AFTER {Later(ran)}".ToUpperInvariant(),
                events == 0 ? "A quiet stretch: no nights." : $"{events} night{(events == 1 ? "" : "s")}, {fights} fight{(fights == 1 ? "" : "s")}.",
                today ? quiet : "Nothing that changed the shape of the sport so far: no new chapter, no house opened or closed.", Big: false);
            StatusText = $"You stopped the clock after {Later(ran)}.";
            Desktop.Open("ringside");
            return;
        }

        bool early = moments.Count > 0 && ran < weeks;
        string span = toChapter ? Span(ran) : weeks switch { 1 => "The week", 4 => "The month", 13 => "Three months", _ => Span(ran) };
        RingsideStop stop;
        if (moments.Count > 0)
        {
            bool chapter = moments.Any(m => !m.StartsWith("open:", StringComparison.Ordinal) && !m.StartsWith("fold:", StringComparison.Ordinal));
            string kicker = toChapter
                ? chapter ? $"THE NEXT CHAPTER  ·  {w.CurrentDate:d MMMM yyyy}  ·  {Later(ran)} LATER"
                          : $"TIME STOPPED BEFORE THE NEXT CHAPTER  ·  {w.CurrentDate:d MMMM yyyy}  ·  AFTER {Later(ran)}"
                : early ? $"TIME STOPPED EARLY  ·  {w.CurrentDate:d MMMM yyyy}  ·  AFTER {Later(ran)}"
                : $"{span} IS UP  ·  {w.CurrentDate:d MMMM yyyy}";
            stop = new RingsideStop(kicker.ToUpperInvariant(), headline!, detail!, Big: true);
            StatusText = $"▶ Time stopped: {headline}";
        }
        else if (toChapter)
        {
            stop = new RingsideStop($"FIVE YEARS ON  ·  {w.CurrentDate:d MMMM yyyy}".ToUpperInvariant(),
                "Five years, and no new chapter.",
                $"{events} nights and {fights} fights went by without a turn in the story. The clock stops here so you can look around.", Big: false);
            StatusText = "Five years went by without a new chapter. The clock stops here so you can look around.";
        }
        else
        {
            stop = new RingsideStop($"{span.ToUpperInvariant()} IS UP  ·  {w.CurrentDate:d MMMM yyyy}".ToUpperInvariant(),
                events == 0 ? "A quiet stretch: no nights." : $"{events} night{(events == 1 ? "" : "s")}, {fights} fight{(fights == 1 ? "" : "s")}.",
                quiet, Big: false);
            StatusText = today
                ? $"{span} is up: {events} night{(events == 1 ? "" : "s")}." + (belts.Length > 0 ? " " + belts : "")
                : $"{span} is up: nothing that changes the shape of the sport.";
        }
        Ringside.Stop = stop;
        Desktop.Open("ringside");
    }

    /// <summary>The week's big moments since the clock started (chapters told, houses opened or folded); true when any.</summary>
    private static bool BigMoments(World w, int chaptersBefore, HashSet<PromotionId> liveBefore, List<string> moments,
        out string? headline, out string? detail)
    {
        moments.Clear();
        headline = detail = null;
        var lines = new List<string>();
        // The first moment is the headline (a chapter is told in full on Ringside below it, so the banner only names
        // it); the rest go in the detail.
        foreach (var rec in w.Era.Chapters.Skip(chaptersBefore))
            if (OriginsStory.View(w, rec) is { } ch)
            {
                moments.Add(ch.Key);
                lines.Add($"A new chapter: {ch.Title}.");
            }
        foreach (var p in w.Promotions.Values.Where(p => !p.Defunct && !liveBefore.Contains(p.Id)).OrderBy(p => p.Id.Value))
        {
            moments.Add($"open:{p.Id.Value}");
            string where = p.HomeCity is { } hc && w.Get(hc) is { } c ? c.Name : "a new city";
            lines.Add($"{p.Name} opens in {where}" + (string.IsNullOrWhiteSpace(p.OwnerName) ? "." : $": {p.OwnerName}'s house."));
        }
        foreach (var id in liveBefore.OrderBy(i => i.Value))
            if (w.Get(id) is { Defunct: true } gone)
            {
                moments.Add($"fold:{id.Value}");
                // Bought by a bigger house (the sport's own headline says so), or simply gone.
                lines.Add(RingsideViewModel.BuyerOf(w, gone) is { } buyer
                    ? $"{buyer.Name} has bought {gone.Name}: its belts retire with the banner."
                    : $"{gone.Name} has closed its doors: one house fewer in the sport.");
            }
        if (moments.Count == 0) return false;
        headline = lines[0];
        var rest = lines.Skip(1);
        // A watcher can found a house of his own in either world: the call is on Ringside.
        rest = rest.Append(w.Mode == WorldMode.Origins
            ? "If you mean to be part of what comes next, Found your promotion is on the right."
            : "If you would rather run one than watch, Found your promotion is on Ringside.");
        detail = string.Join(" ", rest);
        return true;
    }

    /// <summary>
    /// The belts that changed hands since <paramref name="since"/> (read off the titles' own lineages, the biggest
    /// houses first): "3 belts changed hands: Ana Ruiz won the AFC women's flyweight belt; …" (or "was awarded the
    /// vacant …" when no title bout that day crowned him). Empty when none did.
    /// </summary>
    internal static string BeltsLine(World w, DateOnly since)
    {
        var won = w.Titles.Values
            .SelectMany(t => t.Lineage.Where(r => r.WonOn > since).Select(r => (Title: t, Reign: r)))
            .Select(x => (x.Title, x.Reign, House: w.Get(x.Title.Promotion), Champ: w.Get(x.Reign.Champion)))
            .Where(x => x.House is { Defunct: false } && x.Champ is not null)
            .OrderByDescending(x => x.House!.Prestige.Value).ThenBy(x => x.Reign.WonOn).ThenBy(x => x.Title.Id.Value)
            .ToList();
        if (won.Count == 0) return "";
        // "Won" only when a title bout that day crowned him; a vacated belt handed to the top contender
        // (Lifecycle.VacateBelt) was awarded, not won.
        var fought = w.Events.Values.Where(e => e.Status == EventStatus.Completed && e.Date > since)
            .SelectMany(e => e.Card.Where(f => f.IsTitleFight && f.Outcome?.Winner is not null)
                .Select(f => (e.Promotion, f.Outcome!.Winner!.Value, e.Date)))
            .ToHashSet();
        var named = won.Take(2).Select(x =>
            $"{x.Champ!.FullName} {(fought.Contains((x.Title.Promotion, x.Champ.Id, x.Reign.WonOn)) ? "won the" : "was awarded the vacant")} "
            + $"{x.House!.Abbreviation} {FighterRow.TitleDivision(w, x.Title, x.Champ.Sex).ToLowerInvariant()} belt");
        return (won.Count == 1 ? "A belt changed hands: " : $"{won.Count} belts changed hands: ")
               + string.Join("; ", named) + (won.Count > 2 ? $"; {won.Count - 2} more in the news." : ".");
    }

    /// <summary>"one week", "3 weeks", "5 months", "2 years".</summary>
    private static string Later(int weeks) => weeks switch
    {
        <= 1 => "one week",
        < 8 => $"{weeks} weeks",
        < 52 => $"{Math.Max(2, (int)Math.Round(weeks / 4.33))} months",
        < 104 => "a year",
        _ => $"{weeks / 52} years",
    };

    private static string Span(int weeks) => weeks switch
    {
        <= 1 => "The week",
        < 8 => $"{weeks} weeks",
        < 52 => $"{Math.Max(2, (int)Math.Round(weeks / 4.33))} months",
        _ => weeks / 52 == 1 ? "A year" : $"{weeks / 52} years",
    };

    /// <summary>The sticky note while watching: where you are, the next night, the one thing to do.</summary>
    private void RingsideNotes()
    {
        DeskNotes.Add("watching from ringside");
        var next = _world.Events.Values.Where(e => e.Status == EventStatus.Scheduled && e.Date >= _world.CurrentDate)
            .OrderBy(e => e.Date).ThenBy(e => e.Id.Value).FirstOrDefault();
        if (IsWatchingToday)
        {
            // Today's calendar is full of hall shows: the note names the next night at one of the big houses.
            var big = _world.Promotions.Values.Where(p => !p.Defunct).OrderByDescending(p => p.Prestige.Value).ThenBy(p => p.Id.Value)
                .Take(RingsideViewModel.TodayHouses).Select(p => p.Id).ToHashSet();
            next = _world.Events.Values.Where(e => e.Status == EventStatus.Scheduled && e.Date >= _world.CurrentDate && big.Contains(e.Promotion))
                .OrderBy(e => e.Date).ThenBy(e => e.Id.Value).FirstOrDefault();
        }
        if (next is not null)
            DeskNotes.Add($"{next.Name}: {Math.Max(0, next.Date.DayNumber - _world.CurrentDate.DayNumber)} days out");
        DeskNotes.Add("found your promotion when you're ready");
    }

    /// <summary>
    /// Watch a finished night back in the fight-night window, bout by bout: the tale of the tape, the stats and the
    /// judges' cards as they were stored. Read-only (the card is in the books); the round-by-round commentary is only
    /// kept for a night as it is run, so a replay has the results without the call.
    /// </summary>
    private void WatchNight(int eventId)
    {
        if (_world?.Get(new EventId(eventId)) is not { Status: EventStatus.Completed } ev || ev.Card.Count == 0 || ev.Format == EventFormat.Tournament) return;
        Watch.Load(_world, ev, replay: true);
        if (HeadlessAutoBoot) return;   // harness runs drive Watch directly (no window to show)
        var win = new WatchWindow { DataContext = this };
        if (System.Windows.Application.Current?.MainWindow is { IsLoaded: true } owner) win.Owner = owner;
        Watch.Start();
        win.ShowDialog();
        Watch.Pause();
    }

    /// <summary>Harness hook: load a finished night into the broadcast as the Ringside "Watch" button does.</summary>
    internal void WatchNightForHarness(int eventId) => WatchNight(eventId);

    // ------------------------------------------------------------------ founding

    private void FoundPromotion()
    {
        if (_world is null || !IsObserving || IsSkipping || HeadlessAutoBoot) return;
        if (IsWatchingToday)
        {
            var today = new ModernFoundingViewModel(_world);
            var tw = new FoundPromotionWindow(today);
            if (System.Windows.Application.Current?.MainWindow is { IsLoaded: true } o) tw.Owner = o;
            if (tw.ShowDialog() != true || today.Result is null) return;
            AfterFoundingToday(today.Result);
            return;
        }
        var vm = new FoundingViewModel(_world);
        var win = new FoundPromotionWindow(vm);
        if (System.Windows.Application.Current?.MainWindow is { IsLoaded: true } owner) win.Owner = owner;
        if (win.ShowDialog() != true || vm.Founded is null) return;
        AfterFounding(vm.Founded);
    }

    /// <summary>
    /// A watcher of today's sport has just founded his house (<see cref="ModernFounding.Found"/>): the desk turns
    /// from a watcher's to an owner's in place. Ringside and its clock go, the house's apps come back on the desk and
    /// the taskbar (RefreshAll re-raises every IsObserving-derived binding, swaps the launcher and re-reads every
    /// screen through his house: the scout reads become his scouts'), the commands re-check, the Dashboard opens, the
    /// welcome letter is in the inbox, the autosave carries on, and the doors-open moment shows his house and what
    /// to do next.
    /// </summary>
    internal void AfterFoundingToday(ModernFoundingResult r)
    {
        Ringside.Stop = null;
        Moments.Reset();
        Briefing.Reset();
        Tryout.Welcome = "";
        RefreshAll();
        Autosave();
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        Desktop.Open("home");
        var w = _world;
        Moments.Show(FoundingMoment.For(w, r, tab => new RelayCommand(() => { Moments.Dismiss(); NavigateTo(tab); })));
        bool late = PlayerFounding.LateInYear(w.CurrentDate);
        StatusText = $"{r.Promotion.Name} is open. Sign your founding class, then book your first card."
                     + (late ? " The owner's targets start on 1 January." : "");
    }

    /// <summary>
    /// A house now exists: the full desktop comes back (RefreshAll), the briefing starts fresh, and the player is
    /// walked straight to his one free open tryout, which points on to booking his first night.
    /// </summary>
    internal void AfterFounding(Promotion promo)
    {
        Ringside.Stop = null;
        Moments.Reset();
        Briefing.Reset();
        RefreshAll();
        Autosave();
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        var w = _world;
        bool late = PlayerFounding.LateInYear(w.CurrentDate);
        string where = promo.HomeCity is { } hc && w.Get(hc) is { } c ? c.Name : "its new home";
        Tryout.Welcome = $"{promo.Name} is open for business in {where}, with {promo.Balance} in the bank and nobody signed. "
                       + (late ? $"There's too little of {w.CurrentDate.Year} left to judge you on it: the owner's targets start on 1 January. " : "")
                       + "First, fighters.";
        Desktop.Open("home");
        Desktop.Open("tryout");
        StatusText = $"{promo.Name} is open. Call your free open tryout, then book your first night."
                   + (late ? " The owner's targets start on 1 January." : "");
    }
}
