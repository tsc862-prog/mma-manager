using MmaManager.Core.Model;
using MmaManager.Core.Sim.Booking;
using MmaManager.Core.Sim.Org;
using MmaManager.Core.Sim.Rng;
using MmaManager.Core.Sim.Scouting;

namespace MmaManager.Core.Sim.Living;

/// <summary>
/// How big a house founded in today's world opens: its bank, its prestige (and so its tier) and the men's divisions
/// it runs unless he picks others. The same three a day-one founding offers at the start screen.
/// </summary>
public sealed record FoundingScale(string Name, string Blurb, Money Bank, int Prestige, IReadOnlyList<WeightClass> Divisions)
{
    /// <summary>The reach tier its prestige gives it (<see cref="OrgSizing.SizeOf"/>).</summary>
    public OrgSize Tier => new[] { OrgSize.International, OrgSize.Continental, OrgSize.National, OrgSize.Regional }
        .FirstOrDefault(size => Prestige >= OrgSizing.PrestigeFor(size), OrgSize.City);

    public override string ToString() => Name;
}

/// <summary>A lane a new house can run (the AI startups' lanes): a set of men's divisions and what it says about the house.</summary>
public sealed record FoundingLane(string Name, IReadOnlyList<WeightClass> Divisions);

/// <summary>
/// A city a house founded today could call home. Any city in the atlas will do, as at the start screen; the live
/// houses already there are named (<see cref="HomeOf"/>: a shared town is a shared crowd). <see cref="FightCapital"/>:
/// the region's biggest market, where a house with no preference would live.
/// </summary>
public sealed record ModernFoundingCity(
    CityId Id, string Name, string Country, string CountryCode, Region Region, int Market, int MmaInterest,
    bool FightCapital, IReadOnlyList<string> HomeOf);

/// <summary>
/// What founding a house in today's world would mean, for the screen: whether he can at all (<see cref="Refusal"/>),
/// the cities, the three scales (<see cref="DefaultScale"/> is the start screen's default), the lanes, the women's
/// divisions a house opens unless he leaves them out, and notes in words. Read-only.
/// </summary>
public sealed record ModernFoundingChoices(
    string? Refusal,
    IReadOnlyList<ModernFoundingCity> Cities,
    IReadOnlyList<FoundingScale> Scales,
    int DefaultScale,
    IReadOnlyList<FoundingLane> Lanes,
    IReadOnlyList<WeightClass> WomensDivisions,
    IReadOnlyList<string> Notes)
{
    public bool CanFound => Refusal is null;
}

/// <summary>
/// The house he asks to found in today's world: its name and abbreviation, its home city, its scale (an index into
/// <see cref="ModernFounding.Scales"/>), its men's divisions (null takes the scale's; a given set must be one or more
/// men's classes), and whether it runs the founder's women's divisions (<see cref="ModernFounding.WomensDivisions"/>).
/// </summary>
public sealed record ModernFoundingSpec(
    string Name, string Abbreviation, CityId City, int Scale = ModernFounding.DefaultScale,
    IReadOnlyCollection<WeightClass>? Divisions = null, bool WomensDivisions = true);

/// <summary>
/// A fighter he could sign, as he can see him: through the public's read before he has a house
/// (<see cref="ScoutingService.PublicRead"/>), through his own house's scouts after (<see cref="ScoutingService.PerceivedAbility(World?, Promotion, Fighter)"/>).
/// Never the truth. <see cref="FoundingClass"/>: one of the local kids who tried out for the house (the house is his
/// discoverer, so he deals with it at the gratitude rate). <see cref="Local"/>: from the house's home country.
/// </summary>
public sealed record FoundingProspect(
    FighterId Fighter, string Name, int Age, WeightClass WeightClass, Sex Sex, string Record, int ScoutedRead,
    bool Local, bool FoundingClass);

