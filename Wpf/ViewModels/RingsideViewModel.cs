using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media;
using MmaManager.Core.Model;
using MmaManager.Core.Sim.Living;
using MmaManager.Wpf.Art;
using MmaManager.Wpf.Mvvm;

namespace MmaManager.Wpf.ViewModels;

/// <summary>One house of the young sport as a spectator sees it: who owns it, where, what its nights are, how it is doing in public.</summary>
public sealed class RingsideHouse
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public required ImageSource Logo { get; init; }
    public string OwnerName { get; init; } = "";
    public bool HasOwner => OwnerName.Length > 0;
    public string Place { get; init; } = "";
    public string Since { get; init; } = "";
    /// <summary>"Owner · City, Country · since 1993".</summary>
    public string Byline => string.Join("  ·  ", new[] { OwnerName, Place, Since }.Where(s => s.Length > 0));
    /// <summary>What a night there is ("An eight-man bracket in one night…").</summary>
    public string Night { get; init; } = "";
    /// <summary>The public read: nights held, the last crowd and its direction, the roster.</summary>
    public string Standing { get; init; } = "";
    public string Champion { get; init; } = "";
    public bool HasChampion => Champion.Length > 0;
    /// <summary>"Crowds growing" / "Crowds thinning" / "": the one word on the house's direction.</summary>
    public string Trend { get; init; } = "";
    public CardTone TrendTone { get; init; }
    public bool HasTrend => Trend.Length > 0;
}

/// <summary>A night, past or coming, as one line: the house's logo, the name, when and where, and what happened.</summary>
public sealed class RingsideNight
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public required ImageSource Logo { get; init; }
    public string When { get; init; } = "";
    public string Line { get; init; } = "";
    /// <summary>A finished card of single bouts: it can be watched back, bout by bout.</summary>
    public bool CanWatch { get; init; }
}

/// <summary>One national scene of the sport: when it woke and what it holds.</summary>
public sealed record RingsideScene(string Name, string Since, string Detail, bool SecondCentre)
{
    public string Tag => SecondCentre ? "SECOND CENTRE" : "";
}

/// <summary>A champion at the top of today's sport: face, name, belt and record (opens the profile).</summary>
public sealed class RingsideChampion
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public required LazyFace Face { get; init; }
    /// <summary>"Lightweight champion".</summary>
    public string Belt { get; init; } = "";
    /// <summary>"22-3  ·  champion since Mar 2025  ·  2 defences".</summary>
    public string Line { get; init; } = "";
}

/// <summary>A feud the public knows about: the two faces, and where it stands (booked, or simmering).</summary>
public sealed class RingsideFeud
{
    public required int AId { get; init; }
    public required int BId { get; init; }
    public required LazyFace AFace { get; init; }
    public required LazyFace BFace { get; init; }
    public required string Title { get; init; }
    public string Line { get; init; } = "";
    /// <summary>"BOOKED" when the two are on a card together, "" otherwise.</summary>
    public string Tag { get; init; } = "";
    public bool HasTag => Tag.Length > 0;
}

/// <summary>Why the clock stopped while watching (session only: what the player was not told yet).</summary>
public sealed record RingsideStop(string Kicker, string Headline, string Detail, bool Big);

/// <summary>
/// RINGSIDE: the home of a player who has no promotion yet (an Origins world built with
/// <c>WorldBuilder.Options.OriginsObserver</c>, <see cref="World.HasPlayer"/> false). The young sport as it reads
/// from the seats: the chapter the story is in and what just happened, the houses that exist, the names people
/// talk about (by fame, a public fact; the read on each is the public read, never the truth), the last and next
/// nights, the scenes around the world, and one standing call to found his own promotion. Read-only: it decides
/// nothing and writes nothing; it holds ids.
/// In TODAY's world (<c>WorldBuilder.Options.ModernObserver</c>) the same screen reads the mature sport instead:
/// the big story in the news, the champions at the summit, the bigger houses and their direction, the names, the
/// feuds, the notable nights, and the same standing call to found his own house (<see cref="ModernFounding"/>).
/// </summary>
public sealed class RingsideViewModel : ObservableObject
{
    /// <summary>Today's sport (a modern world), not the young one: the era copy, the founding call and the scenes give way.</summary>
    public bool IsToday { get; private set; }
    public bool IsOrigins => !IsToday;

    /// <summary>"The Story So Far ▸" (Origins) or "All the news ▸" (today).</summary>
    public string StoryButton => IsToday ? "All the news ▸" : "The Story So Far ▸";
    public string NamesHint => IsToday
        ? "The best-known fighters in the sport right now. The read is the public one: nobody scouts for you."
        : "The best-known men in the sport. The read is the public one: nobody scouts for you yet.";

