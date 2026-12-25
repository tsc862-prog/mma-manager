using MmaManager.Core.Model;
using MmaManager.Core.Sim.Booking;
using MmaManager.Core.Sim.Contracts;
using MmaManager.Core.Sim.Engine;
using MmaManager.Core.Sim.Rng;

namespace MmaManager.Core.Sim.Living;

/// <summary>What happened while time moved forward — a running tally for the caller/UI.</summary>
public sealed class WorldTickReport
{
    public DateOnly Date { get; set; }
    public int EventsRun { get; set; }
    public int Fights { get; set; }
    public int Finishes { get; set; }
    public int Injuries { get; set; }
    public int Healed { get; set; }
    public int Retired { get; set; }
    public int Washouts { get; set; }
    public int Newgens { get; set; }
    public int FreeAgentSignings { get; set; }
    public int Cuts { get; set; }
    public int LocalFights { get; set; }

    /// <summary>Set when an advance stopped because one of the player's cards came due.</summary>
    public Event? PendingPlayerEvent { get; set; }

    /// <summary>
    /// Set when an advance stopped because one of the player's cards lost its
    /// main event (a withdrawal, a retirement, a fighter released or signed
    /// away) — the mail says who and why; the card needs a new headliner.
    /// </summary>
    public Event? MainEventLost { get; set; }

    /// <summary>
    /// Set when a rival's offer for one of the player's fighters needs him now: one
    /// just made for a champion or a top-billed fighter, or a pending one entering
    /// its final week (Contracts.OfferMarket). Offers for anyone else go to the Desk
    /// and the inbox without stopping the clock.
    /// </summary>
    public RivalOffer? OfferNeedsYou { get; set; }

    public void Add(WorldTickReport o)
    {
        EventsRun += o.EventsRun; Fights += o.Fights; Finishes += o.Finishes;
        Injuries += o.Injuries; Healed += o.Healed; Retired += o.Retired; Washouts += o.Washouts;
        Newgens += o.Newgens; FreeAgentSignings += o.FreeAgentSignings; Cuts += o.Cuts; LocalFights += o.LocalFights;
        OfferNeedsYou ??= o.OfferNeedsYou;
        Date = o.Date;
    }
}

/// <summary>
/// Advances the world in weekly steps and makes it live: promotions run events
/// on a staggered cadence, fighters develop and age month to month, the hurt get
/// injured and heal, the old retire, and a fresh intake of prospects keeps the
/// talent pool renewing. The whole thing is deterministic from the world seed
/// and current date, so a run reproduces exactly.
/// </summary>
public sealed partial class WorldTick
{
    private const int NewgenBaseline = 4;      // young intake beyond replacing outflow — the base of the pyramid stays wide

    private readonly Matchmaker _matchmaker;
    private readonly EventService _events;
    private readonly FightEngine _engine;

    public WorldTick(FightEngine? engine = null)
    {
        _matchmaker = new Matchmaker();
        _engine = engine ?? new FightEngine();
        _events = new EventService(_engine);
    }

    public WorldTickReport AdvanceWeeks(World world, int weeks)
    {
        var total = new WorldTickReport { Date = world.CurrentDate };
        for (int i = 0; i < weeks; i++) total.Add(AdvanceWeek(world));
        return total;
    }

