using System.Collections.ObjectModel;
using System.Windows.Input;
using MmaManager.Core.Model;
using MmaManager.Core.Sim.Living;
using MmaManager.Core.Sim.Org;
using MmaManager.Wpf.Art;
using MmaManager.Wpf.Mvvm;

namespace MmaManager.Wpf.ViewModels;

/// <summary>A city a house founded today could call home: where, what kind of market, who already lives there.</summary>
// The rows below are INotifyPropertyChanged though nothing in them changes: a binding to a plain object's property
// hooks a static PropertyDescriptor table, which then holds the row (and anything it reaches) after the window shuts.
public sealed class ModernCityRow : ObservableObject
{
    public ModernCityRow(ModernFoundingCity c)
    {
        City = c;
        Name = c.Name;
        Line = $"{c.Country}  ·  {FoundingViewModel.MarketWords(c.Market)}";
        HomeLine = c.HomeOf.Count == 0 ? "" : "Home of " + Words(c.HomeOf);
        Tag = c.FightCapital ? "FIGHT CAPITAL" : "";
        Lead = c.FightCapital || c.Market >= BigMarket;
        Search = $"{c.Name} {c.Country}".ToLowerInvariant();
    }

    /// <summary>A market this big leads the list with the fight capitals (the "big market" words start here).</summary>
    public const int BigMarket = 72;

    public ModernFoundingCity City { get; }
    public string Name { get; }
    public string Line { get; }
    /// <summary>"Home of AFC Fight Series and Pacific Combat" (the live houses already based there), or empty.</summary>
    public string HomeLine { get; }
    public bool HasHomes => HomeLine.Length > 0;
    public string Tag { get; }
    public bool HasTag => Tag.Length > 0;
    /// <summary>A fight capital or a big market: the list leads with these.</summary>
    public bool Lead { get; }
    internal string Search { get; }

    internal static string Words(IReadOnlyList<string> items) => items.Count switch
    {
        0 => "",
        1 => items[0],
        _ => string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1],
    };
}

/// <summary>One of the three sizes a house can start at, as a card: the bank, the standing, the divisions it opens.</summary>
public sealed class FoundingScaleCard : ObservableObject
{
    public FoundingScaleCard(int index, FoundingScale s)
    {
        Index = index;
        Name = s.Name;
        Bank = s.Bank.ToString();
        Standing = $"prestige {s.Prestige}  ·  {OrgSizing.Label(s.Tier)} tier";
        Blurb = s.Blurb;
        Divisions = $"{s.Divisions.Count} men's division{(s.Divisions.Count == 1 ? "" : "s")}: "
                    + ModernCityRow.Words(s.Divisions.Select(wc => OriginsReforms.Name(wc).ToLowerInvariant()).ToList());
    }

    public int Index { get; }
    public string Name { get; }
    public string Bank { get; }
    public string Standing { get; }
    public string Blurb { get; }
    public string Divisions { get; }
    public override string ToString() => Name;
}

/// <summary>A ready-made set of men's divisions: the size's own set, or one of the lanes the AI startups run.</summary>
public sealed record FoundingPreset(string Name, string Tip, IReadOnlyList<WeightClass> Classes) : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
    public override string ToString() => Name;
}

/// <summary>A fighter on a division's shortlist, as he can be seen: a face, a name, the read (public before he founds).</summary>
public sealed class FoundingFace : ObservableObject
{
    public required int Id { get; init; }
    public required LazyFace Face { get; init; }
    public required string Name { get; init; }
    public required int Read { get; init; }
    /// <summary>"Ana Ruiz, 24, 5-1 · from your country · public read 52".</summary>
    public string Tip { get; init; } = "";
}

/// <summary>One division the house would open and the free-agent market in it, best few first by the public read.</summary>
public sealed class FoundingMarketRow : ObservableObject
{
    public required string Title { get; init; }
    public required string Count { get; init; }
    public required IReadOnlyList<FoundingFace> Faces { get; init; }
    /// <summary>"Best on the market: Ana Ruiz (read 58)", or why there is nobody.</summary>
    public string Best { get; init; } = "";
    public bool Thin { get; init; }
}

