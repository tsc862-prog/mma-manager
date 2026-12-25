using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MmaManager.Core.Model;
using MmaManager.Core.Sim.Flavor;
using MmaManager.Core.Sim.Living;
using MmaManager.Wpf.Mvvm;

namespace MmaManager.Wpf.ViewModels;

/// <summary>One line of the live broadcast — a bout intro, a round header, action, or the result.</summary>
public sealed class WatchLine
{
    public required string Text { get; init; }
    public required string Kind { get; init; }   // "Header" | "Round" | "Action" | "Result"

    /// <summary>Which bout this line belongs to (drives the "now in the cage" panel).</summary>
    public int BoutIndex { get; init; } = -1;

    /// <summary>The line split around the fighters' names, so each renders in their corner color.</summary>
    public IReadOnlyList<CornerSeg> Segments { get; init; } = Array.Empty<CornerSeg>();
}

/// <summary>
/// The bout currently in the cage: the walkout card (full-body shots, records,
/// billing), a pre-fight tale of the tape, the judges' card filling in round by
/// round, and the result block the broadcast reveals when it's over.
/// </summary>
public sealed class WatchBoutCard : ObservableObject
{
    /// <summary>The corners as they were billed at the walkout (an unnamed local is "Local Striker").</summary>
    public required string RedBilled { get; init; }
    public required string BlueBilled { get; init; }
    public required ImageSource? RedBilledBody { get; init; }
    public required ImageSource? BlueBilledBody { get; init; }
    public required string BilledResult { get; init; }

    /// <summary>A local discovered in this bout: his real name, look and result line, once the broadcast reveals him.</summary>
    public string? RedRevealed { get; init; }
    public string? BlueRevealed { get; init; }
    public ImageSource? RedRevealedBody { get; init; }
    public ImageSource? BlueRevealedBody { get; init; }
    public string? RevealedResult { get; init; }

    private bool _namesRevealed;
    /// <summary>The broadcast has read the discovery line: the panel shows his real name from here.</summary>
    public bool NamesRevealed
    {
        get => _namesRevealed;
        set
        {
            if (!Set(ref _namesRevealed, value)) return;
            OnPropertyChanged(nameof(RedName)); OnPropertyChanged(nameof(BlueName));
            OnPropertyChanged(nameof(RedBody)); OnPropertyChanged(nameof(BlueBody));
            OnPropertyChanged(nameof(ResultText));
        }
    }

    public string RedName => NamesRevealed && RedRevealed is { } n ? n : RedBilled;
    public string BlueName => NamesRevealed && BlueRevealed is { } n ? n : BlueBilled;
    public ImageSource? RedBody => NamesRevealed && RedRevealed is not null ? RedRevealedBody : RedBilledBody;
    public ImageSource? BlueBody => NamesRevealed && BlueRevealed is not null ? BlueRevealedBody : BlueBilledBody;
    public string ResultText => NamesRevealed && RevealedResult is { } r ? r : BilledResult;

    public required string RedRecord { get; init; }
    public required string BlueRecord { get; init; }
    public required string Billing { get; init; }
    public required string Stars { get; init; }
    public required IReadOnlyList<TaleRow> Stats { get; init; }

    /// <summary>Pre-fight compare (age, frame, style, form) — shown until the result.</summary>
    public required IReadOnlyList<TaleRow> Tale { get; init; }

    /// <summary>Did the red/blue corner take it (drives the winner emphasis).</summary>
    public required bool RedWon { get; init; }
    public required bool BlueWon { get; init; }

    /// <summary>The full canonical judges' card (every completed round).</summary>
    public required IReadOnlyList<TaleRow> AllScores { get; init; }

    /// <summary>The rounds scored SO FAR — the broadcast adds to this as each round ends.</summary>
    public ObservableCollection<TaleRow> Scorecard { get; } = new();

    public void RevealScoresUpTo(int completedRounds)
    {
        while (Scorecard.Count < Math.Min(completedRounds, AllScores.Count))
            Scorecard.Add(AllScores[Scorecard.Count]);
    }
}

