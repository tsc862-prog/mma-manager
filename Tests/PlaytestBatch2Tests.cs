using MmaManager.Core.Model;
using MmaManager.Core.Sim.Booking;
using MmaManager.Core.Sim.Contracts;
using MmaManager.Core.Sim.Living;
using Xunit.Abstractions;

namespace MmaManager.Tests;

/// <summary>
/// Owner playtest, second batch (2026-12-24): read-only helpers the app's fight night, camp stipend and
/// negotiation feedback lean on. None of them may change who wins, who signs or what anything costs.
/// </summary>
public class PlaytestBatch2Tests
{
    private readonly ITestOutputHelper _out;
    public PlaytestBatch2Tests(ITestOutputHelper output) => _out = output;

    private static World Build(ulong seed) => new WorldBuilder().Build(new WorldBuilder.Options { Seed = seed });

    // --- Negotiation: an identical run of offers gives identical verdicts, numbers and patience -----------------

    // The owner's sequence: an opening bid at 85% of his number, then "split the difference" again and again
    // (halfway from the last bid to his current number), until he signs, walks or six rounds pass.
    private static string Replay(ulong seed)
    {
        var w = Build(seed);
        var promo = w.Get(w.PlayerPromotion)!;
        var f = w.FreeAgents().Where(x => x.Status == FighterStatus.Active).OrderBy(x => x.Id.Value).First();
        var exp = new FighterValuation().Evaluate(w, f);
        var s = new NegotiationSession(w, f, promo, exp);
        bool excl = Negotiator.WantsExclusivity(promo);
        var bid = s.TheirTermsAsOffer(excl, clause: false);
        bid.PursePerFight = new Money(Math.Round(bid.PursePerFight.Amount * 0.85m / 500m) * 500m);
        var log = new List<string>();
        for (int round = 0; round < 6; round++)
        {
            var r = s.Table(bid);
            log.Add($"{r.Verdict}:{s.DemandPurse(excl, false).Amount:0}:{s.Patience}");
            if (r.Verdict != TalkVerdict.Counter) break;
            decimal last = bid.PursePerFight.Amount;
            bid = s.TheirTermsAsOffer(excl, clause: false);   // his terms now, with the purse split
            bid.PursePerFight = new Money(Math.Floor((last + bid.PursePerFight.Amount) / 2m / 500m) * 500m);
        }
        return string.Join(" ", log);
    }

    // Pinned on main (591b115) before the wording changes: verdict : his number : patience left, per round.
    [Theory]
    [InlineData(5ul, "Counter:71500:2 Counter:69500:1 WalkOut:69500:0")]
    [InlineData(7ul, "Counter:73500:2 Counter:71500:1 WalkOut:71500:0")]
    [InlineData(11ul, "Counter:73500:2 Counter:71500:1 WalkOut:71500:0")]
    public void Negotiation_SameOffers_SameVerdictsAsMain(ulong seed, string pinned)
    {
        string got = Replay(seed);
        _out.WriteLine($"seed {seed}: {got}");
        Assert.Equal(pinned, got);
    }

    private static (World W, NegotiationSession S, bool Excl) Talks(ulong seed, int pick = 0)
    {
        var w = Build(seed);
        var promo = w.Get(w.PlayerPromotion)!;
        var f = w.FreeAgents().Where(x => x.Status == FighterStatus.Active).OrderBy(x => x.Id.Value).Skip(pick).First();
        var exp = new FighterValuation().Evaluate(w, f);
        return (w, new NegotiationSession(w, f, promo, exp), Negotiator.WantsExclusivity(promo));
    }

    // His terms with the purse at a share of his number (floored to the $500 step).
    private static ContractOffer At(NegotiationSession s, bool excl, decimal share)
    {
        var o = s.TheirTermsAsOffer(excl, clause: false);
        o.PursePerFight = new Money(Math.Floor(o.PursePerFight.Amount * share / 500m) * 500m);
        return o;
    }