    /// <summary>
    /// Advance up to <paramref name="weeks"/> weeks but stop the moment one of the
    /// player's booked cards comes due — leaving it unrun so the player can watch it.
    /// The stopped-on card is reported in <see cref="WorldTickReport.PendingPlayerEvent"/>.
    /// </summary>
    public WorldTickReport AdvanceWeeksStoppingForPlayer(World world, int weeks)
    {
        var total = new WorldTickReport { Date = world.CurrentDate };
        bool players = world.Get(world.PlayerPromotion) is not null;
        for (int i = 0; i < weeks; i++)
        {
            // The main event each of the player's cards is headed by going into the week.
            var mains = !players ? new List<(Event Card, FightId Main)>() : world.Events.Values
                .Where(e => e.Status == EventStatus.Scheduled && e.Promotion == world.PlayerPromotion && e.Card.Count > 0)
                .OrderBy(e => e.Date).ThenBy(e => e.Id.Value)
                .Select(e => (Card: e, Main: e.Card[^1].Id))
                .ToList();

            var week = AdvanceWeek(world, runPlayerEvents: false);
            total.Add(week);
            var pending = !players ? null : world.Events.Values
                .Where(e => e.Status == EventStatus.Scheduled && e.Promotion == world.PlayerPromotion && e.Date <= world.CurrentDate)
                .OrderBy(e => e.Date).ThenBy(e => e.Id.Value)
                .FirstOrDefault();
            if (pending is not null) { total.PendingPlayerEvent = pending; break; }

            // Time stops when one of the player's MAIN EVENTS falls out (a
            // withdrawal, a retirement, a fighter lost): the card needs a decision.
            var lost = mains.FirstOrDefault(m => m.Card.Status == EventStatus.Scheduled && m.Card.Card.All(f => f.Id != m.Main)).Card;
            if (lost is not null) { total.MainEventLost = lost; break; }

            // ...and when a rival's offer for one of his fighters needs an answer now.
            if (week.OfferNeedsYou is not null) break;
        }
        return total;
    }