/// <summary>
/// One bout on the running order. The result is known from the start (the card
/// is pre-simulated) but stays hidden until the broadcast reaches it — no
/// spoilers scrolling ahead of the commentary.
/// </summary>
public sealed class WatchCardRow : ObservableObject
{
    public required string Order { get; init; }
    public required string BilledMatchup { get; init; }
    public required string Billing { get; init; }
    public required string BilledResult { get; init; }
    public required string Stars { get; init; }

    /// <summary>The same with a discovered local's real name (null when nobody in the bout was discovered).</summary>
    public string? RevealedMatchup { get; init; }
    public string? RevealedResult { get; init; }

    public string Matchup => NamesRevealed && RevealedMatchup is { } m ? m : BilledMatchup;
    public string Result => NamesRevealed && RevealedResult is { } r ? r : BilledResult;

    private bool _revealed;
    public bool Revealed { get => _revealed; set => Set(ref _revealed, value); }

    private bool _namesRevealed;
    /// <summary>The broadcast has named the local discovered in this bout.</summary>
    public bool NamesRevealed
    {
        get => _namesRevealed;
        set
        {
            if (!Set(ref _namesRevealed, value)) return;
            OnPropertyChanged(nameof(Matchup)); OnPropertyChanged(nameof(Result));
        }
    }
}

/// <summary>
/// The broadcast booth: reveals a just-run card's play-by-play line by line, like
/// watching it live. The card is already simulated (real results); this just paces
/// the commentary out with a timer, with play/pause and skip.
/// </summary>
public sealed class WatchViewModel : ObservableObject
{
    private readonly DispatcherTimer _timer;
    private readonly List<WatchLine> _script = new();
    private int _cursor;

    public WatchViewModel()
    {
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
        _timer.Tick += (_, _) => Reveal();
        PlayPauseCommand = new RelayCommand(TogglePlay, () => _script.Count > 0 && _cursor < _script.Count);
        SkipCommand = new RelayCommand(SkipToEnd, () => _script.Count > 0 && _cursor < _script.Count);
        NextBoutCommand = new RelayCommand(NextBout, () => _script.Count > 0 && _cursor < _script.Count);
        RestartCommand = new RelayCommand(Restart, () => _script.Count > 0);
    }

    public ICommand PlayPauseCommand { get; }
    /// <summary>Skip to end: the whole card at once.</summary>
    public ICommand SkipCommand { get; }
    /// <summary>Next bout: finish the bout in the cage and go on from the next walkout (<see cref="NextBout"/>).</summary>
    public ICommand NextBoutCommand { get; }
    public ICommand RestartCommand { get; }

    public string[] Speeds { get; } = { "Slow", "Normal", "Fast" };

    private string _speed = "Normal";
    public string Speed
    {
        get => _speed;
        set
        {
            if (!Set(ref _speed, value)) return;
            _timer.Interval = TimeSpan.FromMilliseconds(value switch { "Slow" => 1100, "Fast" => 280, _ => 650 });
        }
    }

    public ObservableCollection<WatchLine> Lines { get; } = new();

    private string _title = "Run one of your events to watch it live.";
    public string Title { get => _title; private set => Set(ref _title, value); }

    private bool _isPlaying;
    public bool IsPlaying { get => _isPlaying; private set { if (Set(ref _isPlaying, value)) OnPropertyChanged(nameof(PlayLabel)); } }
    public string PlayLabel => IsPlaying ? "Pause" : "Play";

    private bool _hasCard;
    public bool HasCard { get => _hasCard; private set => Set(ref _hasCard, value); }

    private readonly List<WatchBoutCard> _bouts = new();

    private WatchBoutCard? _currentBout;
    public WatchBoutCard? CurrentBout { get => _currentBout; private set => Set(ref _currentBout, value); }

    private bool _showResult;
    public bool ShowResult { get => _showResult; private set => Set(ref _showResult, value); }

    /// <summary>The card in billing order (main event on top) — results fill in as the broadcast reaches them.</summary>
    public ObservableCollection<WatchCardRow> CardRows { get; } = new();

    // Same rows keyed by broadcast order, so reveals can find their row.
    private readonly List<WatchCardRow> _rowByBout = new();

    private bool _cardOver;
    /// <summary>The broadcast has ended: the running order is now the full results sheet.</summary>
    public bool CardOver { get => _cardOver; private set => Set(ref _cardOver, value); }