    [Theory]
    [InlineData(5ul)]
    [InlineData(7ul)]
    [InlineData(11ul)]
    [InlineData(13ul)]
    public void Negotiation_LastAnswerLine_ExactlyOnTheLastPointOfPatience(ulong seed)
    {
        int lastLines = 0;
        foreach (decimal share in new[] { 0.80m, 0.86m, 0.92m, 0.96m })
            for (int pick = 0; pick < 3; pick++)
            {
                var (_, s, excl) = Talks(seed, pick);
                for (int round = 0; round < 8 && s.Outcome == TalkOutcome.Open; round++)
                {
                    var r = s.Table(At(s, excl, share));
                    if (r.Verdict != TalkVerdict.Counter) break;
                    bool last = s.Patience == 1 && s.Outcome == TalkOutcome.Open;
                    Assert.Equal(last, r.Line.Contains(NegotiationSession.LastAnswer, StringComparison.Ordinal));
                    Assert.Equal(last, NegotiationSession.IsLastAnswer(s.View(excl, false)));
                    if (last) { lastLines++; Assert.EndsWith("\"", r.Line); }
                }
            }
        Assert.True(lastLines > 0, "the sweep never reached a last point of patience");
    }

    // Review nit: a lowball costs two points, so from two points it walks him with no last-answer warning first. The
    // counter now says so exactly when a lowball would end the talks (patience or mood), and the lowball still does.
    [Theory]
    [InlineData(5ul)]
    [InlineData(7ul)]
    [InlineData(11ul)]
    public void Negotiation_LowballWarning_ExactlyWhenALowballWouldEndIt_AndItDoes(ulong seed)
    {
        int warned = 0;
        foreach (decimal share in new[] { 0.50m, 0.80m, 0.92m })
            for (int pick = 0; pick < 3; pick++)
            {
                var (_, s, excl) = Talks(seed, pick);
                for (int round = 0; round < 8 && s.Outcome == TalkOutcome.Open; round++)
                {
                    var r = s.Table(At(s, excl, share));
                    if (r.Verdict != TalkVerdict.Counter) break;
                    bool wouldEnd = s.Patience != 1 && (s.Patience - 2 <= 0 || s.Mood - 25 <= 15);
                    bool says = r.Line.Contains(NegotiationSession.LowballWarning, StringComparison.Ordinal)
                                || r.Line.Contains(NegotiationSession.LowballAgainWarning, StringComparison.Ordinal);
                    Assert.Equal(wouldEnd, says);
                    if (!says) continue;
                    warned++;
                    Assert.EndsWith("\"", r.Line);
                    Assert.Equal(TalkVerdict.WalkOut, s.Table(At(s, excl, 0.20m)).Verdict);   // and it does
                }
            }
        Assert.True(warned > 0, "the sweep never reached a point where a lowball would end it");
    }

    [Theory]
    [InlineData(5ul)]
    [InlineData(7ul)]
    [InlineData(11ul)]
    public void Negotiation_AlmostThere_OnlyForAGenuinelySmallGap_AndTheGapIsZeroExactlyWhenTheMoneyCloses(ulong seed)
    {
        int close = 0, near = 0, zero = 0;
        var w = Build(seed);   // one world: a session reads it and tables against itself only
        var promo = w.Get(w.PlayerPromotion)!;
        bool excl = Negotiator.WantsExclusivity(promo);
        for (int pick = 0; pick < 4; pick++)
            for (decimal share = 0.85m; share <= 1.001m; share += 0.005m)
            {
                var f = w.FreeAgents().Where(x => x.Status == FighterStatus.Active).OrderBy(x => x.Id.Value).Skip(pick).First();
                var s = new NegotiationSession(w, f, promo, new FighterValuation().Evaluate(w, f));
                var offer = At(s, excl, share);
                double ratio = (double)(Negotiator.MoneyValue(w, offer) / s.NeededFor(offer));
                var gap = s.ShortOfHisNumber(offer);
                // The figure is zero exactly when the money would close it.
                Assert.Equal(ratio >= NegotiationSession.AcceptRatio, gap.Amount == 0);
                if (gap.Amount == 0) zero++;
                var r = s.Table(offer);
                if (gap.Amount == 0) Assert.Equal(TalkVerdict.Accept, r.Verdict);   // his own terms otherwise: he signs
                bool almost = r.Line.Contains("Almost there", StringComparison.Ordinal) || r.Line.Contains("That's close", StringComparison.Ordinal);
                if (almost) { close++; Assert.True(ratio >= NegotiationSession.CloseRatio, $"\"{r.Line}\" at {ratio:P1}"); }
                if (r.Verdict == TalkVerdict.Counter && ratio >= 0.90 && ratio < NegotiationSession.CloseRatio)
                {
                    near++;
                    Assert.Contains("short", r.Line);
                    Assert.Contains("$", r.Line);
                }
            }
        _out.WriteLine($"seed {seed}: close {close}, near {near}, zero-gap {zero}");
        Assert.True(close > 0 && near > 0 && zero > 0);
    }

