using MmaManager.Core.Model;
using MmaManager.Core.Sim.Booking;
using MmaManager.Core.Sim.Living;
using MmaManager.Core.Sim.Org;
using MmaManager.Core.Sim.Scouting;
using MmaManager.Persistence;

namespace MmaManager.Tests;

/// <summary>
/// Founding a promotion mid-game in TODAY's world (<see cref="ModernFounding"/>) from a modern observer start: the
/// day-one founder's kind of start on any date, the founding class and the market read through the fog, honest
/// refusals, determinism, a world nobody founds in left alone, and the save.
/// </summary>
public class ModernFoundingTests
{
    private static World Observer(ulong seed) => new WorldBuilder().Build(WorldBuilder.Options.ModernObserver(seed));

    /// <summary>A city in the atlas by name (Manchester-style second cities as well as the capitals).</summary>
    private static City CityNamed(World w, string name) =>
        w.Cities.Values.OrderBy(c => c.Id.Value).First(c => c.Name == name);

    private static ModernFoundingSpec Spec(World w, string name = "Harbour Lights Fighting", string abbr = "HLF",
        string city = "Toronto", int scale = ModernFounding.DefaultScale) =>
        new(name, abbr, CityNamed(w, city).Id, scale);

    private static ModernFoundingResult FoundOk(World w, ModernFoundingSpec spec)
    {
        var r = ModernFounding.Found(w, w.CurrentDate, spec, out var why);
        Assert.True(r is not null, why);
        return r!;
    }

    private static World RoundTrip(World w)
    {
        string path = Path.Combine(Path.GetTempPath(), $"mma_modfound_{Guid.NewGuid():N}.db");
        try { SaveGame.Save(w, path); return SaveGame.Load(path); }
        finally { File.Delete(path); }
    }

    private static void AssertSame(World expected, World actual, string what)
    {
        var diffs = PersistenceGraph.Diff(expected, actual);
        Assert.True(diffs.Count == 0, what + ":\n" + PersistenceGraph.Describe(diffs));
    }

    // ---- day one -------------------------------------------------------------------