/// <summary>
/// FOUND YOUR PROMOTION in today's world (a watcher of the modern sport opening his own house mid-game): the name and
/// its suggested abbreviation, a home city from the whole atlas (the fight capitals and big markets first, who is
/// already based in each), one of the three starting sizes as cards, the men's divisions (the size's own set, the AI
/// lanes as presets, any class toggled) and the women's on or off; and beside it, live, what founding with exactly
/// that would give him, read from <see cref="ModernFounding.Preview"/>: the bank and tier, the market in each division
/// with its best faces by the PUBLIC read (he has no scouts yet), the founding class's size and this year's targets.
/// A refusal is the sim's own words, set beside the field it concerns. The only write is <see cref="ModernFounding.Found"/>,
/// asked first. Every date is <see cref="World.CurrentDate"/>.
/// </summary>
public sealed class ModernFoundingViewModel : FoundingForm
{
    private readonly ModernFoundingChoices _choices;
    private readonly List<ModernCityRow> _allCities;
    private readonly List<FoundingLine> _lines = new();
    private readonly Dictionary<WeightClass, int> _freeAgents = new();
    private ModernFoundingPreview? _preview;
    private bool _quiet = true;

    public override string Lede => "A name, a home and a size. Every big house is already taken; yours opens at the bottom, "
                                   + "with a bank, a backer and a tryout of local kids, and climbs from there.";
    public override double WindowWidth => 1300;
    public override double WindowHeight => 860;   // (the divisions summary sits under the toggles without scrolling; still fits a 1080p desk)
    public override double MinWindowWidth => 1100;
    protected override string Suggest(string name) => ModernFounding.SuggestAbbreviation(_w, name);
    protected override void Changed() => Refresh();

    public ModernFoundingViewModel(World w) : base(w)
    {
        var today = w.CurrentDate;
        _choices = ModernFounding.Choices(w, today);

        // The cities: the fight capitals first, then the big markets, then everywhere else, biggest first.
        _allCities = _choices.Cities.Select(c => new ModernCityRow(c))
            .OrderByDescending(r => r.City.FightCapital).ThenByDescending(r => r.Lead)
            .ThenByDescending(r => r.City.Market).ThenBy(r => r.Name, StringComparer.Ordinal).ToList();
        CityCount = _allCities.Count;
        LeadCount = _allCities.Count(r => r.Lead);

        // The sizes, as cards.
        for (int i = 0; i < _choices.Scales.Count; i++) Scales.Add(new FoundingScaleCard(i, _choices.Scales[i]));
        _scale = Scales[Math.Clamp(_choices.DefaultScale, 0, Scales.Count - 1)];

        // How many free agents each men's class holds today (read once off a preview of every class: the count is the
        // world's, not the city's), so every toggle can say what is out there before he picks it.
        var anyCity = _choices.Cities.FirstOrDefault(c => c.FightCapital) ?? _choices.Cities.FirstOrDefault();
        var mensAll = Enum.GetValues<WeightClass>().ToList();
        if (anyCity is not null && _choices.CanFound)
            foreach (var d in ModernFounding.Preview(w, today, new ModernFoundingSpec("", "", anyCity.Id, _scale.Index, mensAll, WomensDivisions: false)).Divisions)
                _freeAgents[d.WeightClass] = d.FreeAgents;

        foreach (var wc in mensAll) _lines.Add(new FoundingLine(wc, locked: false, LineToggled, LineWords));
        // (An ObservableCollection, not the list: an ItemsControl over a plain List keeps its window alive after it
        // closes; WPF's table of default collection views holds the list's view, and the view the generator.)
        Lines = new ObservableCollection<FoundingLine>(_lines);
        BuildPresets();

        WomensLine = "Women's " + ModernCityRow.Words(_choices.WomensDivisions.Select(wc => OriginsReforms.Name(wc).ToLowerInvariant()).ToList())
                     + ", each with a vacant belt";
        Notes = _choices.Notes;
        FoundCommand = new RelayCommand(Found, () => BlockReason.Length == 0);
        RestoreSetCommand = new RelayCommand(() => SelectedPreset = Presets[0]);
        ShowAllCitiesCommand = new RelayCommand(() => ShowAllCities = !ShowAllCities);

        ApplyClasses(_scale.Index < _choices.Scales.Count ? _choices.Scales[_scale.Index].Divisions : Array.Empty<WeightClass>());
        FilterCities();
        _quiet = false;
        Refresh();
    }