    private ImageSource? _poster;
    /// <summary>Tonight's poster — the cage-side panel shows it until the first walkouts.</summary>
    public ImageSource? Poster { get => _poster; private set => Set(ref _poster, value); }

    /// <summary>
    /// Build the broadcast script from a card that has just been run with play-by-play, or (<paramref name="replay"/>)
    /// a finished night watched back from Ringside: then the tale of the tape reads as of THAT night (age on the
    /// event date, the record before the bout, read back off the bout history) and drops what cannot be read back
    /// (form, which is only kept as of today).
    /// </summary>
    /// <remarks>
    /// Either way the broadcast is told as it was fought, not as the world reads after it: the record at each walkout is
    /// the record going in (the card is simulated before the broadcast, so today's tally already holds tonight), the
    /// form is <paramref name="formBefore"/> when the shell took it before running the card (left out otherwise), and an
    /// unnamed local discovered in his bout (<see cref="LocalScene.DiscoveredIn"/>) walks out, fights and wins as he was
    /// billed ("Local Striker") — his real name comes in one broadcast line after his result, and only from there on
    /// the panel and the running order. The live path hands in <paramref name="poster"/> drawn before the card ran, so
    /// the cold open's poster bills him as the town did.
    /// </remarks>
    public void Load(World world, Event ev, bool replay = false, IReadOnlyDictionary<FighterId, int>? formBefore = null, ImageSource? poster = null)
    {
        _timer.Stop();
        _script.Clear();
        _bouts.Clear();
        Lines.Clear();
        CardRows.Clear();
        _cursor = 0;
        CurrentBout = null;
        ShowResult = false;
        CardOver = false;
        Title = $"{ev.Name} — {ev.Date:ddd d MMM yyyy}";
        Poster = poster ?? Art.PosterFactory.For(world, ev);   // (live: the poster as it was billed, drawn before the card ran)

        // The cold open: a beat on the poster before the first walkouts. The
        // tease line tints the main-event names in their corner colors.
        // How each corner was billed the night it was fought: a local discovered in his bout keeps "Local Striker"
        // until the broadcast names him (the play-by-play was written while he was still unnamed).
        string Billed(Fighter? who, Fight bout) => who is null ? "?"
            : LocalScene.DiscoveredIn(who, bout.Id) ? LocalScene.BilledName(who) : who.FullName;
        var mainBout = ev.Card.Count > 0 ? ev.Card[^1] : null;
        var (mainRed, mainBlue) = mainBout is not null
            ? (world.Get(mainBout.RedCorner), world.Get(mainBout.BlueCorner)) : (null, null);
        string mainRedName = mainBout is null ? "??" : Billed(mainRed, mainBout);
        string mainBlueName = mainBout is null ? "??" : Billed(mainBlue, mainBout);
        WatchLine Intro(string kind, string text) => new()
        {
            Kind = kind, BoutIndex = -1, Text = text,
            Segments = CornerText.Segment(text, mainRedName, mainBlueName),
        };
        string where = ev.Venue is { Length: > 0 } v ? $"live from {v}" : $"live in {FighterRow.Pretty(ev.Region.ToString())}";
        _script.Add(Intro("Header", $"🎙  Welcome to {ev.Name}, {where}!"));
        if (mainRed is not null && mainBlue is not null)
            _script.Add(Intro("Action", $"{ev.Card.Count} bout{(ev.Card.Count == 1 ? "" : "s")} tonight, and it all builds to the main event — {mainRedName} against {mainBlueName}."));

        _rowByBout.Clear();
        // Every finished bout's date, to take tonight's (and, watched back, every later) result back off today's records.
        var dates = world.Events.Values.Where(e => e.Status == EventStatus.Completed)
            .SelectMany(e => e.Card.Select(x => (x.Id, e.Date, Fight: x))).ToDictionary(x => x.Id, x => (x.Date, x.Fight));
        for (int i = 0; i < ev.Card.Count; i++)
        {
            var f = ev.Card[i];
            var (r, b) = (world.Get(f.RedCorner), world.Get(f.BlueCorner));
            bool rFound = r is not null && LocalScene.DiscoveredIn(r, f.Id);
            bool bFound = b is not null && LocalScene.DiscoveredIn(b, f.Id);
            string red = Billed(r, f), blue = Billed(b, f);
            string realRed = r?.FullName ?? "?", realBlue = b?.FullName ?? "?";
            string slot = CardBilling.Slot(i, ev.Card.Count);
            WatchLine Line(string kind, string text) => new()
            {
                Kind = kind, BoutIndex = i, Text = text,
                Segments = CornerText.Segment(text, red, blue),
            };
            _bouts.Add(BuildCard(world, ev, f, r, b, replay, red, blue, rFound, bFound,
                fighter => RecordBefore(fighter, ev, dates), formBefore));
            bool found = rFound || bFound;
            _rowByBout.Add(new WatchCardRow
            {
                Order = $"{CardBilling.Position(i, ev.Card.Count)}",
                BilledMatchup = $"{red} vs {blue}",
                RevealedMatchup = found ? $"{realRed} vs {realBlue}" : null,
                Billing = slot + "  ·  " + FighterRow.DivisionLabel(f, world.Get(f.RedCorner)?.Sex ?? Sex.Male) + (f.IsTitleFight ? "  ·  ★ TITLE" : ""),
                BilledResult = ShortResult(f, red, blue),
                RevealedResult = found ? ShortResult(f, realRed, realBlue) : null,
                Stars = MatchRating.StarsFor(f),
            });

            _script.Add(Line("Header", $"{slot.ToUpperInvariant()} — {red} vs {blue}{(f.IsTitleFight ? "  ★ TITLE" : "")}"));

            if (f.Outcome?.PlayByPlay is { } pbp)
                foreach (var line in pbp)
                    _script.Add(Line(line.StartsWith("---") ? "Round" : "Action", line));

            _script.Add(Line("Result", $"{ResultLine(f, red, blue)}  {MatchRating.StarsFor(f)}"));

            // The reveal: one line naming him, in his corner's colour; the panel and the sheet follow it.
            foreach (var (who, isFound, billedAs, isRed) in new[] { (r, rFound, red, true), (b, bFound, blue, false) })
            {
                if (!isFound || who is null) continue;
                string text = RevealText(who, billedAs);
                _script.Add(new WatchLine
                {
                    Kind = "Reveal", BoutIndex = i, Text = text,
                    Segments = CornerText.Segment(text, isRed ? who.FullName : "", isRed ? "" : who.FullName),
                });
            }
        }

        // The visible sheet reads top-billed: main event first.
        foreach (var row in _rowByBout.AsEnumerable().Reverse()) CardRows.Add(row);

        HasCard = _script.Count > 0;
    }