    [Fact]
    public void DayOne_GivesTheStartScreensStart_PlusAFoundingClass()
    {
        var w = Observer(21);
        Assert.False(w.HasPlayer);
        var choices = ModernFounding.Choices(w, w.CurrentDate);
        Assert.True(choices.CanFound, choices.Refusal);
        Assert.Equal(w.Cities.Count, choices.Cities.Count);
        Assert.Equal(3, choices.Scales.Count);
        Assert.Contains(choices.Cities, c => c.FightCapital && c.HomeOf.Count > 0);   // Las Vegas: the AFC's town

        var toronto = CityNamed(w, "Toronto");
        int fightersBefore = w.Fighters.Count;
        var r = FoundOk(w, Spec(w));
        var promo = r.Promotion;
        var scale = ModernFounding.Scales[ModernFounding.DefaultScale];

        // He is the player now.
        Assert.True(w.HasPlayer);
        Assert.Equal(promo.Id, w.PlayerPromotion);
        Assert.True(promo.IsPlayerControlled);
        Assert.Equal(w.CurrentDate.Year, promo.FoundedYear);

        // The scale's bank, prestige and tier; home where he chose; vacant belts in every division.
        Assert.Equal(scale.Bank, promo.Balance);
        Assert.Equal(scale.Prestige, promo.Prestige.Value);
        Assert.Equal(OrgSize.City, promo.TierClearance);
        Assert.Equal(toronto.Id, promo.HomeCity);
        Assert.Equal(toronto.Region, promo.BaseRegion);
        Assert.Equal(scale.Prestige + 10, promo.PopularityByCity[toronto.Id].Value);
        Assert.Equal(scale.Divisions.Count + ModernFounding.WomensDivisions.Count, promo.Divisions.Count);
        Assert.All(promo.Titles, t => Assert.Null(w.Get(t)!.CurrentChampion));
        Assert.Empty(w.RosterOf(promo.Id));
        Assert.Empty(promo.Staff);
        Assert.Empty(promo.MediaDeals);
        Assert.Null(promo.Stream);
        Assert.Single(promo.SponsorDeals);
        Assert.Equal(r.Sponsor, promo.SponsorDeals[0].Partner);

        // The founding class: three a division, 0-0, unsigned, his to discover; read by his scouts.
        Assert.Equal(promo.Divisions.Count * FoundingClass.PerDivision, r.FoundingClass.Count);
        Assert.Equal(fightersBefore + r.FoundingClass.Count, w.Fighters.Count);   // (spare ids are burned; only the class enters)
        foreach (var p in r.FoundingClass)
        {
            var f = w.Get(p.Fighter)!;
            Assert.Null(f.Contract);
            Assert.Equal(0, f.Record.TotalBouts);
            Assert.Equal(promo.Id, f.DiscoveredBy);
            Assert.True(p.FoundingClass);
            Assert.Equal(ScoutingService.PerceivedAbility(w, promo, f), p.ScoutedRead);
        }
        Assert.Contains(r.FoundingClass, p => p.Sex == Sex.Female);

        // The year's objectives (a 1 January founding: the full six) and the first letter.
        Assert.Equal(Objectives.ShowsPerYear, promo.Objectives.Single(o => o.Kind == ObjectiveKind.RunEvents).Target);
        Assert.Contains(promo.Objectives, o => o.Kind == ObjectiveKind.StayProfitable);
        var letter = Assert.Single(w.Mail);
        Assert.Equal(r.Welcome, letter.Body);
        Assert.Contains(w.News, n => n.Headline == $"{promo.Name} opens in Toronto");

        // The market as he reads it, per division.
        Assert.Equal(promo.Divisions.Count, r.Divisions.Count);
        Assert.All(r.Divisions, d => Assert.True(d.Shortlist.Count <= ModernFounding.ShortlistPerDivision));
        Assert.All(r.Divisions.SelectMany(d => d.Shortlist),
            p => Assert.Equal(ScoutingService.PerceivedAbility(w, promo, w.Get(p.Fighter)!), p.ScoutedRead));

        Assert.False(ModernFounding.Choices(w, w.CurrentDate).CanFound);
    }

    [Fact]
    public void DayOne_MatchesWhatTheStartScreenGivesAFounder()
    {
        // The same scale through the start screen's path (WorldBuilder.Options.Founding).
        var scale = ModernFounding.Scales[ModernFounding.DefaultScale];
        var start = new WorldBuilder().Build(new WorldBuilder.Options
        {
            Seed = 21,
            Founding = new WorldBuilder.FoundingSpec
            {
                Name = "Harbour Lights Fighting", Abbreviation = "HLF", Region = Region.NorthAmerica, HomeCityName = "Toronto",
                Prestige = scale.Prestige, StartingBalance = scale.Bank, Divisions = scale.Divisions.ToArray(),
            },
        });
        var dayOne = start.Get(start.PlayerPromotion)!;

        var w = Observer(21);
        var mid = FoundOk(w, Spec(w)).Promotion;

        Assert.Equal(dayOne.Balance, mid.Balance);
        Assert.Equal(dayOne.Prestige.Value, mid.Prestige.Value);
        Assert.Equal(dayOne.TierClearance, mid.TierClearance);
        Assert.Equal(dayOne.BaseRegion, mid.BaseRegion);
        Assert.Equal(start.Get(dayOne.HomeCity!.Value)!.Name, w.Get(mid.HomeCity!.Value)!.Name);
        Assert.Equal(dayOne.Divisions.Select(d => (d.WeightClass, d.Sex)).OrderBy(x => x), mid.Divisions.Select(d => (d.WeightClass, d.Sex)).OrderBy(x => x));
        Assert.Equal(dayOne.SponsorDeals.Count, mid.SponsorDeals.Count);
        Assert.Equal(dayOne.Staff.Count, mid.Staff.Count);
        Assert.Equal(dayOne.MediaDeals.Count, mid.MediaDeals.Count);
        Assert.Equal(dayOne.Objectives.Select(o => (o.Kind, o.Target)), mid.Objectives.Select(o => (o.Kind, o.Target)));
        // The same following city by city (the one seeding path): every city, every value.
        Assert.NotEmpty(dayOne.PopularityByCity);
        Assert.Equal(
            dayOne.PopularityByCity.Select(kv => (start.Get(kv.Key)!.Name, kv.Value.Value)).OrderBy(x => x.Name, StringComparer.Ordinal).ThenBy(x => x.Value),
            mid.PopularityByCity.Select(kv => (w.Get(kv.Key)!.Name, kv.Value.Value)).OrderBy(x => x.Name, StringComparer.Ordinal).ThenBy(x => x.Value));
    }

