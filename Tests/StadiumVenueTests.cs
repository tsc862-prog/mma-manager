using MmaManager.Core.Model;
using MmaManager.Core.Sim.Booking;
using MmaManager.Core.Sim.Geography;
using MmaManager.Core.Sim.Living;
using MmaManager.Core.Sim.Org;

namespace MmaManager.Tests;

/// <summary>
/// The stadium-scale rooms appended after the arenas: where they stand, what they cost, who may book them. A stadium is
/// an OCCASION's room (a card at pay-per-view tier or above: for an AI house its flagship and its superfights), and it
/// costs like one (a build-out folded into the hire, a dearer seat and a dearer head), so a well-sold stadium nets
/// moderately more than the sold-out arena and a half-full one nets less.
/// </summary>
public class StadiumVenueTests
{
    private static World Build(int seed) => new WorldBuilder().Build(new WorldBuilder.Options { Seed = (ulong)seed });

    [Fact]
    public void Stadiums_AreAppendedAfterEveryHall_WithLoreAndDistinctNames()
    {
        var w = Build(5);
        var halls = w.Venues.Values.Where(v => v.Capacity < Venues.StadiumFloor).Max(v => v.Id.Value);
        var stadiums = w.Venues.Values.Where(v => v.Capacity >= Venues.StadiumFloor).OrderBy(v => v.Id.Value).ToList();
        Assert.Equal(Venues.Stadiums.Count, stadiums.Count);
        Assert.All(stadiums, s => Assert.True(s.Id.Value > halls));
        Assert.Equal(Venues.Stadiums.Select(s => s.Name), stadiums.Select(s => s.Name));
        Assert.Equal(stadiums.Count, stadiums.Select(s => s.Name).Distinct().Count());
        Assert.Equal(w.Venues.Count, w.Venues.Values.Select(v => v.Name).Distinct().Count());
        Assert.All(Venues.Stadiums, s => Assert.False(string.IsNullOrWhiteSpace(Venues.LoreOf(s.Name))));
        Assert.All(Venues.Stadiums, s => Assert.InRange(s.Capacity, 25_000, 70_000));
        Assert.True(Venues.Stadiums.Select(s => w.Cities.Values.First(c => c.Name == s.City).Region).Distinct().Count() >= 6);
    }

    [Fact]
    public void Stadiums_SeatMoreThanAnyArena_AndTheirRentIsHashedNotDrawn()
    {
        var a = Build(5);
        var b = Build(9);
        var arena = a.Venues.Values.Where(v => v.Capacity < Venues.StadiumFloor).Max(v => v.Capacity);
        Assert.All(a.Venues.Values.Where(v => v.Capacity >= Venues.StadiumFloor), s => Assert.True(s.Capacity > arena));
        foreach (var s in Venues.Stadiums)   // the same rent in every world: no RNG behind it
            Assert.Equal(a.Venues.Values.First(v => v.Name == s.Name).Rent, b.Venues.Values.First(v => v.Name == s.Name).Rent);
    }

    [Fact]
    public void ATradition_KeepsTheTownsArena_NotTheStadium()
    {
        var w = Build(5);
        foreach (var s in Venues.Stadiums)
        {
            var city = w.Cities.Values.First(c => c.Name == s.City);
            var big = WorldMap.BiggestVenueIn(w, city.Id)!;
            Assert.True(big.Capacity < Venues.StadiumFloor, $"{s.City}: {big.Name}");
        }
    }