    /// <summary>
    /// His record going into <paramref name="ev"/>: today's tally less every result from that night on (read off his
    /// bout history; a bout the index does not know is left counted).
    /// </summary>
    private static FightRecord RecordBefore(Fighter who, Event ev, Dictionary<FightId, (DateOnly Date, Fight Fight)> dates)
    {
        var rec = new FightRecord { Wins = who.Record.Wins, Losses = who.Record.Losses, Draws = who.Record.Draws, NoContests = who.Record.NoContests };
        foreach (var id in who.BoutHistory)
        {
            if (!dates.TryGetValue(id, out var at) || at.Date < ev.Date || at.Fight.Outcome is not { } o) continue;
            if (o.Method == FightMethod.NoContest) rec.NoContests--;
            else if (o.Winner is not { } win) rec.Draws--;
            else if (win == who.Id) rec.Wins--;
            else rec.Losses--;
        }
        rec.Wins = Math.Max(0, rec.Wins); rec.Losses = Math.Max(0, rec.Losses);
        rec.Draws = Math.Max(0, rec.Draws); rec.NoContests = Math.Max(0, rec.NoContests);
        return rec;
    }

    /// <summary>The one broadcast line that names a local discovered in the bout just read.</summary>
    public static string RevealText(Fighter who, string billedAs) =>
        $"🎤  The local has a name: {who.FullName}. Billed tonight as \"{billedAs}\" — nobody in the building knew it walking in; everyone will know it walking out.";