    // ---- after a stretch ----------------------------------------------------------------

    [Fact]
    public void AfterAStretch_FoundsOnTheDay_AndTheTickTreatsHimAsThePlayer()
    {
        var w = Observer(22);
        var tick = new WorldTick();
        tick.AdvanceWeeks(w, 10);
        var date = w.CurrentDate;
        Assert.False(w.HasPlayer);
        Assert.Empty(w.Mail);

        var preview = ModernFounding.Preview(w, date, Spec(w, scale: 0, city: "Manchester"));
        Assert.True(preview.CanFound, preview.Refusal);
        var r = FoundOk(w, Spec(w, scale: 0, city: "Manchester"));
        var promo = r.Promotion;

        // What the preview promised.
        Assert.Equal(preview.Bank, promo.Balance);
        Assert.Equal(preview.Prestige, promo.Prestige.Value);
        Assert.Equal(preview.FoundingClassSize, r.FoundingClass.Count);
        Assert.Equal(preview.Divisions.Select(d => (d.WeightClass, d.Sex)), r.Divisions.Select(d => (d.WeightClass, d.Sex)));
        Assert.Equal(preview.ShowsThisYear, promo.Objectives.Single(o => o.Kind == ObjectiveKind.RunEvents).Target);
        Assert.Equal(Objectives.ShowsForRestOfYear(date), preview.ShowsThisYear);
        Assert.True(preview.ShowsThisYear < Objectives.ShowsPerYear);   // ten weeks gone
        Assert.All(r.FoundingClass, p => Assert.Equal(0, w.Get(p.Fighter)!.Record.TotalBouts));

        // A month of play: the AI books nothing for him, his inbox is his, he is still the player.
        tick.AdvanceWeeks(w, 5);
        Assert.Equal(promo.Id, w.PlayerPromotion);
        Assert.DoesNotContain(w.Events.Values, e => e.Promotion == promo.Id);
        Assert.True(w.Mail.Count >= 1);
        Assert.False(promo.Defunct);
        Assert.Empty(promo.Staff);   // the AI front office never hires for him
    }

    [Fact]
    public void Objectives_LateInTheYear_StartOnFirstJanuary()
    {
        Assert.Equal(6, Objectives.ShowsForRestOfYear(new DateOnly(2026, 1, 1)));
        Assert.Equal(3, Objectives.ShowsForRestOfYear(new DateOnly(2026, 7, 2)));
        Assert.Equal(1, Objectives.ShowsForRestOfYear(new DateOnly(2026, 12, 20)));
        Assert.True(PlayerFounding.LateInYear(new DateOnly(2026, 11, 1)));
        var preview = ModernFounding.Preview(Observer(23), new DateOnly(2026, 11, 1), new ModernFoundingSpec("Late Night Fights", "LNF", default));
        Assert.Equal(0, preview.ShowsThisYear);
    }

    // ---- determinism and leaving the world alone ------------------------------------------

    [Fact]
    public void SameWorldSameDaySameChoices_SameHouseAndClass()
    {
        var a = Observer(24);
        var b = Observer(24);
        new WorldTick().AdvanceWeeks(a, 3);
        new WorldTick().AdvanceWeeks(b, 3);
        var ra = FoundOk(a, Spec(a));
        var rb = FoundOk(b, Spec(b));
        Assert.Equal(ra.FoundingClass, rb.FoundingClass);
        Assert.Equal(ra.Sponsor, rb.Sponsor);
        AssertSame(a, b, "Two foundings on the same day differ");

        new WorldTick().AdvanceWeeks(a, 3);
        new WorldTick().AdvanceWeeks(b, 3);
        AssertSame(a, b, "Two founded worlds drifted apart");
    }

