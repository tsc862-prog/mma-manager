using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using MmaManager.Wpf.Art;
using MmaManager.Core.Model;
using MmaManager.Core.Sim.Booking;
using MmaManager.Core.Sim.Living;
using MmaManager.Persistence;
using MmaManager.Wpf.Mvvm;
using RetentionService = MmaManager.Core.Sim.Contracts.RetentionService;
using OfferMarket = MmaManager.Core.Sim.Contracts.OfferMarket;
using Lifers = MmaManager.Core.Sim.Contracts.Lifers;
using MarketingService = MmaManager.Core.Sim.Org.MarketingService;

namespace MmaManager.Wpf.ViewModels;

/// <summary>
/// Tab indexes for the main TabControl — the single source of truth, matching
/// the TabItem order in MainWindow.xaml. Your-promotion tabs first (gold),
/// then the disabled WORLD divider, then the world-research tabs (blue).
/// </summary>
public static class Tab
{
    public const int Home = 0, MyRoster = 1, BookEvent = 2, Contracts = 3, Finance = 4, Org = 5, Inbox = 6;
    // 7 = the disabled "WORLD" section header. (The broadcast is not a tab —
    // watching a card opens the fight-night WatchWindow.)
    public const int Fighters = 8, Fighter = 9, Rankings = 10, WorldRankings = 11, Events = 12, News = 13, WorldMap = 14, Camps = 15;
    // Desktop-only apps (never had sidebar tabs).
    public const int Notes = 16;
    public const int Media = 17;   // the Media desk: rights deals + the in-house platform
    public const int Orgs = 18;    // the Organizations pages (every promotion in the sport)
    public const int Planner = 19; // the calendar: your cards, your deadlines, the world's announced cards
    public const int Briefing = 20; // the Monday briefing: why the clock stopped, the fix, what happened, what's next
}