    // --- today: the summit's champions, the feuds, and the houses past the first few
    public string SummitKicker { get; private set; } = "";
    public string SummitName { get; private set; } = "";
    public ImageSource? SummitLogo { get; private set; }
    public int SummitId { get; private set; }
    public string SummitLine { get; private set; } = "";
    public ObservableCollection<RingsideChampion> Champions { get; } = new();
    public ObservableCollection<RingsideFeud> Feuds { get; } = new();
    public bool HasFeuds => Feuds.Count > 0;
    /// <summary>The rest of the fortnight's big stories, under the lead one ("12 Jan · headline").</summary>
    public ObservableCollection<string> AlsoNews { get; } = new();
    public bool HasAlsoNews => AlsoNews.Count > 0;

    // --- today: the biggest night of the next fortnight, as its poster
    public bool HasBigNight => BigNightPoster is not null;
    public ImageSource? BigNightPoster { get; private set; }
    public int BigNightId { get; private set; }
    public string BigNightName { get; private set; } = "";
    public string BigNightWhen { get; private set; } = "";
    public string BigNightLine { get; private set; } = "";
    private (int Id, string Key, ImageSource Poster)? _posterCache;   // a poster is a render: redrawn only when the card changes

    public string MoreHousesLine { get; private set; } = "";
    public string NextEmpty => IsToday ? "No card at a big house in the next two weeks." : "No night is on the calendar yet.";
    public string LastEmpty => IsToday ? "No card at a big house in the last two weeks." : "Nobody has fought yet."; 
    public bool HasMoreHouses => MoreHousesLine.Length > 0;
    public ICommand? OpenOrgsCommand { get; set; }
    /// <summary>Watch a finished night back (parameter = event id).</summary>
    public ICommand? WatchNightCommand { get; set; }

    /// <summary>How many of the biggest houses today's Ringside lists (the rest are one line and the Organizations app).</summary>
    public const int TodayHouses = 6;

    public string DateLine { get; private set; } = "";
    public string EraLine { get; private set; } = "";
    public string EraName { get; private set; } = "";

    // --- the chapter the story is in
    public string ChapterKicker { get; private set; } = "";
    public string ChapterHeadline { get; private set; } = "";
    public string ChapterBody { get; private set; } = "";
    public ImageSource? ChapterPicture { get; private set; }
    public bool HasChapterPicture => ChapterPicture is not null;
    public bool ChapterPictureIsLogo { get; private set; }
    public string ChapterTally { get; private set; } = "";

    // --- why the clock stopped (set by the shell after an advance; cleared when read again later)
    private RingsideStop? _stop;
    public RingsideStop? Stop { get => _stop; set { if (Set(ref _stop, value)) OnPropertyChanged(nameof(HasStop)); } }
    public bool HasStop => _stop is not null;

    // --- the call to action
    public string FoundLine { get; private set; } = "";
    public string FoundDetail { get; private set; } = "";
    public string FoundRefusal { get; private set; } = "";
    public bool CanFound { get; private set; }
    public ICommand? FoundCommand { get; set; }
    public ICommand? OpenStoryCommand { get; set; }

    public ObservableCollection<RingsideHouse> Houses { get; } = new();
    public string HousesLine { get; private set; } = "";
    public string GoneLine { get; private set; } = "";
    public bool HasGone => GoneLine.Length > 0;

    public ObservableCollection<FighterCardModel> Names { get; } = new();
    public bool HasNames => Names.Count > 0;

    public ObservableCollection<RingsideNight> LastNights { get; } = new();
    public ObservableCollection<RingsideNight> NextNights { get; } = new();
    public bool HasLastNights => LastNights.Count > 0;
    public bool HasNextNights => NextNights.Count > 0;

    public ObservableCollection<RingsideScene> Scenes { get; } = new();
    public ObservableCollection<ComingCard> Coming { get; } = new();
    public bool HasComing => Coming.Count > 0;