    [Fact]
    public void ARegionalOrCityCard_NeverFitsAStadium_EvenWithACrowdThatWouldFillIt()
    {
        var w = Build(5);
        var promo = w.Promotions.Values.Where(p => OrgSizing.SizeOf(p) <= OrgSize.Regional && p.Id != w.PlayerPromotion)
            .OrderBy(p => p.Id.Value).First();
        int bites = 0;
        foreach (var s in Venues.Stadiums)
        {
            var city = w.Cities.Values.First(c => c.Name == s.City);
            var rooms = w.Venues.Values.Where(v => v.City == city.Id).OrderBy(v => v.Id.Value).ToList();
            var stadium = rooms.Single(Financials.IsStadium);
            // A small house's night is a Fight Night (its biggest tier): even a crowd that sells the stadium out
            // leaves it in a hall.
            Assert.Equal(EventTier.FightNight, OrgPerks.MaxEventTier(promo));
            var ev = new Event { Id = new EventId(9_000), Name = "T", Promotion = promo.Id, Date = w.CurrentDate.AddDays(30), Tier = EventTier.FightNight };
            Assert.False(Financials.IsStadium(RoomFit.Choose(w, ev, rooms, stadium.Capacity)));
            // ...which is the gate at work: where the stadium out-nets every hall on that crowd at pay-per-view prices
            // (the bigger stadiums, even at a small house's ticket), the same crowd on a pay-per-view night takes it.
            var occasion = new Event { Id = new EventId(9_001), Name = "T", Promotion = promo.Id, Date = w.CurrentDate.AddDays(30), Tier = EventTier.Ppv };
            if (rooms.Where(v => v != stadium).All(v => Financials.DoorNet(w, occasion, v, stadium.Capacity) < Financials.DoorNet(w, occasion, stadium, stadium.Capacity)))
            {
                Assert.Same(stadium, RoomFit.Choose(w, occasion, rooms, stadium.Capacity));
                bites++;
            }
        }
        Assert.True(bites >= 3, $"the gate was tested against a stadium that would win in only {bites} towns");
    }

    private static Promotion House(World w, string abbr) => w.Promotions.Values.Single(p => p.Abbreviation == abbr);

    private static Venue StadiumIn(World w, string city) =>
        w.Venues.Values.Single(v => Financials.IsStadium(v) && w.Get(v.City)!.Name == city);

    private static Venue HallIn(World w, CityId city) => WorldMap.BiggestVenueIn(w, city)!;

    private static Event Night(World w, Promotion p, Venue room, EventTier tier) => new()
    {
        Id = w.NewEventId(), Promotion = p.Id, Name = "Test Night", Date = w.CurrentDate.AddDays(30), Region = p.BaseRegion,
        VenueId = room.Id, Venue = room.Name, Tier = tier,
    };

    [Fact]
    public void AStadium_IsHiredLikeOne_BuildOutAndADearerSeat()
    {
        var w = Build(5);
        foreach (var s in w.Venues.Values.Where(Financials.IsStadium))
        {
            decimal perSeat = (s.Rent.Amount - Financials.StadiumBuildOut) / s.Capacity;
            Assert.InRange(perSeat, Financials.StadiumHirePerSeat - 2, Financials.StadiumHirePerSeat + 2);
        }
        // Well above any hall a seat, build-out aside.
        decimal hallMax = w.Venues.Values.Where(v => !Financials.IsStadium(v)).Max(v => v.Rent.Amount / v.Capacity);
        Assert.True(Financials.StadiumHirePerSeat - 2 > hallMax);
    }

    [Fact]
    public void AnOrdinaryFightNight_NeverFitsAStadium_EvenWhenItWouldFillIt()
    {
        var w = Build(5);
        var afc = House(w, "AFC");
        var bowl = StadiumIn(w, "Las Vegas");
        var rooms = w.Venues.Values.Where(v => v.City == bowl.City).OrderBy(v => v.Id.Value).ToList();
        var hall = HallIn(w, bowl.City);

        var fightNight = Night(w, afc, hall, EventTier.FightNight);
        Assert.Same(hall, RoomFit.Choose(w, fightNight, rooms, bowl.Capacity));   // the bowl would sell out: still the arena
        Assert.False(RoomFit.IsOccasion(fightNight));

        // The same crowd on a pay-per-view night: the bowl, because it nets more.
        var ppv = Night(w, afc, hall, EventTier.Ppv);
        Assert.True(RoomFit.IsOccasion(ppv));
        Assert.Same(bowl, RoomFit.Choose(w, ppv, rooms, bowl.Capacity));
    }