    public WorldTickReport AdvanceWeek(World world, bool runPlayerEvents = true)
    {
        var before = world.CurrentDate;
        var after = before.AddDays(7);
        world.CurrentDate = after;

        var rng = new SimRandom(SimRandom.Mix(world.RngSeed, (ulong)after.DayNumber));
        var report = new WorldTickReport { Date = after };

        using (TickProbe.Phase("week/heal")) report.Healed = Lifecycle.HealReturning(world, after);
        // A winless man at the wall (0-5) is done before he can be fought again: before the club shows and the
        // calendar, which takes him off any card he was on (today's mode; no RNG).
        using (TickProbe.Phase("week/winless-wall")) report.Washouts += Lifecycle.RetireTheWinless(world, after);
        // The club shows the local circuit staged for this week's dates (no RNG:
        // their rolls were made when they were staged; the bouts seed off fight ids).
        using (TickProbe.Phase("week/local-run")) report.LocalFights += LocalCircuit.RunDue(world, after);
        // The world's clock: AI promotions announce their shows weeks ahead,
        // fill the undercards as the dates close in, and take anyone who has
        // left, retired or been suspended off the cards they were booked on.
        using (TickProbe.Phase("week/calendar")) ForwardCalendar.RunWeekly(world, after, _matchmaker, _events);

        // The weeks before a card have their own stories: camp injuries force
        // withdrawals (and short-notice saves), the press tours sell the big
        // fights, and any public bidding war over a star escalates.
        using (TickProbe.Phase("week/camp-withdrawals")) Storylines.RollCampWithdrawals(world, after, rng);
        using (TickProbe.Phase("week/press-tour")) PressTour.RunWeekly(world, after, rng);
        using (TickProbe.Phase("week/bidding-wars")) BiddingWars.RunWeekly(world, after, rng);

        using (TickProbe.Phase("week/events")) RunDueEvents(world, after, rng, report, runPlayerEvents);

        // Rival offers for the player's fighters on their last fight: answered,
        // timed out, or taken the day a window closes on a let-go one; and new
        // calls (no RNG stream: keyed hash rolls). Before the windows run, so a
        // closing window with an offer standing goes to the rival, not the market.
        using (TickProbe.Phase("week/offer-market")) report.OfferNeedsYou = OfferMarket.RunWeekly(world, after);

        // The player's deals that have been fought out: windows opened, the last
        // week warned, the run-out ones closed onto the open market (no RNG).
        using (TickProbe.Phase("week/deal-window")) DealWindow.RunWeekly(world, after);

        // The authored stories, told as the world earns them: text only (news and one accolade), no draws, nothing a
        // system decides on reads them. Before the digest so the week's paper has them. (The owners speak at the tick's end.)
        using (TickProbe.Phase("week/arcs")) Flavor.Arcs.RunWeekly(world, after);

        // The week's paper: one digest mail with the stories, the calendar,
        // and a prospect worth circling.
        using (TickProbe.Phase("week/digest")) Digest.Weekly(world, after);

        // Monthly: development, retirements, newgen intake, roster restocking.
        if (after.Month != before.Month)
        {
            // Development runs through the ROOM a fighter trains in (their camp),
            // with the player org's coaching staff stacking on top for their own
            // roster — capped so the two levers can't compound into inflation.
            var devPhase = TickProbe.Phase("month/development");
            double coach = world.Get(world.PlayerPromotion) is { } pp ? Org.StaffService.CoachGrowthMultiplier(pp) : 1.0;
            foreach (var f in world.Fighters.Values)
            {
                double mult = Camps.GrowthMultiplier(world, f)
                            * (f.Contract?.Promotion == world.PlayerPromotion ? coach : 1.0);
                // (Origins: a man in a one-art room grows in his own half of the game only; today's mode never asks.)
                FighterDevelopment.Advance(f, after, rng, Math.Min(mult, 1.35),
                    world.Mode == WorldMode.Origins && OriginsCamps.TrainsOneArt(world, f));
            }
            devPhase.Dispose();

            using (TickProbe.Phase("month/retirements")) report.Retired = Lifecycle.RollRetirements(world, after, rng);
            using (TickProbe.Phase("month/washouts")) report.Washouts += Lifecycle.RollWashouts(world, after, rng);   // (+=: a winless-wall exit this week feeds the intake too)
            // Intake tracks outflow so the population self-balances instead of
            // ballooning — and because washouts prune the failures EARLY while
            // the intake arrives green, the whole pool tilts young: a wide base
            // of low-fight-count kids, filtered hard by their records. The
            // growth baseline follows OPPORTUNITY: when a quarter of the sport
            // is already unsigned, fewer people turn pro (the unchecked
            // baseline grew the free-agent pool without bound).
            int actives = 0, unsigned = 0;
            foreach (var f in world.Fighters.Values)
            {
                if (f.Status != FighterStatus.Active || f.LocalTalent) continue;
                actives++;
                if (f.Contract is null) unsigned++;
            }
            int baseline = unsigned > actives / 4 ? 1 : NewgenBaseline;
            int intake = report.Retired + report.Washouts + baseline;
            // The birth of the sport grows its own (Origins: specialists from the countries with a scene,
            // on the month's own stream, at a young sport's pace - it takes the shared stream nothing).
            var newgenPhase = TickProbe.Phase("month/newgens");
            report.Newgens = world.Mode == WorldMode.Origins
                ? OriginsTalent.Intake(world, Math.Max(0, OriginsTalent.MonthlyIntake(report.Retired + report.Washouts, actives, OriginsTalent.TargetFor(world))
                                                          - OriginsTalent.TryoutDeduction(world, after)), after).Count   // (a deduction bigger than the month's intake loses the excess)
                : NewgenService.ForWorld(world).GenerateIntake(world, intake, rng).Count;
            newgenPhase.Dispose();

            // Expiring deals renew / get poached / hit the market (the player's own
            // are courted weekly by OfferMarket instead), orgs trim the fighters
            // they no longer want, then everyone fills their gaps.
            using (TickProbe.Phase("month/promises")) Promises.RunMonthly(world, after);  // promises made at the table: kept, broken, warned (no RNG; none in an AI world)
            using (TickProbe.Phase("month/lifers")) Lifers.RunMonthly(world, after);   // standing grievances wear lifers down (no RNG)
            using (TickProbe.Phase("month/expiries")) ContractLifecycle.ProcessExpiries(world, after);
            using (TickProbe.Phase("month/roster-cuts")) report.Cuts = RosterManagement.RunMonthly(world, after);
            using (TickProbe.Phase("month/free-agency")) report.FreeAgentSignings = FreeAgencyService.RunMonthly(world, after);

            // The scenes beyond the promotions: idle fighters take local fights,
            // and the wider combat-sports calendar (Olympics, world championships).
            using (TickProbe.Phase("month/local-stage")) LocalCircuit.RunMonthly(world, after, rng);   // staged now, fought on their dates (report.LocalFights counts them then)
            using (TickProbe.Phase("month/special-circuit")) SpecialCircuit.RunMonthly(world, after, rng);

            // Off-cage drama: feuds flare on social media, fresh beefs start, and
            // bad blood that can't be settled cools off instead of simmering forever.
            using (TickProbe.Phase("month/drama")) Storylines.MonthlyDrama(world, after, rng);
            using (TickProbe.Phase("month/superfight")) Storylines.MaybeSuperfight(world, after, rng);   // a dominant champ moves up: champ vs champ
            using (TickProbe.Phase("month/acquisitions")) Acquisitions.RunMonthly(world, after, rng);      // the market consolidates: a giant buys a bleeding rival
            using (TickProbe.Phase("month/decisions")) Decisions.RunMonthly(world, after, rng);         // the owner's desk: calls awaiting the player

            // And the warm side: friendships form (camp mates hardest) and deepen,
            // and head coaches take the room's best prospect under their wing.
            using (TickProbe.Phase("month/bonds")) Bonds.RunMonthly(world, after, rng);
            using (TickProbe.Phase("month/camps")) Camps.RunMonthly(world, after, rng);

            // A promotion that goes dark slips out of the conversation — its fame
            // fades a touch each month it doesn't put on a card. And a fighter left
            // on the shelf sours on the org that isn't using them.
            using (TickProbe.Phase("month/decay")) { DecayIdleOrgReputation(world, after); DecayNeglectedLoyalty(world, after); }

            // MMA interest decays toward each place's baseline, and a homegrown star
            // props up interest in their home region.
            using (TickProbe.Phase("month/interest")) Geography.MmaInterest.Tick(world);

            // Recurring income (sponsors, broadcast, merch), then keeping the lights on.
            using (TickProbe.Phase("month/revenue")) Finance.RevenueService.CollectMonthly(world, after);
            using (TickProbe.Phase("month/front-office")) Org.AiFrontOffice.RunMonthly(world, after);      // rivals set marketing budgets, retain & build talent
            using (TickProbe.Phase("month/marketing")) Org.MarketingService.RunMonthly(world, after);   // active fighter promo pushes grow draws + bill
            using (TickProbe.Phase("month/org-marketing")) Org.OrgMarketing.ChargeMonthly(world, after);    // bill every promotion's brand campaign
            using (TickProbe.Phase("month/camp-charges")) Camps.ChargeMonthly(world, after);               // bill camp stipends + team deals (loyalty back)
            using (TickProbe.Phase("month/overhead")) Finance.Ledger.ChargeMonthlyOverhead(world, after);

            // With the month's money settled, anyone past the debt ceiling folds.
            using (TickProbe.Phase("month/solvency")) Org.Solvency.RunMonthly(world, after);

            // A brand that hasn't run in months fades — prestige slips until it books again.
            using (TickProbe.Phase("month/standing")) Org.Standing.MonthlyDrift(world, after);

            // Offer eligible orgs a step up the ladder (player decides; AI promotes only
            // when it can afford the bigger stage, so it doesn't overextend and fold).
            using (TickProbe.Phase("month/ladder")) Org.PromotionLadder.RunMonthly(world, after);

            // Faces of the company: catch a lost face (crisis) and let AI orgs crown one.
            using (TickProbe.Phase("month/franchise")) Org.Franchise.RunMonthly(world, after);

            // The macro living world: crossover stars arrive, new promotions launch.
            using (TickProbe.Phase("month/world-events")) WorldEvents.RunMonthly(world, after, rng);

            // Nudge the player about expiring deals and the state of the books.
            using (TickProbe.Phase("month/mail")) Mail.MonthlyReview(world, after);

            // Owner objectives + year-end honours when the calendar rolls over.
            if (after.Year != before.Year)
            {
                if (world.Get(world.PlayerPromotion) is { } py)
                    Org.Objectives.Seed(py, new DateOnly(after.Year, 1, 1), new DateOnly(after.Year, 12, 31), world);
                using (TickProbe.Phase("month/year-end")) Storylines.YearEndAwards(world, after);
            }
            using (TickProbe.Phase("month/objectives")) Org.Objectives.Evaluate(world, after);

            // Refresh the cross-org and pound-for-pound rankings.
            using (TickProbe.Phase("month/rankings")) GlobalRankings.Recompute(world);
        }

        // The sport's own history (Origins): chapters fire as the world earns them, and on the first week
        // of a month the Backlash, rule reforms, new houses and scheduled arrivals move. Keyed rolls only:
        // it takes nothing from the week's stream, and today's mode never enters.
        if (world.Mode == WorldMode.Origins)
            using (TickProbe.Phase("week/origins-timeline")) OriginsTimeline.RunWeekly(world, after);

        // Whatever changed tonight comes off the calendar tonight, not next
        // week: the month's exits (expiries, cuts, retirements, sales, closures)
        // and the week's own (a belt passed on when a champion is suspended
        // after a card, a signing out of a bidding war).
        using (TickProbe.Phase("week/audit")) { ForwardCalendar.Audit(world, after); LocalCircuit.Audit(world); }

        // The week has moved the world: a rival offer's Desk call shows today's match
        // price (his last fight fought, his record, his people) — the number Match signs.
        using (TickProbe.Phase("week/refresh-desk")) OfferMarket.RefreshDesk(world);

        // The owners' words come LAST: the month's retirements, expiries, poachings and free-agent signings, and the
        // Origins timeline, post their news dated tonight, and the next pass's window starts after tonight.
        using (TickProbe.Phase("week/owner-voices")) Flavor.OwnerVoices.RunWeekly(world, after);

        return report;
    }