    public void Attach(World w)
    {
        IsToday = w.Mode != WorldMode.Origins;
        if (IsToday) { AttachToday(w); return; }
        Champions.Clear(); Feuds.Clear(); AlsoNews.Clear(); MoreHousesLine = ""; BigNightPoster = null;
        var today = w.CurrentDate;
        DateLine = $"RINGSIDE  ·  {today:dddd d MMMM yyyy}".ToUpperInvariant();
        var (era, name) = OriginsStory.CurrentEra(w);
        int year = today.Year - w.StartDate.Year + 1;
        EraLine = $"ERA {era}  ·  YEAR {year} OF THE SPORT";
        EraName = name;

        // The chapter the story is in: the newest one told, or the opening before any.
        var told = OriginsStory.SoFar(w);
        if (told.LastOrDefault() is { } last)
        {
            ChapterKicker = $"THE LATEST CHAPTER  ·  {last.Date:MMMM yyyy}  ·  {last.Title}".ToUpperInvariant();
            ChapterHeadline = last.Headline;
            ChapterBody = last.Body;
            ChapterPicture = null; ChapterPictureIsLogo = false;
            if (last.Fighter is { } fid && w.Get(fid) is { } f) ChapterPicture = Portraits.Thumb(f, w);
            else if (last.Promotion is { } pid && w.Get(pid) is { } p) { ChapterPicture = LogoFactory.ForPromotion(p); ChapterPictureIsLogo = true; }
            ChapterTally = $"{told.Count} chapter{(told.Count == 1 ? "" : "s")} of the story told so far.";
        }
        else
        {
            ChapterKicker = "BEFORE THE FIRST CHAPTER";
            ChapterHeadline = "The sport has no name yet.";
            ChapterBody = "Three small promotions on three continents put on fights with almost no rules: no weight classes, no rounds anyone agrees on, "
                        + "no television. Nobody knows which style wins. The first nights will start to tell.";
            ChapterPicture = null; ChapterPictureIsLogo = false;
            ChapterTally = "Nothing has happened yet that the history books will keep.";
        }

        // The call to action: what founding today would mean, in the sim's own numbers.
        var choices = PlayerFounding.Choices(w, today);
        CanFound = choices.CanFound;
        FoundRefusal = choices.Refusal ?? "";
        int open = choices.Cities.Count(c => c.Open);
        FoundLine = $"{choices.Bank} in the bank  ·  prestige {choices.Prestige}  ·  one free open tryout";
        FoundDetail = open == 0
            ? "No city can take a new house today: every scene with a crowd already has one, or the halls are closed. That changes as the sport spreads."
            : $"No deadline. Pick a name and a home: {open} {(open == 1 ? "city has" : "cities have")} room for a new house today"
              + (choices.OpenWeight ? ", and the sport still fights at open weight." : ".");

        BuildHouses(w);
        BuildNames(w);
        BuildNights(w);

        Scenes.Clear();
        foreach (var s in OriginsScenes.Scenes(w))
        {
            string houses = s.Houses == 1 ? "1 house" : $"{s.Houses} houses";
            string gyms = s.Gyms == 1 ? "1 gym" : $"{s.Gyms} gyms";
            Scenes.Add(new RingsideScene(s.Name, s.WokeOn <= w.StartDate ? "from the start" : $"since {s.WokeOn:MMM yyyy}",
                $"{houses}  ·  {gyms}  ·  {s.Men} fighters", s.SecondCentre));
        }

        Coming.Clear();
        foreach (var c in OriginsStory.Coming(w, 3)) Coming.Add(new ComingCard(c.EraName, c.Title, c.When));

        OnPropertyChanged(string.Empty);
    }

    // ------------------------------------------------------------------ today's sport

    // The stories worth the hero, best first (the MMA Weekly editor's order).
    private static readonly NewsCategory[] StoryOrder =
    {
        NewsCategory.TitleChange, NewsCategory.Milestone, NewsCategory.Signing, NewsCategory.Callout,
        NewsCategory.Rivalry, NewsCategory.TitleDefense, NewsCategory.Retirement, NewsCategory.Finance,
    };

