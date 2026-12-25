using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media;
using MmaManager.Core.Model;
using MmaManager.Core.Sim.Living;
using MmaManager.Wpf.Art;
using MmaManager.Wpf.Mvvm;

namespace MmaManager.Wpf.ViewModels;

/// <summary>
/// Before the doors open: what fight week did to the player's card (<see cref="WorldTick.PrepareFightNight"/>) and
/// the answers he can still give - a stand-in from the roster or the free-agent pool, an unnamed local, or nothing.
/// Every number is the sim's (<see cref="FightNight.StandIns"/>, the report's live reads); the panel only words them.
/// The night is held in memory while this is up: the only way out is <see cref="RunCommand"/>, which runs the card.
/// </summary>
public sealed class FightNightPauseViewModel : ObservableObject
{
    private readonly World _w;
    private readonly WorldTick _tick;
    private readonly Event _ev;
    private readonly bool _live;

    public FightNightPauseViewModel(World world, WorldTick tick, Event ev, FightNightReport report, bool live)
    {
        _w = world; _tick = tick; _ev = ev; _live = live;
        Report = report;
        // Top of the bill first: the main event, then down the running order.
        foreach (var lost in report.Lost.OrderByDescending(l => l.WasMainEvent).ThenByDescending(l => l.BillingIndex))
            Lost.Add(new PauseLostBout(this, lost));
        // A belt lost at the scale first: that is the one he must not find out about afterwards.
        foreach (var m in report.WeightMisses.OrderByDescending(m => m.ChampionStripped).ThenByDescending(m => m.TitleOffTheLine is not null))
            Misses.Add(new PauseMiss(world, m));
        RunCommand = new RelayCommand(Run, () => !IsFinished);
        Refresh();
    }

    public FightNightReport Report { get; }
    public string EventName => _ev.Name;
    public string Kicker => $"{_ev.Name}  ·  before the doors open".ToUpperInvariant();

    public ObservableCollection<PauseLostBout> Lost { get; } = new();
    public ObservableCollection<PauseMiss> Misses { get; } = new();
    public ObservableCollection<string> BeltsOff { get; } = new();
    public bool HasLost => Lost.Count > 0;
    public bool HasMisses => Misses.Count > 0;
    public bool HasBeltsOff => BeltsOff.Count > 0;

    private string _headline = "", _lede = "", _topLine = "", _paddingLine = "", _cancelLine = "", _primaryText = "", _openLine = "";
    private bool _cancelling;
    public string Headline { get => _headline; private set => Set(ref _headline, value); }
    public string Lede { get => _lede; private set => Set(ref _lede, value); }
    /// <summary>The bout that tops the bill as it stands now.</summary>
    public string TopLine { get => _topLine; private set => Set(ref _topLine, value); }
    /// <summary>What the house will add to fill the card (the night's own loop, previewed).</summary>
    public string PaddingLine { get => _paddingLine; private set => Set(ref _paddingLine, value); }
    /// <summary>Lost bouts still unanswered, as it stands.</summary>
    public string OpenLine { get => _openLine; private set => Set(ref _openLine, value); }
    /// <summary>Running it now calls the card off: the warning (empty when the card stands).</summary>
    public string CancelLine { get => _cancelLine; private set => Set(ref _cancelLine, value); }
    public bool IsCancelling { get => _cancelling; private set => Set(ref _cancelling, value); }
    public string PrimaryText { get => _primaryText; private set => Set(ref _primaryText, value); }

    public ICommand RunCommand { get; }
    public bool IsFinished { get; private set; }
    /// <summary>Raised once, when the player chose to run the night (the window closes on it).</summary>
    public event Action? Finished;
    /// <summary>Ask before calling the card off (the window sets it; headless leaves it null and goes ahead).</summary>
    public Func<string, string, string?, string, string, bool>? Confirm { get; set; }