    [Fact]
    public void AWellSoldStadium_NetsModeratelyMore_AndAThinCrowdIsARealLoss()
    {
        var w = Build(5);
        var afc = House(w, "AFC");
        foreach (var s in Venues.Stadiums)
            foreach (var tier in new[] { EventTier.Ppv, EventTier.SuperCard })
            {
                var stadium = StadiumIn(w, s.City);
                var hall = HallIn(w, stadium.City);
                var ev = Night(w, afc, hall, tier);
                decimal arena = Financials.DoorNet(w, ev, hall, hall.Capacity);   // the arena sold out
                // The arena's own sell-out crowd in the stadium (every one of them would have had a seat next door):
                // the build-out and the dearer hire and heads are a loss of hundreds of thousands.
                decimal same = Financials.DoorNet(w, ev, stadium, hall.Capacity);
                Assert.True(arena - same > Financials.StadiumBuildOut, $"{s.City} {tier}: {same:N0} vs arena {arena:N0}");
                // Half full: the stadium's fixed costs eat the extra seats when it is not far bigger than the arena.
                if (stadium.Capacity / 2 <= hall.Capacity)
                    Assert.True(Financials.DoorNet(w, ev, stadium, stadium.Capacity / 2) < arena, $"{s.City} {tier}: half full");
                // Sold out it nets more than the arena, but a crowd half again the arena's nets well under double it.
                Assert.True(Financials.DoorNet(w, ev, stadium, stadium.Capacity) > arena, $"{s.City} {tier}: sold out");
                Assert.True(Financials.DoorNet(w, ev, stadium, hall.Capacity * 3 / 2) < 1.5m * arena, $"{s.City} {tier}: half again");
            }
    }

    [Fact]
    public void TheCardDesksQuote_ForAStadium_IsTheSettledBill()
    {
        // The default build hands the player the AFC (Las Vegas). He books his own pay-per-view in the Mojave Bowl.
        var w = Build(5);
        var booking = new PlayerBooking();
        var mine = w.Get(w.PlayerPromotion)!;
        var bowl = StadiumIn(w, "Las Vegas");
        var ev = booking.CreateEvent(w, w.CurrentDate.AddDays(45), tier: EventTier.Ppv, city: bowl.City);
        foreach (var pair in ReadyPairs(w, mine, ev, 3))
            Assert.True(booking.AddBout(w, ev, pair.Red, pair.Blue, 3, false, out var err), err);
        Assert.True(booking.SetVenue(w, ev, bowl.Id, out var why), why);

        var quote = booking.Project(w, ev);
        const decimal ppvProduction = 1.4m;
        // The quoted hire is the stadium's stored hire, build-out included; production is 20 a head (a hall's 12 plus
        // the stadium's 8), before the pay-per-view multiplier.
        Assert.Equal(bowl.Rent, quote.Rent);
        Assert.True(quote.Rent.Amount > Financials.StadiumBuildOut);
        Assert.Equal((10_000m + quote.Attendance * 20m) * ppvProduction, quote.Production.Amount);

        new WorldTick().RunEventLive(w, ev, playByPlay: false);
        var bill = ev.Financials!;
        Assert.Equal(bowl.Id, ev.VenueId);   // the player's room is his: nothing moved it
        // The bill: the same hire and the same 20 a head on the crowd that came.
        Assert.Equal(quote.Rent.Amount, bill.ProductionCost.Amount - (10_000m + bill.Attendance * 20m) * ppvProduction);
    }

    private static List<(FighterId Red, FighterId Blue)> ReadyPairs(World w, Promotion p, Event ev, int n)
    {
        var pairs = new List<(FighterId, FighterId)>();
        var used = new HashSet<FighterId>();
        foreach (var d in p.Divisions.OrderBy(d => d.Sex).ThenBy(d => d.WeightClass))
        {
            var men = w.RosterOf(p.Id).Where(f => d.Matches(f) && f.IsMatchReady(ev.Date) && !used.Contains(f.Id))
                .OrderBy(f => f.Id.Value).Take(2).ToList();
            if (men.Count < 2) continue;
            pairs.Add((men[0].Id, men[1].Id));
            used.Add(men[0].Id); used.Add(men[1].Id);
            if (pairs.Count == n) break;
        }
        return pairs;
    }

