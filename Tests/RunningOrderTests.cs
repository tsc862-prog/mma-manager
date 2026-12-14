using MmaManager.Core.Model;
using MmaManager.Core.Sim.Booking;
using MmaManager.Core.Sim.Living;


namespace MmaManager.Tests;

/// <summary>
/// An AI house's running order (Booking.RunningOrder): below the main event, a belt first, then the bouts the public
/// knows best, so the broadcast window carries the house's draws. Only positions move; the player's cards are his.
/// </summary>
public class RunningOrderTests
{
    private static int _ids = 950_000;

    private static (World W, Promotion P, List<Fighter> F) Setup()
    {
        var w = new WorldBuilder().Build(new WorldBuilder.Options { Seed = 4 });
        w.PlayerPromotion = default;
        var p = w.Promotions.Values.First(x => x.Abbreviation == "AFC");
        var f = w.Fighters.Values.Where(x => x.Status == FighterStatus.Active && !x.LocalTalent)
            .OrderBy(x => x.Id.Value).Take(16).ToList();
        foreach (var x in f) x.Intangibles.Popularity = 10;
        return (w, p, f);
    }

    private static Fight Bout(Fighter red, Fighter blue, bool title = false) => new()
    {
        Id = new FightId(++_ids), RedCorner = red.Id, BlueCorner = blue.Id, IsTitleFight = title,
    };

    // A date well clear of any authored booking's night.
    private static Event Card(World w, Promotion p, params Fight[] bottomUp)
    {
        var ev = new Event { Id = new EventId(++_ids), Promotion = p.Id, Name = "Test card", Date = w.CurrentDate.AddYears(4), MainCardFights = 3 };
        ev.Card.AddRange(bottomUp);
        return ev;
    }

    [Fact]
    public void Draws_GoUpTheCard_BelowAnUnmovedMainEvent()
    {
        var (w, p, f) = Setup();
        f[0].Intangibles.Popularity = 75;   // the card's best-known man, booked first so on the prelims
        f[4].Intangibles.Popularity = 55;
        var star = Bout(f[0], f[1]);
        var unknownA = Bout(f[2], f[3]);
        var name = Bout(f[4], f[5]);
        var unknownB = Bout(f[6], f[7]);
        var main = Bout(f[8], f[9]);        // the house's main event: a nobody, stays on top anyway
        var ev = Card(w, p, star, unknownA, name, unknownB, main);
        Assert.True(ev.IsPrelim(star));

        RunningOrder.Arrange(w, ev);

        Assert.Same(main, ev.Card[^1]);
        Assert.Same(star, ev.Card[^2]);
        Assert.Same(name, ev.Card[^3]);
        Assert.False(ev.IsPrelim(star));
        Assert.False(ev.IsPrelim(name));
        // Equal draws below: the lower fight id sits higher.
        Assert.Same(unknownA, ev.Card[1]);
        Assert.Same(unknownB, ev.Card[0]);
    }

    [Fact]
    public void ABelt_StaysAboveEveryName_AndFillerSitsBelowSignedMen()
    {
        var (w, p, f) = Setup();
        f[0].Intangibles.Popularity = 90;
        var local = w.Fighters.Values.Where(x => x.LocalTalent).OrderBy(x => x.Id.Value).Take(2).ToList();
        Assert.Equal(2, local.Count);
        foreach (var l in local) l.Intangibles.Popularity = 40;
        var belt = Bout(f[2], f[3], title: true);
        var star = Bout(f[0], f[1]);
        var filler = Bout(local[0], local[1]);
        var plain = Bout(f[4], f[5]);
        var main = Bout(f[6], f[7]);
        var ev = Card(w, p, belt, star, plain, filler, main);

        RunningOrder.Arrange(w, ev);

        Assert.Equal(new[] { filler, plain, star, belt, main }, ev.Card);
    }

    [Fact]
    public void OnlyPositionsChange()
    {
        var (w, p, f) = Setup();
        for (int i = 0; i < 12; i++) f[i].Intangibles.Popularity = 60 - 5 * i;   // booked best-known first: the prelims
        var bouts = Enumerable.Range(0, 6).Select(i => Bout(f[2 * i], f[2 * i + 1])).ToArray();
        foreach (var b in bouts) b.ScheduledRounds = 3;
        bouts[^1].ScheduledRounds = 5;
        var before = bouts.Select(b => (b.Id, b.RedCorner, b.BlueCorner, b.ScheduledRounds, b.IsTitleFight)).OrderBy(x => x.Id.Value).ToList();
        var ev = Card(w, p, bouts);

        RunningOrder.Arrange(w, ev);
        var once = ev.Card.ToList();
        RunningOrder.Arrange(w, ev);

        Assert.Equal(once, ev.Card);   // stable: a second pass changes nothing
        Assert.Equal(before, ev.Card.Select(b => (b.Id, b.RedCorner, b.BlueCorner, b.ScheduledRounds, b.IsTitleFight)).OrderBy(x => x.Id.Value).ToList());
        Assert.Same(bouts[^1], ev.Card[^1]);
        Assert.Equal(bouts.Take(5).Reverse(), ev.Card.Take(5));
    }

    [Fact]
    public void OnAnAuthoredNight_TheTableCoMainStaysSecond()
    {
        var (w, _, f) = Setup();
        // A house with an authored night (DesignedBookings): its first such night.
        var (p, night) = w.Promotions.Values.OrderBy(x => x.Id.Value)
            .Select(x => (P: x, Nights: ForwardCalendar.BookedNights(w, x)))
            .Where(x => x.Nights.Count > 0).Select(x => (x.P, x.Nights[0].Night)).First();
        f[0].Intangibles.Popularity = 90;   // the best-known man on the card, on the prelims
        var star = Bout(f[0], f[1]);
        var plain = Bout(f[2], f[3]);
        var coMain = Bout(f[4], f[5]);      // the table's co-main: nobodies, stays second anyway
        var main = Bout(f[6], f[7]);
        var ev = new Event { Id = new EventId(++_ids), Promotion = p.Id, Name = "Authored night", Date = night, MainCardFights = 3 };
        ev.Card.AddRange(new[] { star, plain, coMain, main });

        RunningOrder.Arrange(w, ev);

        Assert.Equal(new[] { plain, star, coMain, main }, ev.Card);

        // The same bill on an ordinary night: the star takes the co-main.
        var ordinary = Card(w, p, Bout(f[0], f[1]), Bout(f[2], f[3]), Bout(f[4], f[5]), Bout(f[6], f[7]));
        var hisBout = ordinary.Card[0];
        RunningOrder.Arrange(w, ordinary);
        Assert.Same(hisBout, ordinary.Card[^2]);
    }

    [Fact]
    public void ThePlayersCard_IsHisToOrder()
    {
        var (w, p, f) = Setup();
        w.PlayerPromotion = p.Id;
        f[0].Intangibles.Popularity = 80;
        var bouts = new[] { Bout(f[0], f[1]), Bout(f[2], f[3]), Bout(f[4], f[5]), Bout(f[6], f[7]) };
        var ev = Card(w, p, bouts);

        RunningOrder.Arrange(w, ev);

        Assert.Equal(bouts, ev.Card);
    }
}