/// <summary>One of the house's divisions and the free-agent market in it: how many could sign, and the best few as he reads them.</summary>
public sealed record FoundingDivisionMarket(WeightClass WeightClass, Sex Sex, int FreeAgents, IReadOnlyList<FoundingProspect> Shortlist);

/// <summary>
/// What founding with this spec today would give him, before he commits: the refusal (null when it would succeed),
/// the bank, prestige and tier, the home city, the divisions with the market in each (public reads), the size of the
/// founding class that would try out, the show target for the rest of the year (0: the targets start on 1 January),
/// and notes in words. Read-only: draws nothing, changes nothing.
/// </summary>
public sealed record ModernFoundingPreview(
    string? Refusal, Money Bank, int Prestige, OrgSize Tier, ModernFoundingCity? City,
    IReadOnlyList<FoundingDivisionMarket> Divisions, int FoundingClassSize, int ShowsThisYear,
    IReadOnlyList<string> Notes)
{
    public bool CanFound => Refusal is null;
}

/// <summary>
/// The house he founded: the promotion, the founding class that tried out (as his scouts read them), the market in
/// each division (his scouts' reads), the sponsor who signed on, and the accountant's first letter.
/// </summary>
public sealed record ModernFoundingResult(
    Promotion Promotion, IReadOnlyList<FoundingProspect> FoundingClass, IReadOnlyList<FoundingDivisionMarket> Divisions,
    string? Sponsor, string Welcome);

/// <summary>
/// Founding a promotion mid-game in TODAY's world: a player who began as an observer
/// (<see cref="WorldBuilder.Options.ModernObserver"/>, <see cref="World.HasPlayer"/> false) opens his own house on any
/// day he likes, with the start a day-one founder gets at the start screen
/// (<see cref="WorldBuilder.Options.Founding"/>), through the same code where the two can share it.
/// <list type="bullet">
/// <item>The same: the house itself (<see cref="WorldBuilder.OpenPlayerHouse"/>: the player's, cleared for its tier, a
/// vacant belt in every division, the founder's two women's divisions unless he leaves them out); the three scales
/// (bank, prestige, default divisions: <see cref="Scales"/>); any atlas city as home and the same city-by-city
/// following (<see cref="WorldBuilder.SeedCityPopularity(World, Promotion, City?)"/>); the hometown backer and the
/// second offer (<see cref="Finance.RevenueService.SeedFounding"/>); empty desks; no owner but him; no media deal (his
/// own platform is his to launch from day one, as for every house); the year's objectives.</item>
/// <item>What differs mid-game: no generated talent pool and no back-dated history (a man generated now could only
/// be 0-0, and today's market is whoever the houses have not signed). In its place the AI startups' mid-game tryout:
/// a founding class of local kids (<see cref="Living.FoundingClass"/>, <see cref="Living.FoundingClass.PerDivision"/>
/// a division, women's divisions too, mostly from his city), 0-0, fogged, with his house as their discoverer, on the
/// open market beside everyone else; the rest he signs off the market as it stands (the preview's shortlist, read
/// through the public's eyes before he founds and his scouts' after). The objectives cover the rest of the year,
/// cut to what is left of it (<see cref="Objectives.ShowsForRestOfYear"/>), or start on 1 January when he founds in
/// its last weeks (<see cref="PlayerFounding.LateInYear"/>). The accountant writes a first letter and the news says
/// the house is open; the year is stamped as its founding.</item>
/// </list>
/// Determinism: no draw on any existing stream. The sponsor comes off one keyed stream (seed, founding day, salt);
/// the founding class off its own (<see cref="Living.FoundingClass"/>'s: seed, house id, day). A world nobody founds
/// in is untouched, and reading the choices or a preview changes nothing.
/// </summary>
public static class ModernFounding
{
    // A keyed stream of its own, high bits unlike every other founding salt (PlayerFounding's 0x5A4D_..., 0x6B71_...,
    // 0x7C82_...; OriginsFounding's 0x0219_...; FoundingClass's 0xF00DC1A55).
    private const ulong SponsorSalt = 0x8D93_B406_0000_0004UL;