    private void AttachToday(World w)
    {
        var today = w.CurrentDate;
        DateLine = $"RINGSIDE  ·  {today:dddd d MMMM yyyy}".ToUpperInvariant();
        var live = w.Promotions.Values.Where(p => !p.Defunct).ToList();
        int signed = w.Fighters.Values.Count(f => f.Contract is not null && f.Status != FighterStatus.Retired);
        EraName = "The sport today";
        EraLine = $"{live.Count} HOUSES  ·  {signed:N0} FIGHTERS UNDER CONTRACT";

        // The hero: the biggest story of the last fortnight (a belt changing hands at the biggest house first).
        var recent = w.News.Where(n => n.Date <= today && n.Date > today.AddDays(-14)).ToList();
        int Rank(NewsItem n) { int i = Array.IndexOf(StoryOrder, n.Category); return i < 0 ? StoryOrder.Length : i; }
        int Prestige(NewsItem n) => w.Get(n.Promotion)?.Prestige.Value ?? 0;
        var ranked = recent.OrderBy(Rank).ThenByDescending(Prestige).ThenByDescending(n => n.Date).ToList();
        var lead = ranked.FirstOrDefault() ?? w.News.Where(n => n.Date <= today).OrderByDescending(n => n.Date).FirstOrDefault();
        AlsoNews.Clear();
        foreach (var n in ranked.Where(n => n != lead && Rank(n) < StoryOrder.Length).Take(3))
            AlsoNews.Add($"{n.Date:d MMM}  ·  {n.Headline}");
        ChapterPicture = null; ChapterPictureIsLogo = false;
        if (lead is not null)
        {
            ChapterKicker = $"THE BIG STORY  ·  {lead.Date:d MMMM yyyy}".ToUpperInvariant();
            ChapterHeadline = lead.Headline;
            ChapterBody = lead.Body;
            if (lead.AboutFighter is { } fid && w.Get(fid) is { } f) ChapterPicture = Portraits.Thumb(f, w);
            else if (w.Get(lead.Promotion) is { } p) { ChapterPicture = LogoFactory.ForPromotion(p); ChapterPictureIsLogo = true; }
            int week = w.News.Count(n => n.Date <= today && n.Date > today.AddDays(-7));
            ChapterTally = week == 0 ? "A quiet week in the news." : $"{week} {(week == 1 ? "story" : "stories")} in the news this week.";
        }
        else
        {
            ChapterKicker = "THE SPORT TODAY";
            ChapterHeadline = "Nothing in the news yet.";
            ChapterBody = "The first results will start the conversation.";
            ChapterTally = "";
        }

        // The call to found his own house, in the sim's own numbers (the three sizes, the year's ask).
        var choices = ModernFounding.Choices(w, today);
        CanFound = choices.CanFound;
        FoundRefusal = choices.Refusal ?? "";
        FoundLine = $"{choices.Scales[0].Bank} to {choices.Scales[^1].Bank}  ·  any city  ·  a tryout of local kids";
        FoundDetail = "Every big house is taken. Yours opens at the bottom: a bank, a hometown backer, empty belts, and today's free-agent market to sign from. "
                      + (PlayerFounding.LateInYear(today)
                          ? $"Open it now and the owner's targets start on 1 January {today.Year + 1}."
                          : $"Open it now and the owner wants {Core.Sim.Org.Objectives.ShowsForRestOfYear(today)} show{(Core.Sim.Org.Objectives.ShowsForRestOfYear(today) == 1 ? "" : "s")} before the year is out.");

        BuildSummit(w, live);
        BuildTodayHouses(w, live);
        BuildNames(w);
        BuildTodayNights(w);
        BuildFeuds(w);
        Scenes.Clear();
        Coming.Clear();
        OnPropertyChanged(string.Empty);
    }

    /// <summary>The summit house's champions (the biggest house by prestige), men's belts then women's, heaviest first.</summary>
    private void BuildSummit(World w, List<Promotion> live)
    {
        Champions.Clear();
        var top = live.OrderByDescending(p => p.Prestige.Value).ThenBy(p => p.Id.Value).FirstOrDefault();
        if (top is null) { SummitKicker = SummitName = SummitLine = ""; SummitLogo = null; SummitId = 0; return; }
        SummitId = top.Id.Value;
        SummitName = top.Name;
        SummitLogo = LogoFactory.ForPromotion(top);
        SummitKicker = "THE SUMMIT  ·  WHO HOLDS THE BELTS";
        int vacant = 0;
        foreach (var d in top.Divisions.OrderBy(d => d.Sex).ThenByDescending(d => d.WeightClass))
        {
            if (d.Title is not { } tid || w.Get(tid) is not { } title) continue;
            if (title.CurrentChampion is not { } cid || w.Get(cid) is not { } champ) { vacant++; continue; }
            var reign = title.Lineage.LastOrDefault(r => r.Champion == cid && r.LostOn is null);
            var bits = new List<string> { champ.Record.ToString() };
            if (reign is not null)
            {
                bits.Add($"champion since {reign.WonOn:MMM yyyy}");
                if (reign.Defenses > 0) bits.Add(reign.Defenses == 1 ? "1 defence" : $"{reign.Defenses} defences");
            }
            Champions.Add(new RingsideChampion
            {
                Id = champ.Id.Value,
                Name = champ.FullName,
                Face = new LazyFace(ready => Portraits.Thumb(champ, w, ready)),
                Belt = $"{FighterRow.DivisionLabel(d)} champion",
                Line = string.Join("  ·  ", bits),
            });
        }
        SummitLine = vacant == 0 ? "" : vacant == 1 ? "One belt is vacant." : $"{Words(vacant)} belts are vacant.";
    }