    // A promotion that hasn't run a card in this long starts to fade from the
    // public eye; each idle month past it costs a little standing.
    private const int IdleReputationDays = 50;

    private static void DecayIdleOrgReputation(World world, DateOnly date)
    {
        // When each promotion last staged a card.
        var lastEvent = new Dictionary<PromotionId, DateOnly>();
        foreach (var ev in world.Events.Values)
        {
            if (ev.Status != EventStatus.Completed) continue;
            if (!lastEvent.TryGetValue(ev.Promotion, out var d) || ev.Date > d)
                lastEvent[ev.Promotion] = ev.Date;
        }

        foreach (var promo in world.Promotions.Values)
        {
            if (promo.Defunct) continue;
            // A promotion that has never run yet hasn't built anything to lose.
            if (!lastEvent.TryGetValue(promo.Id, out var last)) continue;
            if (date.DayNumber - last.DayNumber >= IdleReputationDays)
                Geography.Reputation.DecayOrg(promo, 1);
        }
    }

    // A contracted fighter who hasn't been booked in this long starts to sour on
    // the org that's leaving them idle — set beyond a normal booking rotation, so
    // only genuine neglect (benched for months) erodes loyalty, not routine gaps.
    private const int LoyaltyNeglectDays = 120;

    internal static void DecayNeglectedLoyalty(World world, DateOnly date)
    {
        var lastFought = new Dictionary<FighterId, DateOnly>();
        foreach (var ev in world.Events.Values)
        {
            if (ev.Status != EventStatus.Completed) continue;
            foreach (var fight in ev.Card)
                foreach (var id in new[] { fight.RedCorner, fight.BlueCorner })
                    if (!lastFought.TryGetValue(id, out var d) || ev.Date > d) lastFought[id] = ev.Date;
        }

        foreach (var f in world.Fighters.Values)
        {
            if (f.Contract is not { } c || f.Status != FighterStatus.Active) continue;
            // Neglect is measured from when they were last AVAILABLE and unused —
            // not from their last bout. A star healing from injury or in age-scaled
            // post-fight recovery isn't being benched, so the clock only starts once
            // they're cleared to fight (ReadyToFightOn) or from the day they signed.
            int availableSince = lastFought.TryGetValue(f.Id, out var last) ? last.DayNumber : c.SignedOn.DayNumber;
            if (f.ReadyToFightOn is { } ready) availableSince = Math.Max(availableSince, ready.DayNumber);
            availableSince = Math.Max(availableSince, c.SignedOn.DayNumber);
            if (date.DayNumber - availableSince < LoyaltyNeglectDays) continue;
            // A lifer left on the shelf long enough to hold it against the org
            // (Contracts.Lifers' Benched grievance, from 180 days) is worn down
            // by that grievance instead — one bite a month, never two.
            if (Lifers.IsLifer(world, f)
                && Lifers.GrievanceOf(world, f, date)?.Kind == Lifers.GrievanceKind.Benched) continue;
            // How hard being benched bites is a matter of character: the restless
            // are already taking calls, the company man assumes there's a reason.
            // (A modifier on the existing decay, not a second drift — an
            // unconditional monthly nudge would be ±12 loyalty a year and would
            // swamp everything else the loyalty system does.)
            int bite = f.Temperament.Ambition.Value >= 70 ? 3
                     : f.Temperament.Ambition.Value <= 30 ? 1
                     : 2;
            f.Loyalty = Math.Max(0, f.Loyalty - bite);
        }
    }