    /// <summary>The start screen's default scale (a regional startup).</summary>
    public const int DefaultScale = 1;

    /// <summary>The best free agents shown per division (by his read).</summary>
    public const int ShortlistPerDivision = 5;

    /// <summary>
    /// The three scales a founding offers, the start screen's (Wpf NewGameWindow.Scales, which carries a
    /// generated-pool size too; mid-game the founding class and the market stand in for that pool).
    /// </summary>
    /// <remarks>
    /// Every list handed out here is a read-only wrapper over a private copy (<see cref="Frozen{T}"/>): a caller that
    /// casts one and writes to it gets an exception, and nothing it does can reach the AI's own arrays (the startups'
    /// lanes, the day-one founding's default divisions and women's classes).
    /// </remarks>
    public static IReadOnlyList<FoundingScale> Scales { get; } = Frozen(new[]
    {
        new FoundingScale("Shoestring", "Two divisions, $100,000, and an empty gym — hire every fighter yourself. The hardest road, the best story.",
            new Money(100_000m), 8, Frozen(new[] { WeightClass.Lightweight, WeightClass.Welterweight })),
        new FoundingScale("Regional startup", "A modest $250,000 bankroll and three empty divisions — build your roster from the free-agent market.",
            new Money(250_000m), 15, Frozen(WorldBuilder.FoundingSpec.DefaultDivisions)),
        new FoundingScale("Funded challenger", "Serious backers, $1,000,000, five divisions to fill — arrive just below the established players.",
            new Money(1_000_000m), 28, Frozen(new[] { WeightClass.Featherweight, WeightClass.Lightweight, WeightClass.Welterweight, WeightClass.Middleweight, WeightClass.LightHeavyweight })),
    });

    /// <summary>The lanes the AI startups pick from (<see cref="WorldEvents.StartupNiches"/>), offered as ready-made division sets (copies).</summary>
    public static IReadOnlyList<FoundingLane> Lanes { get; } =
        Frozen(WorldEvents.StartupNiches.Select(n => new FoundingLane(n.Flavor, Frozen(n.Classes))));

    /// <summary>The women's divisions a founded house opens (a day-one founding's two; a copy).</summary>
    public static IReadOnlyList<WeightClass> WomensDivisions { get; } = Frozen(WorldBuilder.FounderWomensClasses);

    /// <summary>A read-only wrapper over a private copy: no cast reaches the source.</summary>
    private static IReadOnlyList<T> Frozen<T>(IEnumerable<T> items) => Array.AsReadOnly(items.ToArray());

    /// <summary>The abbreviation a name suggests, never one <see cref="Found"/> would refuse (<see cref="PlayerFounding.SuggestAbbreviation"/>).</summary>
    public static string SuggestAbbreviation(World world, string name) => PlayerFounding.SuggestAbbreviation(world, name);

    // ------------------------------------------------------------------ reading the choices

    /// <summary>Why he cannot found anything today (null when he can): not today's world, or a house already his.</summary>
    public static string? Unavailable(World world)
    {
        if (world.Mode != WorldMode.Modern)
            return "An Origins world founds its houses through its own story: found yours from the Origins founding screen.";
        if (world.HasPlayer)
            return world.Get(world.PlayerPromotion) is { } mine ? $"You already run {mine.Name}." : "You already run a promotion.";
        return null;
    }