    /// <summary>The biggest houses today: tier, reach, how often they run, the crowd's direction, the face of the company.</summary>
    private void BuildTodayHouses(World w, List<Promotion> live)
    {
        Houses.Clear();
        var today = w.CurrentDate;
        var lastYear = w.Events.Values.Where(e => e.Status == EventStatus.Completed && e.Date > today.AddDays(-365)).ToList();
        var ordered = live.OrderByDescending(p => p.Prestige.Value).ThenBy(p => p.Id.Value).ToList();
        foreach (var p in ordered.Take(TodayHouses))
        {
            var nights = lastYear.Where(e => e.Promotion == p.Id).OrderBy(e => e.Date).ThenBy(e => e.Id.Value).ToList();
            var crowds = nights.Where(e => e.Financials is { Attendance: > 0 }).Select(e => e.Financials!.Attendance).ToList();
            int roster = w.RosterOf(p.Id).Count(f => f.Status != FighterStatus.Retired);
            bool women = p.Divisions.Any(d => d.Sex == Sex.Female);
            string trend = ""; var tone = CardTone.Neutral;
            if (crowds.Count >= 4)
            {
                double before = crowds.Take(crowds.Count - 1).TakeLast(3).Average(), now = crowds[^1];
                if (now >= before * 1.15) { trend = "Crowds growing"; tone = CardTone.Good; }
                else if (now <= before * 0.85) { trend = "Crowds thinning"; tone = CardTone.Warn; }
            }
            var bits = new List<string> { nights.Count == 1 ? "1 night in the last year" : $"{nights.Count} nights in the last year" };
            if (crowds.Count > 0) bits.Add($"last crowd {crowds[^1]:N0}");
            bits.Add($"{roster} fighters");
            string face = p.FaceOfCompany is { } fid && w.Get(fid) is { Status: not FighterStatus.Retired } fc ? $"Face of the company: {fc.FullName}" : "";
            Houses.Add(new RingsideHouse
            {
                Id = p.Id.Value,
                Name = p.Name,
                Logo = LogoFactory.ForPromotion(p),
                OwnerName = p.OwnerName ?? "",
                Place = Place(w, p),
                Since = p.FoundedYear > 0 ? $"since {p.FoundedYear}" : "",
                Night = $"{Core.Sim.Org.OrgSizing.Label(Core.Sim.Org.OrgSizing.SizeOf(p))} house  ·  {p.Divisions.Count} divisions"
                        + (women ? ", men's and women's" : "") + ".",
                Standing = string.Join("  ·  ", bits),
                Champion = face,
                Trend = trend,
                TrendTone = tone,
            });
        }
        int rest = ordered.Count - Houses.Count;
        HousesLine = $"The {Words(Houses.Count).ToLowerInvariant()} biggest of {ordered.Count} houses running today.";
        MoreHousesLine = rest <= 0 ? "" : $"{rest} smaller {(rest == 1 ? "house" : "houses")} below them: every one is in Organizations.";
        // The rise and fall: houses gone since he sat down (folded, or bought by a bigger one).
        // The most recent three by name, the rest as a count.
        var gone = w.Promotions.Values.Where(p => p.Defunct)
            .Select(p => (House: p, Deal: Bought(w, p)))
            .Select(x => (x.House, x.Deal, On: x.Deal?.On ?? LastNight(w, x.House)))
            .OrderByDescending(x => x.On).ThenByDescending(x => x.House.Id.Value).ToList();
        GoneLine = gone.Count == 0 ? "" : "Gone since you sat down: "
            + string.Join("; ", gone.Take(3).Select(g => g.Deal is { } d ? $"{g.House.Name} (bought by {d.Buyer.Abbreviation}, {d.On:MMM yyyy})" : $"{g.House.Name} (closed)"))
            + (gone.Count > 3 ? $"; and {gone.Count - 3} more" : "") + ".";
    }

    /// <summary>"Coastal Combat (bought by UFL)" or "Cape Fury (closed)": read off the sport's own headlines.</summary>
    /// <summary>The house that bought <paramref name="gone"/> (null: it folded).</summary>
    internal static Promotion? BuyerOf(World w, Promotion gone) => Bought(w, gone)?.Buyer;

    /// <summary>
    /// Who bought <paramref name="gone"/> and when, read off the buyer's ledger ("Acquisition of {name}", the durable
    /// record the sale writes; the news feed caps at 1000 items, so a headline can scroll off). Null: it folded.
    /// </summary>
    private static (Promotion Buyer, DateOnly On)? Bought(World w, Promotion gone)
    {
        string line = $"Acquisition of {gone.Name}";
        foreach (var p in w.Promotions.Values.OrderBy(p => p.Id.Value))
            if (p.Id != gone.Id && p.Ledger.LastOrDefault(e => e.Category == FinanceCategory.Acquisition && e.Description == line) is { } entry)
                return (p, entry.Date);
        return null;
    }

    /// <summary>When a folded house was last on the calendar (its last night, held or not).</summary>
    private static DateOnly LastNight(World w, Promotion p) =>
        w.Events.Values.Where(e => e.Promotion == p.Id).Select(e => e.Date).DefaultIfEmpty(w.StartDate).Max();

