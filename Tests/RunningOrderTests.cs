using MmaManager.Core.Model;
using MmaManager.Core.Sim.Booking;
using MmaManager.Core.Sim.Living;

namespace MmaManager.Tests;

/// <summary>
/// An AI house's running order (Booking.RunningOrder): the main event and the bout second from the top stay where they
/// are; a bout that holds a main-card place keeps it (sticky membership), so announced bouts the network moved down are
/// still on the main card on the night; the places nobody holds go to the best draws, a belt first. Only positions move;
/// the player's cards are his.
/// </summary>
public class RunningOrderTests
{
    private static int _ids = 950_000;

    private static (World W, Promotion P, List<Fighter> F) Setup(int window = 4, int? starBar = null)
    {
        var w = new WorldBuilder().Build(new WorldBuilder.Options { Seed = 4 });
        w.PlayerPromotion = default;
        var p = w.Promotions.Values.First(x => x.Abbreviation == "AFC");
        OnAir(w, p, window, starBar);
        var f = w.Fighters.Values.Where(x => x.Status == FighterStatus.Active && !x.LocalTalent)
            .OrderBy(x => x.Id.Value).Take(24).ToList();
        foreach (var x in f) x.Intangibles.Popularity = 10;
        return (w, p, f);
    }

    // One network deal: a broadcast window of exactly this size, and a star clause if asked.
    private static void OnAir(World w, Promotion p, int window, int? starBar = null)
    {
        p.MediaDeals.Clear();
        var deal = new MediaDeal { Kind = MediaKind.CableSports, Partner = "Test CableSports", MonthsRemaining = 24, SignedOn = w.CurrentDate.AddDays(-30) };
        deal.Requirements.Add(new DealRequirement(DealRequirementKind.MinMainCard, window));
        deal.Requirements.Add(new DealRequirement(DealRequirementKind.MaxMainCard, window));
        if (starBar is { } bar) deal.Requirements.Add(new DealRequirement(DealRequirementKind.MinStarPower, bar));
        p.MediaDeals.Add(deal);
    }

    private static Fight Bout(Fighter red, Fighter blue, bool title = false) => new()
    {
        Id = new FightId(++_ids), RedCorner = red.Id, BlueCorner = blue.Id, IsTitleFight = title,
    };

    // The next two fighters in the list as a bout whose red corner (the better-known man) has this popularity.
    private static Fight Drawing(List<Fighter> f, ref int next, int pop)
    {
        f[next].Intangibles.Popularity = pop;
        var b = Bout(f[next], f[next + 1]);
        next += 2;
        return b;
    }

    // A date well clear of any authored booking's night; the split as the run would set it.
    private static Event Card(World w, Promotion p, params Fight[] bottomUp)
    {
        var ev = new Event { Id = new EventId(++_ids), Promotion = p.Id, Name = "Test card", Date = w.CurrentDate.AddYears(4) };
        ev.Card.AddRange(bottomUp);
        ev.MainCardFights = RunningOrder.Window(w, ev);
        return ev;
    }

    // The weekly fill as FillUndercards does it: the undercard goes in below the card, then competes for the open places.
    private static void Fill(World w, Event ev, params Fight[] under)
    {
        var before = RunningOrder.WindowNow(w, ev);
        ev.Card.InsertRange(0, under);
        RunningOrder.Arrange(w, ev, members: before);
        ev.MainCardFights = RunningOrder.Window(w, ev);
    }

    [Fact]
    public void AtTheFirstFill_TheOpenPlaces_GoToTheBestDraws()
    {
        var (w, p, f) = Setup();
        f[0].Intangibles.Popularity = 75;   // the card's best-known man, booked first so on the prelims
        f[4].Intangibles.Popularity = 55;
        var star = Bout(f[0], f[1]);
        var unknownA = Bout(f[2], f[3]);
        var name = Bout(f[4], f[5]);
        var unknownB = Bout(f[6], f[7]);
        var coMain = Bout(f[8], f[9]);      // the announced co-main: nobodies, stays second anyway
        var main = Bout(f[10], f[11]);      // the house's main event, stays on top
        var ev = Card(w, p, coMain, main);

        Fill(w, ev, star, unknownA, name, unknownB);

        Assert.Equal(new[] { unknownB, unknownA, name, star, coMain, main }, ev.Card);   // equal draws: the lower id sits higher
        Assert.False(ev.IsPrelim(star));
        Assert.False(ev.IsPrelim(name));
    }