    // Run every scheduled event whose date has arrived — AI cards booked this
    // tick and any the player has scheduled for now or earlier.
    private void RunDueEvents(World world, DateOnly asOf, SimRandom rng, WorldTickReport report, bool runPlayerEvents)
    {
        var due = world.Events.Values
            .Where(e => e.Status == EventStatus.Scheduled && e.Date <= asOf
                        && !LocalCircuit.IsLocalCard(e)                                  // the club shows run themselves (LocalCircuit.RunDue)
                        && (runPlayerEvents || e.Promotion != world.PlayerPromotion))   // player watches their own
            // The player's cards run first on their night, as they always did
            // when AI cards were created on the day (and so always had the
            // higher ids): an AI card announced weeks ago must not move the
            // player's card along the week's shared stream.
            .OrderBy(e => e.Date)
            .ThenBy(e => e.Promotion == world.PlayerPromotion ? 0 : 1)
            .ThenBy(e => e.Id.Value)
            .ToList();

        foreach (var ev in due)
        {
            // A fight night the player paused (PrepareFightNight) finishes from its own held stream, never
            // rolled again. Headless worlds never prepare one, so this is always false for them.
            if (TakePrepared(world, ev, out var held))
            {
                if (held is not null) FinishPrepared(world, ev, held, playByPlay: false, report);
                continue;
            }
            RunEventCore(world, ev, rng, playByPlay: false, report);
        }
    }