    [Fact]
    public void ReadingChoicesAndPreviews_ChangesNothing()
    {
        var a = Observer(25);
        var b = Observer(25);
        var tick = new WorldTick();
        for (int week = 0; week < 4; week++)
        {
            ModernFounding.Choices(a, a.CurrentDate);
            ModernFounding.Preview(a, a.CurrentDate, Spec(a));
            ModernFounding.Preview(a, a.CurrentDate, Spec(a, scale: 2, city: "Lagos"));
            ModernFounding.SuggestAbbreviation(a, "Harbour Lights Fighting");
            tick.AdvanceWeek(a);
        }
        new WorldTick().AdvanceWeeks(b, 4);
        AssertSame(b, a, "Reading the founding choices moved the world");
        Assert.False(a.HasPlayer);
        Assert.Empty(a.Mail);
    }

    [Fact]
    public void PreviewReadsArePublic_NotTheTruth()
    {
        var w = Observer(26);
        var p = ModernFounding.Preview(w, w.CurrentDate, Spec(w));
        Assert.True(p.CanFound, p.Refusal);
        var shown = p.Divisions.SelectMany(d => d.Shortlist).ToList();
        Assert.NotEmpty(shown);
        Assert.All(shown, x => Assert.Equal(ScoutingService.PublicRead(w, w.Get(x.Fighter)!), x.ScoutedRead));
        // Each shortlist is the best by that read (id as the last word).
        foreach (var d in p.Divisions)
            Assert.Equal(d.Shortlist.OrderByDescending(x => x.ScoutedRead).ThenBy(x => x.Fighter.Value).Select(x => x.Fighter), d.Shortlist.Select(x => x.Fighter));
    }

    // ---- the save ----------------------------------------------------------------------

    [Fact]
    public void FoundedHouse_RoundTrips_AndKeepsBehaving()
    {
        var never = Observer(27);
        new WorldTick().AdvanceWeeks(never, 2);
        var r = FoundOk(never, Spec(never));

        var loaded = RoundTrip(never);
        AssertSame(never, loaded, "Founded world changed across the save");
        var lp = loaded.Get(loaded.PlayerPromotion)!;
        Assert.Equal(r.Promotion.Id, lp.Id);
        Assert.True(lp.IsPlayerControlled);
        Assert.All(r.FoundingClass, k => Assert.Equal(lp.Id, loaded.Get(k.Fighter)!.DiscoveredBy));
        Assert.False(ModernFounding.Choices(loaded, loaded.CurrentDate).CanFound);

        new WorldTick().AdvanceWeeks(never, 4);
        new WorldTick().AdvanceWeeks(loaded, 4);
        AssertSame(never, loaded, "Loaded founded world drifted from the never-saved one");
    }

    // ---- refusals ----------------------------------------------------------------------