    private static WatchBoutCard BuildCard(World world, Event ev, Fight f, Fighter? r, Fighter? b, bool replay,
        string redBilled, string blueBilled, bool rFound, bool bFound,
        Func<Fighter, FightRecord> recordBefore, IReadOnlyDictionary<FighterId, int>? formBefore)
    {
        var asOf = replay ? ev.Date : world.CurrentDate;
        var rs = f.Outcome?.Stats.GetValueOrDefault(f.RedCorner) ?? new FightStatline();
        var bs = f.Outcome?.Stats.GetValueOrDefault(f.BlueCorner) ?? new FightStatline();
        string Time(int s) => $"{s / 60}:{s % 60:00}";

        // The pre-fight tale of the tape (shown until the result comes in).
        var tale = new List<TaleRow>();
        if (r is not null && b is not null)
        {
            int rAge = r.AgeOn(asOf), bAge = b.AgeOn(asOf);
            tale.Add(new TaleRow { Label = "Age", Red = rAge.ToString(), Blue = bAge.ToString(), Edge = 0 });
            tale.Add(new TaleRow { Label = "Height", Red = $"{r.HeightCm} cm", Blue = $"{b.HeightCm} cm", Edge = Math.Sign(b.HeightCm - r.HeightCm) });
            tale.Add(new TaleRow { Label = "Reach", Red = $"{r.ReachCm} cm", Blue = $"{b.ReachCm} cm", Edge = Math.Sign(b.ReachCm - r.ReachCm) });
            tale.Add(new TaleRow { Label = "Style", Red = FighterRow.Pretty(r.PrimaryStyle.ToString()), Blue = FighterRow.Pretty(b.PrimaryStyle.ToString()), Edge = 0 });
            // Form only as it stood going in (today's already carries tonight's result).
            if (!replay && formBefore is not null
                && formBefore.TryGetValue(r.Id, out int rForm) && formBefore.TryGetValue(b.Id, out int bForm))
                tale.Add(new TaleRow { Label = "Form", Red = rForm.ToString("+0;-0;0"), Blue = bForm.ToString("+0;-0;0"), Edge = Math.Sign(bForm - rForm) });
        }
        // The record going in. A discovered local's club record went with his old name: he walks out off the local circuit.
        string RecordText(Fighter? who, bool found) => who is null ? "" : found ? "Local circuit" : recordBefore(who).ToString();
        bool anyFound = rFound || bFound;

        // The canonical judges' card, one TaleRow per completed round.
        var scores = (f.Outcome?.RoundScores ?? new List<RoundScore>())
            .Select((s, i) => new TaleRow
            {
                Label = $"Round {i + 1}", Red = s.Red.ToString(), Blue = s.Blue.ToString(),
                Edge = Math.Sign(s.Blue - s.Red),
            })
            .ToList();

        return new WatchBoutCard
        {
            RedBilled = redBilled,
            BlueBilled = blueBilled,
            RedRevealed = rFound ? r!.FullName : null,
            BlueRevealed = bFound ? b!.FullName : null,
            RedRecord = RecordText(r, rFound),
            BlueRecord = RecordText(b, bFound),
            // A local walks out in the grey club-fighter figure he wore before anyone knew him.
            RedBilledBody = r is null ? null : rFound ? (Art.PlaceholderLibrary.Body(r) ?? Art.Portraits.Body(r, world)) : Art.Portraits.Body(r, world),
            BlueBilledBody = b is null ? null : bFound ? (Art.PlaceholderLibrary.Body(b) ?? Art.Portraits.Body(b, world)) : Art.Portraits.Body(b, world),
            RedRevealedBody = rFound ? Art.Portraits.Body(r!, world) : null,
            BlueRevealedBody = bFound ? Art.Portraits.Body(b!, world) : null,
            Billing = FighterRow.DivisionLabel(f, r?.Sex ?? Sex.Male)
                      + $"  ·  {HouseRules.Rounds(f.ScheduledRounds, world.Get(ev.Promotion))}"
                      + (f.IsTitleFight ? "  ·  TITLE FIGHT" : ""),
            BilledResult = ResultLine(f, redBilled, blueBilled),
            RevealedResult = anyFound ? ResultLine(f, r?.FullName ?? "?", b?.FullName ?? "?") : null,
            Stars = MatchRating.StarsFor(f),
            Tale = tale,
            AllScores = scores,
            RedWon = f.Outcome?.Winner is { } rw && r?.Id == rw,
            BlueWon = f.Outcome?.Winner is { } bw && b?.Id == bw,
            Stats = new[]
            {
                new TaleRow { Label = "Sig. strikes", Red = $"{rs.SignificantStrikesLanded}/{rs.SignificantStrikesAttempted}", Blue = $"{bs.SignificantStrikesLanded}/{bs.SignificantStrikesAttempted}", Edge = bs.SignificantStrikesLanded - rs.SignificantStrikesLanded },
                new TaleRow { Label = "Knockdowns", Red = rs.KnockdownsScored.ToString(), Blue = bs.KnockdownsScored.ToString(), Edge = bs.KnockdownsScored - rs.KnockdownsScored },
                new TaleRow { Label = "Takedowns", Red = $"{rs.TakedownsLanded}/{rs.TakedownsAttempted}", Blue = $"{bs.TakedownsLanded}/{bs.TakedownsAttempted}", Edge = bs.TakedownsLanded - rs.TakedownsLanded },
                new TaleRow { Label = "Sub attempts", Red = rs.SubmissionAttempts.ToString(), Blue = bs.SubmissionAttempts.ToString(), Edge = bs.SubmissionAttempts - rs.SubmissionAttempts },
                new TaleRow { Label = "Control", Red = Time(rs.ControlTimeSeconds), Blue = Time(bs.ControlTimeSeconds), Edge = bs.ControlTimeSeconds - rs.ControlTimeSeconds },
            },
        };
    }