    // --- Camp stipend: the preview is the click --------------------------------------------------------------

    [Theory]
    [InlineData(9ul)]
    [InlineData(4ul)]
    [InlineData(21ul)]
    public void StipendPreview_AgreesWithPayStipend_AndTheFeeIsWhatTheMonthBills(ulong seed)
    {
        var world = Build(seed);
        int paid = 0, none = 0;
        foreach (var promo in world.Promotions.Values.Where(p => !p.Defunct).OrderBy(p => p.Id.Value).Take(6))
            foreach (var f in world.RosterOf(promo.Id).Where(x => x.Status == FighterStatus.Active && !x.CampStipend).OrderBy(x => x.Id.Value).Take(12))
            {
                var quote = Camps.StipendPreview(world, promo, f);
                var room = Camps.PayStipend(world, promo, f);
                Assert.Equal(quote is null, room is null);
                if (room is null) { none++; continue; }
                paid++;
                Assert.Equal(quote!.Camp.Id, room.Id);
                Assert.Equal(Camps.StipendFee(promo, room), quote.MonthlyFee);
            }
        // The month's bill for each of them is the fee the preview quoted.
        var date = world.CurrentDate.AddDays(1);
        Camps.ChargeMonthly(world, date);
        foreach (var promo in world.Promotions.Values.Where(p => !p.Defunct))
            foreach (var f in world.RosterOf(promo.Id).Where(x => x.CampStipend && x.Camp is not null))
            {
                var camp = world.Get(f.Camp!.Value)!;
                var billed = promo.Ledger.Last(e => e.Date == date && e.Description == $"Camp stipend — {f.FullName} at {camp.Name}");
                Assert.Equal(Camps.StipendFee(promo, camp).Amount, -billed.Amount.Amount);
            }
        _out.WriteLine($"seed {seed}: paid {paid}, no room {none}");
        Assert.True(paid > 0);
    }

    [Fact]
    public void StipendFee_IsHalfAtTheHousesSponsoredCamp()
    {
        var world = Build(9);
        var promo = world.Promotions.Values.First(p => !p.Defunct);
        var camp = world.Camps.Values.OrderBy(c => c.Id.Value).First();
        Assert.Equal(camp.MonthlyFee, Camps.StipendFee(promo, camp));
        promo.SponsoredCamp = camp.Id;
        Assert.Equal(camp.MonthlyFee.Amount / 2, Camps.StipendFee(promo, camp).Amount);
    }

    // --- A local discovered on the night ---------------------------------------------------------------------

    private static World FoundedWorld(ulong seed) =>
        new WorldBuilder().Build(new WorldBuilder.Options
        {
            Seed = seed,
            Founding = new WorldBuilder.FoundingSpec { Prestige = 15, Divisions = new[] { WeightClass.Lightweight, WeightClass.Welterweight } },
        });