    [Fact]
    public void Refusals_SayWhy_AndChangeNothing()
    {
        var w = Observer(28);
        int promos = w.Promotions.Count, fighters = w.Fighters.Count, news = w.News.Count;
        var afc = w.Promotions.Values.Single(p => p.Abbreviation == "AFC");
        var city = CityNamed(w, "Toronto").Id;

        string Refuse(ModernFoundingSpec s)
        {
            Assert.Null(ModernFounding.Found(w, w.CurrentDate, s, out var why));
            Assert.False(string.IsNullOrWhiteSpace(why));
            Assert.Equal(why, ModernFounding.Preview(w, w.CurrentDate, s).Refusal);
            return why!;
        }

        Assert.Contains("already", Refuse(new ModernFoundingSpec(afc.Name, "ZZZ", city)));
        Assert.Contains("already", Refuse(new ModernFoundingSpec("Brand New Fights", "afc", city)));
        Refuse(new ModernFoundingSpec("", "BNF", city));
        Refuse(new ModernFoundingSpec("Brand New Fights", "B", city));
        Refuse(new ModernFoundingSpec("Brand New Fights", "B-F", city));
        Assert.Contains("city", Refuse(new ModernFoundingSpec("Brand New Fights", "BNF", default)));
        Assert.Contains("how big", Refuse(new ModernFoundingSpec("Brand New Fights", "BNF", city, Scale: 7)));
        Assert.Contains("at least one", Refuse(new ModernFoundingSpec("Brand New Fights", "BNF", city, Divisions: Array.Empty<WeightClass>())));
        Assert.Contains("not a weight class", Refuse(new ModernFoundingSpec("Brand New Fights", "BNF", city, Divisions: new[] { (WeightClass)99 })));

        Assert.Equal(promos, w.Promotions.Count);
        Assert.Equal(fighters, w.Fighters.Count);
        Assert.Equal(news, w.News.Count);
        Assert.False(w.HasPlayer);
        Assert.Empty(w.Mail);

        // A custom set of divisions, no women's.
        var r = FoundOk(w, new ModernFoundingSpec("Brand New Fights", "BNF", city,
            Divisions: new[] { WeightClass.Heavyweight, WeightClass.LightHeavyweight }, WomensDivisions: false));
        Assert.Equal(new[] { WeightClass.LightHeavyweight, WeightClass.Heavyweight }, r.Promotion.Divisions.Select(d => d.WeightClass).OrderBy(x => x));
        Assert.All(r.Promotion.Divisions, d => Assert.Equal(Sex.Male, d.Sex));

        // Once he has a house, he cannot found another.
        Assert.Contains("already run", Refuse(Spec(w, "Second House Fights", "SHF")));
    }

    [Fact]
    public void Refuses_AWorldThatAlreadyHasAPlayer_AndOrigins()
    {
        var taken = new WorldBuilder().Build(new WorldBuilder.Options { Seed = 2, GenerateHistory = false });
        Assert.True(taken.HasPlayer);
        var spec = new ModernFoundingSpec("Brand New Fights", "BNF", taken.Cities.Values.OrderBy(c => c.Id.Value).First().Id);
        Assert.Null(ModernFounding.Found(taken, taken.CurrentDate, spec, out var why));
        Assert.Contains("already run", why);
        Assert.False(ModernFounding.Choices(taken, taken.CurrentDate).CanFound);

        var origins = new WorldBuilder().Build(WorldBuilder.Options.OriginsObserver(3));
        var ospec = new ModernFoundingSpec("Brand New Fights", "BNF", origins.Cities.Values.OrderBy(c => c.Id.Value).First().Id);
        Assert.Null(ModernFounding.Found(origins, origins.CurrentDate, ospec, out var owhy));
        Assert.Contains("Origins", owhy);
        Assert.False(origins.HasPlayer);
    }

    // ---- only today ----------------------------------------------------------------------

    [Fact]
    public void Refuses_AnyDateButToday_InChoicesPreviewAndFound_AndChangesNothing()
    {
        var w = Observer(29);
        var twin = Observer(29);
        new WorldTick().AdvanceWeeks(w, 3);
        new WorldTick().AdvanceWeeks(twin, 3);
        var spec = Spec(w);
        Assert.True(ModernFounding.Preview(w, w.CurrentDate, spec).CanFound);   // the spec itself is good today

        foreach (var date in new[] { w.CurrentDate.AddDays(-14), w.CurrentDate.AddDays(-1), w.CurrentDate.AddDays(1), w.CurrentDate.AddDays(400) })
        {
            Assert.Null(ModernFounding.Found(w, date, spec, out var why));
            Assert.Contains("only be founded today", why);
            Assert.Equal(why, ModernFounding.Preview(w, date, spec).Refusal);
            Assert.Equal(why, ModernFounding.Choices(w, date).Refusal);
        }
        Assert.False(w.HasPlayer);
        Assert.Empty(w.Mail);
        AssertSame(twin, w, "A refused off-day founding moved the world");

        // The same spec on the day itself goes through.
        FoundOk(w, spec);
        Assert.True(w.HasPlayer);
    }