    public void Start()
    {
        if (_script.Count == 0) return;
        IsPlaying = true;
        _timer.Start();
    }

    // One timer tick: the next line, or the end of the broadcast.
    private void Reveal()
    {
        if (_cursor >= _script.Count) { _timer.Stop(); IsPlaying = false; return; }
        RevealLine();
    }

    /// <summary>
    /// Next bout: finish the bout in the cage — every line through its result, scorecard and
    /// running order filled in as if it had played — and leave the broadcast at the next bout's
    /// walkout, still playing or paused as it was. Between bouts (the cold open, or a result just
    /// read) it moves on to the next walkout instead. On the last bout it finishes the card.
    /// </summary>
    public void NextBout()
    {
        if (_cursor >= _script.Count) return;
        var next = _script[_cursor];
        if (next.BoutIndex < 0 || next.Kind is "Header" or "Reveal")
        {
            // Not in a bout: through the next walkout (the cold open's lines on the way).
            while (_cursor < _script.Count)
            {
                var line = RevealLine();
                if (line.Kind == "Header" && line.BoutIndex >= 0) break;
            }
        }
        else
        {
            int bout = next.BoutIndex;
            while (_cursor < _script.Count && _script[_cursor].BoutIndex == bout)
                if (RevealLine().Kind == "Result") break;
            // A local discovered in it is named straight after his result: part of finishing the bout.
            while (_cursor < _script.Count && _script[_cursor].Kind == "Reveal" && _script[_cursor].BoutIndex == bout)
                RevealLine();
        }

        if (_cursor >= _script.Count) { _timer.Stop(); IsPlaying = false; }
        else if (IsPlaying) { _timer.Stop(); _timer.Start(); }   // a full beat before the next line
    }

    /// <summary>Show the next script line and keep the cage-side panel and the running order in step with it.</summary>
    private WatchLine RevealLine()
    {
        var line = _script[_cursor++];
        Lines.Add(line);

        // Keep the "now in the cage" panel and the running order in step.
        if (line.BoutIndex >= 0 && line.BoutIndex < _bouts.Count)
        {
            if (line.Kind == "Header") { CurrentBout = _bouts[line.BoutIndex]; ShowResult = false; }
            else if (line.Kind == "Round" && CurrentBout is { } cb)
            {
                // "--- Round N ---": rounds 1..N-1 are in the books — post their scores.
                if (TryParseRound(line.Text, out int n)) cb.RevealScoresUpTo(n - 1);
            }
            else if (line.Kind == "Result")
            {
                CurrentBout?.RevealScoresUpTo(int.MaxValue);
                ShowResult = true;
                if (line.BoutIndex < _rowByBout.Count) _rowByBout[line.BoutIndex].Revealed = true;
            }
            else if (line.Kind == "Reveal")
            {
                // The local has a name: from here the panel and the sheet use it.
                _bouts[line.BoutIndex].NamesRevealed = true;
                if (line.BoutIndex < _rowByBout.Count) _rowByBout[line.BoutIndex].NamesRevealed = true;
            }
        }

        if (_cursor >= _script.Count) CardOver = true;   // that's the card — full results sheet
        return line;
    }