/// <summary>
/// The whole application state for the observe-and-advance UI: it owns the World,
/// exposes it as bindable collections for the four screens, and drives New Game /
/// Save / Load and time advancement through the sim.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    /// <summary>Set by App when any command-line render/selftest hook is running:
    /// boot straight into the deterministic quick-start world (seed 2026) instead
    /// of showing the interactive start screen — the harness needs a game to exist
    /// before it can screenshot anything.</summary>
    public static bool HeadlessAutoBoot;

    private World _world = null!;   // null until a career starts (start screen showing)

    /// <summary>The live world, read only by the crash handler's rescue save;
    /// null while the start screen is up.</summary>
    internal World? LiveWorld => _world;

    /// <summary>The desktop shell's window manager.</summary>
    public Shell.DesktopViewModel Desktop { get; } = new();
    public Shell.DisplayPreferences Display => Shell.DisplayPreferences.Current;

    /// <summary>The navigation seam: every internal jump opens (or focuses) the
    /// matching app window on the desktop.</summary>
    public void NavigateTo(int tab) => Desktop.OpenForTab(tab);
    private readonly WorldTick _tick = new();
    private IReadOnlyDictionary<FightId, (Fight, Event)> _fightIndex = new Dictionary<FightId, (Fight, Event)>();

    public MainViewModel()
    {
        // (Nothing that replaces or writes the world while a ringside skip is running: IsSkipping.)
        NewGameCommand = new RelayCommand(NewGame, () => !IsSkipping);
        SaveCommand = new RelayCommand(Save, () => _world is not null && !IsSkipping);
        LoadCommand = new RelayCommand(Load, () => !IsSkipping);
        QuickStartCommand = new RelayCommand(QuickStart);
        ContinueCommand = new RelayCommand(ContinueCareer, () => HasContinue);
        ExitCommand = new RelayCommand(() => System.Windows.Application.Current?.Shutdown());

        // The front door's CONTINUE: the newest save in the default directory.
        RefreshContinue();
        AdvanceWeekCommand = new RelayCommand(() => Advance(1), () => !IsSkipping);
        AdvanceMonthCommand = new RelayCommand(() => Advance(4), () => !IsSkipping);
        ViewProfileCommand = new RelayCommand(() => NavigateTo(Tab.Fighter), () => SelectedFighter is not null);
        OpenFighterCommand = new RelayCommand<int>(OpenFighter);
        OpenInboxCommand = new RelayCommand(() => NavigateTo(Tab.Inbox));
        OpenBriefingCommand = new RelayCommand(() => NavigateTo(Tab.Briefing));
        OpenEventCommand = new RelayCommand<int>(id => { EventsPage.Select(id); NavigateTo(Tab.Events); });
        ToggleShortlistCommand = new RelayCommand<int>(ToggleShortlist);
        OpenOrgCommand = new RelayCommand<int>(id =>
        {
            OrgsPage.Select(id);
            NavigateTo(Tab.Orgs);
        });
        WatchTonightCommand = new RelayCommand(() => { if (DuePlayerEvent() is { } ev) RunLive(ev); }, () => IsFightNight && !IsBracketNight);
        SimTonightCommand = new RelayCommand(SimPendingEvent, () => IsFightNight);
        RetainFighterCommand = new RelayCommand(RetainSelected, () => CanRetainSelected);
        NegotiateFighterCommand = new RelayCommand<int>(NegotiateFighter);
        LetCourtedGoCommand = new RelayCommand<int>(LetCourtedGo);
        BookFighterCommand = new RelayCommand<int>(BookFighter);
        ToggleMarketingCommand = new RelayCommand(ToggleMarketingSelected, () => SelectedIsMine);
        ToggleCampStipendCommand = new RelayCommand(ToggleCampStipendSelected, CanToggleCampStipend);
        PayStipendCommand = new RelayCommand<int>(PayStipendFor);
        MakeFaceCommand = new RelayCommand(MakeFaceSelected, () => SelectedIsMine);
        ClearStatusCommand = new RelayCommand(() => StatusText = "");
        Desktop.ScreenContext = this;       // app windows host the same screens the tabs do
        Contracts.OnChanged = RefreshAll;   // a signing/release moves the balance and roster
        // Talks that ended without a signature (a walk-out, a final offer in writing): an open briefing redraws.
        Contracts.OnTalksMoved = () => { if (_world is not null && Desktop.Windows.Any(w => w.Spec.Id == "briefing")) Briefing.Attach(_world); };
        Org.OnChanged = RefreshAll;         // hiring/firing changes staff and overhead
        if (!HeadlessAutoBoot)
            Org.Confirm = (heading, body, detail, confirm) =>
                MessageWindow.Ask(heading, body, detail, confirm, keep: "Keep them on");
        Camps.OnChanged = RefreshAll;       // a team deal / camp report moves the balance
        Media.OnChanged = RefreshAll;       // a deal signed or a platform closed moves the screens and the books
        Finance.OnChanged = RefreshAll;     // a sponsor signed or passed moves the balance every screen shows
        Media.Said = line => StatusText = line;
        Finance.Said = line => StatusText = line;   // a sponsor offer that lapsed before he signed it
        if (!HeadlessAutoBoot)
            Media.Confirm = (heading, body, detail, confirm, keep) => MessageWindow.Ask(heading, body, detail, confirm, keep);
        Booking.OnRunLive = RunLive;        // "run & watch" a card
        Tournament.OnChanged = RefreshAll;  // a night booked or cancelled
        Booking.OpenContracts = () => NavigateTo(Tab.Contracts);   // empty roster: go sign someone
        Booking.SimTonightCommand = SimTonightCommand;             // fight night's second door, on the card's header
        // Destructive booking actions ask first — in the interactive app only;
        // harness runs never open a dialog (null = go ahead as scripted).
        if (!HeadlessAutoBoot)
            Tournament.Confirm = (heading, body, detail, confirm) =>
                MessageWindow.Ask(heading, body, detail, confirm, keep: "Keep the night");
        if (!HeadlessAutoBoot)
            Booking.Confirm = (heading, body, detail, confirm) =>
                MessageWindow.Ask(heading, body, detail, confirm, keep: "Keep the event");
        if (!HeadlessAutoBoot)
            Org.ConfirmReform = (heading, body, detail, confirm) =>
                MessageWindow.Ask(heading, body, detail, confirm, keep: "Not yet");
        Dashboard.Navigate = NavigateTo;                  // home-page shortcuts jump to their screen
        Dashboard.GetWorld = () => _world;                // the desk acts on the live world
        Dashboard.OnDecisionMade = RefreshAll;            // a decision moves loyalty/rankings/money
        Dashboard.WatchTonightCommand = WatchTonightCommand;   // home "needs you": fight night's two doors
        Dashboard.SimTonightCommand = SimTonightCommand;
        Dashboard.NegotiateCommand = NegotiateFighterCommand;  // home "needs you": re-sign a fighter
        Dashboard.LetCourtedGoCommand = LetCourtedGoCommand;   // a rival's offer to a free agent you court
        Dashboard.OpenFighterCommand = OpenFighterCommand;
        Dashboard.IsFightNight = () => IsFightNight;
        MyRoster.OpenContracts = () => NavigateTo(Tab.Contracts);   // the empty gym's way out
        AppCommands.OpenFighter = OpenFighterCommand;             // what every card template binds
        AppCommands.ToggleShortlist = ToggleShortlistCommand;
        AppCommands.OpenOrg = OpenOrgCommand;
        AppCommands.OpenEvent = OpenEventCommand;
        AppCommands.BookFighter = BookFighterCommand;             // "Book him": a promise to keep, a letter
        AppCommands.ShowFame = new RelayCommand<int>(id =>        // "Where he's known": the map in fame mode
        {
            if (_world is null) return;
            WorldMap.ShowFighter(id);
            NavigateTo(Tab.WorldMap);
        });
        News.OpenFighterCommand = OpenFighterCommand;             // follow a story to its people
        News.OpenOrgCommand = OpenOrgCommand;
        News.OpenEventCommand = OpenEventCommand;
        // The Planner's doors: plan a card on a date (Book Event's plan form), open
        // one of your cards on the booking desk, or jump to the app a deadline belongs to.
        Planner.PlanCardOn = date =>
        {
            Booking.NewEventDate = date.ToDateTime(TimeOnly.MinValue);
            if (Tournament.Applies && !Tournament.HasNext) { Tournament.Date = date.ToDateTime(TimeOnly.MinValue); Tournament.ShowNextNight = true; }
            NavigateTo(Tab.BookEvent);
        };
        Planner.OpenMyCard = id =>
        {
            Booking.SelectEvent(id);
            if (Tournament.Applies) { if (LiveWorld?.Get(id) is { Status: EventStatus.Completed }) Tournament.ShowNight(id); else Tournament.ShowNextNight = true; }
            NavigateTo(Tab.BookEvent);
        };
        Planner.Navigate = NavigateTo;
        Planner.NegotiateCommand = NegotiateFighterCommand;   // a free agent's offer deadline: sit down with him
        Moments.OpenFighter = OpenFighter;
        Moments.OpenEvent = id => OpenEventCommand.Execute(id);
        WireMail();
        WireBriefing();
        WireRingside();

        RankingDivisions = new ObservableCollection<DivisionPick>(RankingPicks());

        // Headless render/selftest runs boot straight into the deterministic
        // quick-start world; the interactive app shows the start screen instead
        // and waits for New Career / Load Career / Quick Start.
        if (HeadlessAutoBoot)
            StartWorld(new WorldBuilder.Options { Seed = 2026 },
                "Quick start — you run the Apex Fighting Championship. Hit New Game to found your own promotion.");
    }

    /// <summary>
    /// The inbox acts inside its letters through commands that already exist —
    /// the desk's decisions (Home), the sponsor and media offers (Finance, Media),
    /// contract talks, and the tier step-up (HQ). Nothing new is decided here.
    /// </summary>
    private void WireMail()
    {
        Mail.AcceptDecisionCommand = Dashboard.AcceptDecisionCommand;   // refreshes the app itself
        Mail.DeclineDecisionCommand = Dashboard.DeclineDecisionCommand;
        Mail.AcceptSponsorCommand = Finance.AcceptOfferCommand;
        Mail.DeclineSponsorCommand = Finance.DeclineOfferCommand;
        Mail.AcceptMediaCommand = Media.AcceptOfferCommand;
        Mail.DeclineMediaCommand = Media.DeclineOfferCommand;
        Mail.NegotiateCommand = NegotiateFighterCommand;
        Mail.LetCourtedGoCommand = LetCourtedGoCommand;                   // asks first, refreshes the app
        Mail.PayStipendCommand = PayStipendCommand;                       // asks first (room + fee), refreshes the app
        Mail.PromoteCommand = Org.AcceptPromotionCommand;                 // Org.OnChanged refreshes
        Mail.Navigate = NavigateTo;
        Mail.AfterAction = RefreshAll;
        if (!HeadlessAutoBoot)
            Mail.Confirm = (heading, body, detail, confirm) =>
                MessageWindow.Ask(heading, body, detail, confirm, keep: "Not yet");
    }

    /// <summary>The Inbox, open on the letter one desk decision came in (the plain Inbox when there is none).</summary>
    public void OpenDecisionLetter(int decisionId)
    {
        if (_world?.Decisions.FirstOrDefault(d => d.Id == decisionId) is { } d) Mail.OpenDecision(_world, d);
        NavigateTo(Tab.Inbox);
    }

    /// <summary>The Inbox, open on one letter.</summary>
    public void OpenLetter(MailMessage message)
    {
        if (_world is not null) Mail.OpenLetter(_world, message);
        NavigateTo(Tab.Inbox);
    }

    /// <summary>
    /// The briefing's doors are the app's own: the card desk, a profile, an event
    /// page, contract talks, the desk's decisions and fight night's two buttons.
    /// </summary>
    private void WireBriefing()
    {
        Briefing.Navigate = NavigateTo;
        Briefing.OpenCard = id =>
        {
            Booking.SelectEvent(new EventId(id));
            if (Tournament.Applies)
            {
                if (LiveWorld?.Get(new EventId(id)) is { Status: EventStatus.Completed }) Tournament.ShowNight(new EventId(id));
                else Tournament.ShowNextNight = true;
            }
            NavigateTo(Tab.BookEvent);
        };
        Briefing.OpenFighter = OpenFighter;
        Briefing.OpenEvent = id => OpenEventCommand.Execute(id);
        Briefing.OpenDecisionLetter = OpenDecisionLetter;
        Briefing.OpenLetter = OpenLetter;
        Briefing.Close = () =>
        {
            if (Desktop.Windows.FirstOrDefault(w => w.Spec.Id == "briefing") is { } win) Desktop.Close(win);
        };
        Briefing.NegotiateCommand = NegotiateFighterCommand;
        Briefing.LetCourtedGoCommand = LetCourtedGoCommand;
        Briefing.WatchTonightCommand = WatchTonightCommand;
        Briefing.SimTonightCommand = SimTonightCommand;
        Briefing.AcceptDecisionCommand = Dashboard.AcceptDecisionCommand;   // OnDecisionMade refreshes everything
        Briefing.DeclineDecisionCommand = Dashboard.DeclineDecisionCommand;
        Briefing.AdvanceWeekCommand = AdvanceWeekCommand;
        Briefing.OpenStoryCommand = new RelayCommand(() => Desktop.Open("story"));
        if (!HeadlessAutoBoot)
            // One confirm for costly desk answers, on every surface (Home, Inbox, Briefing
            // all run Dashboard.AcceptDecisionCommand).
            Dashboard.Confirm = (heading, body, detail, confirm) =>
                MessageWindow.Ask(heading, body, detail, confirm, keep: "Not yet");
        Desktop.BeforeOpen = id =>
        {
            if (id == "briefing" && _world is not null) Briefing.Attach(_world);
            // A fresh Media window starts without the shut-down question open (bringing an open one forward keeps it).
            if (id == "media" && !Desktop.Windows.Any(w => w.Spec.Id == "media")) Media.CloseShutdown();
        };
    }

    /// <summary>
    /// Whether the clock stopping opens the briefing on its own. On in play; off in
    /// harness runs (their screenshots are of other apps) unless a harness asks for it.
    /// </summary>
    public bool BriefingOnStop { get; set; } = !HeadlessAutoBoot;

    /// <summary>
    /// Put the briefing on the desk (behind the Moment, if one is up: the Moment
    /// shows first, the briefing follows). A quiet stretch only opens it when the
    /// player wants that; otherwise it is a toast that opens it.
    /// </summary>
    private void ShowBriefing()
    {
        if (!BriefingOnStop || _world is null) return;
        Moments.Then(() =>
        {
            if (Briefing.IsQuiet && !Display.BriefingOnQuietWeeks)
            {
                if (Desktop.Windows.Any(w => w.Spec.Id == "briefing")) { NavigateTo(Tab.Briefing); return; }
                Desktop.Notify("📋", Briefing.Headline, "Nothing needs you. Click for the week's digest.", () => NavigateTo(Tab.Briefing));
                return;
            }
            NavigateTo(Tab.Briefing);
        });
    }

    /// <summary>Start-screen shortcut: a fresh random world with you at the helm of the AFC.</summary>
    private void QuickStart() =>
        StartWorld(new WorldBuilder.Options { Seed = (ulong)Random.Shared.Next(1, 1_000_000) },
            "Quick start — you run the Apex Fighting Championship, the biggest stage in the sport.");

    // --- Commands -----------------------------------------------------------
    public ICommand NewGameCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand LoadCommand { get; }

    /// <summary>Start-screen doors: resume the latest save, jump into a fresh world, or leave.</summary>
    public ICommand QuickStartCommand { get; }
    public ICommand ContinueCommand { get; }
    public ICommand ExitCommand { get; }

    private bool _hasContinue;
    /// <summary>A save exists in the default directory — the front door offers CONTINUE.</summary>
    public bool HasContinue { get => _hasContinue; private set => Set(ref _hasContinue, value); }

    private string _continueDetail = "";
    public string ContinueDetail { get => _continueDetail; private set => Set(ref _continueDetail, value); }

    private void ContinueCareer()
    {
        if (SaveLocator.MostRecent() is { } recent) LoadFromPath(recent.FullName);
    }

    private bool _isGameStarted;
    /// <summary>False until a career starts — the start screen shows over the game shell.</summary>
    public bool IsGameStarted { get => _isGameStarted; private set => Set(ref _isGameStarted, value); }
    public ICommand AdvanceWeekCommand { get; }
    public ICommand AdvanceMonthCommand { get; }
    public ICommand ViewProfileCommand { get; }

    /// <summary>Jump to any fighter's profile from anywhere (parameter = fighter id).</summary>
    public ICommand OpenFighterCommand { get; }

    /// <summary>The tray envelope: open the mail app.</summary>
    public ICommand OpenInboxCommand { get; }

    /// <summary>The tray's briefing button: why the clock last stopped, and the desk as it stands.</summary>
    public ICommand OpenBriefingCommand { get; }

    /// <summary>Jump to an event's page from anywhere (parameter = event id).</summary>
    public ICommand OpenEventCommand { get; }

    /// <summary>Pin/unpin a fighter on the shortlist from anywhere (parameter = fighter id).</summary>
    public ICommand ToggleShortlistCommand { get; }

    /// <summary>Open a promotion's page (Rankings & Champions) from anywhere (parameter = promotion id).</summary>
    public ICommand OpenOrgCommand { get; }

    /// <summary>The profile's shortlist toggle, labelled for the selected fighter.</summary>
    public string ShortlistButtonText =>
        SelectedFighter?.Model is { } sf && _world is not null && _world.Shortlist.Contains(sf.Id)
            ? "★ On the shortlist — remove"
            : "☆ Add to shortlist";

    private void ToggleShortlist(int fighterId)
    {
        if (_world is null || _world.Get(new FighterId(fighterId)) is not { } f) return;
        if (_world.Shortlist.Remove(f.Id))
            StatusText = $"{f.FullName} taken off the shortlist.";
        else
        {
            _world.Shortlist.Add(f.Id);
            StatusText = $"☆ {f.FullName} pinned to the shortlist — manage it in Notes.";
        }
        Notes.Attach(_world);
        FightersPage.ShortlistChanged();
        OnPropertyChanged(nameof(ShortlistButtonText));
    }

    /// <summary>Open contract talks from a profile (parameter = fighter id; free agents and own roster).</summary>
    public ICommand NegotiateFighterCommand { get; }

    /// <summary>Front-office spending on the selected fighter (only your own roster).</summary>
    public ICommand RetainFighterCommand { get; }
    public ICommand ToggleMarketingCommand { get; }
    public ICommand ToggleCampStipendCommand { get; }
    public ICommand MakeFaceCommand { get; }

    /// <summary>Fight night's two doors: the broadcast, or straight to the results.</summary>
    public ICommand WatchTonightCommand { get; }
    public ICommand SimTonightCommand { get; }

    /// <summary>Open the Fighter tab on the given fighter, wherever they were clicked.</summary>
    public void OpenFighter(int fighterId)
    {
        if (_world.Get(new FighterId(fighterId)) is not { } f) return;
        SelectedFighter = new FighterRow(f, _world, _fightIndex);
        MyRoster.SelectedFighterId = fighterId;   // the roster remembers who was opened last
        FightersPage.SelectedFighterId = fighterId;   // and so does the world database
        NavigateTo(Tab.Fighter);
    }

    /// <summary>
    /// Open contract talks with a fighter straight from their profile: lands on
    /// the Contracts screen with them across the table (free agents and our own
    /// roster — anyone else is under someone else's paper).
    /// </summary>
    private void NegotiateFighter(int fighterId)
    {
        if (IsObserving) { StatusText = NoHouseLine; return; }
        var id = new FighterId(fighterId);
        if (Contracts.OpenTalksWith(id))
        {
            NavigateTo(Tab.Contracts);
        }
        else if (_world.Get(id) is { Contract: { } c } f && _world.Get(c.Promotion) is { } theirs)
        {
            StatusText = $"Can't open talks with {f.FullName}: under contract with {theirs.Abbreviation}. Wait for the deal to run out, then bid.";
        }
    }

    /// <summary>"Book him" (parameter = fighter id): the Card Desk with him in the first corner.</summary>
    public ICommand BookFighterCommand { get; }

    /// <summary>
    /// "Book him": open the Card Desk on the next card of yours he can make (for a promised
    /// fight at home, the soonest card in his country first), with him in the first corner
    /// and the finder looking for his opponent. No card on the calendar: the Planner, and why.
    /// </summary>
    private void BookFighter(int fighterId)
    {
        if (_world is null || _world.Get(new FighterId(fighterId)) is not { } f) return;
        if (IsObserving) { StatusText = NoHouseLine; return; }
        var w = _world;
        string name = $"{f.FirstName} {f.LastName}";
        // His deal is fought out: nobody can book him until he re-signs. The table, and why.
        if (DeskCalls.FoughtOut(w, f))
        {
            NegotiateFighter(fighterId);
            StatusText = DeskCalls.FoughtOutLine(f);
            return;
        }
        // Cards still open for bouts: from tomorrow (fight night's card is already being run).
        var cards = w.Events.Values
            .Where(e => e.Status == EventStatus.Scheduled && PlayerHouse.Is(w, e.Promotion) && e.Date > w.CurrentDate)
            .OrderBy(e => e.Date).ThenBy(e => e.Id.Value).ToList();
        bool OnIt(Event e) => e.Card.Any(x => x.RedCorner == f.Id || x.BlueCorner == f.Id);
        bool CanMake(Event e) => !OnIt(e) && ForwardCalendar.WhyUnavailable(w, e, f.Id) is null;
        bool AtHome(Event e) => MmaManager.Core.Sim.Geography.WorldMap.CityOf(w, e) is { } c && w.Get(c)?.Country == f.Country;
        bool wantsHome = DeskCalls.OpenPromises(w).Any(x => x.Fighter.Id == f.Id && x.Status.Kind == PromiseKind.HomeShow);
        var pick = (wantsHome ? cards.FirstOrDefault(e => CanMake(e) && AtHome(e)) : null)
                   ?? cards.FirstOrDefault(CanMake);
        if (pick is null)
        {
            // No card can take him: the Planner, with the real reason (the sim's own availability rule).
            string why = cards.Count == 0
                ? $"There's no card of yours on the calendar to book {name} on. Plan one, then book him."
                : cards.All(OnIt)
                    ? $"{name} is already booked on every card you have. Plan another to give him one more fight."
                    : cards.First(e => !OnIt(e)) is var first && ForwardCalendar.WhyUnavailable(w, first, f.Id) is { } off
                        ? $"{name} {off} for {first.Name} ({first.Date:d MMM})" + (cards.Count(e => !OnIt(e)) > 1 ? ", or any later card of yours." : ".")
                          + " Plan a card he can make."
                        : $"No card of yours can take {name}. Plan one he can make.";
            NavigateTo(Tab.Planner);
            StatusText = Lifers.Gendered(f, why);
            return;
        }
        // The player is part-way through a pairing on the desk: ask before putting him in its place.
        if (Booking.IsMidPairing(f.Id) && !HeadlessAutoBoot
            && !MessageWindow.Ask(Lifers.Gendered(f, $"Put {name} in the first corner?"),
                $"You're in the middle of building a bout on the card desk ({Booking.PairingLine}).",
                Lifers.Gendered(f, $"Booking {name} drops that pairing; nothing on the card itself changes until you add a bout."),
                Lifers.Gendered(f, "Book him"), keep: "Keep my pairing"))
        {
            NavigateTo(Tab.BookEvent);
            return;
        }
        Booking.SelectEvent(pick.Id);
        Booking.FindOpponentFor(f.Id);
        NavigateTo(Tab.BookEvent);
        StatusText = Booking.SelectedRed?.Id == f.Id
            ? Lifers.Gendered(f, $"Booking {name} on {pick.Name} ({pick.Date:d MMM}): pick his opponent."
                + (wantsHome && !AtHome(pick) ? " None of your cards is in his home country yet: plan one there to keep that promise." : ""))
            : Lifers.Gendered(f, $"{name} couldn't be put on {pick.Name}: {Booking.Status}");
    }

    /// <summary>
    /// Stop courting a free agent a rival has made an offer to (parameter = fighter id):
    /// the rival signs him when the week turns. Asks first in the interactive app.
    /// </summary>
    public ICommand LetCourtedGoCommand { get; }

    private void LetCourtedGo(int fighterId)
    {
        if (_world is null || DeskCalls.CourtedOffer(_world, new FighterId(fighterId)) is not { } offer
            || _world.Get(offer.Fighter) is not { } f) return;
        var cost = DeskCalls.LetGoCosts(_world, offer);
        if (!HeadlessAutoBoot && !MessageWindow.Ask(cost.Heading, cost.Body, cost.Detail, cost.Confirm, keep: "Not yet")) return;
        OfferMarket.LetGo(_world, offer, _world.CurrentDate);
        string abbr = _world.Get(offer.From)?.Abbreviation ?? "the rival";
        RefreshAll();
        StatusText = Lifers.Gendered(f, $"You let {f.FirstName} {f.LastName} go: {abbr} signs him when the week turns.");
    }

    /// <summary>The home page (your promotion at a glance).</summary>
    public DashboardViewModel Dashboard { get; } = new();

    /// <summary>The Book Event screen (player matchmaking).</summary>
    public BookingViewModel Booking { get; } = new();

    /// <summary>The Bracket Desk: Book Event at a one-night-tournament house (Origins).</summary>
    public TournamentDeskViewModel Tournament { get; } = new();

    /// <summary>Tonight's night of yours is a one-night bracket: nothing to watch bout by bout, the bracket is run.</summary>
    public bool IsBracketNight { get => _isBracketNight; private set { if (Set(ref _isBracketNight, value)) OnPropertyChanged(nameof(SimTonightText)); } }
    private bool _isBracketNight;

    /// <summary>The fight-night bar's sim button: "Sim Result", or "Run the bracket" on a tournament night.</summary>
    public string SimTonightText => _isBracketNight ? "▶ Run the bracket" : "Sim Result";

    /// <summary>The Contracts screen (free agency, renewals, releases).</summary>
    public ContractsViewModel Contracts { get; } = new();

    /// <summary>The Finance screen (ledger, P&amp;L, sponsors).</summary>
    public FinanceViewModel Finance { get; } = new();

    /// <summary>The Media desk (rights deals, offers, the in-house platform).</summary>
    public MediaViewModel Media { get; } = new();

    /// <summary>The News feed.</summary>
    public NewsViewModel News { get; } = new();

    /// <summary>The player's inbox.</summary>
    public MailViewModel Mail { get; } = new();

    /// <summary>The org screen (staff + objectives).</summary>
    public OrgViewModel Org { get; } = new();

    /// <summary>Cross-org world rankings (P4P + per division).</summary>
    public WorldRankingsViewModel WorldRankings { get; } = new();

    public WorldMapViewModel WorldMap { get; } = new();

    /// <summary>The Camps tab (every room in the sport + team deals and camp reports).</summary>
    public CampsViewModel Camps { get; } = new();

    /// <summary>The Roster screen (your fighters with the front-office columns).</summary>
    public MyRosterViewModel MyRoster { get; } = new();

    /// <summary>The Fighters app: every fighter in the world, searchable.</summary>
    public FightersViewModel FightersPage { get; } = new();

    /// <summary>The Fighters app's current matches (best first by the scout's read) — the harness reads these.</summary>
    public ObservableCollection<FighterRow> Roster => FightersPage.Rows;

    /// <summary>The Events screen (world card list + full event pages).</summary>
    public EventsViewModel EventsPage { get; } = new();

    /// <summary>The Notes app (the owner's pad + the fighter shortlist).</summary>
    public NotesViewModel Notes { get; } = new();

    /// <summary>The Organizations app (full org pages for every promotion).</summary>
    public OrgsViewModel OrgsPage { get; } = new();

    /// <summary>The Planner (your calendar and the world's announced cards).</summary>
    public PlannerViewModel Planner { get; } = new();

    /// <summary>The live broadcast of a just-run card.</summary>
    public WatchViewModel Watch { get; } = new();

    /// <summary>The Moment: the full-desktop card after a big night on your own card.</summary>
    public MomentsViewModel Moments { get; } = new();

    /// <summary>The Monday briefing: why the clock stopped, the fix, what happened, what's next.</summary>
    public BriefingViewModel Briefing { get; } = new();
    /// <summary>The Story So Far (Origins only).</summary>
    public StoryViewModel Story { get; } = new();

    

    // --- Header -------------------------------------------------------------
    private string _title = "PromoterOS";
    public string Title { get => _title; private set => Set(ref _title, value); }

    private string _dateText = "";
    public string DateText { get => _dateText; private set => Set(ref _dateText, value); }

    private string _balanceText = "";
    public string BalanceText { get => _balanceText; private set => Set(ref _balanceText, value); }

    private string _statusText = "";
    /// <summary>
    /// The latest result of something the player did (shown in the shell's
    /// result strip above the taskbar). Every set raises a change, even for the
    /// same text, so a repeated result still flashes the strip. A plain set is
    /// a routine result; <see cref="Alert"/> marks a must-not-miss one.
    /// </summary>
    public string StatusText
    {
        get => _statusText;
        private set
        {
            _statusText = value ?? "";
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasStatus));
            StatusIsAlert = false;
        }
    }

    public bool HasStatus => _statusText.Length > 0;

    private bool _statusIsAlert;
    /// <summary>True when the strip is showing a must-not-miss result (game over, failed save/load).</summary>
    public bool StatusIsAlert { get => _statusIsAlert; private set => Set(ref _statusIsAlert, value); }

    public ICommand ClearStatusCommand { get; }

    /// <summary>
    /// A result the player must not miss: it goes on the strip (in red) and, in
    /// the interactive app, also opens a blocking message window. Headless
    /// harness runs never open a dialog.
    /// </summary>
    internal void Alert(string heading, string strip, string body, string? detail = null)
    {
        StatusText = strip;
        StatusIsAlert = true;
        if (HeadlessAutoBoot) return;
        MessageWindow.ShowOver(heading, body, detail, severe: true);
    }

    private ImageSource? _playerLogo;
    public ImageSource? PlayerLogo { get => _playerLogo; private set => Set(ref _playerLogo, value); }

    // --- Sidebar identity: who you are, worn on the shell -------------------
    private string _orgName = "";
    public string OrgName { get => _orgName; private set => Set(ref _orgName, value); }

    private string _orgTierLine = "";
    /// <summary>The climb at a glance ("National · 46% to Continental").</summary>
    public string OrgTierLine { get => _orgTierLine; private set => Set(ref _orgTierLine, value); }

    private int _orgTierProgress;
    public int OrgTierProgress { get => _orgTierProgress; private set => Set(ref _orgTierProgress, value); }

    private string _lastAdvance = "New game started.";
    public string LastAdvance { get => _lastAdvance; private set => Set(ref _lastAdvance, value); }

    // --- Collections --------------------------------------------------------
    public ObservableCollection<PromotionRow> Promotions { get; } = new();
    public ObservableCollection<RankRow> Standings { get; } = new();

    public ObservableCollection<DivisionPick> RankingDivisions { get; }

    // --- Selections ---------------------------------------------------------
    private FighterRow? _selectedFighter;
    public FighterRow? SelectedFighter
    {
        get => _selectedFighter;
        set
        {
            if (!Set(ref _selectedFighter, value)) return;
            OnPropertyChanged(nameof(HasSelectedFighter));
            OnPropertyChanged(nameof(SelectedIsMine));
            OnPropertyChanged(nameof(RetentionButtonText));
            OnPropertyChanged(nameof(MarketingButtonText));
            OnPropertyChanged(nameof(CampButtonText));
            OnPropertyChanged(nameof(FaceButtonText));
            OnPropertyChanged(nameof(ShortlistButtonText));
        }
    }
    public bool HasSelectedFighter => _selectedFighter is not null;

    // --- Front office: spend on the selected fighter (own roster only) -------
    /// <summary>Is the selected fighter under contract to the player's promotion?</summary>
    public bool SelectedIsMine =>
        SelectedFighter?.Model is { } f && _world is not null && PlayerHouse.Is(_world, f.Contract?.Promotion);

    private bool CanRetainSelected =>
        _world is not null && SelectedFighter?.Model is { } f && _world.Get(_world.PlayerPromotion) is { } promo
        && RetentionService.CanPay(_world, promo, f, out _);

    /// <summary>Label for the retention-bonus button — the price/loyalty on offer, or why you can't.</summary>
    public string RetentionButtonText
    {
        get
        {
            if (_world is null || SelectedFighter?.Model is not { } f) return "Pay retention bonus";
            if (f.Loyalty >= 100) return "Fully loyal — no bonus needed";
            return $"Pay retention bonus — {RetentionService.Quote(_world, f)} (+{RetentionService.LoyaltyGain(f)} loyalty, now {f.Loyalty})";
        }
    }

    /// <summary>Label for the marketing-push toggle — start (with cost) or stop.</summary>
    public string MarketingButtonText
    {
        get
        {
            if (SelectedFighter?.Model is not { } f) return "Marketing push";
            return f.MarketingPush
                ? "Stop marketing push"
                : $"Start marketing push — {MarketingService.MonthlyCost(f)}/mo";
        }
    }

    private void RetainSelected()
    {
        if (_world is null || SelectedFighter?.Model is not { } f || _world.Get(_world.PlayerPromotion) is not { } promo) return;
        StatusText = RetentionService.TryPayBonus(_world, promo, f, out var reason)
            ? $"Locked down {f.FullName} with a retention bonus — loyalty up to {f.Loyalty}."
            : $"No retention bonus for {f.FullName}: {reason}";
        RefreshAll();
    }

    private void ToggleMarketingSelected()
    {
        if (_world is null || SelectedFighter?.Model is not { } f) return;
        f.MarketingPush = !f.MarketingPush;
        StatusText = f.MarketingPush
            ? $"Marketing push started on {f.FullName} — {MarketingService.MonthlyCost(f)}/mo to build their name."
            : $"Marketing push on {f.FullName} ended.";
        RefreshAll();
    }

    /// <summary>Label for the face-of-the-company toggle — crown them, or step back from the bet.</summary>
    public string FaceButtonText
    {
        get
        {
            if (_world is null || SelectedFighter?.Model is not { } f) return "Face of the company";
            if (_world.Get(_world.PlayerPromotion)?.FaceOfCompany == f.Id) return "📣 Our face — step back from the bet";
            return "Make the face of the company — their fame feeds the brand (and their asking price)";
        }
    }

    private void MakeFaceSelected()
    {
        if (_world is null || SelectedFighter?.Model is not { } f || _world.Get(_world.PlayerPromotion) is not { } promo) return;
        if (promo.FaceOfCompany == f.Id)
        {
            promo.FaceOfCompany = null;
            StatusText = $"{f.FullName} is no longer the face of the company.";
        }
        else
        {
            MmaManager.Core.Sim.Org.Franchise.SetFace(_world, promo, f, _world.CurrentDate);
            StatusText = $"{f.FullName} is the face of the company — the brand (and the partners) run through them now.";
        }
        RefreshAll();
    }

    /// <summary>Label for the camp-stipend toggle — the move on offer, or the fee being paid.</summary>
    public string CampButtonText
    {
        get
        {
            if (_world is null || SelectedFighter?.Model is not { } f) return "Camp stipend";
            var promo = _world.Get(_world.PlayerPromotion);
            if (f.CampStipend && f.Camp is { } cur && _world.Get(cur) is { } room)
                return $"Stop camp stipend ({room.Name}, {(promo is null ? room.MonthlyFee : MmaManager.Core.Sim.Living.Camps.StipendFee(promo, room))}/mo)";
            if (promo is null || MmaManager.Core.Sim.Living.Camps.StipendPreview(_world, promo, f) is not { } quote)
                return "Camp stipend: no better room has space right now";
            return $"Pay camp stipend: {quote.Camp.Name}, {quote.MonthlyFee}/mo…";
        }
    }

    /// <summary>The stipend button acts: stop one that is paid, or pay one when a better room has space.</summary>
    private bool CanToggleCampStipend() =>
        SelectedIsMine && _world is not null && SelectedFighter?.Model is { } f
        && (f.CampStipend || _world.Get(_world.PlayerPromotion) is { } p && MmaManager.Core.Sim.Living.Camps.StipendPreview(_world, p, f) is not null);

    /// <summary>
    /// The question before a stipend is paid, read off <see cref="MmaManager.Core.Sim.Living.Camps.StipendPreview"/> (the room
    /// <see cref="MmaManager.Core.Sim.Living.Camps.PayStipend"/> will move him to and the fee the month bills): the room, its
    /// coaching beside his own room's (the number the Camps app shows), the monthly fee, and that stopping costs loyalty.
    /// Null when there is nothing to pay for. Harness hook too (the dialog never opens there).
    /// </summary>
    internal (string Heading, string Body, string Detail, string Confirm)? StipendQuestion(Fighter f)
    {
        if (_world is null || _world.Get(_world.PlayerPromotion) is not { } promo
            || MmaManager.Core.Sim.Living.Camps.StipendPreview(_world, promo, f) is not { } quote) return null;
        var now = f.Camp is { } cid ? _world.Get(cid) : null;
        string city = _world.Get(quote.Camp.City)?.Name is { } c ? $" in {c}" : "";
        string name = $"{f.FirstName} {f.LastName}";
        string body = Lifers.Gendered(f, $"{name} moves to {quote.Camp.Name}{city}: coaching {quote.Camp.CoachQuality}"
            + (now is null ? " (he has no camp now)." : $", against {now.CoachQuality} at {now.Name}.")
            + $" {promo.Abbreviation} pays {quote.MonthlyFee} a month for as long as the stipend runs.");
        string detail = Lifers.Gendered(f, $"He remembers who paid for his corner: loyalty +{MmaManager.Core.Sim.Living.Camps.StipendLoyalty} today, a little more each month it's paid. "
            + $"Stopping it later sends him back to a local room and costs loyalty (-{MmaManager.Core.Sim.Living.Camps.StopStipendLoyalty}).");
        return (Lifers.Gendered(f, $"Pay {name}'s camp stipend?"), body, detail, $"Pay {quote.MonthlyFee}/mo");
    }

    private void ToggleCampStipendSelected()
    {
        if (_world is null || SelectedFighter?.Model is not { } f) return;
        if (f.CampStipend)
        {
            MmaManager.Core.Sim.Living.Camps.StopStipend(_world, f);
            StatusText = $"Stopped paying {f.FullName}'s camp fees — they're back on the local scene.";
        }
        else
        {
            PayStipendFor(f.Id.Value);
            return;
        }
        RefreshAll();
    }

    /// <summary>Pay one of your fighters' camp stipend (parameter = fighter id): asks first with the room and the fee, then pays.</summary>
    public ICommand PayStipendCommand { get; }

    private void PayStipendFor(int fighterId)
    {
        if (_world is null || _world.Get(new FighterId(fighterId)) is not { } f
            || _world.Get(_world.PlayerPromotion) is not { } promo || !PlayerHouse.Is(_world, f.Contract?.Promotion)) return;
        if (f.CampStipend) { StatusText = $"{f.FullName}'s camp stipend is already paid."; return; }
        if (StipendQuestion(f) is not { } q)
        {
            StatusText = $"No better room has space for {f.FullName} right now: nothing was paid.";
            return;
        }
        if (!HeadlessAutoBoot && !MessageWindow.Ask(q.Heading, q.Body, q.Detail, q.Confirm, keep: "Not now")) return;
        var room = MmaManager.Core.Sim.Living.Camps.PayStipend(_world, promo, f);
        StatusText = room is null
            ? $"No better room has space for {f.FullName} right now."
            : $"{f.FullName} moves to {room.Name} ({MmaManager.Core.Sim.Living.Camps.StipendFee(promo, room)}/mo on our books) — loyalty up to {f.Loyalty}.";
        RefreshAll();
    }

    /// <summary>The divisions the Rankings screen offers: every class (today), or only the ones the sport
    /// has so far (an Origins world: the open division, filed under its nominal class, first).</summary>
    private List<DivisionPick> RankingPicks()
    {
        var all = Enum.GetValues<WeightClass>().Select(w => new DivisionPick(w, Sex.Male))
            .Concat(new[] { WeightClass.Strawweight, WeightClass.Flyweight, WeightClass.Bantamweight }
                .Select(w => new DivisionPick(w, Sex.Female)));
        if (FighterRow.EraWorld is not { Mode: WorldMode.Origins }) return all.ToList();
        // (Labelled by the house being viewed: its open division, or ITS band's weights, never the player's.)
        var house = (_selectedOrg ?? _world?.Get(_world.PlayerPromotion))?.Id;
        return new[] { new DivisionPick(Division.OpenClass, Sex.Male) }
            .Concat(all.Where(p => FighterRow.ClassExists(p.WeightClass, p.Sex))).Distinct()
            .Select(p => p with { House = house }).ToList();
    }

    /// <summary>Rebuild the Rankings picker when its picks or their labels changed (the viewed house), keeping the pick.</summary>
    private void RefreshRankingPicks()
    {
        var picks = RankingPicks();
        if (picks.Select(p => p.Label).SequenceEqual(RankingDivisions.Select(p => p.Label))) return;
        var keep = _rankingDivision;
        RankingDivisions.Clear();
        foreach (var p in picks) RankingDivisions.Add(p);
        _rankingDivision = picks.FirstOrDefault(p => p == keep) ?? picks[0];
        OnPropertyChanged(nameof(RankingDivision));
    }

    private DivisionPick _rankingDivision = new(WeightClass.Lightweight, Sex.Male);
    public DivisionPick RankingDivision { get => _rankingDivision; set { if (value is not null && Set(ref _rankingDivision, value)) RefreshStandings(); } }

    // Which promotion's belts/rankings to show — every org has its own.
    public ObservableCollection<Promotion> Organizations { get; } = new();

    private Promotion? _selectedOrg;
    public Promotion? SelectedOrg { get => _selectedOrg; set { if (Set(ref _selectedOrg, value)) { RefreshRankingPicks(); RefreshStandings(); } } }

    private string _championText = "";
    public string ChampionText { get => _championText; private set => Set(ref _championText, value); }

    private string _championKicker = "CHAMPION";
    public string ChampionKicker { get => _championKicker; private set => Set(ref _championKicker, value); }

    private string _championReign = "";
    public string ChampionReign { get => _championReign; private set => Set(ref _championReign, value); }

    private ImageSource? _championPortrait;
    public ImageSource? ChampionPortrait { get => _championPortrait; private set => Set(ref _championPortrait, value); }

    private int _championId;
    public int ChampionId { get => _championId; private set => Set(ref _championId, value); }

    /// <summary>The selected promotion's popularity by region (shown on the Rankings screen).</summary>
    public ObservableCollection<RatingBar> OrgRegions { get; } = new();

    private string _selectedOrgBio = "";
    public string SelectedOrgBio { get => _selectedOrgBio; private set => Set(ref _selectedOrgBio, value); }

    // --- Actions ------------------------------------------------------------
    private void NewGame()
    {
        if (IsSkipping) return;
        var dialog = new NewGameWindow();
        if (System.Windows.Application.Current?.MainWindow is { IsLoaded: true } owner)
            dialog.Owner = owner;
        if (dialog.ShowDialog() != true || dialog.Result is null) return;   // cancelled — keep the current world
        StartWorld(dialog.Result, dialog.Summary);

        // Watching from ringside: no house yet, so Ringside is home (BeginSession opens it).
        if (IsObserving) { StatusText = dialog.Summary; return; }

        // A founded promotion starts with an empty gym — land on the free-agent
        // market so the first move (hiring a roster) is right in front of you.
        if (dialog.Result.Founding is not null)
        {
            NavigateTo(Tab.Contracts);
            StatusText = $"{OrgName} is open for business with an empty roster — sign fighters from the free-agent market, then book your first card.";
        }
    }

    // The art pack as a portrait-first generation catalog, built once.
    private static Core.Sim.Generation.IdentityCatalog? _artCatalog;
    private static Core.Sim.Generation.IdentityCatalog? ArtCatalog =>
        _artCatalog ??= Art.PaintedLibrary.BuildCatalog();

    /// <summary>Build a fresh world from <paramref name="options"/> and rebind every screen to it.</summary>
    public void StartWorld(WorldBuilder.Options options, string summary)
    {
        // Generate fighters to match real portraits from the pack.
        _world = new WorldBuilder().Build(options with { IdentityCatalog = ArtCatalog });
        Tryout.Welcome = "";   // a founding's "just opened" words belong to that career only
        Moments.Reset();
        Briefing.Reset();
        LastAdvance = summary;
        StatusText = "";   // the last career's results don't carry over
        IsGameStarted = true;
        RefreshAll();
        BeginSession();
    }

    private void Advance(int weeks)
    {
        if (_world is null || IsSkipping) return;
        if (NightOnHold) { StatusText = NightOnHoldLine; return; }
        if (NightBroken) { StatusText = NightBrokenLine; return; }
        // No house of the player's: the spectator's clock (stops on the sport's big moments, then Ringside).
        if (IsObserving) { AdvanceWatching(weeks, toChapter: false); return; }
        Moments.Reset();   // a moment never holds the clock: moving on takes it down (and what waited behind it)
        int unreadBefore = _world.Mail.Count(m => !m.Read);

        // Fight night is a hard stop: a due card must be watched or simmed
        // before time moves on — no skipping past your own show.
        if (DuePlayerEvent() is { } due)
        {
            Booking.SelectEvent(due.Id);
            StopLine(due.Format == EventFormat.Tournament
                ? $"▶ Time can't move on: {due.Name} is tonight. Run the bracket from the red fight-night bar first."
                : $"▶ Time can't move on: {due.Name} is tonight. Use Watch Live or Sim Result in the red fight-night bar first.",
                w => w.Get(due.Id) is { Status: EventStatus.Scheduled });
            Briefing.Blocked(_world, due);
            if (BriefingOnStop) NavigateTo(Tab.Briefing);
            else NavigateTo(Tab.BookEvent);
            return;
        }

        // A new stretch of time: the last action's result is old news (the
        // advance itself is summarised in the tray).
        StatusText = "";

        var before = BriefingBaseline.Take(_world);   // ids only: what the briefing compares against
        var r = _tick.AdvanceWeeksStoppingForPlayer(_world, weeks);
        LastAdvance =
            $"Advanced to {r.Date:d MMM yyyy}: {r.EventsRun} events, {r.Fights} fights " +
            $"({(r.Fights == 0 ? 0 : 100.0 * r.Finishes / r.Fights):0.0}% finishes), " +
            $"{r.Injuries} injuries, {r.Retired} retired, {r.Newgens} prospects in, {r.FreeAgentSignings} signed" +
            (r.Cuts > 0 ? $", {r.Cuts} cut" : "") +
            (r.LocalFights > 0 ? $", {r.LocalFights} local-circuit fights." : ".");
        RefreshAll();

        // Bankruptcy is the end of the road (no autosave — CONTINUE keeps the
        // last world that was still alive).
        if (_world.Get(_world.PlayerPromotion) is { Defunct: true } dead)
        {
            // The last stop's briefing must not sit over a dead promotion.
            Briefing.Close?.Invoke();
            Briefing.Reset();
            Alert("GAME OVER",
                $"GAME OVER — {dead.Name} is bankrupt. Start menu → New Game for a new career, or Load an earlier save.",
                $"{dead.Name} has gone bankrupt and closed its doors. Your career with it is over.",
                "The collapse was not autosaved, so your saves (and Continue) still hold the career as it was before it. " +
                "Start menu → New Game begins a new career; Load picks up an earlier save.");
            return;
        }
        Autosave();

        // New mail lands as a toast in the notification corner.
        if (!HeadlessAutoBoot)
        {
            int newMail = _world.Mail.Count(m => !m.Read) - unreadBefore;
            if (newMail > 0)
                Desktop.Notify("✉", $"{newMail} new message{(newMail == 1 ? "" : "s")}",
                    _world.Mail.LastOrDefault(m => !m.Read)?.Subject ?? "",
                    () => NavigateTo(Tab.Inbox));
        }

        // One of your cards lost its main event — time stops for the decision.
        if (r.MainEventLost is { } hit)
        {
            Booking.SelectEvent(hit.Id);
            if (!BriefingOnStop) NavigateTo(Tab.BookEvent);
            var topNow = hit.Card.LastOrDefault()?.Id;   // the bout now at the top: a new headliner replaces it
            StopLine($"▶ Time stopped: {hit.Name} lost its main event. The briefing says who and why; book a new headliner.",
                w => w.Get(hit.Id) is { Status: EventStatus.Scheduled } open && open.Card.LastOrDefault()?.Id == topNow);
        }

        // A rival's offer for one of your fighters needs an answer now (a champion or
        // headliner, or its last week): time stops, and the briefing carries the three ways forward.
        if (r.OfferNeedsYou is { } bid && _world.Get(bid.Fighter) is { } courted)
        {
            string abbr = _world.Get(bid.From)?.Abbreviation ?? "A rival";
            if (bid.Kind == MmaManager.Core.Model.RivalOfferKind.FreeAgent)
            {
                // A free agent you're courting: no Desk card, no match — the table or let him go.
                if (!BriefingOnStop) NegotiateFighter(courted.Id.Value);
                StopLine(Lifers.Gendered(courted, DeskCalls.CameBackToday(_world, bid)
                    ? $"▶ Time stopped: {abbr} came back for {courted.FirstName} {courted.LastName} — he signs with them after {bid.Deadline:d MMM} unless you beat it. Sit down with him, or let him go: the briefing has both."
                    : $"▶ Time stopped: {abbr} has made {courted.FirstName} {courted.LastName} an offer — he signs it after {bid.Deadline:d MMM} unless you beat it. Sit down with him, or let him go: the briefing has both."),
                    w => OfferStands(w, bid));
            }
            else
            {
                if (!BriefingOnStop) NavigateTo(Tab.Home);
                StopLine(Lifers.Gendered(courted, $"▶ Time stopped: {abbr} has made {courted.FullName} an offer. "
                           + "Match it, sit down with him, or let him go — the briefing has all three."),
                    w => OfferStands(w, bid));
            }
        }

        // Reached one of your cards — the advance force-pauses on fight night.
        if (r.PendingPlayerEvent is { } pending)
        {
            Booking.SelectEvent(pending.Id);
            if (!BriefingOnStop) NavigateTo(Tab.BookEvent);
            StopLine(pending.Format == EventFormat.Tournament
                ? $"▶ Time stopped: {pending.Name} is tonight. Run the bracket from the red fight-night bar."
                : $"▶ Time stopped: {pending.Name} is tonight. Use Watch Live or Sim Result in the red fight-night bar.",
                w => w.Get(pending.Id) is { Status: EventStatus.Scheduled });
        }

        // Every stop gets the briefing: why it stopped, the fix, what happened, what's next.
        Briefing.AfterAdvance(_world, before, r, weeks);
        if (r.MainEventLost is null && r.PendingPlayerEvent is null && r.OfferNeedsYou is null)
        {
            string span = weeks > 1 ? "The month is up" : "The week is up";
            StatusText = Briefing.Kind == BriefingKind.Quiet
                ? $"{span} — nothing new needs you."
                : $"▶ {span}. First on your desk: {Briefing.Headline}";
        }
        ShowBriefing();
    }

    /// <summary>
    /// The player card whose night has arrived (time can't move past it). None while watching: a watcher's
    /// PlayerPromotion is id 0, the same id a local club card carries, and the fight-night bar must never run a
    /// hall show on his behalf (PR #109 review: "Local Fight Night — Las Vegas", ModernObserver(7), 7 May 2026).
    /// </summary>
    private Core.Model.Event? DuePlayerEvent() => _world is not { HasPlayer: true } ? null : _world.Events.Values
        .Where(e => e.Status == EventStatus.Scheduled && PlayerHouse.Is(_world, e.Promotion) && e.Date <= _world.CurrentDate)
        .OrderBy(e => e.Date).ThenBy(e => e.Id.Value)
        .FirstOrDefault();

    private bool _isFightNight;
    /// <summary>True while a due player card is waiting on the watch/sim decision.</summary>
    public bool IsFightNight { get => _isFightNight; private set => Set(ref _isFightNight, value); }

    private string _fightNightLine = "";
    public string FightNightLine { get => _fightNightLine; private set => Set(ref _fightNightLine, value); }

    // Sim tonight's card without the broadcast and land on the results.
    private void SimPendingEvent()
    {
        if (DuePlayerEvent() is not { } ev) return;
        if (NightBroken) { StatusText = NightBrokenLine; return; }   // running it again would fight its bouts twice
        var before = BriefingBaseline.Take(_world);
        BeforeTheDoors(ev, live: false);
        RunTheNight(ev, playByPlay: false);
        RefreshAll();
        Autosave();
        EventsPage.Select(ev.Id.Value);
        var fin = ev.Financials;
        if (ev.Format == EventFormat.Tournament)
        {
            // A bracket night lands on its bracket (the Bracket Desk), not on a card page.
            Tournament.ShowNight(ev.Id);
            if (!BriefingOnStop) NavigateTo(Tab.BookEvent);
            var board = Tournament.Board;
            StatusText = ev.Status == EventStatus.Cancelled
                ? $"{ev.Name} was called off: you couldn't field a full bracket tonight."
                : (board?.HasChampion == true ? $"{board.ChampionName} wins {ev.Name}." : $"{ev.Name} ends without a champion.")
                  + (fin is null ? "" : $" House {fin.Attendance:N0}, gate {fin.GateRevenue}.");
        }
        else
        {
            if (!BriefingOnStop) NavigateTo(Tab.Events);
            NightOnTheStrip(ev);
        }
        // The result is on the strip; a big night then takes the desk, and the
        // briefing (the night's results, what's next) follows it.
        Briefing.AfterCard(_world, before, ev);
        Moments.Offer(_world, ev);
        ShowBriefing();
    }

    /// <summary>
    /// The strip after a card's night (simmed, or watched to the end of the broadcast): in the books, or - when the
    /// card fell apart before the doors opened - called off (the Events app's words; never "in the books").
    /// </summary>
    private void NightOnTheStrip(Core.Model.Event ev)
    {
        if (ev.Status == EventStatus.Cancelled)
        {
            StatusText = $"{ev.Name} was called off — the card fell apart before the doors opened. Your inbox has who dropped out and why.";
            return;
        }
        var fin = ev.Financials;
        StatusText = fin is null
            ? $"{ev.Name} is in the books — results are on the event page."
            : $"{ev.Name} is in the books — house {fin.Attendance:N0}, gate {fin.GateRevenue}.";
    }

    // Run one of the player's booked cards now, with commentary, and open the
    // fight-night broadcast window over the shell.
    private void RunLive(Core.Model.Event ev)
    {
        if (NightBroken) { StatusText = NightBrokenLine; return; }   // running it again would fight its bouts twice
        var before = BriefingBaseline.Take(_world);
        BeforeTheDoors(ev, live: true);
        // The tale of the tape reads form as it stood going in: running the card moves it.
        var formBefore = ev.Card.SelectMany(f => new[] { f.RedCorner, f.BlueCorner }).Distinct()
            .Select(id => _world.Get(id)).Where(x => x is not null)
            .ToDictionary(x => x!.Id, x => x!.Momentum);
        // The stop line ("... is tonight") goes now; the result waits for the broadcast to end.
        var poster = PosterFactory.For(_world, ev);   // the night as billed (a local discovered on it is still "Local Striker")
        StatusText = $"{ev.Name} is on air.";
        RunTheNight(ev, playByPlay: true);
        Watch.Load(_world, ev, formBefore: formBefore, poster: poster);
        RefreshAll();
        Autosave();

        // Nothing was fought: no broadcast of an empty card, just the truth on the strip and the briefing.
        if (ev.Status == EventStatus.Cancelled)
        {
            NightOnTheStrip(ev);
            Briefing.AfterCard(_world, before, ev);
            ShowBriefing();
            return;
        }

        // Headless harness runs drive Watch state directly (no window to show).
        if (HeadlessAutoBoot) { NightOnTheStrip(ev); Briefing.AfterCard(_world, before, ev); Moments.Offer(_world, ev); ShowBriefing(); return; }

        var win = new WatchWindow { DataContext = this };
        if (System.Windows.Application.Current?.MainWindow is { IsLoaded: true } owner)
            win.Owner = owner;
        Watch.Start();
        win.ShowDialog();
        Watch.Pause();   // leaving the arena stops the broadcast clock

        // Only now do the strip and the briefing learn the results: set before the broadcast,
        // they would spoil the night from behind the arena window.
        NightOnTheStrip(ev);
        Briefing.AfterCard(_world, before, ev);

        // Back on the desk after the broadcast: a big night takes the screen
        // (never over the arena, which may still be mid-card when the player leaves).
        Moments.Offer(_world, ev);
        ShowBriefing();
    }

    /// <summary>
    /// Fight week on a player card, then (only if it did something) the pause before the doors open: what was lost
    /// at the scale and in camp, and the stand-ins that can still save it. Nothing at all on a quiet night - the door
    /// carries straight on. The night is held in memory by the tick until RunEventLive, so the pause is modal and
    /// nothing may save or advance meanwhile (<see cref="NightOnHold"/>; loading or starting another career is safe: a
    /// new World drops the held night). One-night brackets have no fight week.
    /// </summary>
    private void BeforeTheDoors(Core.Model.Event ev, bool live)
    {
        LastPause = null;
        if (_world is null || ev.Format == EventFormat.Tournament) return;
        // From here until RunEventLive has taken the held night, the world must not be written (NightOnHold).
        // A retry after a failure (the pause window threw) gets the same report back: nothing is rolled twice.
        // A failure inside fight week itself holds nothing (the tick only keeps a night it finished rolling) and may
        // leave the week half applied (bouts pulled, injuries set, letters sent): the world is broken, not held, so
        // nothing writes it and the night is never rolled again. (A failure after this, in the pause window, leaves
        // the night properly held: that stays a hold, recoverable from the fight-night bar.)
        FightNightReport? report;
        try { report = _tick.PrepareFightNight(_world, ev); }
        catch { MarkNightBroken(ev); throw; }
        if (report is null) return;
        _heldNight = ev;
        if (!report.AnythingHappened) return;
        var vm = new FightNightPauseViewModel(_world, _tick, ev, report, live);
        LastPause = vm;
        if (HeadlessAutoBoot) { HeadlessPauseAnswer?.Invoke(vm); return; }
        var win = new FightNightPauseWindow { DataContext = vm };
        if (System.Windows.Application.Current?.MainWindow is { IsLoaded: true } owner) win.Owner = owner;
        win.ShowDialog();
    }

    // The card whose fight week was rolled by BeforeTheDoors (null before any).
    private Core.Model.Event? _heldNight;

    /// <summary>
    /// A fight night is held between fight week and the card: the tick still holds its generator for this world.
    /// Read from the tick itself, so it ends exactly when RunEventLive takes the night (or the card is cancelled or
    /// removed, or another world is loaded) and can never stick. While it holds, nothing may save, autosave or advance
    /// (a save would keep the rolled card without the generator, and a reload would roll fight week again).
    /// </summary>
    // What Save and Advance say while the night is held (reachable after the crash guard's "keep playing" in the pause).
    private const string NightOnHoldLine = "Tonight's card is waiting at the doors: run it from the red fight-night bar (Watch Live or Sim Result) before saving or moving on.";

    internal bool NightOnHold => _heldNight is { } held && _world is not null && _tick.PreparedFightNight(_world, held) is not null;

    /// <summary>
    /// The world whose card threw part-way through being run (null when none did). The tick has already taken the held
    /// night, so some bouts may be fought and booked while the card still reads as scheduled: saving it would keep a
    /// half-run night, and running it again would fight its bouts twice. Nothing is repaired here; Save, Autosave,
    /// Advance and the night's own buttons refuse, and the way on is to load (a new World ends it, as a held night).
    /// </summary>
    private World? _brokenNightWorld;
    private string _brokenNightName = "";

    /// <summary>A card of this world broke off while it was being run (see <see cref="_brokenNightWorld"/>).</summary>
    internal bool NightBroken => _brokenNightWorld is not null && ReferenceEquals(_brokenNightWorld, _world);

    private string NightBrokenLine =>
        $"{_brokenNightName} broke off part-way through: this world can't be saved or moved on. Load your last save (Start menu → Load; your autosave is from before tonight) to carry on.";

    // Run the card (the held night, if fight week paused it). A failure inside marks the world broken before it goes
    // on to the crash guard, so nothing then writes or re-runs the half-run night.
    private void RunTheNight(Core.Model.Event ev, bool playByPlay)
    {
        try { _tick.RunEventLive(_world, ev, playByPlay); }
        catch { MarkNightBroken(ev); throw; }
    }

    // This world's night failed from fight week onward: refuse every write and every re-run until another world is loaded.
    private void MarkNightBroken(Core.Model.Event ev)
    {
        _brokenNightWorld = _world;
        _brokenNightName = ev.Name;
        StatusText = NightBrokenLine;
    }

    /// <summary>The last fight-night pause shown (null when the night was quiet), for the harness.</summary>
    internal FightNightPauseViewModel? LastPause { get; private set; }

    /// <summary>Harness only: answers a fight-night pause when there is no window (headless). Null: answer nothing.</summary>
    internal static Action<FightNightPauseViewModel>? HeadlessPauseAnswer { get; set; }

    private void Save()
    {
        if (_world is not { } world || IsSkipping) return;
        if (NightOnHold) { StatusText = NightOnHoldLine; return; }
        if (NightBroken) { StatusText = NightBrokenLine; return; }

        // Default the save name to the org so a career's saves sort together.
        string name = world.Get(world.PlayerPromotion)?.Abbreviation.ToLowerInvariant() is { Length: > 0 } abbr
            ? $"{abbr}-career" : world.HasPlayer ? "career" : $"ringside-{world.CurrentDate.Year}";
        var dialog = new SaveFileDialog
        {
            Filter = "MMA save (*.mmasave)|*.mmasave", DefaultExt = ".mmasave",
            FileName = name, InitialDirectory = SaveLocator.Ensure(),
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            SaveGame.Save(world, dialog.FileName);
            StatusText = $"Career saved to {Path.GetFileName(dialog.FileName)}.";
            RefreshContinue();
        }
        catch (Exception ex)
        {
            Alert("SAVE FAILED",
                $"Save failed — {Path.GetFileName(dialog.FileName)} was not written: {ex.Message}",
                $"The career was not saved to {Path.GetFileName(dialog.FileName)}. Nothing in the game has changed; try saving again, to another name or folder.",
                ex.Message);
        }
    }

    /// <summary>
    /// A safety-net save after every advance and every settled fight night,
    /// written silently to autosave.mmasave in the default save directory —
    /// so CONTINUE always has tonight's world even if the player never saves.
    /// </summary>
    private void Autosave()
    {
        // Headless render/selftest runs advance time too — never let the
        // harness write into the player's real save directory.
        if (_world is null || HeadlessAutoBoot || NightOnHold || NightBroken) return;
        try
        {
            SaveGame.Save(_world, Path.Combine(SaveLocator.Ensure(), "autosave.mmasave"));
            RefreshContinue();
        }
        catch { /* an autosave must never interrupt play */ }
    }

    private void RefreshContinue()
    {
        if (SaveLocator.MostRecent() is not { } recent) return;
        HasContinue = true;
        ContinueDetail = $"{Path.GetFileNameWithoutExtension(recent.Name)}  ·  saved {recent.LastWriteTime:d MMM yyyy, HH:mm}";
    }

    private void Load()
    {
        if (IsSkipping) return;
        var picker = new LoadGameWindow();
        if (System.Windows.Application.Current?.MainWindow is { IsLoaded: true } owner)
            picker.Owner = owner;
        if (picker.ShowDialog() != true || picker.ChosenPath is null) return;
        LoadFromPath(picker.ChosenPath);
    }

    internal void LoadFromPath(string path)
    {
        try
        {
            _world = SaveGame.Load(path);
            _world.ArtCatalog = ArtCatalog;                      // re-attach for future newgens
            Tryout.Welcome = "";
            Moments.Reset();
            Briefing.Reset();
            Briefing.Loaded(_world);                             // chapters in the save were told already
            LastAdvance = $"Loaded {Path.GetFileName(path)}.";
            StatusText = "";   // the last career's results don't carry over
            IsGameStarted = true;
            RefreshAll();
            BeginSession();
        }
        catch (Exception ex)
        {
            StartScreenError = IsGameStarted ? "" : $"Couldn't load {Path.GetFileName(path)} — {ex.Message}";
            Alert("LOAD FAILED",
                $"Load failed — {Path.GetFileName(path)} could not be opened: {ex.Message}",
                $"{Path.GetFileName(path)} could not be loaded. It may be damaged or from an older version of the game " +
                "(saves don't carry across versions). Load another save, or start a new career.",
                ex.Message);
        }
    }

    private string _startScreenError = "";
    /// <summary>A load failure surfaced on the start screen (the status strip is hidden there).</summary>
    public string StartScreenError { get => _startScreenError; private set => Set(ref _startScreenError, value); }

    // --- The sign-in moment (the OS boots, then the day begins) -------------
    private bool _isBooting;
    /// <summary>True during the brief PromoterOS sign-in interstitial.</summary>
    public bool IsBooting { get => _isBooting; private set => Set(ref _isBooting, value); }

    private string _bootLine = "";
    public string BootLine { get => _bootLine; private set => Set(ref _bootLine, value); }

    private void BeginSession()
    {
        // The harness has no patience for theatre.
        if (HeadlessAutoBoot) { Desktop.Open("home"); return; }

        IsBooting = true;
        BootLine = IsObserving ? "Taking a seat at ringside" : $"Signing in — the desk of {OrgName}";
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.9) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            IsBooting = false;
            Desktop.Open("home");
            MorningBriefing();
        };
        timer.Start();
    }

    /// <summary>The first toast of the day: what's waiting on the desk.</summary>
    private void MorningBriefing()
    {
        if (_world is null) return;
        if (IsObserving)
        {
            Desktop.Notify("🔔", "A seat at ringside", IsWatchingToday
                    ? "No promotion of your own: today's sport is yours to watch. The champions, the feuds and the big nights are on Ringside."
                    : "No promotion of your own yet. Watch the sport take shape, and found yours when you're ready.",
                () => Desktop.Open("ringside"));
            return;
        }
        int unread = _world.Mail.Count(m => !m.Read);
        var next = _world.Events.Values
            .Where(e => e.Status == EventStatus.Scheduled && PlayerHouse.Is(_world, e.Promotion))
            .OrderBy(e => e.Date).FirstOrDefault();
        string agenda = next is null
            ? "No card on the calendar — the cage is waiting."
            : $"Next card: {next.Name}, {Math.Max(0, next.Date.DayNumber - _world.CurrentDate.DayNumber)} days out.";
        Desktop.Notify("☀", "Good morning, boss",
            $"{(unread > 0 ? $"{unread} unread message{(unread == 1 ? "" : "s")}. " : "")}{agenda}",
            () => NavigateTo(unread > 0 ? Tab.Inbox : Tab.BookEvent));
    }

    /// <summary>The sticky note on the desk: what actually needs doing.</summary>
    public ObservableCollection<string> DeskNotes { get; } = new();

    private void RefreshDeskNotes(Promotion? promo)
    {
        DeskNotes.Clear();
        if (_world is not null && IsObserving) { RingsideNotes(); return; }
        if (_world is null || promo is null) return;

        var next = _world.Events.Values
            .Where(e => e.Status == EventStatus.Scheduled && e.Promotion == promo.Id)
            .OrderBy(e => e.Date).FirstOrDefault();
        DeskNotes.Add(next is null
            ? "book the next card!"
            : $"{next.Name} — {Math.Max(0, next.Date.DayNumber - _world.CurrentDate.DayNumber)} days out");

        int expiring = _world.RosterOf(promo.Id).Count(f =>
            f.Status == FighterStatus.Active && f.Contract is { FightsRemaining: <= 1 });
        if (expiring > 0) DeskNotes.Add($"{expiring} deal{(expiring == 1 ? "" : "s")} running out — re-sign or lose them");

        int unread = _world.Mail.Count(m => !m.Read);
        if (unread > 0) DeskNotes.Add($"{unread} unread message{(unread == 1 ? "" : "s")}");

        if (promo.Balance.Amount < 0) DeskNotes.Add("the books are IN THE RED");
        if (DeskNotes.Count == 1 && next is not null) DeskNotes.Add("all quiet — build something");
    }

    // --- Refresh ------------------------------------------------------------
    private void RefreshAll()
    {
        if (_world is null) return;
        FighterRow.EraWorld = _world;   // every label below reads the sport's era (open weight in 1993)
        var player = _world.Get(_world.PlayerPromotion);
        Title = player is null ? "PromoterOS" : $"PromoterOS — {player.Name}";
        PlayerLogo = player is null ? null : LogoFactory.ForPromotion(player);
        DateText = _world.CurrentDate.ToString("dddd, d MMMM yyyy");
        BalanceText = player?.Balance.ToString() ?? (IsObserving ? "Watching from ringside" : "—");
        OnPropertyChanged(nameof(IsObserving));
        OnPropertyChanged(nameof(IsWatchingOrigins));
        OnPropertyChanged(nameof(IsWatchingToday));
        OnPropertyChanged(nameof(QuarterTip));
        OnPropertyChanged(nameof(ScoutTip));
        // No house of the player's: Ringside replaces the house's apps (and they come back when he founds one).
        Desktop.SetObserving(IsObserving);
        Desktop.ShowTryoutApp(TryoutApplies);

        // The sidebar wears the org: name, the climb, and the org's signature
        // accent colour (the same one that dresses its posters) pushed into the
        // app resources so every {DynamicResource OrgAccent} follows the player.
        OrgName = player?.Name ?? (IsObserving ? "Ringside" : "");
        if (player is not null)
        {
            var standing = Core.Sim.Org.OrgSizing.Progress(player);
            OrgTierProgress = standing.Percent;
            OrgTierLine = standing.Next is { } next
                ? $"{Core.Sim.Org.OrgSizing.Label(standing.Tier)} · {standing.Percent}% to {Core.Sim.Org.OrgSizing.Label(next)}"
                : $"{Core.Sim.Org.OrgSizing.Label(standing.Tier)} · top of the sport";
        }
        if (System.Windows.Application.Current is { } app)
        {
            var accent = PosterFactory.AccentFor(player);
            var brush = new SolidColorBrush(accent); brush.Freeze();
            var dim = new SolidColorBrush(Color.FromArgb(0x46, accent.R, accent.G, accent.B)); dim.Freeze();
            app.Resources["OrgAccent"] = brush;
            app.Resources["OrgAccentDim"] = dim;
        }
        // (StatusText is the player's last result — a refresh must never
        // overwrite it, or every action's message is lost the moment it lands.)

        Promotions.Clear();
        Organizations.Clear();
        foreach (var p in _world.Promotions.Values.Where(p => !p.Defunct).OrderByDescending(p => p.Prestige.Value))
        {
            Promotions.Add(new PromotionRow(p, _world));
            Organizations.Add(p);
        }
        // Default the rankings view to the player's promotion (set the backing
        // field so we don't refresh standings twice during RefreshAll).
        _selectedOrg = _world.Get(_world.PlayerPromotion) ?? Organizations.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedOrg));
        RefreshRankingPicks();   // (after the viewed house is known: the picks are labelled by it)

        // Index every simulated bout so fighter profiles can show their history.
        _fightIndex = _world.Events.Values
            .SelectMany(e => e.Card.Select(f => (fight: f, ev: e)))
            .ToDictionary(x => x.fight.Id, x => (x.fight, x.ev));

        // Fight night: a due player card holds time hostage until watched/simmed.
        var tonight = DuePlayerEvent();
        IsFightNight = tonight is not null;
        IsBracketNight = tonight?.Format == EventFormat.Tournament;
        FightNightLine = tonight is null ? ""
            : IsBracketNight ? $"🔔  FIGHT NIGHT — {tonight.Name}: the bracket is drawn from your roster tonight"
            : $"🔔  FIGHT NIGHT — {tonight.Name}, {tonight.Card.Count} bout{(tonight.Card.Count == 1 ? "" : "s")}  ·  weigh-ins and medicals as the doors open";

        RefreshRoster();
        RefreshStandings();
        EventsPage.Attach(_world);
        Dashboard.Attach(_world);
        Booking.Attach(_world);
        Tournament.Attach(_world);
        Contracts.Attach(_world);
        Finance.Attach(_world);
        Media.Attach(_world);
        News.Attach(_world);
        Mail.Attach(_world);
        Org.Attach(_world);
        WorldRankings.Attach(_world);
        WorldMap.Attach(_world);
        Camps.Attach(_world);
        MyRoster.Attach(_world);
        Notes.Attach(_world);
        OrgsPage.Attach(_world);
        Planner.Attach(_world);
        // The Story So Far is an Origins app: on the desktop only while an Origins world is loaded.
        Desktop.ShowStoryApp(_world.Mode == WorldMode.Origins);
        if (_world.Mode == WorldMode.Origins) Story.Attach(_world);
        if (IsObserving) Ringside.Attach(_world);
        if (TryoutApplies || Desktop.Windows.Any(w => w.Spec.Id == "tryout")) Tryout.Attach(_world);
        if (Desktop.Windows.Any(w => w.Spec.Id == "briefing")) Briefing.Attach(_world);   // (opening it attaches it)
        RefreshDeskNotes(player);
        // A "time stopped" line goes once what stopped the clock is dealt with (and never outlives another message).
        if (_stopLine is { } stop)
        {
            if (!ReferenceEquals(_statusText, stop.Line)) _stopLine = null;
            else if (!stop.Stands(_world)) { _stopLine = null; StatusText = ""; }
        }
    }

    // The strip's current "time stopped" line and what keeps it true (null when the strip says something else).
    private (string Line, Func<World, bool> Stands)? _stopLine;

    /// <summary>Put a "time stopped" line on the strip that stands only while <paramref name="stands"/> holds.</summary>
    private void StopLine(string line, Func<World, bool> stands)
    {
        StatusText = line;
        _stopLine = (_statusText, stands);
    }

    // A rival's offer that stopped the clock is still the one on the table, unanswered.
    private static bool OfferStands(World w, RivalOffer bid) =>
        OfferMarket.LiveFor(w, bid.Fighter) is { State: RivalOfferState.Pending } live && live.Id == bid.Id;

    private void RefreshRoster()
    {
        if (_world is null) return;
        int? keepId = SelectedFighter?.Id;
        // The world database: search and filters run over everyone (built lazily,
        // only once the Fighters app has been opened).
        FightersPage.Attach(_world, _fightIndex);

        // Keep the same fighter on the profile across advances — whoever was opened,
        // wherever from: the profile must never silently become someone else. A fresh
        // world with no selection starts on the best fighter by the scout's read.
        SelectedFighter = keepId is { } id && _world.Get(new FighterId(id)) is { } kept
            ? new FighterRow(kept, _world, _fightIndex)
            : _world.Fighters.Values.Where(f => f.Status != FighterStatus.Retired)
                .OrderByDescending(f => FighterRow.Scouted(_world, f)).ThenBy(f => f.Id.Value)
                .Select(f => new FighterRow(f, _world, _fightIndex)).FirstOrDefault();
    }

    private void RefreshStandings()
    {
        if (_world is null) return;
        Standings.Clear();
        ChampionText = "";
        ChampionReign = "";
        ChampionPortrait = null;
        ChampionId = 0;
        var org = SelectedOrg ?? _world.Get(_world.PlayerPromotion);

        // Regional popularity + bio for the selected promotion.
        OrgRegions.Clear();
        SelectedOrgBio = org is null ? "" : Core.Sim.Flavor.Biographer.Promotion(_world, org);
        if (org is not null)
            foreach (var region in Enum.GetValues<Region>())
                OrgRegions.Add(new RatingBar(FighterRow.Pretty(region.ToString()),
                    Core.Sim.Geography.Reputation.OrgInRegion(_world, org, region)));

        var div = org?.Divisions.FirstOrDefault(d => d.WeightClass == RankingDivision.WeightClass && d.Sex == RankingDivision.Sex);
        // Which division of THIS house the pick lands on, when the era makes it ambiguous (its open division,
        // or a weight band after its split): "CHAMPION · OPEN WEIGHT". Today it stays "CHAMPION".
        ChampionKicker = div is not null && _world.Mode == WorldMode.Origins
            ? $"CHAMPION  ·  {FighterRow.DivisionLabel(div).ToUpperInvariant()}" : "CHAMPION";
        if (div is null) return;

        if (div.Title is { } tid && _world.Get(tid) is { CurrentChampion: { } cid } title && _world.Get(cid) is { } champ)
        {
            ChampionText = $"{champ.FullName}  ({champ.Record})";
            ChampionPortrait = Portraits.For(champ, _world);
            ChampionId = champ.Id.Value;
            var reign = title.Lineage.LastOrDefault(r => r.LostOn is null);
            string beltName = $"belt prestige {title.Prestige.Value}";
            bool bracket = org?.Rules.ShowFormat == ShowFormat.OneNightTournament;
            ChampionReign = reign is null
                ? beltName
                : bracket
                    ? $"Won the tournament {reign.WonOn:MMM yyyy}" + (reign.Defenses > 0 ? $"  ·  won it again {reign.Defenses}×" : "") + $"  ·  {beltName}"
                    : $"Champion since {reign.WonOn:MMM yyyy}  ·  {reign.Defenses} defense{(reign.Defenses == 1 ? "" : "s")}  ·  {beltName}";
            Standings.Add(new RankRow("C", champ, _world));
        }
        else if (div.Title is { } vid && _world.Get(vid) is { } vacant && vacant.Lineage.LastOrDefault() is { LostOn: { } gone } last
                 && _world.Get(last.Champion) is { } former)
            // A belt that has had champions is vacant AGAIN: say who held it last and how it came free.
            ChampionText = last.Vacated
                ? $"Vacant since {gone:MMM yyyy} — {former.FullName} left it without losing it"
                : $"Vacant since {gone:MMM yyyy} — last held by {former.FullName}";
        else if (div.Title is null && div.Open)
            ChampionText = "No belt here — this house's nights crown nobody";
        else ChampionText = "Vacant — the belt is waiting for a first champion";

        int rank = 1;
        foreach (var id in div.Rankings)
            if (_world.Get(id) is { } f) Standings.Add(new RankRow($"#{rank++}", f, _world));
    }

}