    /// <summary>What founding today would mean: the cities, the scales, the lanes, the women's divisions. Read-only.</summary>
    public static ModernFoundingChoices Choices(World world, DateOnly date)
    {
        var homes = HomesOfLiveHouses(world);
        var capitals = Enum.GetValues<Region>()
            .Select(r => Geography.WorldMap.AnchorCity(world, r)?.Id).Where(id => id is not null).Select(id => id!.Value).ToHashSet();
        var cities = world.Cities.Values.OrderBy(c => c.Id.Value).Select(c => CityRow(world, c, homes, capitals)).ToList();
        var notes = new List<string>
        {
            "Any city in the world can be home: where your fans are, where you draw best and the default stop for every card.",
            "You open with an empty roster and vacant belts. A founding class of local kids tries out for you "
            + $"({FoundingClass.PerDivision} a division, green and 0-0, yours to sign at a friendly price); everyone else is on the free-agent market as it stands.",
            "Your back office is empty (hire your own), no network carries you yet, and your own streaming platform is yours to launch whenever you can pay for it.",
            PlayerFounding.LateInYear(date)
                ? $"There is too little of {date.Year} left to judge you on: the owner's targets start on 1 January."
                : $"For the rest of {date.Year} the owner wants {Objectives.ShowsForRestOfYear(date)} show(s) and the year finished in the black.",
        };
        return new ModernFoundingChoices(Unavailable(world) ?? PlayerFounding.DateRefusal(world, date), cities, Scales, DefaultScale, Lanes, WomensDivisions, notes);
    }

    /// <summary>
    /// What this spec would give him if he founded today (refusal, bank, tier, divisions and the market in each by the
    /// public's read, the founding class's size, the year's show target). Read-only.
    /// </summary>
    public static ModernFoundingPreview Preview(World world, DateOnly date, ModernFoundingSpec spec)
    {
        string? refusal = Validate(world, date, spec, out _, out _, out var city, out var scale, out var mens, out var womens);
        var s = scale ?? Scales[DefaultScale];
        var homes = HomesOfLiveHouses(world);
        var capitals = Enum.GetValues<Region>()
            .Select(r => Geography.WorldMap.AnchorCity(world, r)?.Id).Where(id => id is not null).Select(id => id!.Value).ToHashSet();
        var row = city is null ? null : CityRow(world, city, homes, capitals);
        string? countryCode = city is not null ? world.Get(city.Country)?.Code : null;
        var divisions = city is null ? new List<FoundingDivisionMarket>()
            : Markets(world, mens, womens, countryCode, f => ScoutingService.PublicRead(world, f));
        int classSize = (mens.Count + womens.Count) * FoundingClass.PerDivision;
        int shows = PlayerFounding.LateInYear(date) ? 0 : Objectives.ShowsForRestOfYear(date);
        var notes = new List<string>
        {
            $"{s.Name}: {s.Bank} in the bank, prestige {s.Prestige} ({s.Tier} tier).",
            $"{mens.Count + womens.Count} division(s), each with a vacant belt; {classSize} local kids try out when you open.",
            shows == 0 ? $"The owner's targets start on 1 January {date.Year + 1}." : $"The owner wants {shows} show(s) by 31 December and the year in the black.",
            "The reads are the public's: once the house is open, your own scouts see them.",
        };
        return new ModernFoundingPreview(refusal, s.Bank, s.Prestige, s.Tier, row, divisions, classSize, shows, notes);
    }

    // ------------------------------------------------------------------ founding