    /// <summary>
    /// The nights worth knowing about, not every hall show: of the next and the last two weeks, the cards at the
    /// biggest houses (a title fight counts double), in date order.
    /// </summary>
    private void BuildTodayNights(World w)
    {
        LastNights.Clear();
        NextNights.Clear();
        var today = w.CurrentDate;
        int Weight(Event e) => (w.Get(e.Promotion)?.Prestige.Value ?? 0) + (e.Card.Any(f => f.IsTitleFight) ? 25 : 0);
        // Local club cards (Promotion = default: nobody's show) are left out BEFORE the five are picked.
        foreach (var e in w.Events.Values.Where(e => e.Status == EventStatus.Completed && e.Date > today.AddDays(-14) && e.Card.Count > 0 && w.Get(e.Promotion) is not null)
                     .OrderByDescending(Weight).ThenByDescending(e => e.Date).ThenBy(e => e.Id.Value).Take(5)
                     .OrderByDescending(e => e.Date).ThenBy(e => e.Id.Value))
        {
            if (w.Get(e.Promotion) is not { } p) continue;
            LastNights.Add(new RingsideNight
            {
                Id = e.Id.Value, Name = e.Name, Logo = LogoFactory.ForPromotion(p),
                When = $"{e.Date:d MMM yyyy}  ·  {Where(w, e, p)}",
                Line = Result(w, e),
                CanWatch = e.Format != EventFormat.Tournament,
            });
        }
        var coming = w.Events.Values.Where(e => e.Status == EventStatus.Scheduled && e.Date >= today && e.Date <= today.AddDays(14) && e.Card.Count > 0 && w.Get(e.Promotion) is not null)
            .OrderByDescending(Weight).ThenBy(e => e.Date).ThenBy(e => e.Id.Value).Take(5).ToList();

        // The biggest of them is the big night: its poster leads the hero.
        BigNightPoster = null; BigNightId = 0; BigNightName = BigNightWhen = BigNightLine = "";
        if (coming.FirstOrDefault() is { } big && w.Get(big.Promotion) is { } bp)
        {
            var bm = big.Card[^1];
            string key = $"{big.Card.Count}|{bm.RedCorner.Value}|{bm.BlueCorner.Value}|{big.Date}";
            if (_posterCache is not { } c || c.Id != big.Id.Value || c.Key != key)
                _posterCache = (big.Id.Value, key, PosterFactory.For(w, big));
            BigNightPoster = _posterCache.Value.Poster;
            BigNightId = big.Id.Value;
            BigNightName = big.Name;
            int d = big.Date.DayNumber - today.DayNumber;
            BigNightWhen = $"{big.Date:dddd d MMMM}  ·  {(d == 0 ? "tonight" : d == 1 ? "tomorrow" : $"in {d} days")}  ·  {Where(w, big, bp)}";
            BigNightLine = w.Get(bm.RedCorner) is { } r0 && w.Get(bm.BlueCorner) is { } b0
                ? $"{r0.FullName} vs {b0.FullName}{(bm.IsTitleFight ? ", for the " + FighterRow.DivisionLabel(bm, r0.Sex).ToLowerInvariant() + " belt" : "")}"
                : "";
        }

        foreach (var e in coming.OrderBy(e => e.Date).ThenBy(e => e.Id.Value))
        {
            if (w.Get(e.Promotion) is not { } p) continue;
            int days = e.Date.DayNumber - today.DayNumber;
            var main = e.Card[^1];
            string top = w.Get(main.RedCorner) is { } r && w.Get(main.BlueCorner) is { } b
                ? $"{r.FullName} vs {b.FullName}{(main.IsTitleFight ? ", for the belt" : "")}" : p.Name;
            NextNights.Add(new RingsideNight
            {
                Id = e.Id.Value, Name = e.Name, Logo = LogoFactory.ForPromotion(p),
                When = $"{e.Date:d MMM yyyy}  ·  {(days == 0 ? "tonight" : days == 1 ? "tomorrow" : $"in {days} days")}  ·  {Where(w, e, p)}",
                Line = top,
            });
        }
    }

    /// <summary>The hottest feuds between two fighters still active: booked against each other first.</summary>
    private void BuildFeuds(World w)
    {
        Feuds.Clear();
        var today = w.CurrentDate;
        var booked = w.Events.Values.Where(e => e.Status == EventStatus.Scheduled && e.Date >= today)
            .OrderBy(e => e.Date).ThenBy(e => e.Id.Value)
            .SelectMany(e => e.Card.Select(f => (Fight: f, Event: e))).ToList();
        var feuds = w.Rivalries
            .Select(r => (R: r, A: w.Get(r.A), B: w.Get(r.B)))
            .Where(x => x.A is { Status: not FighterStatus.Retired } && x.B is { Status: not FighterStatus.Retired })
            .Select(x => (x.R, A: x.A!, B: x.B!, On: booked.FirstOrDefault(b => (b.Fight.RedCorner == x.R.A && b.Fight.BlueCorner == x.R.B)
                                                                                || (b.Fight.RedCorner == x.R.B && b.Fight.BlueCorner == x.R.A))))
            .OrderByDescending(x => x.On.Event is not null)
            .ThenByDescending(x => x.R.Intensity)
            .ThenBy(x => x.R.A.Value).ThenBy(x => x.R.B.Value)
            .Take(5);
        foreach (var (r, a, b, on) in feuds)
        {
            string heat = r.Intensity >= 80 ? "Boiling over" : r.Intensity >= 55 ? "Bad blood" : "Simmering";
            string line = on.Event is { } ev
                ? $"{ev.Name}  ·  {ev.Date:d MMM}{(on.Fight.IsTitleFight ? "  ·  for the belt" : "")}"
                : $"{heat} since {r.Since:MMM yyyy}  ·  {Affiliation(w, a)} and {Affiliation(w, b)}";
            Feuds.Add(new RingsideFeud
            {
                AId = a.Id.Value, BId = b.Id.Value,
                AFace = new LazyFace(ready => Portraits.Thumb(a, w, ready)),
                BFace = new LazyFace(ready => Portraits.Thumb(b, w, ready)),
                Title = $"{a.FullName} vs {b.FullName}",
                Line = line,
                Tag = on.Event is null ? "" : "BOOKED",
            });
        }
    }