    [Fact]
    public void TheDefaultRoomPickers_NeverChooseAStadium()
    {
        // In the real atlas these pickers cannot reach a stadium anyway: PickVenueIn's estimate tops out near 14,000
        // (190 + 38 a prestige point + 900 + 78 a point of city fame + 14 of regional), and PickVenue aims at
        // 220 seats a prestige point (22,000 at most), both nearer some hall than the smallest stadium. So the test
        // builds the town where one would: the AFC at full fame in a Las Vegas whose arena and forum are gone, with
        // only the club hall (about 1,200 seats) beside a 25,000-seat stadium. Without the filters both pickers
        // would choose the stadium.
        var w = Build(5);
        var afc = House(w, "AFC");
        var vegas = afc.HomeCity!.Value;
        afc.Prestige = 100;
        foreach (var c in w.Cities.Values.Where(c => c.Region == afc.BaseRegion)) afc.PopularityByCity[c.Id] = 100;
        foreach (var v in w.Venues.Values.Where(v => w.Get(v.City)!.Region == afc.BaseRegion && v.Capacity > 1_500 && !Financials.IsStadium(v)).ToList())
            w.Venues.Remove(v.Id);
        var bowl = w.Venues.Values.Single(v => v.City == vegas && Financials.IsStadium(v));
        bowl.Capacity = Venues.StadiumFloor;
        int expected = 190 + 100 * 38 + 900 + Reputation.OrgInCity(afc, vegas) * 78 + Reputation.OrgInRegion(w, afc, afc.BaseRegion) * 14;
        var hall = w.Venues.Values.Where(v => v.City == vegas && !Financials.IsStadium(v)).OrderByDescending(v => v.Capacity).First();
        Assert.True(Math.Abs(bowl.Capacity - expected) < Math.Abs(hall.Capacity - expected));   // the bowl is the nearer fit
        Assert.True(w.Venues.Values.Where(v => w.Get(v.City)!.Region == afc.BaseRegion)
            .All(v => Financials.IsStadium(v) || Math.Abs(v.Capacity - 100 * 220) > Math.Abs(bowl.Capacity - 100 * 220)));

        Assert.False(Financials.IsStadium(WorldMap.PickVenueIn(w, afc, vegas)));
        Assert.False(Financials.IsStadium(WorldMap.PickVenue(w, afc)));
    }

    [Fact]
    public void ThePlayersNewCard_NeverOpensInAStadium_EvenWhenOneWouldNetMore_AndTheDeskSaysSo()
    {
        // The player runs the AFC in Las Vegas. His arena is shrunk to 8,000 seats so that a super-card headlined by
        // the most famous men in the sport would fit the 32,000-seat bowl by the AI's rule (the test bites).
        var w = Build(5);
        var booking = new PlayerBooking();
        var mine = w.Get(w.PlayerPromotion)!;
        var vegas = mine.HomeCity!.Value;
        var bowl = w.Venues.Values.Single(v => v.City == vegas && Financials.IsStadium(v));
        HallIn(w, vegas).Capacity = 8_000;
        foreach (var f in w.RosterOf(mine.Id)) f.Intangibles.Popularity = 100;

        var ev = booking.CreateEvent(w, w.CurrentDate.AddDays(45), tier: EventTier.SuperCard, city: vegas);
        Assert.False(Financials.IsStadium(w.Get(ev.VenueId!.Value)));   // the new card's room: never the bowl
        foreach (var pair in ReadyPairs(w, mine, ev, 3))
            Assert.True(booking.AddBout(w, ev, pair.Red, pair.Blue, 3, false, out var err), err);
        int demand = Financials.Demand(w, ev);
        Assert.True(demand >= RoomFit.MinFill * bowl.Capacity, $"demand {demand}");
        Assert.Same(bowl, RoomFit.Pick(w, ev, vegas));   // the AI's rule would take the bowl for this card
        Assert.False(Financials.IsStadium(PlayerBooking.FittedRoom(w, mine, ev, vegas)));
        Assert.DoesNotContain(booking.VenueOptions(w, ev), o => o.SimPick && o.Venue == bowl.Id);

        // The desk says the bowl would net more, in its own words; he may book it himself.
        Assert.Contains(booking.Project(w, ev).Risks, r => r.Kind == BookingRiskKind.RoomTooSmall && r.Text.StartsWith(bowl.Name));
        Assert.True(booking.SetVenue(w, ev, bowl.Id, out var why), why);
        Assert.Equal(bowl.Id, ev.VenueId);
    }