    /// <summary>
    /// Run one due event with the full match-day pipeline: fight-week pullouts,
    /// the card itself, injuries, and the storyline beats. Shared by the tick and
    /// the player's "run it live" path. Fight outcomes are seeded per-fight, so a
    /// live run produces exactly the same results the auto-advance would have.
    /// </summary>
    private void RunEventCore(World world, Event ev, SimRandom rng, bool playByPlay, WorldTickReport? report)
    {
        // A one-night bracket (Origins) is drawn and fought on the night: no pullouts or weigh-ins to run
        // first (its card is empty until the bracket fills it), then the same aftermath as any card.
        if (ev.Format == EventFormat.Tournament)
        {
            if (OriginsShows.RunTournament(world, ev, _engine)) AfterCard(world, ev, rng, report);
            return;
        }
        bool aiCard = IsAiCard(world, ev);
        if (!OpenCard(world, ev, aiCard)) return;
        RollFightWeek(world, ev, rng, aiCard, watch: null);
        FinishCard(world, ev, rng, aiCard, playByPlay, report);
    }

    private static bool IsAiCard(World world, Event ev) =>
        ev.Promotion != world.PlayerPromotion && world.Get(ev.Promotion) is not null;

    // Fight night opens: false (and the card is done with) when there is nothing booked on it.
    private static bool OpenCard(World world, Event ev, bool aiCard)
    {
        if (ev.Card.Count > 0) return true;
        // An announced AI card that lost everything is a collapse (standing
        // hit and a headline); an empty card nobody booked is a non-event.
        if (aiCard) ForwardCalendar.Collapse(world, ev, ev.Date);
        else ev.Status = EventStatus.Cancelled;
        return false;
    }

    // Fight week on a card that has bouts: the guard, the pullouts, (AI) the headliner restored, the weigh-ins.
    // The draws, in this order, are the event's stream's first; FightNightWatch only observes (the player's pause).
    private static void RollFightWeek(World world, Event ev, SimRandom rng, bool aiCard, FightNightWatch? watch)
    {
        // Fight night's last word on an AI card: only fighters signed to the
        // promotion (or its local filler), none retired, suspended or booked
        // elsewhere, and no belt on a bout it can't be on.
        var announcedMain = ev.Card[^1];
        using (TickProbe.Phase("events/guard")) ForwardCalendar.GuardAtRun(world, ev, watch is null ? null : watch.OnGuardPulled);
        watch?.AfterGuard();
        using (TickProbe.Phase("events/pullouts")) Storylines.RollPullouts(world, ev, ev.Date, rng, watch is null ? null : watch.OnPulledOut);
        // AI cards: only a main event that actually came off the card is replaced
        // at the top of the bill (an announced feud headliner stays above a belt).
        if (aiCard && ev.Card.Count > 0 && !ev.Card.Contains(announcedMain)) ForwardCalendar.RestoreHeadliner(world, ev);
        watch?.BeforeWeighIns();
        using (TickProbe.Phase("events/weight-misses")) Storylines.RollWeightMisses(world, ev, ev.Date, rng);   // weigh-in day: fines, catchweights, stripped champs
        watch?.AfterWeighIns();
    }