    /// <summary>Re-read the card as it stands (after an answer): headline, footer, every bout's state.</summary>
    internal void Refresh()
    {
        foreach (var l in Lost) l.Refresh();
        var r = Report;

        // Belts the fight-night check took off, worded from the card as it stands: the check runs before the fight-week
        // pullouts, so the bout may since have come off the card itself.
        BeltsOff.Clear();
        foreach (var b in r.BeltsOff)
            BeltsOff.Add(StillOnCard(b.Bout)
                ? $"{BeltName(b.Belt)} is off {Matchup(b.Bout)}: the fight-night check found the belt can't be fought for tonight. The bout goes ahead as a non-title fight."
                : $"{BeltName(b.Belt)} came off {Matchup(b.Bout)} at the fight-night check, and the bout was then lost in fight week (see above): neither the belt nor the bout is on tonight.");
        IsCancelling = r.WouldBeCancelled;

        // The most important thing first.
        var mainLost = r.Lost.FirstOrDefault(l => l.WasMainEvent);
        var stripped = r.WeightMisses.FirstOrDefault(m => m.ChampionStripped);
        var offLine = r.WeightMisses.FirstOrDefault(m => m.TitleOffTheLine is not null);
        int open = r.Unanswered.Count();
        if (r.WouldBeCancelled)
        {
            Headline = $"Fight week emptied the card: {_ev.Name} is off unless someone steps in.";
            Lede = "Every bout on it is gone. Book a stand-in below and the night goes ahead; leave it, and the card is called off at the door.";
        }
        else if (mainLost is not null && !mainLost.IsSettled(_ev))
        {
            Headline = $"Your main event is off: {Name(mainLost.Out)} is out.";
            Lede = $"{Cap(OutWhy(mainLost))}. {Name(mainLost.Stranded)} is left without an opponent"
                   + (mainLost.Belt is { } b ? $", and the {BeltName(b)} came off the card with the bout." : ".");
        }
        else if (mainLost?.StrandedRebooked(_ev) is { } movedTo)
        {
            // Still off, but nothing is left to answer: its stranded man now fights in another lost bout's place.
            Headline = $"Your main event is off: {Name(mainLost.Out)} is out, and {Name(mainLost.Stranded)} fights in {SlotOf(movedTo)} instead.";
            Lede = "Nothing is left to answer for the bout you booked on top: it stays off the card"
                   + (mainLost.Belt is { } b ? $", and the {BeltName(b)} with it." : ".");
        }
        else if (stripped is not null)
        {
            Headline = $"{Name(stripped.Misser)} missed weight and is stripped of the {BeltName(stripped.TitleOffTheLine)}.";
            Lede = "The belt is vacant and it is not on the line tonight. The bout goes ahead at a catchweight.";
        }
        else if (offLine is not null)
        {
            Headline = $"{Name(offLine.Misser)} missed weight: the {BeltName(offLine.TitleOffTheLine)} is off the line.";
            Lede = "Nobody leaves with the belt tonight. The bout goes ahead as a non-title fight at a catchweight.";
        }
        else if (mainLost?.Replacement is not null)
        {
            Headline = $"Your main event was saved: {Matchup(mainLost.Replacement)} tops the bill.";
            Lede = "Fight week took the bout you booked; the stand-in keeps its place at the top of the card.";
        }
        else if (r.Lost.Count > 0)
        {
            Headline = r.Lost.Count == 1 ? $"A bout came off the card: {Name(r.Lost[0].Out)} is out." : $"{r.Lost.Count} bouts came off the card in fight week.";
            // "Every hole is filled" only when every lost bout has a real stand-in; a bout settled by its stranded man's
            // move stays off the card.
            int stayOff = r.Lost.Count(l => l.Replacement is null);
            Lede = open > 0 ? "Find a stand-in below, or leave it off and the card goes ahead without it."
                : stayOff == 0 ? "Every hole is filled. The doors are about to open."
                : $"Nothing is left to answer: {Plural(stayOff, "bout")} {(stayOff == 1 ? "stays" : "stay")} off the card.";
        }
        else if (r.WeightMisses.Count > 0)
        {
            var m = r.WeightMisses[0];
            Headline = r.WeightMisses.Count == 1 ? $"{Name(m.Misser)} missed weight." : $"{r.WeightMisses.Count} fighters missed weight.";
            Lede = "The bouts go ahead at a catchweight; the fines go to the house.";
        }
        else if (r.BeltsOff.Any(b => StillOnCard(b.Bout)))
        {
            // (only bouts still on the card: one that was then lost is a lost bout, headlined above)
            Headline = "A belt came off the card before the doors opened.";
            Lede = "The bout goes ahead, but not for the title.";
        }
        else
        {
            Headline = "Fight week changed the card.";
            Lede = "What came off and why is below.";
        }

        // The footer: what happens now, as it stands.
        TopLine = r.Headliner is { } top
            ? $"Tops the bill: {Matchup(top)}"
              + (top.IsTitleFight && top.Title is { } t ? $" for the {BeltName(t)}" : "")
              + (top.WeightMissBy is not null && top.CatchweightLbs is { } cw ? $", at a {cw} lb catchweight" : "") + "."
            : "Nothing is left on the card.";
        var pad = r.Padding(_w);
        int adds = pad.Bouts.Count;
        PaddingLine = r.WouldBeCancelled || adds == 0 ? ""
            : pad.LocalPairs > 0
                ? $"The house fills the card with {Plural(adds, "bout")} ({Plural(pad.LocalPairs, "local pairing")}): {pad.BoutsAfter} on the night."
                : $"The house fills the card with {Plural(adds, "bout")} from your roster: {pad.BoutsAfter} on the night.";
        OpenLine = r.WouldBeCancelled || open == 0 ? "" : open == 1 ? "One lost bout is still unanswered: it stays off the card." : $"{open} lost bouts are still unanswered: they stay off the card.";
        CancelLine = r.WouldBeCancelled
            ? $"Running it now CALLS {_ev.Name.ToUpperInvariant()} OFF: the card fell apart in fight week, and a cancelled show costs the promotion standing with fans and the press."
            : "";
        PrimaryText = r.WouldBeCancelled ? "Call the card off" : _live ? "Start the broadcast" : "Open the doors";
        OnPropertyChanged(nameof(HasLost));
        OnPropertyChanged(nameof(HasBeltsOff));
    }