    // ------------------------------------------------------------------ the city

    public ObservableCollection<ModernCityRow> ShownCities { get; } = new();
    public int CityCount { get; }
    public int LeadCount { get; }

    private string _citySearch = "";
    /// <summary>Search every city in the world by name or country.</summary>
    public string CitySearch
    {
        get => _citySearch;
        set { if (Set(ref _citySearch, value ?? "")) FilterCities(); }
    }

    private bool _showAll;
    /// <summary>Browse every city, not just the fight capitals and big markets.</summary>
    public bool ShowAllCities
    {
        get => _showAll;
        set { if (Set(ref _showAll, value)) FilterCities(); }
    }
    public ICommand ShowAllCitiesCommand { get; }
    public string ShowAllText => _showAll ? "Lead cities only" : $"Every city ({CityCount})";
    public string CityListLine { get; private set; } = "";

    private bool _filtering;
    private void FilterCities()
    {
        string q = _citySearch.Trim().ToLowerInvariant();
        var rows = (q.Length > 0 ? _allCities.Where(r => r.Search.Contains(q, StringComparison.Ordinal))
                 : _showAll ? _allCities : _allCities.Where(r => r.Lead)).ToList();
        // The picked home stays on the list (at its head) when browsing leaves it off: found by a search, say.
        if (q.Length == 0 && _city is not null && !rows.Contains(_city)) rows.Insert(0, _city);
        _filtering = true;   // the list dropping the picked city must not un-pick it
        ShownCities.Clear();
        foreach (var r in rows) ShownCities.Add(r);
        _filtering = false;
        CityListLine = q.Length > 0
            ? ShownCities.Count == 0 ? $"No city matches \"{_citySearch.Trim()}\"." : $"{ShownCities.Count} cit{(ShownCities.Count == 1 ? "y" : "ies")} match."
            : _showAll ? $"All {CityCount} cities, fight capitals first, then by the size of the market."
            : $"The fight capitals and the big markets ({LeadCount} of {CityCount}). Search, or browse every city.";
        OnPropertyChanged(nameof(CityListLine));
        OnPropertyChanged(nameof(ShowAllText));
        OnPropertyChanged(nameof(SelectedCity));   // put the selection back on the list if the city is still on it
    }

    private ModernCityRow? _city;
    public ModernCityRow? SelectedCity
    {
        get => _city;
        set
        {
            if (value is null && _filtering) return;
            if (!Set(ref _city, value)) return;
            Error = "";
            Refresh();
        }
    }

    /// <summary>Pick a city by name (harness runs, and the map later).</summary>
    public bool PickCity(string name)
    {
        var row = _allCities.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
        if (row is null) return false;
        SelectedCity = row;
        FilterCities();
        return true;
    }

    public string CityTitle { get; private set; } = "";
    public string CityDetail { get; private set; } = "";
    public string CityHomes { get; private set; } = "";

    // ------------------------------------------------------------------ the size

    public ObservableCollection<FoundingScaleCard> Scales { get; } = new();

    private FoundingScaleCard _scale;
    public FoundingScaleCard SelectedScale
    {
        get => _scale;
        set
        {
            if (value is null || !Set(ref _scale, value)) return;
            // The size's own set follows the size, unless he has made his own pick.
            if (!_linesEdited) { _chosenPreset = 0; ApplyClasses(_choices.Scales[value.Index].Divisions); }
            BuildPresets();
            Error = "";
            Refresh();
        }
    }

    // ------------------------------------------------------------------ the divisions

    public ObservableCollection<FoundingLine> Lines { get; }
    public ObservableCollection<FoundingPreset> Presets { get; } = new();
    private bool _linesEdited;

    private void BuildPresets()
    {
        Presets.Clear();
        var s = _choices.Scales[_scale.Index];
        Presets.Add(new FoundingPreset($"The {s.Name.ToLowerInvariant()} set", "The divisions this size opens with unless you pick others.", s.Divisions));
        foreach (var lane in _choices.Lanes)
            Presets.Add(new FoundingPreset(Capital(lane.Name), "The lane some of today's new houses run: " + ModernCityRow.Words(lane.Divisions.Select(wc => OriginsReforms.Name(wc).ToLowerInvariant()).ToList()) + ".", lane.Divisions));
        OnPropertyChanged(nameof(SelectedPreset));
    }

