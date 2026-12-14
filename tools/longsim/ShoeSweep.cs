using System.Collections.Concurrent;
using MmaManager.Core.Model;
using MmaManager.Core.Sim.Ability;
using MmaManager.Core.Sim.Booking;
using MmaManager.Core.Sim.Contracts;
using MmaManager.Core.Sim.Living;
using MmaManager.Core.Sim.Org;
using MmaManager.Core.Sim.Scouting;

namespace LongSim;

/// <summary>
/// shoesweep &lt;fromSeed&gt; &lt;toSeed&gt; &lt;years&gt; [--script-only] [--ai-renewals] [--no-resign] [--old-rooms] [--par N]: the shoestring
/// playthrough (same founding, same scripted owner as <c>shoestring</c>) over many
/// seeds in parallel, reported as a distribution: final prestige (mean, median),
/// share reaching each tier, median year of each tier crossing, and the yearly
/// money lines averaged over seeds — plus the MARKET the script shops in each
/// year (free agents in its divisions, how many it can afford, the best
/// scouted read among those). Reporting only; the script reads true ability
/// exactly as <c>shoestring</c> does.
/// </summary>
public static class ShoeSweep
{
    private sealed class Year
    {
        public int Prestige, Roster, Hires, Cards, FaPool, FaHome, Affordable, BestRead, AffordableTop5True;
        public double RosterCa, Payroll, Gate, Locals, Bouts;
        // The house's screens and the market around it (reporting only, PR #111's shoesweep question).
        public int TvDeals, Strikes, DealsEnded, LeftOrg, ToMarket, SkipDear, Pop50, Pop70;
        public double RosterPop;
        public int[] OffersByKind = new int[6], AiHeldByKind = new int[6], FreeByKind = new int[6];
    }

    private sealed class Run
    {
        public ulong Seed;
        public bool Folded;
        public int FinalPrestige;
        public OrgSize FinalTier;
        public Dictionary<OrgSize, int> Crossed = new();
        public int ReSigned, Lapsed;
        public List<Year> Years = new();
        public Diag D = new();
        public int? FirstCableWeek;   // weeks from the start to the house's first SpecialtyCable-or-better deal
        public CardOrder Order = new();
    }

    /// <summary>
    /// Why the founded org keeps or loses its fighters (reporting only, read-only): every
    /// deal that ended is classed by what became of him, renewals are priced against the
    /// deal they replace and against what the AI's own renewal would have offered, and
    /// the script's in-window refusals are counted by reason.
    /// </summary>
    public sealed class Diag
    {
        public int AiRenewals, ScriptRenewals, EarlyRenewals, PoachedOrSigned, ToMarket, Retired;
        public double AiRenewRatioSum, ScriptRenewRatioSum, ScriptVsAiOfferSum;
        public int ScriptVsAiN, AiOfferWouldBeTaken;
        public decimal ScriptSigningBonus;
        public int SkipSkid, SkipDear, SkipBroke, SkipRefused;
        public double SkipDearAskOverPurseSum, SkipDearAskOverCapSum;
        public double RenewedCaSum, LeftCaSum, RenewedPopSum, LeftPopSum;
        public int RenewedN, LeftN;
        public long IdleChecks, RosterChecks;
        public int DaysToResignSum, DaysToResignN;
        public int ChampAiRenewals, ChampAiRenewBelowAsk, ChampLeft, AiRenewBelowAsk, BeltChecks, BeltHeldChecks, TitleFights, Cards;
        // Rival offers (Contracts.OfferMarket): how the script answered, and how each ended.
        public int OffersLodged, OffersMatchedByScript, OffersLetGoByScript, OfferEndMatched, OfferEndBeaten, OfferEndSigned, OfferEndWithdrawn, OffersOpen, LiferRefusals;
        public int OfferChampions, OfferTop2, OfferStarsLost;
        public decimal MatchPurseSum;
        // Free-agent offers (contracts stage 7): free agents the script courted, the rivals'
        // offers that came for them, how the script answered, and how each ended.
        public int FaCourted, FaCourtSigned, FaOffers, FaBeatenAtTable, FaFinalsLodged, FaFinalsRefused, FaLetGo, FaImproved;
        public int FaEndBeaten, FaEndSigned, FaEndWithdrawn, FaOpen;
        public decimal FaOfferPurseSum, FaWonPurseSum;
        public int FaWonPurseN, FaWonByFinal, FaRivalFolded, FaLostAfterFinal, FaFinalOffTerms, FaFinalTooDear, FaFinalNoCash;
        // Promises and matching rights (contracts stage 9): what the script wrote into renewals, and how each ended.
        public int PromTitle, PromActivity, PromKept, PromBroken, PromVoid, RightsBought, RightMatches;
        public decimal PromPurseOffSum, RightMatchPurseSum, RightRivalPurseSum, RightPremiumSum;
        public int PromNoDiscount, PromAtWaryTable;
        // Streaming giants (MajorStream) at the script's house: offers it received, how each ended, deals it held, the
        // year of its first; and how many of the four giants had no live deal (sampled every 4 weeks).
        public int MsOffers, MsOfferSigned, MsOfferWithdrawn, MsOfferLapsed, MsOfferOpen, MsDeals, MsSeedsWithDeal, MsFirstYearSum, GiantSamples, GiantsFreeSum;
        public int MsSeedsOffered;
        public void Add(Diag o)
        {
            foreach (var fl in typeof(Diag).GetFields())
            {
                var a = fl.GetValue(this)!; var b = fl.GetValue(o)!;
                fl.SetValue(this, a switch { int x => (object)(x + (int)b), long x => x + (long)b, double x => x + (double)b, decimal x => x + (decimal)b, _ => a });
            }
        }
    }