    private void Run()
    {
        if (IsFinished) return;
        if (Report.WouldBeCancelled && Confirm is { } ask
            && !ask($"Call {_ev.Name} off?",
                    $"Nobody is left on the card. Calling it off at the door costs the promotion standing with fans and the press.",
                    "A stand-in for any lost bout saves the night: book one on the panel instead.",
                    "Call the card off", "Back to the card"))
            return;
        IsFinished = true;
        Finished?.Invoke();
    }

    // ---- answers (the lost-bout cards call these) ----

    internal bool Book(PauseLostBout card, FighterId id, out string? error)
    {
        bool ok = _tick.BookStandIn(_w, _ev, card.Model, id, out error);
        if (ok) Refresh();
        return ok;
    }

    internal bool BookLocal(PauseLostBout card, PrimaryStyle style, out string? error)
    {
        bool ok = _tick.BookLocalStandIn(_w, _ev, card.Model, style, out error);
        if (ok) Refresh();
        return ok;
    }

    // ---- words ----

    internal World World => _w;
    internal Event Event => _ev;
    internal string Name(FighterId id) => _w.Get(id) is { } f ? (f.LocalTalent ? $"a local {LocalScene.Label(f.PrimaryStyle).ToLowerInvariant()}" : f.FullName) : "the local opponent";
    internal string Matchup(Fight f) => $"{Billed(f.RedCorner)} vs {Billed(f.BlueCorner)}";
    // A local in a bout is billed as the night bills him ("Local Grappler"); nobody knows his name yet.
    internal string Billed(FighterId id) => _w.Get(id) is { } f ? (f.LocalTalent ? LocalScene.BilledName(f) : f.FullName) : "a local";
    // Is this bout still on tonight's card (not lost in fight week)?
    private bool StillOnCard(Fight f) => _ev.Card.Contains(f) && !Report.Lost.Any(l => ReferenceEquals(l.Bout, f));