    /// <summary>The preset he picked, by its place in <see cref="Presets"/> (rebuilt with the size), or -1 once he toggles a line.</summary>
    private int _chosenPreset = 0;

    private HashSet<WeightClass> OnClasses() => _lines.Where(l => l.On).Select(l => l.Class).ToHashSet();

    /// <summary>
    /// The preset he picked while the toggles still match it; otherwise the first the toggles match (null: his own pick).
    /// Picking one sets the toggles to it. (A lane with exactly the size's own set stays the lane he picked.)
    /// </summary>
    public FoundingPreset? SelectedPreset
    {
        get
        {
            var on = OnClasses();
            if (_chosenPreset >= 0 && _chosenPreset < Presets.Count && on.SetEquals(Presets[_chosenPreset].Classes))
                return Presets[_chosenPreset];
            return Presets.FirstOrDefault(p => on.SetEquals(p.Classes));
        }
        set
        {
            if (value is null) return;
            _chosenPreset = Presets.IndexOf(value);
            _linesEdited = _chosenPreset != 0;
            ApplyClasses(value.Classes);
            Error = "";
            Refresh();
        }
    }

    public ICommand RestoreSetCommand { get; }
    /// <summary>The toggles are off the size's own set: "back to the set" is offered.</summary>
    public bool OffTheSet => Presets.Count > 0 && !OnClasses().SetEquals(Presets[0].Classes);
    public string RestoreSetText => $"Back to the {_choices.Scales[_scale.Index].Name.ToLowerInvariant()} set";

    private void ApplyClasses(IReadOnlyList<WeightClass> classes)
    {
        var set = classes.ToHashSet();
        var scaleSet = _choices.Scales[_scale.Index].Divisions.ToHashSet();
        foreach (var l in _lines)
        {
            l.Suggest(scaleSet.Contains(l.Class), anySuggestion: false);   // gold note: in the size's own set
            l.Put(set.Contains(l.Class));
        }
    }

    private void LineToggled()
    {
        _linesEdited = true;
        _chosenPreset = -1;
        Error = "";
        Refresh();
    }

    private (string Note, string Tip) LineWords(FoundingLine l)
    {
        string market = _freeAgents.TryGetValue(l.Class, out int n)
            ? n == 0 ? "nobody on the market" : $"{n} free agent{(n == 1 ? "" : "s")}"
            : "";
        // (A gold note: one of the size's own set.)
        string note = market.Length > 0 ? market : l.Suggested ? "in the set" : "";
        string set = l.Suggested ? $" One of the {_choices.Scales[_scale.Index].Name.ToLowerInvariant()} set." : "";
        string tip = (l.On ? "Opens with a vacant belt. Click to leave it out." : "Click to open it too, with a vacant belt.") + set;
        return (note, tip);
    }

    private bool _womens = true;
    /// <summary>Open the founder's women's divisions too.</summary>
    public bool Womens
    {
        get => _womens;
        set { if (Set(ref _womens, value)) { Error = ""; Refresh(); } }
    }
    public string WomensLine { get; }

    /// <summary>What the picked set means, in words.</summary>
    public string DivisionsLine { get; private set; } = "";

    // ------------------------------------------------------------------ the preview

    public string PreviewBank { get; private set; } = "";
    public string PreviewStanding { get; private set; } = "";
    public string PreviewHome { get; private set; } = "";
    public string ClassLine { get; private set; } = "";
    public string TargetsLine { get; private set; } = "";
    public ObservableCollection<FoundingMarketRow> Markets { get; } = new();
    public bool HasMarkets => Markets.Count > 0;
    public string MarketsEmpty { get; private set; } = "";
    public IReadOnlyList<string> Notes { get; }

    // The sim's refusal, set beside the field it concerns (one of these, or the general one).
    public string NameRefusal { get; private set; } = "";
    public string AbbreviationRefusal { get; private set; } = "";
    public string CityRefusal { get; private set; } = "";
    public string ScaleRefusal { get; private set; } = "";
    public string DivisionsRefusal { get; private set; } = "";
    public string GeneralRefusal { get; private set; } = "";
    public bool HasGeneralRefusal => GeneralRefusal.Length > 0;
    public bool HasCity => _city is not null;