    /// <summary>
    /// Found the player's house in today's world on <paramref name="date"/>. Null, with the reason in words, when it
    /// cannot be founded: not today's world, a house already his, a date that is not the world's today, a name or abbreviation missing, malformed or taken,
    /// no such city, no such scale, or divisions that are not men's weight classes.
    /// </summary>
    public static ModernFoundingResult? Found(World world, DateOnly date, ModernFoundingSpec spec, out string? refused)
    {
        refused = Validate(world, date, spec, out var name, out var abbr, out var city, out var scale, out var mens, out var womens);
        if (refused is not null) return null;
        var country = world.Get(city!.Country);

        // The house as a day-one founding opens it (the one path), on today's date.
        var promo = WorldBuilder.OpenPlayerHouse(world, name, abbr, city.Region, scale!.Bank, scale.Prestige, mens, womens);
        promo.FoundedYear = date.Year;

        // Its founding class: the AI startups' tryout, his city's kids first, his house their discoverer (its own keyed stream).
        var kids = FoundingClass.Generate(world, promo, city.Region, mens, date, womens, city);

        // The hometown backer and a second offer, as on day one, off a keyed stream of the founding day.
        var rng = new SimRandom(SimRandom.Mix(world.RngSeed, (ulong)date.DayNumber ^ SponsorSalt));
        Finance.RevenueService.SeedFounding(world, promo, date, rng);
        WorldBuilder.SeedCityPopularity(world, promo, city);
        RankingService.RecomputePromotion(world, promo, date);

        bool late = PlayerFounding.LateInYear(date);
        if (!late)
            Objectives.Seed(promo, date, new DateOnly(date.Year, 12, 31), world, Objectives.ShowsForRestOfYear(date));

        string where = country is null ? city.Name : $"{city.Name}, {country.Name}";
        News.Post(world, date, NewsCategory.Finance, $"{name} opens in {city.Name}",
            $"A new promotion has opened in {where}: {promo.Divisions.Count} divisions, every belt vacant, nobody signed yet. "
            + $"{kids.Count} local hopefuls have tried out for it.", promo.Id);

        var reads = kids.Select(f => Prospect(world, f, f2 => ScoutingService.PerceivedAbility(world, promo, f2), country?.Code, promo.Id))
            .OrderByDescending(p => p.ScoutedRead).ThenBy(p => p.Fighter.Value).ToList();
        var markets = Markets(world, mens, womens, country?.Code, f => ScoutingService.PerceivedAbility(world, promo, f), promo.Id);
        string? sponsor = promo.SponsorDeals.FirstOrDefault()?.Partner;
        string welcome = Welcome(world, promo, where, kids.Count, sponsor, late, date);
        Mail.Post(world, date, MailCategory.BoardNote, "The Accountant", $"{name} is open for business", welcome);

        return new ModernFoundingResult(promo, reads, markets, sponsor, welcome);
    }

    /// <summary>Everything the founding checks, in the order the screen would want them answered.</summary>
    private static string? Validate(World world, DateOnly date, ModernFoundingSpec spec, out string name, out string abbr, out City? city,
        out FoundingScale? scale, out List<WeightClass> mens, out List<WeightClass> womens)
    {
        name = (spec.Name ?? "").Trim();
        abbr = (spec.Abbreviation ?? "").Trim().ToUpperInvariant();
        city = world.Get(spec.City);
        scale = spec.Scale >= 0 && spec.Scale < Scales.Count ? Scales[spec.Scale] : null;
        mens = (spec.Divisions ?? scale?.Divisions ?? Scales[DefaultScale].Divisions).Distinct().OrderBy(w => w).ToList();
        womens = spec.WomensDivisions ? WomensDivisions.ToList() : new List<WeightClass>();
        // (Divisions the era does not run are never opened; in today's world it runs them all.)
        mens = mens.Where(wc => Enum.IsDefined(wc) && Era.AllowsDivision(world, wc, Sex.Male)).ToList();
        womens = womens.Where(wc => Era.AllowsDivision(world, wc, Sex.Female)).ToList();

        if (Unavailable(world) is { } no) return no;
        // Only on the world's today: a past date would seed objectives already due (met for free) and date the news and
        // the letter behind the world, and any other date would re-roll the founding's keyed sponsor and class streams.
        if (PlayerFounding.DateRefusal(world, date) is { } notToday) return notToday;
        if (name.Length < 3) return "Give the promotion a name of at least three letters.";
        if (name.Length > 40) return "Keep the name to forty characters or fewer.";
        if (PlayerFounding.NameRefusal(world, name) is { } badName) return badName;
        if (PlayerFounding.AbbreviationRefusal(world, abbr) is { } badAbbr) return badAbbr;
        if (city is null) return "Pick a city for the promotion's home.";
        if (scale is null) return "Pick how big the promotion starts: a shoestring, a regional startup or a funded challenger.";
        if (spec.Divisions is { } want)
        {
            if (want.Any(wc => !Enum.IsDefined(wc))) return "That is not a weight class.";
            if (mens.Count == 0) return "Open at least one men's division.";
        }
        return null;
    }