    // Where a stand-in bout sits: the slot of the lost bout it replaced.
    internal string SlotOf(Fight f) => Report.Lost.FirstOrDefault(l => ReferenceEquals(l.Replacement, f)) is { } l
        ? l.WasMainEvent ? "the main event slot" : $"bout {l.BillingIndex + 1}'s slot"
        : "another bout on the card";
    internal string BeltName(TitleId? t) => t is { } id && _w.Get(id) is { } title ? title.Name : "title";
    internal string OutWhy(LostBout l) => l.Cause == LostBoutCause.FightWeekInjury
        ? $"{Name(l.Out)} is out injured: {l.Reason}"
        : $"{Name(l.Out)} can't fight tonight: {l.Reason}";
    internal static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
    internal static string Plural(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";
    internal static string He(Fighter? f) => f?.Sex == Sex.Female ? "she" : "he";
    internal static string His(Fighter? f) => f?.Sex == Sex.Female ? "her" : "his";
}

/// <summary>One bout fight week took off the card, and the answers to it.</summary>
public sealed class PauseLostBout : ObservableObject
{
    private readonly FightNightPauseViewModel _owner;

    internal PauseLostBout(FightNightPauseViewModel owner, LostBout lost)
    {
        _owner = owner;
        Model = lost;
        var w = owner.World;
        var outF = w.Get(lost.Out);
        var stay = w.Get(lost.Stranded);
        OutName = outF is { LocalTalent: false } ? outF.FullName : "The local opponent";
        OutFace = outF is null ? null : Portraits.Thumb(outF, w);
        OutLine = lost.Cause == LostBoutCause.FightWeekInjury ? $"Out injured: {lost.Reason}." : $"Out: {lost.Reason}.";
        StrandedName = stay is null ? "The local opponent" : stay.LocalTalent ? LocalScene.BilledName(stay) : stay.FullName;
        StrandedFace = stay is null ? null : Portraits.Thumb(stay, w);
        StrandedRecord = stay is { LocalTalent: false } ? stay.Record.ToString() ?? "" : "Local circuit";
        string where = lost.WasMainEvent ? "MAIN EVENT" : $"BOUT {lost.BillingIndex + 1} ON THE CARD";
        Tag = lost.Belt is { } b ? $"{where}  ·  {owner.BeltName(b).ToUpperInvariant()}" : where;
        _beltLine = lost.Belt is { } belt
            ? $"The {owner.BeltName(belt)} was on the line. Each name below says whether it stays on with him."
            : "";
        Styles = LocalScene.OfferedStyles.Select(s => new LocalStylePick(s, LocalScene.Label(s))).ToList();
        _style = Styles.FirstOrDefault(s => stay is not null && s.Style != stay.PrimaryStyle) ?? Styles[0];
        BookLocalCommand = new RelayCommand(BookLocal, () => CanLocal);
        Refresh();
    }

    public LostBout Model { get; }
    public string Tag { get; }
    public bool IsMainEvent => Model.WasMainEvent;
    public bool IsTitle => Model.Belt is not null;
    public string OutName { get; }
    public ImageSource? OutFace { get; }
    public string OutLine { get; }
    public string StrandedName { get; }
    public ImageSource? StrandedFace { get; }
    public string StrandedRecord { get; }
    private readonly string _beltLine;
    /// <summary>The belt that was on the bout, while the choice is open (an answered card says what happened instead).</summary>
    public string BeltLine => IsAnswered ? "" : _beltLine;