    /// <summary>The sim's refusal of founding with exactly this form today (empty when the doors would open).</summary>
    public override string BlockReason => _preview?.Refusal ?? _choices.Refusal ?? "";

    internal enum RefusalField { General, Name, Abbreviation, City, Scale, Divisions }

    /// <summary>A name no house carries, for asking the sim whether the typed one is what it refuses.</summary>
    private const string ProbeName = "Founding Form Probe";

    /// <summary>
    /// Which field the sim refused: put an accepted value in each field in the sim's own order and see whether the
    /// refusal changes. A refusal that never changes (not today, a house already his) is general.
    /// </summary>
    internal RefusalField RefusedField(DateOnly today, string refusal)
    {
        var spec = Spec();
        if (_choices.Refusal is not null) return RefusalField.General;
        bool Moves(ModernFoundingSpec s) => ModernFounding.Preview(_w, today, s).Refusal != refusal;
        if (Moves(spec = spec with { Name = ProbeName })) return RefusalField.Name;
        if (Moves(spec = spec with { Abbreviation = ModernFounding.SuggestAbbreviation(_w, ProbeName) })) return RefusalField.Abbreviation;
        if (_allCities.Count > 0 && Moves(spec = spec with { City = _allCities[0].City.Id })) return RefusalField.City;
        if (Moves(spec = spec with { Scale = ModernFounding.DefaultScale })) return RefusalField.Scale;
        if (Moves(spec with { Divisions = null })) return RefusalField.Divisions;
        return RefusalField.General;
    }

    private ModernFoundingSpec Spec() => new(Name, Abbreviation, _city?.City.Id ?? default, _scale.Index,
        _lines.Where(l => l.On).Select(l => l.Class).ToList(), _womens);