    // The LocalFightTests upset recipe: a hidden-killer local against a gutted pro, so the discovery happens.
    private static (World W, Event Ev, Fighter Mine, Fighter Local, string Billed) DiscoveryNight()
    {
        var world = FoundedWorld(23);
        var promo = world.Get(world.PlayerPromotion)!;
        var pick = SigningAdvisor.Suggest(world, promo, f => MmaManager.Core.Sim.Scouting.ScoutingService.PerceivedAbility(world, promo, f))!;
        var exp = new FighterValuation().Evaluate(world, pick.Fighter);
        ContractLifecycle.Sign(world, pick.Fighter, new ContractOffer
        {
            Fighter = pick.Fighter.Id, Promotion = promo.Id,
            PursePerFight = exp.AskingPurse, WinBonus = exp.AskingWinBonus, Fights = exp.DesiredFights,
        }, world.CurrentDate);
        var mine = pick.Fighter;
        var booking = new PlayerBooking();
        var ev = booking.CreateEvent(world, world.CurrentDate.AddDays(7));
        Assert.True(booking.AddLocalBout(world, ev, mine.Id, PrimaryStyle.Grappler, 3, out _));
        var local = world.Get(ev.Card[0].BlueCorner)!;
        string billed = local.FullName;
        foreach (var set in new Action<int>[]
        {
            v => local.Grappling.SubmissionOffense = v, v => local.Grappling.TakedownOffense = v,
            v => local.Grappling.TopControl = v, v => local.Physical.Strength = v,
            v => local.Physical.Cardio = v, v => local.Physical.Chin = v,
            v => local.Striking.StrikingDefense = v, v => local.Grappling.TakedownDefense = v,
            v => local.Mental.FightIQ = v, v => local.Mental.Heart = v,
            v => local.Grappling.SubmissionDefense = v, v => local.Grappling.BottomGame = v,
        }) set(95);
        foreach (var set in new Action<int>[]
        {
            v => mine.Physical.Chin = v, v => mine.Grappling.TakedownDefense = v,
            v => mine.Grappling.SubmissionDefense = v, v => mine.Physical.Cardio = v,
            v => mine.Striking.PunchPower = v, v => mine.Striking.KickPower = v,
            v => mine.Striking.PunchTechnique = v, v => mine.Physical.Strength = v,
            v => mine.Mental.Heart = v, v => mine.Grappling.Scrambling = v,
            v => mine.Grappling.SubmissionOffense = v, v => mine.Grappling.TakedownOffense = v,
            v => mine.Grappling.TopControl = v,
        }) set(5);
        Assert.False(LocalScene.DiscoveredIn(local, ev.Card[0].Id));   // still unnamed: not discovered in anything
        new EventService().RunEvent(world, ev);
        return (world, ev, mine, local, billed);
    }

    [Fact]
    public void DiscoveredIn_TrueForTheDiscoveryBoutOnly()
    {
        var (w, ev, mine, local, billed) = DiscoveryNight();
        var bout = ev.Card.Single(x => x.RedCorner == local.Id || x.BlueCorner == local.Id);
        Assert.Equal(local.Id, bout.Outcome?.Winner);
        Assert.False(local.LocalTalent);

        Assert.True(LocalScene.DiscoveredIn(local, bout.Id));
        Assert.Equal(billed, LocalScene.BilledName(local));          // he walked out as "Local Grappler"
        Assert.NotEqual(billed, local.FullName);                      // and left with a name
        Assert.False(LocalScene.DiscoveredIn(mine, bout.Id));         // never a local
        foreach (var other in ev.Card.Where(x => x.Id != bout.Id))    // the undercard
        {
            Assert.False(LocalScene.DiscoveredIn(local, other.Id));
            foreach (var id in new[] { other.RedCorner, other.BlueCorner })
                if (w.Get(id) is { } x && (x.LocalTalent || x.Contract is not null))
                    Assert.False(LocalScene.DiscoveredIn(x, other.Id));   // a local who stayed unnamed; a signed pro
        }
        // His next fight is just a fight.
        var next = new FightId(bout.Id.Value + 100_000);
        local.BoutHistory.Add(next);
        Assert.False(LocalScene.DiscoveredIn(local, next));
        Assert.True(LocalScene.DiscoveredIn(local, bout.Id));
    }
}