    [Fact]
    public void Origins_RefusesAnyDateButToday_AndChangesNothing()
    {
        var w = new WorldBuilder().Build(WorldBuilder.Options.OriginsObserver(4));
        var twin = new WorldBuilder().Build(WorldBuilder.Options.OriginsObserver(4));
        var open = PlayerFounding.Choices(w, w.CurrentDate).Cities.First(c => c.Open);
        var spec = new PlayerFoundingSpec("Harbour Lights Fighting", "HLF", open.Id);
        foreach (var date in new[] { w.CurrentDate.AddDays(-7), w.CurrentDate.AddDays(7) })
        {
            Assert.Null(PlayerFounding.Found(w, date, spec, out var why));
            Assert.Contains("only be founded today", why);
            Assert.Equal(why, PlayerFounding.Choices(w, date).Refusal);
        }
        Assert.True(PlayerFounding.Choices(w, w.CurrentDate).CanFound);
        AssertSame(twin, w, "A refused off-day Origins founding moved the world");
        Assert.NotNull(PlayerFounding.Found(w, w.CurrentDate, spec, out var ok));
        Assert.Null(ok);
    }

    // ---- the choice lists are the caller's to read, never to write -------------------------

    [Fact]
    public void ChoiceLists_AreCopies_ThatNoCastCanWriteThrough()
    {
        var w = Observer(30);
        var niches = WorldEvents.StartupNiches.Select(n => n.Classes.ToArray()).ToList();
        var defaults = WorldBuilder.FoundingSpec.DefaultDivisions.ToArray();
        var womens = WorldBuilder.FounderWomensClasses.ToArray();
        var before = ModernFounding.Preview(w, w.CurrentDate, Spec(w));
        var choices = ModernFounding.Choices(w, w.CurrentDate);

        var lists = new List<IReadOnlyList<WeightClass>> { ModernFounding.WomensDivisions, choices.WomensDivisions };
        lists.AddRange(ModernFounding.Scales.Select(s => s.Divisions));
        lists.AddRange(ModernFounding.Lanes.Select(l => l.Divisions));
        lists.AddRange(choices.Scales.Select(s => s.Divisions));
        lists.AddRange(choices.Lanes.Select(l => l.Divisions));
        foreach (var list in lists)
        {
            Assert.IsNotType<WeightClass[]>(list);
            var asList = Assert.IsAssignableFrom<IList<WeightClass>>(list);
            Assert.True(asList.IsReadOnly);
            Assert.Throws<NotSupportedException>(() => asList[0] = WeightClass.Heavyweight);
            Assert.Throws<NotSupportedException>(() => asList.Add(WeightClass.Heavyweight));
        }
        foreach (var outer in new object[] { ModernFounding.Scales, ModernFounding.Lanes })
        {
            Assert.False(outer is Array);
            Assert.True(((System.Collections.IList)outer).IsReadOnly);
        }

        // None of them is the AI's own array.
        Assert.DoesNotContain(lists, l => ReferenceEquals(l, WorldBuilder.FoundingSpec.DefaultDivisions) || ReferenceEquals(l, WorldBuilder.FounderWomensClasses)
            || WorldEvents.StartupNiches.Any(n => ReferenceEquals(l, n.Classes)));

        // After every write was refused: the AI's lanes and day-one sets, and a later preview, are as they were.
        Assert.Equal(niches, WorldEvents.StartupNiches.Select(n => n.Classes.ToArray()).ToList());
        Assert.Equal(defaults, WorldBuilder.FoundingSpec.DefaultDivisions);
        Assert.Equal(womens, WorldBuilder.FounderWomensClasses);
        Assert.Equal(niches, ModernFounding.Lanes.Select(l => l.Divisions.ToArray()).ToList());
        var after = ModernFounding.Preview(w, w.CurrentDate, Spec(w));
        Assert.Equal(before.Divisions.Select(d => (d.WeightClass, d.Sex)), after.Divisions.Select(d => (d.WeightClass, d.Sex)));
    }
}