    /// <summary>Ask the sim what this form would found today, and say it.</summary>
    private void Refresh()
    {
        if (_quiet) return;
        var today = _w.CurrentDate;
        var p = _preview = ModernFounding.Preview(_w, today, Spec());

        PreviewBank = p.Bank.ToString();
        PreviewStanding = $"in the bank  ·  prestige {p.Prestige}  ·  {OrgSizing.Label(p.Tier)} tier";
        PreviewHome = p.City is { } c
            ? $"Home: {c.Name}, {c.Country}" + (c.HomeOf.Count == 0 ? ". No house is based there yet." : $", a town shared with {ModernCityRow.Words(c.HomeOf)}.")
            : "Home: pick a city.";

        CityTitle = _city is null ? "" : $"{_city.City.Name}, {_city.City.Country}";
        CityDetail = _city is null ? "" : $"{Capital(FoundingViewModel.MarketWords(_city.City.Market))} (market {_city.City.Market}), MMA interest {_city.City.MmaInterest}"
                                          + (_city.City.FightCapital ? ". The fight capital of its region." : ".");
        CityHomes = _city is null ? "" : _city.City.HomeOf.Count == 0 ? "No house is based there yet: the town is yours alone."
            : $"Already based there: {ModernCityRow.Words(_city.City.HomeOf)}. A shared town is a shared crowd.";

        int mens = _lines.Count(l => l.On);
        int womens = _womens ? _choices.WomensDivisions.Count : 0;
        DivisionsLine = $"{mens + womens} division{(mens + womens == 1 ? "" : "s")}, each with a vacant belt: "
                        + ModernCityRow.Words(_lines.Where(l => l.On).Select(l => l.Name.ToLowerInvariant())
                            .Concat(_womens ? _choices.WomensDivisions.Select(wc => "women's " + OriginsReforms.Name(wc).ToLowerInvariant()) : Enumerable.Empty<string>()).ToList())
                        + ". More belts to crown means more fighters to keep signed.";
        ClassLine = p.FoundingClassSize == 0 ? "No tryout: open a division first."
            : $"{p.FoundingClassSize} local kids try out the day you open ({FoundingClass.PerDivision} a division): green, 0-0, and yours to sign at a friendly price.";
        TargetsLine = p.ShowsThisYear == 0
            ? $"It's late in {today.Year}: the owner's targets start on 1 January {today.Year + 1}."
            : $"For the rest of {today.Year} the owner wants {p.ShowsThisYear} show{(p.ShowsThisYear == 1 ? "" : "s")} and the year in the black.";

        Markets.Clear();
        var w = _w;   // (the faces' loaders hold the world, not this form)
        foreach (var d in p.Divisions)
        {
            var faces = d.Shortlist.Select(sp => _w.Get(sp.Fighter) is { } f
                ? new FoundingFace
                {
                    Id = sp.Fighter.Value, Name = sp.Name, Read = sp.ScoutedRead,
                    Face = new LazyFace(ready => Portraits.Thumb(f, w, ready)),
                    Tip = $"{sp.Name}, {sp.Age}, {sp.Record}{(sp.Local ? "  ·  from your country" : "")}  ·  public read {sp.ScoutedRead}",
                }
                : null).OfType<FoundingFace>();
            var best = d.Shortlist.FirstOrDefault();
            Markets.Add(new FoundingMarketRow
            {
                Title = FighterRow.DivisionLabel(d.WeightClass, d.Sex),
                Count = d.FreeAgents == 0 ? "nobody on the market" : $"{d.FreeAgents} free agent{(d.FreeAgents == 1 ? "" : "s")}",
                Faces = new ObservableCollection<FoundingFace>(faces),   // (observable: a plain list as ItemsSource outlives its window)
                Best = best is null ? "Only your tryout kids, to start." : $"Best by the public read: {best.Name} ({best.ScoutedRead})",
                Thin = d.FreeAgents < 4,
            });
        }
        MarketsEmpty = _city is null ? "Pick a home city to see the market in each division." : "Open a division to see its market.";

        // The refusal, beside the field it concerns. Which field is found by asking the sim, not by reading its words:
        // it checks name, abbreviation, city, size, divisions in that order, so the first field that, set to a value it
        // accepts, changes the refusal is the one refused. (A name like "Capital City Abbreviation FC" lands under Name.)
        string r = p.Refusal ?? "";
        NameRefusal = AbbreviationRefusal = CityRefusal = ScaleRefusal = DivisionsRefusal = GeneralRefusal = "";
        if (r.Length > 0)
        {
            switch (RefusedField(today, r))
            {
                case RefusalField.Name: NameRefusal = Name.Trim().Length == 0 ? "" : r; break;   // (an untouched name box is not an error yet: the commit bar says it)
                case RefusalField.Abbreviation: AbbreviationRefusal = r; break;
                case RefusalField.City: CityRefusal = r; break;
                case RefusalField.Scale: ScaleRefusal = r; break;
                case RefusalField.Divisions: DivisionsRefusal = r; break;
                default: GeneralRefusal = r; break;
            }
        }

        foreach (var l in _lines) l.Redescribe();
        OnPropertyChanged(string.Empty);
        CommandManager.InvalidateRequerySuggested();
    }

    // ------------------------------------------------------------------ founding

    public override ICommand FoundCommand { get; }

    /// <summary>What founding gave him (the result moment reads it).</summary>
    public ModernFoundingResult? Result { get; private set; }

    private void Found()
    {
        Refresh();
        if (BlockReason is { Length: > 0 } blocked) { Error = blocked; return; }
        var p = _preview!;
        string body = $"{Name.Trim()} ({Abbreviation.Trim().ToUpperInvariant()}) opens in {_city!.City.Name}, {_city.City.Country}, today, "
                    + $"with {p.Bank} in the bank, prestige {p.Prestige} ({OrgSizing.Label(p.Tier)} tier) and nobody signed. "
                    + $"{p.Divisions.Count} division{(p.Divisions.Count == 1 ? "" : "s")}, every belt vacant; {p.FoundingClassSize} local kids try out.";
        if (Confirm is { } ask && !ask(body, NoWayBack)) return;
        var result = ModernFounding.Found(_w, _w.CurrentDate, Spec(), out var refused);
        if (result is null) { Error = refused ?? "The promotion could not be founded."; return; }
        Result = result;
        Founded = result.Promotion;
        Done?.Invoke();
    }

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