    public static void Main(string[] args)
    {
        ulong from = ulong.Parse(args[1]), to = ulong.Parse(args[2]);
        int years = int.Parse(args[3]);
        bool scriptOnly = args.Contains("--script-only");
        bool dealRules = PlayerDealRules(args), resign = !args.Contains("--no-resign");
        Early = args.Contains("--early-resign"); KeepToCap = args.Contains("--keep-to-cap"); DepthBookable = args.Contains("--depth-bookable"); MimicAi = args.Contains("--mimic-ai") || args.Contains("--mimic-ai-no-champ"); MimicNoChampForce = args.Contains("--mimic-ai-no-champ"); Court = !args.Contains("--no-court"); Promising = !args.Contains("--no-promises"); OldRooms = args.Contains("--old-rooms");
        var runs = new ConcurrentBag<Run>();
        Parallel.ForEach(Enumerable.Range((int)from, (int)(to - from + 1)).Select(i => (ulong)i),
            new ParallelOptions { MaxDegreeOfParallelism = Parallelism(args) },
            seed => runs.Add(One(seed, years, scriptOnly, dealRules, resign)));

        var all = runs.OrderBy(r => r.Seed).ToList();
        Console.WriteLine($"=== SHOESWEEP seeds {from}-{to} · {years} years · {(scriptOnly ? "SCRIPT ONLY" : "default harness (world AI also signs)")}"
            + $" · {(dealRules ? (resign ? "player deal rules, script re-signs in the window" : "player deal rules, NO re-signing") : "AI renewals")}"
            + $"{(Early ? " · re-signs on the LAST FIGHT" : "")}{(dealRules && Court ? " · courts free agents" : "")}{(dealRules && resign && Promising ? " · makes promises" : "")}{(KeepToCap ? " · keeps up to the org's purse cap" : "")}{(DepthBookable ? " · hires around men in their window" : "")} ===");
        Console.WriteLine($"  re-signed in the window (all seeds): {all.Sum(r => r.ReSigned)} · windows lapsed to free agency: {all.Sum(r => r.Lapsed)}");
        Console.WriteLine("  per seed: " + string.Join(" ", all.Select(r => $"{r.Seed}:{r.FinalPrestige}{(r.Folded ? "F" : "")}")));
        var d = new Diag(); foreach (var r in all) d.Add(r.D);
        static string R(double sum, int n) => n == 0 ? "-" : (sum / n).ToString("0.00");
        int ended = d.AiRenewals + d.ScriptRenewals + d.PoachedOrSigned + d.ToMarket;
        Console.WriteLine($"  DIAG deals ended (all seeds): {ended} · renewed by AI {d.AiRenewals} (new/old purse {R(d.AiRenewRatioSum, d.AiRenewals)})"
            + $" · renewed by script {d.ScriptRenewals} (of which before expiry {d.EarlyRenewals}; new/old purse {R(d.ScriptRenewRatioSum, d.ScriptRenewals)};"
            + $" table purse / AI renewal offer {R(d.ScriptVsAiOfferSum, d.ScriptVsAiN)}, AI offer would have been taken {d.AiOfferWouldBeTaken}/{d.ScriptVsAiN}; signing bonuses {d.ScriptSigningBonus:C0})"
            + $" · left to another org {d.PoachedOrSigned} · left to the market {d.ToMarket} · retired off the roster {d.Retired}");
        Console.WriteLine($"  DIAG script skipped in window: skid {d.SkipSkid} · too dear {d.SkipDear} (ask/purse {R(d.SkipDearAskOverPurseSum, d.SkipDear)}, ask/PurseCap {R(d.SkipDearAskOverCapSum, d.SkipDear)}) · bank under $100k {d.SkipBroke} · table refused {d.SkipRefused}"
            + $" · days from deal end to re-sign {R(d.DaysToResignSum, d.DaysToResignN)}");
        Console.WriteLine($"  DIAG streaming giants at the script's house: MajorStream offers received {d.MsOffers} (seeds offered one {d.MsSeedsOffered}) · signed {d.MsOfferSigned} · withdrawn from under it (the giant signed elsewhere) {d.MsOfferWithdrawn}"
            + $" · lapsed {d.MsOfferLapsed} · still open {d.MsOfferOpen} · MajorStream deals held {d.MsDeals} · seeds with one {d.MsSeedsWithDeal} (first in year {R(d.MsFirstYearSum, d.MsSeedsWithDeal)} on average)"
            + $" · giants free {R(d.GiantsFreeSum, d.GiantSamples)} of 4 (sampled every 4 weeks)");
        Console.WriteLine($"  DIAG who: renewed mean CA {R(d.RenewedCaSum, d.RenewedN)} pop {R(d.RenewedPopSum, d.RenewedN)} · left mean CA {R(d.LeftCaSum, d.LeftN)} pop {R(d.LeftPopSum, d.LeftN)}"
            + $" · roster share sitting at 0 fights (monthly checks) {(d.RosterChecks == 0 ? 0 : 100.0 * d.IdleChecks / d.RosterChecks):0.0}%");
        int seedYears = Math.Max(1, all.Sum(r => r.Years.Count));
        Console.WriteLine($"  DIAG rival offers: lodged {d.OffersLodged} ({(double)d.OffersLodged / seedYears:0.00} per seed-year; champions {d.OfferChampions}, top-2 in division {d.OfferTop2})"
            + $" · script matched {d.OffersMatchedByScript} (mean match purse {(d.OffersMatchedByScript == 0 ? 0 : d.MatchPurseSum / d.OffersMatchedByScript):N0}) · let go {d.OffersLetGoByScript}"
            + $" · ended: matched {d.OfferEndMatched} · beaten at the table {d.OfferEndBeaten} · LOST to the rival {d.OfferEndSigned} (champion/top-2 {d.OfferStarsLost})"
            + $" · withdrawn {d.OfferEndWithdrawn} · still open {d.OffersOpen} · lifer refusals {d.LiferRefusals}");
        Console.WriteLine($"  DIAG free-agent offers: courted {d.FaCourted} (signed by courting {d.FaCourtSigned}) · offers {d.FaOffers} ({(double)d.FaOffers / seedYears:0.00} per seed-year,"
            + $" all offers {(double)(d.FaOffers + d.OffersLodged) / seedYears:0.00}; mean rival purse {(d.FaOffers == 0 ? 0 : d.FaOfferPurseSum / d.FaOffers):N0})"
            + $" · script: beat at the table {d.FaBeatenAtTable} · finals lodged {d.FaFinalsLodged} (refused {d.FaFinalsRefused}) · let go {d.FaLetGo} · rival came back {d.FaImproved}"
            + $" · ended: won {d.FaEndBeaten} (mean purse at signing {(d.FaWonPurseN == 0 ? 0 : d.FaWonPurseSum / d.FaWonPurseN):N0}) · LOST to the rival {d.FaEndSigned} · withdrawn {d.FaEndWithdrawn} · still open {d.FaOpen}");
        Console.WriteLine($"  DIAG free-agent finals: lodged {d.FaFinalsLodged} (none fit: too dear {d.FaFinalTooDear}, no real deal in budget {d.FaFinalOffTerms}, bank {d.FaFinalNoCash}) · rival raised {d.FaImproved} · rival folded {d.FaRivalFolded} · won by a final {d.FaWonByFinal} · lost after a final {d.FaLostAfterFinal}");

        if (Promising)
            Console.WriteLine($"  DIAG promises: made {d.PromTitle + d.PromActivity} (title shot {d.PromTitle}, activity {d.PromActivity}; the promise alone took a mean {(d.PromTitle + d.PromActivity == 0 ? 0 : d.PromPurseOffSum / (d.PromTitle + d.PromActivity)):0} off his number, nothing after $500 rounding {d.PromNoDiscount}, at a table warier from a public break {d.PromAtWaryTable})"
                + $" · kept {d.PromKept} · broken {d.PromBroken} · void {d.PromVoid}"
                + $" · matching rights bought {d.RightsBought} (mean premium {(d.RightsBought == 0 ? 0 : d.RightPremiumSum / d.RightsBought):0}), used {d.RightMatches} (mean match purse {(d.RightMatches == 0 ? 0 : d.RightMatchPurseSum / d.RightMatches):0} vs rival {(d.RightMatches == 0 ? 0 : d.RightRivalPurseSum / d.RightMatches):0})");
        Console.WriteLine($"  DIAG belts: champions renewed by the AI {d.ChampAiRenewals} (below his ask {d.ChampAiRenewBelowAsk}) · all AI renewals below his ask {d.AiRenewBelowAsk}/{d.AiRenewals}"
            + $" · champions who left {d.ChampLeft} · belts filled {(d.BeltChecks == 0 ? 0 : 100.0 * d.BeltHeldChecks / d.BeltChecks):0.0}% of monthly checks · title fights {d.TitleFights} on {d.Cards} cards");
        foreach (var r in all.Where(r => r.Seed is 3 or 5))
            Console.WriteLine($"  DIAG seed {r.Seed}: final {r.FinalPrestige} · AI renew {r.D.AiRenewals} · script renew {r.D.ScriptRenewals} (early {r.D.EarlyRenewals}) · left org {r.D.PoachedOrSigned} · left market {r.D.ToMarket} · skip dear {r.D.SkipDear} skid {r.D.SkipSkid} broke {r.D.SkipBroke}"
                + " · prestige by year " + string.Join(",", r.Years.Select(y => y.Prestige)) + " · roster by year " + string.Join(",", r.Years.Select(y => y.Roster)));
        var finals = all.Select(r => (double)r.FinalPrestige).OrderBy(x => x).ToList();
        Console.WriteLine($"  final prestige: mean {finals.Average():0.0} · median {Median(finals):0.0} · min {finals.Min()} · max {finals.Max()} · folded {all.Count(r => r.Folded)}/{all.Count}");
        foreach (var t in new[] { OrgSize.Regional, OrgSize.National, OrgSize.Continental })
        {
            var ys = all.Where(r => r.Crossed.ContainsKey(t)).Select(r => (double)r.Crossed[t]).OrderBy(x => x).ToList();
            Console.WriteLine($"  reached {OrgSizing.Label(t),-12} {ys.Count,3}/{all.Count} · median crossing year {(ys.Count == 0 ? "-" : Median(ys).ToString("0.0"))}");
        }
        PrintScreens(all, years);
        Console.WriteLine("  yearly means over seeds:  yr | prestige roster hires(cum) rosterCA | cards payroll/card gate/card bouts/card locals/card | FA pool (home) affordable bestRead top5TrueCA(affordable)");
        for (int y = 0; y < years; y++)
        {
            var ys = all.Where(r => r.Years.Count > y).Select(r => r.Years[y]).ToList();
            if (ys.Count == 0) break;
            Console.WriteLine($"    {y + 1,2} | {ys.Average(v => v.Prestige),5:0.0} {ys.Average(v => v.Roster),5:0.0} {ys.Average(v => v.Hires),6:0.0} {ys.Average(v => v.RosterCa),6:0.0} | "
                + $"{ys.Average(v => v.Cards),4:0.0} {ys.Average(v => v.Payroll),9:N0} {ys.Average(v => v.Gate),9:N0} {ys.Average(v => v.Bouts),4:0.0} {ys.Average(v => v.Locals),4:0.0} | "
                + $"{ys.Average(v => v.FaPool),5:0} ({ys.Average(v => v.FaHome),4:0}) {ys.Average(v => v.Affordable),5:0.0} {ys.Average(v => v.BestRead),5:0.0} {ys.Average(v => v.AffordableTop5True),5:0.0}");
        }
    }

    // Every partner on the media ladder by rung (MediaService.Ladder is private: read once by reflection, reporting only).
    private static readonly Lazy<List<(MediaKind Kind, string Name)>> LadderPartners = new(() =>
    {
        var list = new List<(MediaKind, string)>();
        var ladder = (System.Collections.IEnumerable)typeof(MmaManager.Core.Sim.Finance.MediaService)
            .GetField("Ladder", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
        foreach (var rung in ladder)
        {
            var kind = (MediaKind)rung.GetType().GetProperty("Kind")!.GetValue(rung)!;
            foreach (var pp in (System.Collections.IEnumerable)rung.GetType().GetProperty("Partners")!.GetValue(rung)!)
                list.Add((kind, (string)pp.GetType().GetProperty("Name")!.GetValue(pp)!));
        }
        return list;
    });

    // The house's screens, its people and the media market around it, by year (reporting only).
    private static void PrintScreens(List<Run> all, int years)
    {
        var kinds = new[] { MediaKind.SpecialtyCable, MediaKind.CableSports, MediaKind.PrimeBroadcast, MediaKind.MajorStream };
        var cw = all.Where(r => r.FirstCableWeek is not null).Select(r => (double)r.FirstCableWeek!.Value).OrderBy(x => x).ToList();
        Console.WriteLine($"  SCREENS first cable-or-better deal: {cw.Count}/{all.Count} seeds · median week {(cw.Count == 0 ? "-" : Median(cw).ToString("0"))} · mean week {(cw.Count == 0 ? "-" : cw.Average().ToString("0"))}");
        Console.WriteLine("  SCREENS by year (means over seeds): yr | TV deals held · strikes · deals ended | offers in the year spec/cable/prime/stream | AI-held spec/cable/prime/stream | free spec/cable/prime/stream | left to a house · to market · skipped too dear | roster pop · pop50+ · pop70+");
        for (int y = 0; y < years; y++)
        {
            var ys = all.Where(r => r.Years.Count > y).Select(r => r.Years[y]).ToList();
            if (ys.Count == 0) break;
            string K(Func<Year, int[]> g) => string.Join("/", kinds.Select(k => ys.Average(v => g(v)[(int)k]).ToString("0.00")));
            Console.WriteLine($"    {y + 1,2} | {ys.Average(v => v.TvDeals),4:0.00} · {ys.Average(v => v.Strikes),4:0.00} · {ys.Average(v => v.DealsEnded),4:0.00} | {K(v => v.OffersByKind)} | {K(v => v.AiHeldByKind)} | {K(v => v.FreeByKind)}"
                + $" | {ys.Average(v => v.LeftOrg),5:0.0} · {ys.Average(v => v.ToMarket),5:0.0} · {ys.Average(v => v.SkipDear),5:0.0} | {ys.Average(v => v.RosterPop),5:0.0} · {ys.Average(v => v.Pop50),4:0.0} · {ys.Average(v => v.Pop70),4:0.0}");
        }
        CardOrder.Print(all.Select(r => r.Order).ToList(), "the script's house only, by its tier then");
    }

    // Half the cores (at least 2) unless --par N says otherwise: a local run must not take the whole machine.
    private static int Parallelism(string[] args)
    {
        int i = Array.IndexOf(args, "--par");
        if (i >= 0 && i + 1 < args.Length && int.TryParse(args[i + 1], out int n) && n > 0) return n;
        return Math.Max(2, Environment.ProcessorCount / 2);
    }

    /// <summary>
    /// The founded promotion lives under the PLAYER's deal rules (Contracts.DealWindow):
    /// its deals end into a 30-day exclusive re-sign window and then free agency,
    /// instead of the AI's monthly renew-or-walk. Default on for shoestring and
    /// shoesweep since the founded org stands in for the player; --ai-renewals
    /// restores the old harness (the world's AI renews for it, poaching at expiry).
    /// </summary>
    public static bool PlayerDealRules(string[] args) => !args.Contains("--ai-renewals");

    /// <summary>
    /// The scripted owner's renewals, inside the window: re-sign at the table at his
    /// terms (the honest player path, NegotiationSession) when the bank has a runway,
    /// he isn't in free fall, and his number fits the shoestring purse budget or is
    /// within 1.5x what he is paid now. --no-resign skips this (the owner who lets
    /// every deal end). Called before each 4-week advance, so every 30-day window
    /// sees at least one pass. Returns how many were re-signed.
    /// </summary>
    public static int ReSignInWindow(World world, Promotion org, decimal maxAsk, FighterValuation valuation, Diag? diag = null)
    {
        int n = 0;
        // --early-resign: a real owner re-signs on the LAST fight of the deal, before it
        // ends, as well as anyone already in his window. --keep-to-cap: the budget for a
        // renewal is at least the org's own purse cap (what the AI renewal pays up to),
        // not just the shoestring hiring budget or 1.5x his old purse.
        var due = world.RosterOf(org.Id)
            .Where(f => DealWindow.InWindow(world, f) || (Early && f.Status == FighterStatus.Active && f.Contract is { FightsRemaining: 1 }))
            .OrderBy(f => f.Contract!.FightsRemaining).ThenBy(f => f.Id.Value).ToList();
        if (MimicAi)
        {
            // --mimic-ai: renew exactly as the AI expiry pass would for this org — a
            // champion is ALWAYS re-signed at the AI's capped opening offer (no
            // acceptance check: ContractLifecycle.ProcessExpiries' champion branch),
            // anyone else at that offer if the org wants him and he accepts.
            // --mimic-ai-no-champ: the same, but a champion must accept like anyone.
            var neg = new Negotiator();
            foreach (var f in due.Where(f => f.Contract!.FightsRemaining <= 0))
            {
                var exp = valuation.Evaluate(world, f);
                var ai = neg.AiOpeningOffer(world, org, f, exp);
                bool champ = world.Titles.Values.Any(t => t.CurrentChampion == f.Id);
                bool ok = (champ && !MimicNoChampForce) || (RosterPolicy.Wants(world, org, f) && neg.Evaluate(world, f, ai, exp).Verdict == NegotiationVerdict.Accept);
                if (!ok) continue;
                if (diag is not null) { diag.ScriptRenewals++; if (champ) diag.ChampAiRenewals++; }
                ContractLifecycle.Sign(world, f, ai, world.CurrentDate);
                n++;
            }
            return n;
        }
        foreach (var f in due)
        {
            bool early = f.Contract!.FightsRemaining > 0;
            if (org.Balance.Amount < 100_000m) { if (diag is not null && !early) diag.SkipBroke++; continue; }
            if (f.Record.CurrentStreak <= -3) { if (diag is not null && !early) diag.SkipSkid++; continue; }
            var exp = valuation.Evaluate(world, f);
            var session = NegotiationSession.Resume(world, f, org, exp);
            var offer = session.TheirTermsAsOffer(Negotiator.WantsExclusivity(org), clause: false);
            // Promises (contracts stage 9; off with --no-promises): about half the renewals (a hash
            // of the fighter and the day) carry one — a title shot to a top-2 contender, else two
            // fights in the year — and a man who matters gets a matching right written in.
            // DIAG, measured as the slip is drawn up, both sides at the same table (so any public
            // wariness scales both): what the promise alone takes off, and what the right alone adds.
            decimal promiseOff = 0m, rightPremium = 0m;
            if (Promising && ((uint)f.Id.Value * 2654435761u ^ (uint)world.CurrentDate.DayNumber * 40503u) % 2u == 0u)
            {
                var (champ, top2) = Matters(world, org, f);
                var slip = new ContractOffer { Fighter = f.Id, Promotion = org.Id, Exclusive = Negotiator.WantsExclusivity(org) };
                if (top2 && Promises.Refusal(world, org, f, PromiseKind.TitleShot, 0, exp.DesiredFights) is null) slip.PromiseTitleShot = true;
                else if (Promises.Refusal(world, org, f, PromiseKind.Activity, 2, exp.DesiredFights) is null) slip.PromiseFights = 2;
                slip.MatchingRight = champ || top2 || f.Intangibles.Popularity.Value >= 40;
                if (slip.HasPromises || slip.MatchingRight)
                {
                    var promisesOnly = new ContractOffer
                    {
                        Fighter = f.Id, Promotion = org.Id, Exclusive = slip.Exclusive,
                        PromiseTitleShot = slip.PromiseTitleShot, PromiseFights = slip.PromiseFights,
                    };
                    var plainSlip = new ContractOffer { Fighter = f.Id, Promotion = org.Id, Exclusive = slip.Exclusive };
                    promiseOff = session.DemandPurse(plainSlip).Amount - session.DemandPurse(promisesOnly).Amount;
                    rightPremium = session.DemandPurse(slip).Amount - session.DemandPurse(promisesOnly).Amount;
                    offer = session.TheirTermsAsOffer(slip);
                }
            }
            decimal budget = Math.Max(maxAsk, f.Contract.PursePerFight.Amount * 1.5m);
            if (KeepToCap) budget = Math.Max(budget, Negotiator.PurseCap(world, org));
            if (offer.PursePerFight.Amount > budget)
            {
                if (diag is not null && !early)
                {
                    diag.SkipDear++;
                    diag.SkipDearAskOverPurseSum += (double)(offer.PursePerFight.Amount / Math.Max(1m, f.Contract.PursePerFight.Amount));
                    diag.SkipDearAskOverCapSum += (double)(offer.PursePerFight.Amount / Math.Max(1m, Negotiator.PurseCap(world, org)));
                }
                continue;
            }
            if (session.Table(offer).Verdict != TalkVerdict.Accept) { if (diag is not null && !early) diag.SkipRefused++; continue; }
            if (diag is not null)
            {
                diag.ScriptRenewals++;
                if (early) diag.EarlyRenewals++;
                diag.ScriptRenewRatioSum += (double)(offer.PursePerFight.Amount / Math.Max(1m, f.Contract.PursePerFight.Amount));
                diag.ScriptSigningBonus += offer.SigningBonus.Amount;
                var ai = new Negotiator().AiOpeningOffer(world, org, f, exp);
                diag.ScriptVsAiOfferSum += (double)(offer.PursePerFight.Amount / Math.Max(1m, ai.PursePerFight.Amount));
                diag.ScriptVsAiN++;
                if (new Negotiator().Evaluate(world, f, ai, exp).Verdict == NegotiationVerdict.Accept) diag.AiOfferWouldBeTaken++;
                diag.RenewedN++; diag.RenewedCaSum += FighterAbility.CurrentAbility(f); diag.RenewedPopSum += f.Intangibles.Popularity.Value;
                if (!early && f.Contract.WindowEndsOn is { } end)
                {
                    diag.DaysToResignSum += world.CurrentDate.DayNumber - (end.DayNumber - DealWindow.WindowDays);
                    diag.DaysToResignN++;
                }
            }
            if (diag is not null)
            {
                if (offer.PromiseTitleShot) diag.PromTitle++;
                if (offer.PromiseFights > 0) diag.PromActivity++;
                if (offer.HasPromises)
                {
                    diag.PromPurseOffSum += promiseOff;
                    if (promiseOff <= 0m) diag.PromNoDiscount++;
                    if (Promises.Wariness(world, org.Id, world.CurrentDate) > 1m) diag.PromAtWaryTable++;
                }
                if (offer.MatchingRight) { diag.RightsBought++; diag.RightPremiumSum += rightPremium; }
            }
            ContractLifecycle.Sign(world, f, offer, world.CurrentDate);
            n++;
        }
        return n;
    }

    /// <summary>Promises resolved since the last look (reporting only; ids already counted are remembered per run).</summary>
    private static void CountPromises(World world, HashSet<int> seen, Diag d)
    {
        foreach (var p in world.Promises)
        {
            if (p.Live || !seen.Add(p.Id)) continue;
            if (p.State == PromiseState.Kept) d.PromKept++;
            else if (p.State == PromiseState.Broken) d.PromBroken++;
            else d.PromVoid++;
        }
    }

    /// <summary>
    /// The scripted owner's answer to each rival offer on the desk (Contracts.OfferMarket):
    /// MATCH when the fighter matters (a champion, one of the two best in his division on
    /// the roster, or a draw at popularity 40+) and the match is affordable (the bank keeps
    /// a $150k runway after the signing bonus, and the purse is within 1.25x of the larger
    /// of the shoestring budget and the org's own purse cap); otherwise LET HIM GO (he can
    /// still be re-signed at the table in his window, at the offer's floor). Reads true
    /// ability, as the rest of the script does.
    /// </summary>
    public static void AnswerOffers(World world, Promotion org, decimal maxAsk, Diag? diag = null)
    {
        foreach (var o in world.RivalOffers.Where(o => o.Holder == org.Id && o.State == RivalOfferState.Pending && o.Kind == RivalOfferKind.EndOfDeal).OrderBy(o => o.Id).ToList())
        {
            if (world.Get(o.Fighter) is not { } f) continue;
            var (champ, top2) = Matters(world, org, f);
            var terms = OfferMarket.MatchTerms(world, o);
            bool matters = champ || top2 || f.Intangibles.Popularity.Value >= 40;
            bool affordable = org.Balance.Amount >= 150_000m + terms.SigningBonus.Amount
                              && terms.PursePerFight.Amount <= Math.Max(maxAsk, Negotiator.PurseCap(world, org)) * 1.25m;
            bool right = OfferMarket.HasMatchingRight(world, o);
            if (matters && affordable && OfferMarket.Match(world, o, world.CurrentDate))
            {
                if (diag is not null && right) { diag.RightMatches++; diag.RightMatchPurseSum += terms.PursePerFight.Amount; diag.RightRivalPurseSum += o.Purse.Amount; }
                if (diag is not null) { diag.OffersMatchedByScript++; diag.MatchPurseSum += terms.PursePerFight.Amount; }
                continue;
            }
            OfferMarket.LetGo(world, o, world.CurrentDate);
            if (diag is not null) diag.OffersLetGoByScript++;
        }
    }

    /// <summary>The script's stretch budget for a free agent it courts: 30% past the shoestring budget.</summary>
    public const decimal StretchFactor = 1.3m;

    /// <summary>
    /// The scripted owner courts free agents (contracts stage 7). Monthly, for up to two
    /// thin divisions, it sits down with the best free agent just past its budget (ask up to
    /// <see cref="StretchFactor"/>x the shoestring budget), tables the budget, and leaves the
    /// table: open talks. The next month it comes back and signs him at his (lower) number if
    /// that fits the stretch. Courted, he is a free agent an AI promotion makes an offer for
    /// instead of signing on the spot (Contracts.OfferMarket), which <see cref="AnswerFreeAgentOffers"/>
    /// answers. Reads true ability to pick, as the rest of the script does. --no-court skips this.
    /// </summary>
    public static void CourtFreeAgents(World world, Promotion org, decimal maxAsk, FighterValuation valuation, Diag? diag = null)
    {
        if (org.Defunct || org.Balance.Amount < 300_000m) return;
        bool excl = Negotiator.WantsExclusivity(org);
        decimal stretch = maxAsk * StretchFactor;
        int depth = 4 + (org.Balance.Amount > 600_000m ? 1 : 0) + (org.Balance.Amount > 1_500_000m ? 1 : 0);
        var thin = org.Divisions
            .Where(d => world.RosterOf(org.Id).Count(f => d.Matches(f) && f.Status == FighterStatus.Active) < depth)
            .Take(2).ToList();
        foreach (var div in thin)
        {
            var pick = world.FreeAgents()
                .Where(f => f.Status == FighterStatus.Active && div.Matches(f) && !OfferMarket.HasLiveOffer(world, f.Id)
                            && NegotiationSession.SouredUntil(world, f.Id, org.Id) is null)
                .Select(f => (Fighter: f, Ask: Negotiator.EffectiveAskingPurse(world, org, f, valuation.Evaluate(world, f)).Amount))
                .Where(x => x.Ask > maxAsk && x.Ask <= stretch)
                .OrderByDescending(x => FighterAbility.CurrentAbility(x.Fighter)).ThenBy(x => x.Fighter.Id.Value)
                .FirstOrDefault();
            if (pick.Fighter is not { } f) continue;
            var exp = valuation.Evaluate(world, f);
            var session = NegotiationSession.Resume(world, f, org, exp);
            var his = session.TheirTermsAsOffer(excl, clause: false);
            if (session.Resumed)
            {
                // Back at the table a month on: if his number fits the stretch, sign him.
                if (his.PursePerFight.Amount <= stretch && org.Balance.Amount >= 150_000m + his.SigningBonus.Amount
                    && session.Table(his).Verdict == TalkVerdict.Accept)
                {
                    session.Remember(world.CurrentDate);
                    ContractLifecycle.Sign(world, f, his, world.CurrentDate);
                    if (diag is not null) diag.FaCourtSigned++;
                    continue;
                }
            }
            else
            {
                // First sit-down: table the budget on his terms, and leave the table.
                var haggle = session.TheirTermsAsOffer(excl, clause: false);
                haggle.PursePerFight = new Money(Math.Min(haggle.PursePerFight.Amount, Math.Max(500m, Math.Floor(maxAsk / 500m) * 500m)));
                session.Table(haggle);
                if (session.Outcome == TalkOutcome.Signed)
                {
                    session.Remember(world.CurrentDate);
                    ContractLifecycle.Sign(world, f, haggle, world.CurrentDate);
                    if (diag is not null) diag.FaCourtSigned++;
                    continue;
                }
                if (diag is not null) diag.FaCourted++;
            }
            if (session.Outcome == TalkOutcome.Open) session.WalkAway();
            session.Remember(world.CurrentDate);
        }
    }

    /// <summary>
    /// The scripted owner's answer to each rival offer for a free agent it courts (run after
    /// every week: their deadlines are 10-14 days). If his number at the table fits the
    /// stretch budget, sign him there; else put the rival-beating terms
    /// (<see cref="OfferMarket.MatchTerms"/>) in writing if they fit; else let him go.
    /// A final offer already in writing waits for the tick to answer it.
    /// </summary>
    public static void AnswerFreeAgentOffers(World world, Promotion org, decimal maxAsk, FighterValuation valuation, Diag? diag = null)
    {
        if (org.Defunct) return;
        bool excl = Negotiator.WantsExclusivity(org);
        decimal stretch = maxAsk * StretchFactor;
        foreach (var o in world.RivalOffers.Where(o => o.Holder == org.Id && o.State == RivalOfferState.Pending
                                                       && o.Kind == RivalOfferKind.FreeAgent && o.Final is null)
                     .OrderBy(o => o.Id).ToList())
        {
            if (world.Get(o.Fighter) is not { } f) continue;
            var session = NegotiationSession.Resume(world, f, org, valuation.Evaluate(world, f));
            if (session.RivalOffer is null) continue;
            var his = session.TheirTermsAsOffer(excl, clause: false);
            bool Cash(ContractOffer x) => org.Balance.Amount >= 150_000m + x.SigningBonus.Amount;
            if (his.PursePerFight.Amount <= stretch && Cash(his) && session.Table(his).Verdict == TalkVerdict.Accept)
            {
                session.Remember(world.CurrentDate);
                ContractLifecycle.Sign(world, f, his, world.CurrentDate);
                if (diag is not null) diag.FaBeatenAtTable++;
                continue;
            }
            // The table won't do it: put the cheapest rival-beating terms the script can afford
            // in writing — the rival's structure on our exclusivity, at the lowest purse he'd take
            // over theirs (and that is a real deal by the table's rules), within the stretch.
            // A final may reach the budget the script matches end-of-deal offers up to (the larger
            // of the stretch and 1.25x its purse cap): it is what it would pay to keep a man.
            decimal finalBudget = Math.Max(stretch, Negotiator.PurseCap(world, org) * 1.25m);
            if (session.Outcome == TalkOutcome.Open)
            {
                var (final, why) = BestFinal(world, o, session, excl, finalBudget, Cash);
                if (final is not null)
                {
                    if (diag is not null) diag.FaFinalsLodged++;
                    session.Remember(world.CurrentDate);
                    continue;
                }
                if (diag is not null)
                {
                    diag.FaFinalsRefused++;
                    if (why == FinalOfferResult.OffTerms) diag.FaFinalOffTerms++;
                    else if (why == FinalOfferResult.NotEnough) diag.FaFinalTooDear++;
                    else diag.FaFinalNoCash++;
                }
            }
            if (session.Outcome == TalkOutcome.Open) session.WalkAway();
            session.Remember(world.CurrentDate);
            OfferMarket.LetGo(world, o, world.CurrentDate);
            if (diag is not null) diag.FaLetGo++;
        }
    }

    // The cheapest final offer that lodges (beats the rival's paper by his lights and passes the
    // table's rules: his length, a real signing bonus if he wants one, enough guaranteed money),
    // stepping the purse up within the budget. Returns it, or null and the last reason refused
    // (NotEnough: too dear for the budget; OffTerms: no real deal within it; CantAfford: the bank).
    private static (ContractOffer? Final, FinalOfferResult Why) BestFinal(World world, RivalOffer o, NegotiationSession session, bool excl, decimal budget, Func<ContractOffer, bool> cash)
    {
        var f = world.Get(o.Fighter)!;
        var exp = new FighterValuation().Evaluate(world, f);
        decimal theirs = OfferMarket.Score(world, f, OfferMarket.AsContractOffer(o), exp);
        // A real signing bonus if he wants one (at least the table's quarter of his quote).
        decimal wantSigning = session.WantsSigningBonus
            ? Math.Ceiling(session.DemandSigning(excl, false).Amount * Negotiator.SigningBonusMinFraction / 500m) * 500m : 0m;
        var x = new ContractOffer
        {
            Fighter = o.Fighter, Promotion = o.Holder, PursePerFight = new Money(500m), WinBonus = o.WinBonus,
            SigningBonus = new Money(Math.Max(o.SigningBonus.Amount, wantSigning)),
            Fights = Math.Abs(o.Fights - exp.DesiredFights) <= 1 ? o.Fights : exp.DesiredFights, Exclusive = excl,
        };
        while (x.PursePerFight.Amount <= budget && OfferMarket.FinalScore(world, f, x, exp) < theirs)
            x.PursePerFight = new Money(x.PursePerFight.Amount + 500m);
        var why = FinalOfferResult.NotEnough;
        for (; x.PursePerFight.Amount <= budget; x.PursePerFight = new Money(x.PursePerFight.Amount + 500m))
        {
            if (!cash(x)) return (null, FinalOfferResult.CantAfford);
            why = session.PutInWriting(x);
            if (why == FinalOfferResult.Lodged) return (x, why);
            if (why is FinalOfferResult.NoOffer or FinalOfferResult.CantAfford) return (null, why);
        }
        return (null, why);
    }

    private static (bool Champ, bool Top2) Matters(World world, Promotion org, Fighter f)
    {
        bool champ = world.Titles.Values.Any(t => t.Promotion == org.Id && t.CurrentChampion == f.Id);
        var div = org.Divisions.FirstOrDefault(d => d.Matches(f));
        bool top2 = div is not null && world.RosterOf(org.Id).Where(x => x.Status == FighterStatus.Active && div.Matches(x))
            .OrderByDescending(FighterAbility.CurrentAbility).ThenBy(x => x.Id.Value).Take(2).Any(x => x.Id == f.Id);
        return (champ, top2);
    }

    /// <summary>The streaming giants' offers at the script's house, scanned weekly off its offer list and deals. Reporting only.</summary>
    public sealed class GiantWatch
    {
        private readonly List<DealOffer> _open = new();
        private readonly HashSet<DealOffer> _seen = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<MediaDeal> _deals = new(ReferenceEqualityComparer.Instance);
        public int Open => _open.Count;

        public void Sample(World world, Diag d)
        {
            d.GiantSamples++;
            d.GiantsFreeSum += MediaHealth.Giants.Count(g => MmaManager.Core.Sim.Finance.MediaService.PartnerFree(world, g));
        }

        public void Scan(World world, Promotion org, Diag d, int year)
        {
            foreach (var o in org.Offers.Where(o => o.Media == MediaKind.MajorStream))
                if (_seen.Add(o))
                {
                    if (d.MsOffers == 0) d.MsSeedsOffered++;
                    d.MsOffers++;
                    _open.Add(o);
                }
            foreach (var o in _open.Where(o => !org.Offers.Contains(o)).ToList())
            {
                _open.Remove(o);
                if (org.MediaDeals.Any(x => x.Kind == MediaKind.MajorStream && x.Partner == o.Partner && x.SignedOn >= o.OfferedOn)) d.MsOfferSigned++;
                else if (o.ExpiresOn < world.CurrentDate) d.MsOfferLapsed++;
                else d.MsOfferWithdrawn++;
            }
            foreach (var x in org.MediaDeals.Where(x => x.Kind == MediaKind.MajorStream))
                if (_deals.Add(x))
                {
                    if (d.MsDeals == 0) { d.MsSeedsWithDeal++; d.MsFirstYearSum += year; }
                    d.MsDeals++;
                }
        }
    }

    /// <summary>
    /// Bookkeeping for the offer DIAG (reporting only): every offer for the org seen this
    /// block, its last state, and lifers who turned a rival down (one per deal).
    /// </summary>
    public sealed class OfferLog
    {
        private readonly Dictionary<(FighterId, DateOnly), RivalOffer> _seen = new();   // (ids are reused once old offers are dropped)
        private readonly HashSet<(FighterId, DateOnly)> _refusals = new();
        private readonly HashSet<RivalOffer> _stars = new(ReferenceEqualityComparer.Instance);
        public void Scan(World world, Promotion org, Diag d)
        {
            foreach (var o in world.RivalOffers.Where(o => o.Holder == org.Id))
            {
                if (o.Kind == RivalOfferKind.FreeAgent)
                {
                    if (_free.TryAdd((o.Fighter, o.Made), o)) { d.FaOffers++; d.FaOfferPurseSum += o.Purse.Amount; }
                    if (o.Improvements > 0 && _improved.Add((o.Fighter, o.Made))) d.FaImproved++;
                    if (o.Final is not null) _hadFinal.Add((o.Fighter, o.Made));
                    // What we signed him for, read the week it happened (not at the end of the run).
                    if (o.State == RivalOfferState.Beaten && world.Get(o.Fighter)?.Contract is { } won && won.Promotion == o.Holder)
                        _wonPurse.TryAdd((o.Fighter, o.Made), won.PursePerFight.Amount);
                    continue;
                }
                if (_seen.TryAdd((o.Fighter, o.Made), o))
                {
                    d.OffersLodged++;
                    if (world.Get(o.Fighter) is { } f)
                    {
                        var (champ, top2) = Matters(world, org, f);
                        if (champ) d.OfferChampions++;
                        if (top2) d.OfferTop2++;
                        if (champ || top2) _stars.Add(o);
                    }
                }
            }
            foreach (var f in world.RosterOf(org.Id))
                if (f.Contract is { BondNoticeOn: { } b } c && b == Contract.RefusalTold && _refusals.Add((f.Id, c.SignedOn)))
                    d.LiferRefusals++;
        }
        private readonly Dictionary<(FighterId, DateOnly), RivalOffer> _free = new();
        private readonly HashSet<(FighterId, DateOnly)> _improved = new();
        private readonly HashSet<(FighterId, DateOnly)> _hadFinal = new();
        private readonly Dictionary<(FighterId, DateOnly), decimal> _wonPurse = new();
        public void Finish(Diag d, World? world = null)
        {
            foreach (var o in _free.Values)
                switch (o.State)
                {
                    case RivalOfferState.Beaten:
                        d.FaEndBeaten++;
                        if (_wonPurse.TryGetValue((o.Fighter, o.Made), out var wp)) { d.FaWonPurseSum += wp; d.FaWonPurseN++; }
                        if (_hadFinal.Contains((o.Fighter, o.Made))) { d.FaWonByFinal++; if (o.Improvements == 0) d.FaRivalFolded++; }
                        break;
                    case RivalOfferState.Signed when _hadFinal.Contains((o.Fighter, o.Made)):
                        d.FaEndSigned++; d.FaLostAfterFinal++;
                        break;
                    case RivalOfferState.Signed: d.FaEndSigned++; break;
                    case RivalOfferState.Withdrawn: d.FaEndWithdrawn++; break;
                    default: d.FaOpen++; break;
                }

            foreach (var o in _seen.Values)
                switch (o.State)
                {
                    case RivalOfferState.Matched: d.OfferEndMatched++; break;
                    case RivalOfferState.Beaten: d.OfferEndBeaten++; break;
                    case RivalOfferState.Signed: d.OfferEndSigned++; if (_stars.Contains(o)) d.OfferStarsLost++; break;
                    case RivalOfferState.Withdrawn: d.OfferEndWithdrawn++; break;
                    default: d.OffersOpen++; break;
                }
        }
    }

    private static bool OldRooms;   // --old-rooms: the script's house books the player's default room (WorldMap.PickVenueIn), not RoomFit's
    private static bool Early, KeepToCap, DepthBookable, MimicAi, MimicNoChampForce, Court = true, Promising = true;   // --no-promises: the stage 7 script (no promises, no matching rights)   // sweep options (one sweep per process); --depth-bookable: a man in his window is not counted as division depth when hiring

    private static double Median(List<double> s) => s.Count == 0 ? 0 : s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;

    private static Run One(ulong seed, int years, bool scriptOnly, bool dealRules, bool resign)
    {
        var world = new WorldBuilder().Build(new WorldBuilder.Options { Seed = seed, Founding = new WorldBuilder.FoundingSpec() });
        var nwf = world.Get(world.PlayerPromotion)!;
        world.PlayerPromotion = default;
        if (dealRules) DealWindow.HarnessPlayerRules(world, nwf.Id);
        FreeAgencyService.HarnessHandsOff = scriptOnly ? nwf.Id : null;
        RoomFit.HarnessOldRooms = OldRooms ? nwf.Id : null;   // --old-rooms: the script's house keeps the player's default room
        MmaManager.Core.Sim.Finance.MediaService.HarnessPlayerLane = nwf.Id;   // the script's house keeps the player's streaming lane
        var tick = new WorldTick();
        var valuation = new FighterValuation();
        int hires = 0;
        decimal MaxAsk() => 3_000m + nwf.Prestige.Value * 300m;

        // The same scripted owner as `shoestring` (Program.cs RunShoestring).
        void PlayerAgent()
        {
            if (nwf.Defunct) return;
            int depth = 4 + (nwf.Balance.Amount > 600_000m ? 1 : 0) + (nwf.Balance.Amount > 1_500_000m ? 1 : 0);
            decimal maxAsk = MaxAsk();
            for (int h = 0; h < 3; h++)
            {
                if (nwf.Balance.Amount < 100_000m) return;
                var thin = nwf.Divisions
                    .Where(d => world.RosterOf(nwf.Id).Count(f => d.Matches(f) && f.Status == FighterStatus.Active && !(DepthBookable && DealWindow.OutOfDeal(world, f))) < depth)
                    .ToList();
                if (thin.Count == 0) return;
                var pick = world.FreeAgents()
                    .Where(f => f.Status == FighterStatus.Active && thin.Any(d => d.Matches(f)))
                    .Where(f => !OfferMarket.HasLiveOffer(world, f.Id))   // a rival's offer stands: the courting path answers it at the table
                    .Select(f => (Fighter: f, Exp: valuation.Evaluate(world, f)))
                    .Where(x => x.Exp.AskingPurse.Amount <= maxAsk)
                    .OrderByDescending(x => FighterAbility.CurrentAbility(x.Fighter)
                        + Math.Max(0, x.Fighter.PotentialAbility.Value - FighterAbility.CurrentAbility(x.Fighter)) * 0.5)
                    .FirstOrDefault();
                if (pick.Fighter is null) return;
                hires++;
                ContractLifecycle.Sign(world, pick.Fighter, new ContractOffer
                {
                    Fighter = pick.Fighter.Id, Promotion = nwf.Id,
                    PursePerFight = pick.Exp.AskingPurse, WinBonus = pick.Exp.AskingWinBonus, Fights = pick.Exp.DesiredFights,
                }, world.CurrentDate);
            }
        }

        var run = new Run { Seed = seed };
        var offers = new OfferLog();
        var giants = new GiantWatch();
        var promisesSeen = new HashSet<int>();
        var lastTier = OrgSizing.SizeOf(nwf);
        run.Order.Only = nwf.Id;
        int week = 0;
        var strikeSeen = new Dictionary<MediaDeal, int>(ReferenceEqualityComparer.Instance);
        var offerSeen = new HashSet<DealOffer>(ReferenceEqualityComparer.Instance);
        try
        {
            for (int year = 1; year <= years; year++)
            {
                var yr = new Year();
                int left0 = run.D.PoachedOrSigned, market0 = run.D.ToMarket, dear0 = run.D.SkipDear;
                for (int m = 0; m < 13 && !nwf.Defunct; m++)
                {
                    foreach (var div in nwf.Divisions)
                        if (div.Title is { } tt && world.Get(tt) is { } belt) { run.D.BeltChecks++; if (belt.CurrentChampion is not null) run.D.BeltHeldChecks++; }
                    foreach (var f in world.RosterOf(nwf.Id).Where(f => f.Status == FighterStatus.Active))
                    {
                        run.D.RosterChecks++;
                        if (f.Contract is { FightsRemaining: <= 0 }) run.D.IdleChecks++;
                    }
                    if (dealRules && !nwf.Defunct) AnswerOffers(world, nwf, MaxAsk(), run.D);
                    if (dealRules && resign && !nwf.Defunct) run.ReSigned += ReSignInWindow(world, nwf, MaxAsk(), valuation, run.D);
                    if (dealRules && Court && !nwf.Defunct) CourtFreeAgents(world, nwf, MaxAsk(), valuation, run.D);
                    PlayerAgent();
                    var inWindow = dealRules ? world.RosterOf(nwf.Id).Where(f => DealWindow.InWindow(world, f)).Select(f => f.Id).ToList() : new();
                    // Every deal on the books before the four weeks, to class what became of it.
                    var before = world.RosterOf(nwf.Id).Where(f => f.Contract is not null)
                        .ToDictionary(f => f.Id, f => (f.Contract!.SignedOn, Purse: f.Contract.PursePerFight.Amount, Ca: FighterAbility.CurrentAbility(f), Pop: f.Intangibles.Popularity.Value,
                            Champ: world.Titles.Values.Any(t => t.Promotion == nwf.Id && t.CurrentChampion == f.Id),
                            Ask: f.Contract.FightsRemaining <= 1 ? Negotiator.EffectiveAskingPurse(world, nwf, f, valuation.Evaluate(world, f)).Amount : 0m));
                    giants.Sample(world, run.D);
                    for (int w = 0; w < 4; w++)
                    {
                        run.Order.BeforeWeek(world);
                        tick.AdvanceWeek(world);
                        run.Order.AfterWeek(world);
                        week++;
                        foreach (var md in nwf.MediaDeals)
                        {
                            int was = strikeSeen.TryGetValue(md, out var s0) ? s0 : 0;
                            if (md.Strikes > was) yr.Strikes += md.Strikes - was;
                            strikeSeen[md] = md.Strikes;
                        }
                        foreach (var gone in strikeSeen.Keys.Where(md => !nwf.MediaDeals.Contains(md)).ToList()) { strikeSeen.Remove(gone); yr.DealsEnded++; }
                        foreach (var o in nwf.Offers) if (o.Media is { } mk && offerSeen.Add(o)) yr.OffersByKind[(int)mk]++;
                        if (run.FirstCableWeek is null && nwf.MediaDeals.Any(md => md.Kind is MediaKind.SpecialtyCable or MediaKind.CableSports or MediaKind.PrimeBroadcast or MediaKind.MajorStream))
                            run.FirstCableWeek = week;
                        giants.Scan(world, nwf, run.D, year);
                        offers.Scan(world, nwf, run.D);
                        if (dealRules && Court && !nwf.Defunct) { AnswerFreeAgentOffers(world, nwf, MaxAsk(), valuation, run.D); offers.Scan(world, nwf, run.D); }
                    }
                    foreach (var (id, was) in before)
                    {
                        var f = world.Get(id);
                        if (f is null || f.Status == FighterStatus.Retired) { run.D.Retired++; continue; }
                        if (f.Contract?.Promotion == nwf.Id)
                        {
                            if (f.Contract.SignedOn == was.SignedOn) continue;
                            run.D.AiRenewals++;   // re-signed during the advance: the world AI's renewal
                            bool below = was.Ask > 0 && f.Contract.PursePerFight.Amount < was.Ask * 0.995m;
                            if (below) run.D.AiRenewBelowAsk++;
                            if (was.Champ) { run.D.ChampAiRenewals++; if (below) run.D.ChampAiRenewBelowAsk++; }
                            run.D.AiRenewRatioSum += (double)(f.Contract.PursePerFight.Amount / Math.Max(1m, was.Purse));
                            run.D.RenewedN++; run.D.RenewedCaSum += was.Ca; run.D.RenewedPopSum += was.Pop;
                            continue;
                        }
                        if (f.Contract is null) run.D.ToMarket++; else run.D.PoachedOrSigned++;
                        if (was.Champ) run.D.ChampLeft++;
                        run.D.LeftN++; run.D.LeftCaSum += was.Ca; run.D.LeftPopSum += was.Pop;
                    }
                    CountPromises(world, promisesSeen, run.D);
                    // a window that closed in these four weeks: he walked to free agency
                    run.Lapsed += inWindow.Count(id => world.Get(id) is { } f && f.Contract?.Promotion != nwf.Id && f.Status != FighterStatus.Retired);
                }
                if (nwf.Defunct) { run.Folded = true; break; }
                var tier = OrgSizing.SizeOf(nwf);
                for (var t = lastTier + 1; t <= tier; t++) run.Crossed.TryAdd(t, year);
                lastTier = tier > lastTier ? tier : lastTier;

                var evs = world.Events.Values.Where(e => e.Promotion == nwf.Id && e.Financials is not null && e.Date > world.CurrentDate.AddDays(-365)).ToList();
                run.D.Cards += evs.Count; run.D.TitleFights += evs.Sum(e => e.Card.Count(x => x.IsTitleFight));
                double cards = Math.Max(1, evs.Count);
                var roster = world.RosterOf(nwf.Id).Where(f => f.Status == FighterStatus.Active).ToList();
                // The market the script shops: free agents in its divisions (home region in brackets).
                var pool = world.FreeAgents().Where(f => f.Status == FighterStatus.Active && nwf.Divisions.Any(d => d.Matches(f))).ToList();
                var affordable = pool.Where(f => valuation.Evaluate(world, f).AskingPurse.Amount <= MaxAsk()).ToList();
                yr.TvDeals = nwf.MediaDeals.Count(md => md.Kind is not MediaKind.InHouseStream and not MediaKind.PpvCarrier);
                yr.LeftOrg = run.D.PoachedOrSigned - left0; yr.ToMarket = run.D.ToMarket - market0; yr.SkipDear = run.D.SkipDear - dear0;
                yr.RosterPop = roster.Count == 0 ? 0 : roster.Average(f => (double)f.Intangibles.Popularity.Value);
                yr.Pop50 = roster.Count(f => f.Intangibles.Popularity.Value >= 50); yr.Pop70 = roster.Count(f => f.Intangibles.Popularity.Value >= 70);
                var heldBy = world.Promotions.Values.Where(p => !p.Defunct && p.Id != nwf.Id).SelectMany(p => p.MediaDeals).ToList();
                foreach (var md in heldBy) yr.AiHeldByKind[(int)md.Kind]++;
                foreach (var (k, name) in LadderPartners.Value) if (MmaManager.Core.Sim.Finance.MediaService.PartnerFree(world, name)) yr.FreeByKind[(int)k]++;
                yr.Prestige = nwf.Prestige.Value;
                run.Years.Add(new Year
                {
                    TvDeals = yr.TvDeals, Strikes = yr.Strikes, DealsEnded = yr.DealsEnded, LeftOrg = yr.LeftOrg, ToMarket = yr.ToMarket, SkipDear = yr.SkipDear,
                    RosterPop = yr.RosterPop, Pop50 = yr.Pop50, Pop70 = yr.Pop70, OffersByKind = yr.OffersByKind, AiHeldByKind = yr.AiHeldByKind, FreeByKind = yr.FreeByKind,
                    Prestige = nwf.Prestige.Value, Roster = roster.Count, Hires = hires, Cards = evs.Count,
                    RosterCa = roster.Count == 0 ? 0 : roster.Average(f => (double)FighterAbility.CurrentAbility(f)),
                    Payroll = (double)evs.Sum(e => e.Financials!.FighterPayroll.Amount) / cards,
                    Gate = (double)evs.Sum(e => e.Financials!.GateRevenue.Amount) / cards,
                    Bouts = evs.Sum(e => e.Card.Count) / cards,
                    Locals = evs.Sum(e => e.Card.Count(fi => (world.Get(fi.RedCorner)?.LocalTalent ?? false) || (world.Get(fi.BlueCorner)?.LocalTalent ?? false))) / cards,
                    FaPool = pool.Count, FaHome = pool.Count(f => f.Nationality == nwf.BaseRegion),
                    Affordable = affordable.Count,
                    BestRead = affordable.Count == 0 ? 0 : affordable.Max(f => ScoutingService.PerceivedAbility(world, nwf, f)),
                    AffordableTop5True = affordable.Count == 0 ? 0 : (int)Math.Round(affordable.Select(f => FighterAbility.CurrentAbility(f)).OrderByDescending(x => x).Take(5).Average()),
                });
            }
        }
        finally { FreeAgencyService.HarnessHandsOff = null; RoomFit.HarnessOldRooms = null; MmaManager.Core.Sim.Finance.MediaService.HarnessPlayerLane = null; }
        offers.Finish(run.D, world);
        run.D.MsOfferOpen += giants.Open;
        run.FinalPrestige = nwf.Prestige.Value;
        run.FinalTier = OrgSizing.SizeOf(nwf);
        return run;
    }
}