    private static string Affiliation(World w, Fighter f) =>
        f.Contract is { } c && w.Get(c.Promotion) is { } p ? p.Abbreviation : "free agent";

    private void BuildHouses(World w)
    {
        Houses.Clear();
        var completed = w.Events.Values.Where(e => e.Status == EventStatus.Completed).ToList();
        foreach (var p in w.Promotions.Values.Where(p => !p.Defunct).OrderBy(p => p.FoundedYear).ThenBy(p => p.Id.Value))
        {
            var nights = completed.Where(e => e.Promotion == p.Id).OrderBy(e => e.Date).ThenBy(e => e.Id.Value).ToList();
            var crowds = nights.Where(e => e.Financials is { Attendance: > 0 }).Select(e => e.Financials!.Attendance).ToList();
            int roster = w.RosterOf(p.Id).Count(f => f.Status != FighterStatus.Retired);
            var bits = new List<string>
            {
                nights.Count == 0 ? "no night held yet" : nights.Count == 1 ? "1 night held" : $"{nights.Count} nights held",
            };
            if (crowds.Count > 0) bits.Add($"last crowd {crowds[^1]:N0}");
            bits.Add(roster == 1 ? "1 fighter" : $"{roster} fighters");

            string trend = ""; var tone = CardTone.Neutral;
            if (crowds.Count >= 3)
            {
                double before = crowds.Take(crowds.Count - 1).TakeLast(3).Average(), now = crowds[^1];
                if (now >= before * 1.15) { trend = "Crowds growing"; tone = CardTone.Good; }
                else if (now <= before * 0.85) { trend = "Crowds thinning"; tone = CardTone.Warn; }
            }

            var champs = p.Divisions.Where(d => d.Title is not null)
                .Select(d => w.Get(d.Title!.Value)?.CurrentChampion is { } cid ? w.Get(cid) : null)
                .OfType<Fighter>().Select(f => f.FullName).Distinct().ToList();
            string night = HouseRules.NightLine(p);
            if (night.Length == 0) night = "A card of single bouts, the house belt on the line when it can be.";

            Houses.Add(new RingsideHouse
            {
                Id = p.Id.Value,
                Name = p.Name,
                Logo = LogoFactory.ForPromotion(p),
                OwnerName = p.OwnerName ?? "",
                Place = Place(w, p),
                Since = p.FoundedYear > 0 ? $"since {p.FoundedYear}" : "",
                Night = $"{night} Nights {HouseRules.Cadence(p)}.",
                Standing = string.Join("  ·  ", bits),
                Champion = champs.Count == 0 ? "" : (champs.Count == 1 ? "Champion: " : "Champions: ") + string.Join(", ", champs),
                Trend = trend,
                TrendTone = tone,
            });
        }
        int live = Houses.Count;
        HousesLine = live == 1 ? "One house puts on nights today." : $"{Words(live)} houses put on nights today.";
        var gone = w.Promotions.Values.Where(p => p.Defunct).OrderBy(p => p.Id.Value).Select(p => p.Name).ToList();
        GoneLine = gone.Count == 0 ? "" : $"Gone: {string.Join(", ", gone)}.";
    }

    private void BuildNames(World w)
    {
        Names.Clear();
        // Fame is a public fact; the badge on each card is the public read (no house of his = no scouts).
        var talked = w.Fighters.Values
            .Where(f => f.Status != FighterStatus.Retired && f.Record.Wins + f.Record.Losses + f.Record.Draws > 0)
            .OrderByDescending(f => f.Intangibles.Popularity.Value).ThenBy(f => f.Id.Value)
            .Take(w.Mode == WorldMode.Origins ? 6 : 8);   // today's sport has more names worth a card
        foreach (var f in talked) Names.Add(new FighterCardModel(f, w, why: Why(w, f)));
    }