    [Fact]
    public void ABelt_TakesAnOpenPlaceFirst_AndFillerSitsBelowSignedMen()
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
        var coMain = Bout(f[8], f[9]);
        var main = Bout(f[6], f[7]);
        var ev = Card(w, p, coMain, main);

        Fill(w, ev, belt, star, plain, filler);

        Assert.Equal(new[] { filler, plain, star, belt, coMain, main }, ev.Card);
    }

    [Fact]
    public void AMainCardPlace_IsKept_AndOnlyPositionsChange()
    {
        var (w, p, f) = Setup();
        for (int i = 0; i < 12; i++) f[i].Intangibles.Popularity = 60 - 5 * i;   // the best-known booked first: the prelims
        var bouts = Enumerable.Range(0, 6).Select(i => Bout(f[2 * i], f[2 * i + 1])).ToArray();
        foreach (var b in bouts) b.ScheduledRounds = 3;
        bouts[^1].ScheduledRounds = 5;
        var before = bouts.Select(b => (b.Id, b.RedCorner, b.BlueCorner, b.ScheduledRounds, b.IsTitleFight)).OrderBy(x => x.Id.Value).ToList();
        var ev = Card(w, p, bouts);

        RunningOrder.Arrange(w, ev);   // a later weekly pass: the window (bouts 2-5) keeps its places
        var once = ev.Card.ToList();
        RunningOrder.Arrange(w, ev);

        Assert.Equal(new[] { bouts[1], bouts[0], bouts[3], bouts[2], bouts[4], bouts[5] }, ev.Card);
        Assert.Equal(once, ev.Card);   // stable: a second pass changes nothing
        Assert.Equal(before, ev.Card.Select(b => (b.Id, b.RedCorner, b.BlueCorner, b.ScheduledRounds, b.IsTitleFight)).OrderBy(x => x.Id.Value).ToList());

        // A main-card bout comes off: the top prelim bout moves into the window and holds the place.
        ev.Card.Remove(bouts[3]);
        RunningOrder.Arrange(w, ev);
        Assert.Equal(new[] { bouts[1], bouts[2], bouts[0], bouts[4], bouts[5] }, ev.Card);
    }

    [Fact]
    public void TheAnnouncedCoMain_StaysSecond_OnAnOrdinaryNight_AndOnAnAuthoredOne()
    {
        var (w, afc, f) = Setup();
        // A house with an authored night (DesignedBookings): its first such night.
        var (p, night) = w.Promotions.Values.OrderBy(x => x.Id.Value)
            .Select(x => (P: x, Nights: ForwardCalendar.BookedNights(w, x)))
            .Where(x => x.Nights.Count > 0).Select(x => (x.P, x.Nights[0].Night)).First();
        OnAir(w, p, 4);
        f[0].Intangibles.Popularity = 90;   // the best-known man on the card, on the prelims
        foreach (var (house, date) in new[] { (afc, w.CurrentDate.AddYears(4)), (p, night) })
        {
            var star = Bout(f[0], f[1]);
            var plain = Bout(f[2], f[3]);
            var coMain = Bout(f[4], f[5]);      // the co-main the feed announced: nobodies, stays second anyway
            var main = Bout(f[6], f[7]);
            var ev = new Event { Id = new EventId(++_ids), Promotion = house.Id, Name = "A night", Date = date, MainCardFights = 3 };
            ev.Card.AddRange(new[] { coMain, main });

            Fill(w, ev, star, plain);

            Assert.Equal(new[] { plain, star, coMain, main }, ev.Card);
            Assert.False(ev.IsPrelim(star));
        }
    }

    [Fact]
    public void ACardNobodyChoseACoMainFor_IsSortedWithOnlyTheMainHeld()
    {
        var (w, p, f) = Setup();
        f[0].Intangibles.Popularity = 90;
        var star = Bout(f[0], f[1]);
        var plain = Bout(f[2], f[3]);
        var second = Bout(f[4], f[5]);      // nobody's choice: the matchmaker's last undercard pick
        var main = Bout(f[6], f[7]);
        var ev = Card(w, p, main);
        ev.Card.InsertRange(0, new[] { star, plain, second });

        RunningOrder.Arrange(w, ev, holdCoMain: false, members: new[] { main });
        Assert.Equal(new[] { second, plain, star, main }, ev.Card);   // ids break the tie between the two nobodies

        RunningOrder.Arrange(w, ev);   // and from then on the co-main is held like an announced one
        Assert.Same(star, ev.Card[^2]);
    }

    [Fact]
    public void AMainTheNetworkMovedDown_StaysOnTheMainCard()
    {
        // A window of five, a star clause of 50, a main event nobody knows (40). The window holds A 60, B 55, C 52 and
        // D 51; E 45 sits on the prelims. The network puts A on top; the old main stays second, not sorted below E.
        var (w, p, f) = Setup(window: 5, starBar: 50);
        int n = 0;
        var e = Drawing(f, ref n, 45); var d = Drawing(f, ref n, 51); var c = Drawing(f, ref n, 52);
        var b = Drawing(f, ref n, 55); var a = Drawing(f, ref n, 60); var m = Drawing(f, ref n, 40);
        var ev = Card(w, p, e, d, c, b, a, m);

        ForwardCalendar.HeadlineForTheNetwork(w, ev);
        Assert.Same(a, ev.Card[^1]);
        Assert.Same(m, ev.Card[^2]);
        RunningOrder.Arrange(w, ev);

        Assert.Same(a, ev.Card[^1]);
        Assert.Same(m, ev.Card[^2]);
        Assert.False(ev.IsPrelim(m), "the main the network moved down fell to the prelims");
        Assert.Same(e, ev.Card[0]);
    }

    [Fact]
    public void TheAnnouncedCoMain_StaysOnTheMainCard_AfterADemotion_ThroughTheNextWeeklyPass()
    {
        // Review finding 1: the network lifts a bigger name over the announced main, which drops to second and pushes
        // the announced co-main (a nobody, 29) to third, where a popularity sort used to send it to the prelims.
        var (w, p, f) = Setup(window: 5, starBar: 50);
        int n = 0;
        var coMain = Drawing(f, ref n, 29);                                          // f[0]
        var main = Drawing(f, ref n, 45);                                            // f[2]
        var u = new[] { 15, 20, 54, 55, 56, 57 }.Select(pop => Drawing(f, ref n, pop)).ToArray();   // f[4] .. f[14]
        var ev = Card(w, p, coMain, main);

        Fill(w, ev, u);   // the three open places go to 55, 56, 57
        Assert.Equal(new[] { u[0], u[1], u[2], u[3], u[4], u[5], coMain, main }, ev.Card);

        ForwardCalendar.HeadlineForTheNetwork(w, ev);   // 57 goes on top
        Assert.Same(u[5], ev.Card[^1]);
        Assert.Same(main, ev.Card[^2]);
        Assert.Same(coMain, ev.Card[^3]);

        // The next weekly pass, with a prelim bout that has since become the best-known on the card.
        f[8].Intangibles.Popularity = 95;   // u[2]'s red corner, 54 -> 95
        RunningOrder.Arrange(w, ev);
        ForwardCalendar.HeadlineForTheNetwork(w, ev);
        Assert.False(ev.IsPrelim(coMain), "the announced co-main fell to the prelims after the network moved");
        Assert.False(ev.IsPrelim(main));
        Assert.True(ev.IsPrelim(u[2]), "a prelim bout took a main-card place nobody had left");
    }

    [Fact]
    public void TwoDemotions_LeaveANonTitleAnnouncedMain_OnTheMainCard()
    {
        // Review finding 2: a second network move pushes the announced main (non-title) to third; a stand-in on the
        // prelims who outdraws it must not take its place.
        var (w, p, f) = Setup(window: 5, starBar: 50);
        int n = 0;
        var coMain = Drawing(f, ref n, 29);                                          // f[0]
        var main = Drawing(f, ref n, 45);                                            // f[2]
        var u = new[] { 15, 20, 54, 55, 56, 57 }.Select(pop => Drawing(f, ref n, pop)).ToArray();   // f[4] .. f[14]
        var ev = Card(w, p, coMain, main);
        Fill(w, ev, u);
        ForwardCalendar.HeadlineForTheNetwork(w, ev);   // first move: 57 on top, the announced main second
        RunningOrder.Arrange(w, ev);
        Assert.Same(u[5], ev.Card[^1]);

        // Week two: the new headliner loses his shine, 56 becomes a star, and a short-notice stand-in who outdraws the
        // announced main replaces a prelim bout in place (Storylines.SaveBout).
        f[14].Intangibles.Popularity = 40;   // u[5]'s red corner, 57 -> 40
        f[12].Intangibles.Popularity = 70;   // u[4]'s red corner, 56 -> 70
        f[16].Intangibles.Popularity = 63;
        var standIn = Bout(f[16], f[17]);
        ev.Card[ev.Card.IndexOf(u[1])] = standIn;

        RunningOrder.Arrange(w, ev);
        ForwardCalendar.HeadlineForTheNetwork(w, ev);   // second move: 70 on top
        Assert.Same(u[4], ev.Card[^1]);
        Assert.Same(main, ev.Card[^3]);
        RunningOrder.Arrange(w, ev);

        Assert.False(ev.IsPrelim(main), "the announced main fell to the prelims after two network moves");
        Assert.False(ev.IsPrelim(coMain));
        Assert.True(ev.IsPrelim(standIn));
    }

    [Fact]
    public void ThePlayersCard_IsHisToOrder()
    {
        var (w, p, f) = Setup();
        w.PlayerPromotion = p.Id;
        f[0].Intangibles.Popularity = 80;
        var bouts = new[] { Bout(f[0], f[1]), Bout(f[2], f[3]), Bout(f[4], f[5]), Bout(f[6], f[7]), Bout(f[8], f[9]) };
        var ev = Card(w, p, bouts);

        RunningOrder.Arrange(w, ev);
        RunningOrder.Arrange(w, ev, holdCoMain: false, members: Array.Empty<Fight>());

        Assert.Equal(bouts, ev.Card);
    }

    [Fact]
    public void TheWeeklyFill_SortsTheNewUndercard_IntoTheOpenPlaces_AndLeavesAFixedPoint()
    {
        // The wiring in ForwardCalendar.FillUndercards, run for real: an announced two-bout card on television, filled
        // a week on. The announced bouts keep their main-card places; the open places go to the best draws among the
        // new bouts; and the card is already where the running order and the network leave it.
        var w = new WorldBuilder().Build(new WorldBuilder.Options { Seed = 5 });
        w.PlayerPromotion = default;
        var day = w.CurrentDate.AddDays(7);
        var ev = w.Events.Values
            .Where(e => e.Status == EventStatus.Scheduled && e.Format == EventFormat.Card && e.Card.Count == 2
                        && !Storylines.IsSuperfight(e)
                        && w.Get(e.Promotion) is { Defunct: false } h && Core.Sim.Finance.MediaService.BroadcastWindow(h) is not null
                        && e.Date.DayNumber - day.DayNumber is > 0 and <= ForwardCalendar.UndercardFillDays)
            .OrderBy(e => e.Date).ThenBy(e => e.Id.Value).First();
        var announced = ev.Card.ToList();

        ForwardCalendar.RunWeekly(w, day, new Matchmaker(), new EventService());

        Assert.True(ev.Card.Count > 2, "the undercard went in");
        ev.MainCardFights = RunningOrder.Window(w, ev);
        foreach (var a in announced.Where(ev.Card.Contains)) Assert.False(ev.IsPrelim(a), "an announced bout is on the prelims");
        int Pop(FighterId id) => w.Get(id)?.Intangibles.Popularity.Value ?? 0;
        (bool, bool, int, int) Key(Fight x) => (x.IsTitleFight,
            !(w.Get(x.RedCorner)?.LocalTalent == true || w.Get(x.BlueCorner)?.LocalTalent == true),
            Math.Max(Pop(x.RedCorner), Pop(x.BlueCorner)), Pop(x.RedCorner) + Pop(x.BlueCorner));
        var fresh = ev.Card.Where(x => !announced.Contains(x)).ToList();
        var freshMain = fresh.Where(x => !ev.IsPrelim(x)).ToList();
        var freshPrelims = fresh.Where(ev.IsPrelim).ToList();
        Assert.NotEmpty(freshMain);
        foreach (var up in freshMain)
            foreach (var down in freshPrelims)
                Assert.True(Key(up).CompareTo(Key(down)) >= 0, "a new prelim bout outdraws a new main-card bout");

        // A fixed point: the running order and the network have both had their say.
        var order = ev.Card.ToList();
        RunningOrder.Arrange(w, ev);
        ForwardCalendar.HeadlineForTheNetwork(w, ev);
        Assert.Equal(order, ev.Card);
    }
}