    public ObservableCollection<PauseStandIn> Options { get; } = new();
    public IReadOnlyList<LocalStylePick> Styles { get; }
    private LocalStylePick _style;
    public LocalStylePick SelectedStyle
    {
        get => _style;
        set { if (value is not null && Set(ref _style, value)) OnPropertyChanged(nameof(LocalButtonText)); }
    }
    public string LocalButtonText => $"Book an unnamed local {_style.Label.ToLowerInvariant()}";
    public ICommand BookLocalCommand { get; }

    private bool _answered, _canLocal, _hasOptions;
    private string _answeredLine = "", _error = "", _noneLine = "";
    public bool IsAnswered { get => _answered; private set { if (Set(ref _answered, value)) { OnPropertyChanged(nameof(IsOpen)); OnPropertyChanged(nameof(BeltLine)); } } }
    public bool IsOpen => !IsAnswered;
    public bool CanLocal { get => _canLocal; private set => Set(ref _canLocal, value); }
    public bool HasOptions { get => _hasOptions; private set => Set(ref _hasOptions, value); }
    public string AnsweredLine { get => _answeredLine; private set => Set(ref _answeredLine, value); }
    public string ErrorLine { get => _error; set => Set(ref _error, value); }
    public string NoneLine { get => _noneLine; private set => Set(ref _noneLine, value); }

    internal void Refresh()
    {
        var w = _owner.World;
        IsAnswered = Model.Replacement is not null;
        if (Model.Replacement is { } sub)
        {
            var other = sub.RedCorner == Model.Stranded ? sub.BlueCorner : sub.RedCorner;
            string title = sub.IsTitleFight && sub.Title is { } t ? $", with the {_owner.BeltName(t)} still on the line" : Model.Belt is not null ? ", as a non-title bout" : "";
            AnsweredLine = $"Answered: {StrandedName} fights {_owner.Billed(other)} instead{title}.";
            Options.Clear();
            CanLocal = false; HasOptions = false; NoneLine = "";
            return;
        }
        // Settled by a move: the stranded man was booked as another lost bout's stand-in, so this one takes nobody.
        if (Model.StrandedRebooked(_owner.Event) is { } moved)
        {
            IsAnswered = true;
            var other = moved.RedCorner == Model.Stranded ? moved.BlueCorner : moved.RedCorner;
            AnsweredLine = $"Settled: {StrandedName} now fights {_owner.Billed(other)} in {_owner.SlotOf(moved)}, so this bout stays off the card.";
            Options.Clear();
            CanLocal = false; HasOptions = false; NoneLine = "";
            return;
        }
        Options.Clear();
        // The sim lists the roster first; show the best three of each so a free agent is always in sight.
        var all = FightNight.StandIns(w, _owner.Event, Model, int.MaxValue);
        foreach (var s in all.Where(s => !s.FreeAgent).Take(3).Concat(all.Where(s => s.FreeAgent).Take(2)))
            Options.Add(new PauseStandIn(this, s));
        HasOptions = Options.Count > 0;
        CanLocal = FightNight.CanBookLocal(w, _owner.Event, Model);
        NoneLine = HasOptions || CanLocal
            ? _owner.Report.WouldBeCancelled
                ? "Or leave it: with nothing else on the card, the show is called off at the door."
                : "Or leave it off: the card goes ahead without it."
            : (w.Get(Model.Stranded) is null
                ? "The local opponent has gone back to the scene: the bout stays off the card"
                : "Nobody can step in on this notice: the bout stays off the card")
              + (_owner.Report.WouldBeCancelled ? ", and with nothing else on it the show is called off at the door." : ".");
    }

