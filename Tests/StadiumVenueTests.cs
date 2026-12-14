using MmaManager.Core.Model;
using MmaManager.Core.Sim.Booking;
using MmaManager.Core.Sim.Geography;
using MmaManager.Core.Sim.Org;

namespace MmaManager.Tests;

/// <summary>The stadium-scale rooms appended after the arenas: where they stand, what they cost, who may book them.</summary>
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
}