    // The card as fight week left it: cancelled (or collapsed) if nothing is left, else fought and its aftermath rolled.
    private void FinishCard(World world, Event ev, SimRandom rng, bool aiCard, bool playByPlay, WorldTickReport? report)
    {
        if (ev.Card.Count == 0)
        {
            // A promoted card that collapsed to nothing is a real black eye.
            if (aiCard) { ForwardCalendar.Collapse(world, ev, ev.Date); return; }
            ev.Status = EventStatus.Cancelled;
            if (world.Get(ev.Promotion) is { } collapsed) Org.Standing.OnCancelled(world, collapsed, ev);
            return;
        }
        // The card has stopped changing: an AI card's room fits the bout that actually headlines.
        if (aiCard) ForwardCalendar.FitRoomOnTheNight(world, ev);
        // ...and its draws sit on the main card as the public knows them tonight (the player orders his own bill).
        if (aiCard) RunningOrder.Arrange(world, ev);

        using (TickProbe.Phase("events/run")) _events.RunEvent(world, ev, playByPlay);
        using (TickProbe.Phase("events/after-card")) AfterCard(world, ev, rng, report);
    }

    /// <summary>A card's aftermath: injuries, storylines, bonds and camps, the player's other cards, the tally.</summary>
    private static void AfterCard(World world, Event ev, SimRandom rng, WorldTickReport? report)
    {
        int injuries;
        using (TickProbe.Phase("after/injuries")) injuries = InjuryModel.RollForEvent(world, ev, ev.Date, rng);
        using (TickProbe.Phase("after/storylines")) Storylines.AfterEvent(world, ev, ev.Date, rng);
        using (TickProbe.Phase("after/bonds")) Bonds.AfterEvent(world, ev, ev.Date);   // a bout between friends/family leaves a mark
        using (TickProbe.Phase("after/camps")) Camps.AfterEvent(world, ev, ev.Date);   // teammates colliding + a protégé's golden night
        // A belt that changed hands tonight may sit on a later card of the player's
        // without its champion: put his other cards right now, not at the next tick.
        if (ev.Promotion == world.PlayerPromotion) ForwardCalendar.AuditPlayerCards(world, ev.Date);

        if (report is not null)
        {
            report.EventsRun++;
            report.Fights += ev.Card.Count;
            report.Finishes += ev.Card.Count(f => f.Outcome is { } o && IsFinish(o.Method));
            report.Injuries += injuries;
        }
    }

    /// <summary>
    /// Run a scheduled event now (optionally with play-by-play), so the player can watch it or run it on the spot.
    /// If <see cref="PrepareFightNight"/> paused this card on this world, the night continues from where fight week
    /// left it, on the generator it held (fight week is never rolled twice); otherwise the whole night runs in one
    /// call on the event's keyed stream, exactly as it always has. A preparation whose card has since been cancelled,
    /// completed or removed is dropped and nothing runs.
    /// </summary>
    public void RunEventLive(World world, Event ev, bool playByPlay = true)
    {
        if (TakePrepared(world, ev, out var held))
        {
            if (held is not null) FinishPrepared(world, ev, held, playByPlay, report: null);
            return;
        }
        RunEventCore(world, ev, LiveStream(world, ev), playByPlay, report: null);
    }

    // The player's "run it live" stream: keyed to the world seed and the event, never the week's shared one.
    private static SimRandom LiveStream(World world, Event ev) =>
        new(SimRandom.Mix(world.RngSeed, 0xE0E0_0000UL ^ (ulong)ev.Id.Value));

    private static bool IsFinish(FightMethod m) => m is
        FightMethod.Knockout or FightMethod.TechnicalKnockout or
        FightMethod.SubmissionTap or FightMethod.TechnicalSubmission;
}
