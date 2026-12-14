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
    public void ARegionalOrCityCard_NeverFitsAStadium()
    {
        var w = Build(5);
        foreach (var s in Venues.Stadiums)
        {
            var city = w.Cities.Values.First(c => c.Name == s.City);
            var rooms = w.Venues.Values.Where(v => v.City == city.Id).ToList();
            var promo = w.Promotions.Values.First(p => OrgSizing.SizeOf(p) <= OrgSize.Regional && p.Id != w.PlayerPromotion);
            var ev = new Event { Id = new EventId(9_000), Name = "T", Promotion = promo.Id, Date = w.CurrentDate.AddDays(30), Tier = EventTier.FightNight };
            // whatever a small house's crowd is, the rule books the stadium only when it fills half
            Assert.NotEqual(s.Name, RoomFit.Choose(w, ev, rooms, 12_000)!.Name);
            Assert.NotEqual(s.Name, RoomFit.Choose(w, ev, rooms, 3_000)!.Name);
        }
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
    public void AStadiumNight_CostsMoreAHead_AndTheQuoteIsTheBill()
    {
        var w = Build(5);
        var afc = House(w, "AFC");
        var bowl = StadiumIn(w, "Las Vegas");
        var hall = HallIn(w, bowl.City);
        var inBowl = Night(w, afc, bowl, EventTier.Ppv);
        var inHall = Night(w, afc, hall, EventTier.Ppv);
        var bowlFin = Financials.Compute(w, inBowl);
        var hallFin = Financials.Compute(w, inHall);
        // Production less the hire, a head: a stadium crowd costs more to stage than an arena's.
        decimal bowlHead = (bowlFin.ProductionCost - bowl.Rent).Amount / Math.Max(1, bowlFin.Attendance);
        decimal hallHead = (hallFin.ProductionCost - hall.Rent).Amount / Math.Max(1, hallFin.Attendance);
        Assert.True(bowlHead > hallHead);
        // What the box office charges is what the door net quotes: the same production and hire.
        int demand = Financials.Demand(w, inBowl);
        Assert.Equal(bowlFin.GateRevenue.Amount - bowlFin.ProductionCost.Amount, Financials.DoorNet(w, inBowl, bowl, demand));
    }

    [Fact]
    public void TheDefaultRoomPickers_NeverChooseAStadium()
    {
        var w = Build(5);
        foreach (var p in w.Promotions.Values.Where(p => !p.Defunct))
        {
            Assert.False(Financials.IsStadium(WorldMap.PickVenue(w, p)));
            foreach (var s in Venues.Stadiums)
                Assert.False(Financials.IsStadium(WorldMap.PickVenueIn(w, p, w.Cities.Values.First(c => c.Name == s.City).Id)));
        }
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