    [Fact]
    public void AFlagship_MovesUpToItsTownsStadium_OnlyWhenItsCrowdFillsIt()
    {
        var w = Build(5);
        w.PlayerPromotion = default;   // an all-AI world, as longsim runs it
        var afc = House(w, "AFC");
        var home = afc.HomeCity!.Value;
        var bowl = w.Venues.Values.Single(v => v.City == home && Financials.IsStadium(v));
        var hall = HallIn(w, home);
        var pair = w.RosterOf(afc.Id).Where(f => f.Status == FighterStatus.Active)
            .GroupBy(f => (f.WeightClass, f.Sex)).Where(g => g.Count() >= 2).OrderBy(g => g.Key.WeightClass).ThenBy(g => g.Key.Sex).First()
            .OrderBy(f => f.Id.Value).Take(2).ToList();
        var ev = new EventService().CreateEvent(w, afc.Id, $"{SignatureEvents.NameOf(afc)} {w.CurrentDate.Year}", w.CurrentDate.AddDays(30),
            new[] { new Matchup(pair[0].Id, pair[1].Id, pair[0].WeightClass, 5, false, null) }, home, biggestRoom: true,
            tier: OrgPerks.MaxEventTier(afc));
        Assert.True(SignatureEvents.IsSignature(w, ev));
        Assert.Equal(hall.Id, ev.VenueId);   // the tradition's address: the town's biggest hall

        // Nobody has heard of the headliners: the bowl would be more than half empty, so the hall it stays.
        foreach (var f in pair) f.Intangibles.Popularity = 0;
        if (Financials.Demand(w, ev) < RoomFit.MinFill * bowl.Capacity)
        {
            Assert.Null(RoomFit.RaiseTradition(w, afc, ev));
            Assert.Equal(hall.Id, ev.VenueId);
        }

        // Two of the most famous men in the sport after a press tour that sold the town: the bowl fills, nets more,
        // and the flagship moves up.
        foreach (var f in pair) f.Intangibles.Popularity = 100;
        ev.HypeBonus = 1.0;
        Assert.True(Financials.Demand(w, ev) >= bowl.Capacity * 3 / 4);
        Assert.Same(hall, RoomFit.RaiseTradition(w, afc, ev));
        Assert.Equal(bowl.Id, ev.VenueId);

        // ...and back down to the hall if the crowd goes away before the night.
        foreach (var f in pair) f.Intangibles.Popularity = 0;
        ev.HypeBonus = 0;
        if (Financials.Demand(w, ev) < RoomFit.MinFill * bowl.Capacity)
        {
            Assert.Same(bowl, RoomFit.RaiseTradition(w, afc, ev));
            Assert.Equal(hall.Id, ev.VenueId);
        }
    }

    [Fact]
    public void AHalfEmptyRoom_IsFlaggedTooBig_HallOrStadium_AndOnlyTheStadiumNamesTheBuildOut()
    {
        // The player's AFC card with nobodies on top, moved to rooms its crowd cannot fill to half: an ordinary arena
        // (the warning every room had before stadiums) and a stadium (whose warning names the build-out).
        var w = Build(5);
        var booking = new PlayerBooking();
        var mine = w.Get(w.PlayerPromotion)!;
        foreach (var f in w.RosterOf(mine.Id)) f.Intangibles.Popularity = 0;
        var ev = booking.CreateEvent(w, w.CurrentDate.AddDays(45));
        foreach (var pair in ReadyPairs(w, mine, ev, 3))
            Assert.True(booking.AddBout(w, ev, pair.Red, pair.Blue, 3, false, out var err), err);

        Venue HalfEmpty(bool stadium) => w.Venues.Values
            .Where(v => Financials.IsStadium(v) == stadium && OrgReach.CanBookIn(w, mine, v.City)
                        && (stadium || v.Id == HallIn(w, v.City).Id)
                        && Financials.DemandAt(w, ev, v) < v.Capacity / 2)
            .OrderBy(v => v.Id.Value).First();

        var arena = HalfEmpty(stadium: false);
        Assert.True(booking.SetVenue(w, ev, arena.Id, out var why), why);
        var risks = booking.Project(w, ev).Risks;
        var tooBig = Assert.Single(risks, r => r.Kind == BookingRiskKind.RoomTooBig);
        Assert.StartsWith(arena.Name, tooBig.Text);
        Assert.Contains("the rent is", tooBig.Text);
        Assert.DoesNotContain(risks, r => r.Kind == BookingRiskKind.RoomTooSmall);   // no stadium note beside it

        var bowl = HalfEmpty(stadium: true);
        Assert.True(booking.SetVenue(w, ev, bowl.Id, out why), why);
        tooBig = Assert.Single(booking.Project(w, ev).Risks, r => r.Kind == BookingRiskKind.RoomTooBig);
        Assert.StartsWith(bowl.Name, tooBig.Text);
        Assert.Contains("hire, build-out included,", tooBig.Text);
    }