    internal void Book(PauseStandIn pick)
    {
        if (!_owner.Book(this, pick.Model.Fighter.Id, out var err)) ErrorLine = err ?? "He can't take this fight tonight.";
        else ErrorLine = "";
    }

    private void BookLocal()
    {
        if (!_owner.BookLocal(this, _style.Style, out var err)) ErrorLine = err ?? "No local opponent can be booked for this bout.";
        else ErrorLine = "";
    }

    internal World World => _owner.World;
}

/// <summary>A local style on offer for an unnamed stand-in.</summary>
public sealed record LocalStylePick(PrimaryStyle Style, string Label)
{
    // The house ComboBox draws its closed box from the item itself.
    public override string ToString() => Label;
}

/// <summary>One short-notice name for a stranded corner, as the scouts see him.</summary>
public sealed class PauseStandIn
{
    private readonly PauseLostBout _card;

    internal PauseStandIn(PauseLostBout card, StandIn s)
    {
        _card = card;
        Model = s;
        var f = s.Fighter;
        Name = f.FullName;
        Record = f.Record.ToString() ?? "";
        Face = Portraits.Thumb(f, card.World);
        Where = s.FreeAgent ? "Free agent" : "Your roster";
        Scouted = $"Scouted {s.ScoutedAbility}";
        CostLine = s.FreeAgent ? $"{s.Purse} for one fight, no talks" : $"{s.Purse} a fight, {FightNightPauseViewModel.His(f)} deal";
        BeltLine = card.IsTitle ? (s.KeepsBelt ? "Belt stays on the line" : "Belt off: a non-title bout") : "";
        BeltKept = s.KeepsBelt;
        ButtonText = s.FreeAgent ? $"Sign for the night: {s.Purse}" : $"Put {(f.Sex == Sex.Female ? "her" : "him")} in";
        BookCommand = new RelayCommand(() => _card.Book(this));
    }

    public StandIn Model { get; }
    public string Name { get; }
    public string Record { get; }
    public ImageSource? Face { get; }
    public string Where { get; }
    public bool FreeAgent => Model.FreeAgent;
    public string Scouted { get; }
    public string CostLine { get; }
    public string BeltLine { get; }
    public bool HasBeltLine => BeltLine.Length > 0;
    public bool BeltKept { get; }
    public string ButtonText { get; }
    public ICommand BookCommand { get; }
}

/// <summary>A weigh-in miss: who, by how much, the catchweight, the fine, and the belt when one came off.</summary>
public sealed class PauseMiss
{
    internal PauseMiss(World w, WeighInMiss m)
    {
        var f = w.Get(m.Misser);
        var opp = w.Get(m.Opponent);
        Name = f?.FullName ?? "A fighter";
        Face = f is null ? null : Portraits.Thumb(f, w);
        string against = opp is null ? "" : $" against {(opp.LocalTalent ? LocalScene.BilledName(opp) : opp.FullName)}";
        Line = $"Came in {m.OverByLbs} lb over. The bout goes ahead{against} at a {m.CatchweightLbs} lb catchweight"
               + (m.Fine.Amount > 0 ? $"; {FightNightPauseViewModel.His(f)} fine of {m.Fine} goes to the house." : ".");
        string belt = m.TitleOffTheLine is { } t && w.Get(t) is { } title ? title.Name : "title";
        Warning = m.ChampionStripped
            ? $"STRIPPED ON THE SCALE: {Name} is no longer the {belt} champion. The belt is vacant and is NOT on the line tonight."
            : m.TitleOffTheLine is not null
                ? $"THE {belt.ToUpperInvariant()} IS OFF THE LINE: nobody leaves with the belt tonight. It is a non-title fight now."
                : "";
    }

    public string Name { get; }
    public ImageSource? Face { get; }
    public string Line { get; }
    /// <summary>The strongest words: a title off the line, or a champion stripped (empty otherwise).</summary>
    public string Warning { get; }
    public bool HasWarning => Warning.Length > 0;
}