    /// <summary>Why people say his name: a belt, the night he won, a streak, or the way he fights.</summary>
    private static string Why(World w, Fighter f)
    {
        if (w.Titles.Values.FirstOrDefault(t => t.CurrentChampion == f.Id) is { } title)
            return $"{w.Get(title.Promotion)?.Abbreviation} CHAMPION".Trim();
        if (f.Accolades.LastOrDefault(a => a.Title.StartsWith("Won ", StringComparison.Ordinal)) is { } won)
            return won.Title.ToUpperInvariant();
        if (f.Record.CurrentStreak >= 3) return $"{f.Record.CurrentStreak} WINS IN A ROW";
        if (OriginsTalent.ListedAsAllRounder(f)) return "AN ALL-ROUNDER";
        return w.Get(f.Country)?.Name.ToUpperInvariant() ?? "";
    }

    private void BuildNights(World w)
    {
        LastNights.Clear();
        NextNights.Clear();
        var today = w.CurrentDate;
        foreach (var e in w.Events.Values.Where(e => e.Status == EventStatus.Completed)
                     .OrderByDescending(e => e.Date).ThenByDescending(e => e.Id.Value).Take(4))
        {
            if (w.Get(e.Promotion) is not { } p) continue;
            LastNights.Add(new RingsideNight
            {
                Id = e.Id.Value, Name = e.Name, Logo = LogoFactory.ForPromotion(p),
                When = $"{e.Date:d MMM yyyy}  ·  {Where(w, e, p)}",
                Line = Result(w, e),
                CanWatch = e.Format != EventFormat.Tournament && e.Card.Count > 0,
            });
        }
        foreach (var e in w.Events.Values.Where(e => e.Status == EventStatus.Scheduled && e.Date >= today)
                     .OrderBy(e => e.Date).ThenBy(e => e.Id.Value).Take(4))
        {
            if (w.Get(e.Promotion) is not { } p) continue;
            int days = e.Date.DayNumber - today.DayNumber;
            NextNights.Add(new RingsideNight
            {
                Id = e.Id.Value, Name = e.Name, Logo = LogoFactory.ForPromotion(p),
                When = $"{e.Date:d MMM yyyy}  ·  {(days == 0 ? "tonight" : days == 1 ? "tomorrow" : $"in {days} days")}",
                Line = $"{p.Name}  ·  {Where(w, e, p)}",
            });
        }
    }

    /// <summary>What a finished night produced: the bracket's winner, or the main event's result.</summary>
    private static string Result(World w, Event e)
    {
        if (e.Format == EventFormat.Tournament)
        {
            var night = BracketNightReader.Read(w, e);
            return night?.Champion is { } c && w.Get(c) is { } champ
                ? $"{champ.FullName} won the bracket"
                : "The bracket ended without a winner";
        }
        if (e.Card.Count == 0 || e.Card[^1].Outcome is not { } o) return e.Card.Count == 0 ? "" : "The main event did not finish";
        var red = w.Get(e.Card[^1].RedCorner); var blue = w.Get(e.Card[^1].BlueCorner);
        if (o.Winner is not { } win || w.Get(win) is not { } winner)
            return $"{red?.FullName} and {blue?.FullName}: {(o.Method == FightMethod.NoContest ? "no contest" : "a draw")}";
        var loser = winner.Id == red?.Id ? blue : red;
        return $"{winner.FullName} beat {loser?.FullName} by {Method(o.Method)}";
    }

    private static string Method(FightMethod m) => m switch
    {
        FightMethod.Knockout => "knockout",
        FightMethod.TechnicalKnockout => "TKO",
        FightMethod.SubmissionTap or FightMethod.TechnicalSubmission => "submission",
        FightMethod.UnanimousDecision => "unanimous decision",
        FightMethod.SplitDecision => "split decision",
        FightMethod.MajorityDecision => "majority decision",
        FightMethod.Disqualification => "disqualification",
        _ => TitleMoment.MethodText(m).ToLowerInvariant(),
    };

    private static string Where(World w, Event e, Promotion p)
    {
        if (e.VenueId is { } vid && w.Get(vid) is { } venue && w.Get(venue.City) is { } vc) return vc.Name;
        return p.HomeCity is { } hc && w.Get(hc) is { } city ? city.Name : e.Venue ?? "";
    }

    private static string Place(World w, Promotion p)
    {
        if (p.HomeCity is not { } hc || w.Get(hc) is not { } city) return FighterRow.Pretty(p.BaseRegion.ToString());
        return w.Get(city.Country) is { } k ? $"{city.Name}, {k.Name}" : city.Name;
    }

    private static string Words(int n) => n switch
    {
        2 => "Two", 3 => "Three", 4 => "Four", 5 => "Five", 6 => "Six", 7 => "Seven", 8 => "Eight", 9 => "Nine", 10 => "Ten", _ => n.ToString(),
    };
}