    private void TogglePlay()
    {
        if (IsPlaying) Pause();
        else Start();
    }

    /// <summary>Stop the broadcast clock (the window is closing, or the user hit pause).</summary>
    public void Pause()
    {
        _timer.Stop();
        IsPlaying = false;
    }

    public void SkipToEnd()
    {
        _timer.Stop();
        IsPlaying = false;
        while (_cursor < _script.Count) Lines.Add(_script[_cursor++]);
        if (_bouts.Count > 0) { CurrentBout = _bouts[^1]; ShowResult = true; }
        foreach (var bout in _bouts) { bout.RevealScoresUpTo(int.MaxValue); bout.NamesRevealed = true; }
        foreach (var row in CardRows) { row.Revealed = true; row.NamesRevealed = true; }
        CardOver = _script.Count > 0;
    }

    private void Restart()
    {
        _timer.Stop();
        Lines.Clear();
        _cursor = 0;
        CurrentBout = null;
        ShowResult = false;
        CardOver = false;
        foreach (var bout in _bouts) { bout.Scorecard.Clear(); bout.NamesRevealed = false; }
        foreach (var row in CardRows) { row.Revealed = false; row.NamesRevealed = false; }
        Start();
    }

    /// <summary>Render-harness helper: one broadcast line, as the clock would show it (null at the end).</summary>
    internal WatchLine? StepLine() => _cursor < _script.Count ? RevealLine() : null;

    /// <summary>Render-harness helper: the script lines not yet shown (a spoiler check reads ahead of nothing else).</summary>
    internal int LinesLeft => _script.Count - _cursor;

    /// <summary>Render-harness helpers: put a chosen bout on the cage-side panel after a skip.</summary>
    public int BoutWithScorecard => _bouts.FindLastIndex(b => b.AllScores.Count > 0);
    public void ShowBout(int index)
    {
        if (index < 0 || index >= _bouts.Count) return;
        CurrentBout = _bouts[index];
        ShowResult = true;
    }

    /// <summary>Pull N out of a "--- Round N ---" play-by-play marker.</summary>
    private static bool TryParseRound(string text, out int round)
    {
        round = 0;
        foreach (char c in text)
            if (char.IsAsciiDigit(c)) round = round * 10 + (c - '0');
        return round > 0;
    }

    /// <summary>Compact result for the running-order sheet ("Duarte — KO · R1 2:33").</summary>
    // The winner under the name the broadcast is using for his corner (billed, or revealed).
    private static string WinnerName(Fight f, FighterId wid, string red, string blue) =>
        wid == f.RedCorner ? red : wid == f.BlueCorner ? blue : "?";

    private static string ShortResult(Fight f, string red, string blue)
    {
        if (f.Outcome is not { } o) return "No result";
        if (o.Winner is not { } wid) return o.Method == FightMethod.NoContest ? "No Contest" : "Draw";
        return $"{WinnerName(f, wid, red, blue)} — {Pretty(o.Method)} · R{o.EndRound} {o.EndTimeSeconds / 60}:{o.EndTimeSeconds % 60:00}";
    }

    private static string ResultLine(Fight f, string red, string blue)
    {
        if (f.Outcome is not { } o) return "No result.";
        if (o.Winner is not { } wid) return o.Method == FightMethod.NoContest ? "Result: No Contest." : "Result: Draw.";
        return $"Result: {WinnerName(f, wid, red, blue)} wins by {Pretty(o.Method)} — R{o.EndRound} {o.EndTimeSeconds / 60}:{o.EndTimeSeconds % 60:00}";
    }

    private static string Pretty(FightMethod m) => m switch
    {
        FightMethod.Knockout => "KO",
        FightMethod.TechnicalKnockout => "TKO",
        FightMethod.SubmissionTap => "submission",
        FightMethod.TechnicalSubmission => "technical submission",
        FightMethod.UnanimousDecision => "unanimous decision",
        FightMethod.SplitDecision => "split decision",
        FightMethod.MajorityDecision => "majority decision",
        _ => m.ToString(),
    };
}