    [Fact]
    public void AnAiFlagship_IsAnnouncedInItsTownsStadium_AndMovesOnTheNightWithTheNews()
    {
        // An all-AI world ticked to the AFC's July flagship, announced two months out, with the house's men at full
        // fame: the crowd fills the Mojave Bowl and it nets more than the arena, so the night is announced there
        // (ForwardCalendar's announcement calls RoomFit.RaiseTradition).
        var w = Build(5);
        w.PlayerPromotion = default;
        foreach (var p in w.Promotions.Values) p.IsPlayerControlled = false;
        var afc = House(w, "AFC");
        var vegas = afc.HomeCity!.Value;
        var bowl = w.Venues.Values.Single(v => v.City == vegas && Financials.IsStadium(v));
        var hall = HallIn(w, vegas);
        var tick = new WorldTick();
        Event? flagship = null;
        for (int week = 0; week < 40 && flagship is null; week++)
        {
            foreach (var f in w.RosterOf(afc.Id)) f.Intangibles.Popularity = 100;
            tick.AdvanceWeek(w);
            flagship = w.Events.Values.FirstOrDefault(e => e.Promotion == afc.Id && e.Status == EventStatus.Scheduled && SignatureEvents.IsSignature(w, e));
        }
        Assert.NotNull(flagship);
        Assert.Equal(bowl.Id, flagship!.VenueId);

        // The crowd goes away before the night (nobody has heard of the men; a lever on the hype shrinks it to about
        // the arena's size): on the night it goes back to the town's arena, and the news says so.
        foreach (var f in w.RosterOf(afc.Id)) f.Intangibles.Popularity = 0;
        flagship.HypeBonus = -1;
        Assert.True(Financials.DoorNet(w, flagship, hall, Financials.Demand(w, flagship)) > Financials.DoorNet(w, flagship, bowl, Financials.Demand(w, flagship)));
        ForwardCalendar.FitRoomOnTheNight(w, flagship);
        Assert.Equal(hall.Id, flagship.VenueId);
        Assert.Contains(w.News, n => n.AboutEvent == flagship.Id && n.Headline == $"{flagship.Name} moves to {hall.Name}");

        // ...and back up to the bowl if the crowd returns, with its own headline.
        foreach (var f in w.RosterOf(afc.Id)) f.Intangibles.Popularity = 100;
        flagship.HypeBonus = 0;
        ForwardCalendar.FitRoomOnTheNight(w, flagship);
        Assert.Equal(bowl.Id, flagship.VenueId);
        Assert.Contains(w.News, n => n.AboutEvent == flagship.Id && n.Headline == $"{flagship.Name} moves to {bowl.Name}");
    }

    [Fact]
    public void ThePlayersFlagship_IsNeverMovedForHim()
    {
        var w = Build(5);
        var mine = w.Get(w.PlayerPromotion)!;
        var city = w.Cities.Values.First(c => c.Name == "Las Vegas").Id;
        var hall = HallIn(w, city);
        var ev = Night(w, mine, hall, EventTier.SuperCard);
        Assert.Null(RoomFit.RaiseTradition(w, mine, ev));
        Assert.Equal(hall.Id, ev.VenueId);
    }
}