    // ------------------------------------------------------------------ reads

    private static ModernFoundingCity CityRow(World world, City c, Dictionary<CityId, List<string>> homes, HashSet<CityId> capitals)
    {
        var k = world.Get(c.Country);
        return new ModernFoundingCity(c.Id, c.Name, k?.Name ?? "", k?.Code ?? "", c.Region, c.Market, c.MmaInterest,
            capitals.Contains(c.Id), homes.TryGetValue(c.Id, out var names) ? names : Array.Empty<string>());
    }

    private static Dictionary<CityId, List<string>> HomesOfLiveHouses(World world)
    {
        var homes = new Dictionary<CityId, List<string>>();
        foreach (var p in world.Promotions.Values.Where(p => !p.Defunct && p.HomeCity is not null).OrderBy(p => p.Id.Value))
        {
            if (!homes.TryGetValue(p.HomeCity!.Value, out var list)) homes[p.HomeCity.Value] = list = new List<string>();
            list.Add(p.Name);
        }
        return homes;
    }

    /// <summary>The free-agent market in each division, best first by <paramref name="read"/> (id as the last word).</summary>
    private static List<FoundingDivisionMarket> Markets(World world, IReadOnlyList<WeightClass> mens, IReadOnlyList<WeightClass> womens,
        string? countryCode, Func<Fighter, int> read, PromotionId house = default)
    {
        var free = world.FreeAgents().Where(f => f.Status == FighterStatus.Active).ToList();
        var result = new List<FoundingDivisionMarket>();
        foreach (var (wc, sex) in mens.Select(w => (w, Sex.Male)).Concat(womens.Select(w => (w, Sex.Female))))
        {
            var here = free.Where(f => f.WeightClass == wc && f.Sex == sex).ToList();
            var best = here.Select(f => (F: f, Read: read(f)))
                .OrderByDescending(x => x.Read).ThenBy(x => x.F.Id.Value)
                .Take(ShortlistPerDivision)
                .Select(x => Prospect(world, x.F, _ => x.Read, countryCode, house))
                .ToList();
            result.Add(new FoundingDivisionMarket(wc, sex, here.Count, best));
        }
        return result;
    }

    private static FoundingProspect Prospect(World world, Fighter f, Func<Fighter, int> read, string? countryCode, PromotionId house) =>
        new(f.Id, f.FullName, f.AgeOn(world.CurrentDate), f.WeightClass, f.Sex, f.Record.ToString(), read(f),
            countryCode is not null && f.OriginCountryCode == countryCode,
            house.Value != 0 && f.DiscoveredBy == house);

    /// <summary>The accountant's first letter: the money, the empty roster, the class, the backer, the year's asks.</summary>
    private static string Welcome(World world, Promotion promo, string where, int kids, string? sponsor, bool late, DateOnly date)
    {
        int shows = promo.Objectives.FirstOrDefault(o => o.Kind == ObjectiveKind.RunEvents)?.Target ?? 0;
        return $"The books are open: {promo.Balance} in the bank and a home in {where}. "
             + $"We run {promo.Divisions.Count} division{(promo.Divisions.Count == 1 ? "" : "s")}, every belt vacant, and nobody is signed. "
             + (kids > 0 ? $"{kids} local kids tried out for us: green, 0-0 and grateful, they'll sign for less with us than with anyone. " : "")
             + "The rest of the roster comes off the free-agent market at their asking terms. "
             + (sponsor is not null ? $"{sponsor} has signed on as our hometown backer, and another brand wants to talk. " : "")
             + "The back office is empty until you hire it, and our own streaming platform is there to launch when we can afford it. "
             + (late
                 ? $"There's too little of {date.Year} left to judge us on it: the owner's targets start on 1 January."
                 : $"For the rest of {date.Year} the owner wants {shows} show{(shows == 1 ? "" : "s")} and the year finished in the black.");
    }
}
