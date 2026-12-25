using MmaManager.Core.Model;
using MmaManager.Core.Sim.Booking;
using MmaManager.Core.Sim.Rng;

namespace MmaManager.Core.Sim.Living;

/// <summary>Why a bout came off the player's card on fight night.</summary>
public enum LostBoutCause
{
    /// <summary>A corner was hurt in fight week (<see cref="Storylines.RollPullouts"/>).</summary>
    FightWeekInjury,
    /// <summary>The fight-night guard found a corner who can no longer fight it (retired, released, signed away, suspended...).</summary>
    Unavailable,
}

/// <summary>
/// One bout fight week took off the player's card. <see cref="Bout"/> is the bout as it was booked (it is no longer
/// on the card); <see cref="Stranded"/> is the corner left without an opponent (an unnamed local the guard pulled
/// against has already gone back to the scene, so may no longer exist in the world).
/// </summary>
public sealed class LostBout
{
    internal LostBout(Fight bout, FighterId outId, LostBoutCause cause, string reason, bool wasMainEvent, int billing,
        FightNightReport? night = null)
    {
        Night = night;
        Bout = bout;
        Out = outId;
        Stranded = bout.RedCorner == outId ? bout.BlueCorner : bout.RedCorner;
        Cause = cause;
        Reason = reason;
        WasMainEvent = wasMainEvent;
        Belt = bout.IsTitleFight ? bout.Title : null;
        BillingIndex = billing;
    }

    /// <summary>The night this bout was lost on: every man fight week took off that card stays off it (<see cref="FightNight.StandIns"/>).</summary>
    internal FightNightReport? Night { get; }
    public Fight Bout { get; }
    public FighterId Out { get; }
    public FighterId Stranded { get; }
    public LostBoutCause Cause { get; }
    /// <summary>"a training-camp injury", or the guard's words ("he retired", "he signed with ...").</summary>
    public string Reason { get; }
    /// <summary>It was the top of the bill as announced.</summary>
    public bool WasMainEvent { get; }
    /// <summary>The belt that was on this bout when it came off (null for a non-title bout).</summary>
    public TitleId? Belt { get; }
    /// <summary>Its place in the announced running order (0 = first prelim; the main event is the highest).</summary>
    public int BillingIndex { get; }
    /// <summary>The stand-in bout the player made of it at the pause (null while unanswered).</summary>
    public Fight? Replacement { get; internal set; }

    /// <summary>
    /// The bout the stranded corner is in now when the player has put him back on the card ANOTHER way - as the
    /// stand-in for a different lost bout - so this one is settled by his move and takes no stand-in of its own
    /// (null if he is not on the card, or if this bout was answered with its own <see cref="Replacement"/>).
    /// Read-only, draw-free.
    /// </summary>
    public Fight? StrandedRebooked(Event ev) =>
        Replacement is not null ? null
        : ev.Card.FirstOrDefault(f => f.RedCorner == Stranded || f.BlueCorner == Stranded);

    /// <summary>Answered with a stand-in, or settled because the stranded corner was booked into another lost bout.</summary>
    public bool IsSettled(Event ev) => Replacement is not null || StrandedRebooked(ev) is not null;
}

/// <summary>A corner who missed weight at the weigh-ins (<see cref="Storylines.RollWeightMisses"/>); the bout goes ahead.</summary>
public sealed record WeighInMiss(Fight Bout, FighterId Misser, FighterId Opponent, int CatchweightLbs, int OverByLbs,
    TitleId? TitleOffTheLine, bool ChampionStripped, Money Fine);

/// <summary>A bout still on the card whose belt the fight-night guard took off (its holder is not in it, or it is no longer the house's).</summary>
public sealed record BeltOffTheCard(Fight Bout, TitleId Belt);

/// <summary>
/// A short-notice name for a stranded corner, as the player's scouts see him (never the truth):
/// <see cref="ScoutedAbility"/> is <see cref="Scouting.ScoutingService.PerceivedAbility(World?, Promotion, Fighter)"/>.
/// <see cref="Purse"/> is what the night costs: a roster man's contract purse, or a free agent's one-fight
/// short-notice price (<see cref="Storylines.StandInPrice"/>, the same the AI pays). <see cref="KeepsBelt"/>: the
/// title stays on the line with him in the bout (the AI's rule: the champion out takes the belt off; a challenger's
/// stand-in keeps it only if ranked).
/// </summary>
public sealed record StandIn(Fighter Fighter, bool FreeAgent, Money Purse, int ScoutedAbility, bool KeepsBelt);

/// <summary>
/// What fight week did to the player's card (<see cref="WorldTick.PrepareFightNight"/>). The lists are what
/// happened; the live members (<see cref="WouldBeCancelled"/>, <see cref="Unanswered"/>, <see cref="Headliner"/>,
/// <see cref="Padding"/>) read the card as it stands now, so they follow the player's answers at the pause.
/// </summary>
public sealed class FightNightReport
{
    internal FightNightReport(Event ev, Fight? announcedMain, bool emptyBefore)
    {
        Event = ev;
        AnnouncedMain = announcedMain;
        EmptyBeforeFightWeek = emptyBefore;
    }

    public Event Event { get; }
    /// <summary>The top of the bill as booked, before fight week (null for a card with nothing on it).</summary>
    public Fight? AnnouncedMain { get; }
    /// <summary>The card had no bouts before fight week: it is cancelled when run, as it always was (no standing hit, nothing to rescue).</summary>
    public bool EmptyBeforeFightWeek { get; }

    internal readonly List<LostBout> LostList = new();
    internal readonly List<WeighInMiss> MissList = new();
    internal readonly List<BeltOffTheCard> BeltOffList = new();

    /// <summary>Bouts that came off the card, in the order they came off (the guard's first, then the pullouts).</summary>
    public IReadOnlyList<LostBout> Lost => LostList;
    /// <summary>Weigh-in misses (the bouts go ahead at a catchweight).</summary>
    public IReadOnlyList<WeighInMiss> WeightMisses => MissList;
    /// <summary>Belts the guard took off bouts that are still on the card.</summary>
    public IReadOnlyList<BeltOffTheCard> BeltsOff => BeltOffList;

    /// <summary>Fight week took the announced main event off the card.</summary>
    public bool MainEventLost => LostList.Any(l => l.WasMainEvent);
    /// <summary>A belt came off the card: a lost title bout, a title off the line at the scale, or the guard's.</summary>
    public bool BeltLost => LostList.Any(l => l.Belt is not null) || MissList.Any(m => m.TitleOffTheLine is not null) || BeltOffList.Count > 0;
    /// <summary>Anything at all for the player to hear about before the doors open.</summary>
    public bool AnythingHappened => LostList.Count > 0 || MissList.Count > 0 || BeltOffList.Count > 0;

    /// <summary>Lost bouts still open: not answered with a stand-in, and the stranded corner not already back on the card
    /// as another lost bout's stand-in (<see cref="LostBout.StrandedRebooked"/>).</summary>
    public IEnumerable<LostBout> Unanswered => LostList.Where(l => !l.IsSettled(Event));
    /// <summary>
    /// Run as it stands, the card would be CANCELLED: nothing is left on it (the house pads only a card that still has
    /// a bout). After fight week took bouts off, that is the cancellation with the standing hit
    /// (<see cref="Org.Standing.OnCancelled"/>); a stand-in for any lost bout saves the night.
    /// </summary>
    public bool WouldBeCancelled => Event.Status == EventStatus.Scheduled && Event.Card.Count == 0;
    /// <summary>The bout that tops the bill now (null if the card is empty).</summary>
    public Fight? Headliner => Event.Card.Count > 0 ? Event.Card[^1] : null;

    /// <summary>
    /// What the house will add to bring the card up to length when it runs, as it stands now (roster bouts by the
    /// house's scouts' read, then local-vs-local pairs for a small house: <see cref="FillerPreview.LocalPairs"/>).
    /// The same loop the night runs (<see cref="CardFiller.Preview"/>), draw-free; nothing for an empty card.
    /// </summary>
    public FillerPreview Padding(World world) => CardFiller.Preview(world, Event);
}

/// <summary>
/// Observes fight week on the player's card for <see cref="WorldTick.PrepareFightNight"/>: every hook reads the
/// world and records; none draws or changes the world (the pullout letter text aside, which is the player's mail).
/// </summary>
internal sealed class FightNightWatch
{
    private readonly World _world;
    private readonly Event _ev;
    private readonly List<Fight> _announced;
    private readonly Dictionary<Fight, TitleId?> _titleBeforeGuard;
    private Dictionary<Fight, (FighterId? MissBy, TitleId? Title, FighterId? Champ)>? _beforeWeighIns;
    public readonly FightNightReport Report;

    public FightNightWatch(World world, Event ev)
    {
        _world = world;
        _ev = ev;
        _announced = ev.Card.ToList();
        _titleBeforeGuard = _announced.ToDictionary(f => f, f => f.IsTitleFight ? f.Title : null, ReferenceEqualityComparer.Instance as IEqualityComparer<Fight>);
        Report = new FightNightReport(ev, _announced.Count > 0 ? _announced[^1] : null, _announced.Count == 0);
    }

    /// <summary>The bout's place in the announced running order (-1 for one that was not on it).</summary>
    public int BillingOf(Fight f) => _announced.IndexOf(f);

    // The guard took a bout off: recorded, and the letter (the bout and the local are already gone) is the one for a
    // card held at the doors - who could step in, if anyone - in place of the between-ticks "rebook from the event
    // screen" one. Null keeps the standard letter (never, here).
    public string? OnGuardPulled(Fight fight, FighterId outId, string reason)
    {
        var lost = new LostBout(fight, outId, LostBoutCause.Unavailable, reason,
            ReferenceEquals(fight, Report.AnnouncedMain), BillingOf(fight), Report);
        Report.LostList.Add(lost);

        var outF = _world.Get(outId);
        string body = $"{outF?.FullName ?? "A booked fighter"} is off {_ev.Name}: {reason}. ";
        body += _world.Get(lost.Stranded) is { } stay   // (an unfought local opponent has already gone: PullPlayerBout)
            ? AtTheDoors(lost, stay.FullName)
            : "The local opponent booked against him has gone back to the scene.";
        if (lost.WasMainEvent) body += " That was your main event.";
        if (_ev.Card.Count == 0) body += " Nothing else is left on the card: without a stand-in the show is called off at the door.";
        return outF is not null ? Contracts.Lifers.Gendered(outF, body) : body;
    }

    // What the player can still do about a lost bout before the doors open: the names worth a call (the pause's own
    // list, StandIns), a local for the stranded man, or nothing tonight.
    private string AtTheDoors(LostBout lost, string stay)
    {
        var names = FightNight.StandIns(_world, _ev, lost, 3)
            .Select(s => $"{s.Fighter.FullName} ({s.Fighter.Record}, {(s.FreeAgent ? "free agent" : "our roster")})")
            .ToList();
        bool local = FightNight.CanBookLocal(_world, _ev, lost);
        if (names.Count == 0 && !local)
            return $"Nobody is free to face {stay} on short notice right now: unless a name turns up before the doors open, the bout stays off the card.";
        string body = $"The bout with {stay} is off unless you find a short-notice replacement before the doors open";
        body += names.Count > 0 ? ": names worth a call — " + string.Join(" · ", names) + "." : ".";
        if (local) body += $" The local scene can also send {stay} an unnamed opponent.";
        return body;
    }

    public void AfterGuard()
    {
        foreach (var f in _ev.Card)
            if (_titleBeforeGuard.TryGetValue(f, out var t) && t is { } belt && !f.IsTitleFight)
                Report.BeltOffList.Add(new BeltOffTheCard(f, belt));
    }

    // A pullout: recorded, and the letter is the one for a card held at the doors (who could step in, if anyone), never
    // the one-call night's "that bout has been scrapped" before the player has answered.
    public string? OnPulledOut(Fight fight, Fighter outF)
    {
        var lost = new LostBout(fight, outF.Id, LostBoutCause.FightWeekInjury, outF.CurrentInjury?.Description ?? "a training-camp injury",
            ReferenceEquals(fight, Report.AnnouncedMain), BillingOf(fight), Report);
        Report.LostList.Add(lost);

        string body = $"{outF.FullName} is out of {_ev.Name} injured. "
                      + AtTheDoors(lost, _world.Get(lost.Stranded)?.FullName ?? "their opponent");
        if (lost.WasMainEvent) body += " That was your main event.";
        if (_ev.Card.Count == 0) body += " Nothing else is left on the card: without a stand-in the show is called off at the door.";
        return body;
    }

    public void BeforeWeighIns() =>
        _beforeWeighIns = _ev.Card.ToDictionary(f => f,
            f => (f.WeightMissBy, f.IsTitleFight ? f.Title : null,
                  f.IsTitleFight && f.Title is { } t ? _world.Get(t)?.CurrentChampion : null),
            ReferenceEqualityComparer.Instance as IEqualityComparer<Fight>);

    public void AfterWeighIns()
    {
        if (_beforeWeighIns is null) return;
        var promo = _world.Get(_ev.Promotion);
        foreach (var f in _ev.Card)
        {
            if (!_beforeWeighIns.TryGetValue(f, out var before) || before.MissBy is not null || f.WeightMissBy is not { } misser) continue;
            int catchweight = f.CatchweightLbs ?? WeightClasses.LimitLbs(f.WeightClass);
            var fine = promo is not null && _world.Get(misser)?.Contract is { } c && c.PursePerFight.Amount > 0
                ? new Money(Math.Round(c.PursePerFight.Amount * 0.2m)) : Money.Zero;   // RollWeightMisses' fine, as it was paid
            Report.MissList.Add(new WeighInMiss(f, misser, f.RedCorner == misser ? f.BlueCorner : f.RedCorner,
                catchweight, catchweight - WeightClasses.LimitLbs(f.WeightClass),
                before.Title, before.Title is not null && before.Champ == misser, fine));
        }
    }
}

/// <summary>The player's answers at a paused fight night: who could step in, and whether a local can.</summary>
public static class FightNight
{
    /// <summary>
    /// The short-notice names for a lost bout's stranded corner, roster first, then free agents, each by the
    /// player's scouts' read (id as the last word). The AI's pool (<see cref="Storylines.ReplacementPool"/>): same
    /// division as the stranded man, active and match-ready on the night (not injured, suspended or retired), not a
    /// local, not on a spent deal or in a bidding war, a free agent with three pro bouts; never anyone on this card,
    /// committed to another scheduled card or fought on another card tonight. Empty when the stranded corner is gone
    /// or can't fight, or the bout is settled (<see cref="LostBout.IsSettled"/>). The stranded corner of ANOTHER lost
    /// bout tonight is a fair name (he is free and in camp shape): booking him settles his own bout, which then takes
    /// no stand-in. The man OUT of any lost bout tonight never is (a released man the guard pulled is a free agent,
    /// but not this card's). Read-only and draw-free.
    /// </summary>
    public static IReadOnlyList<StandIn> StandIns(World world, Event ev, LostBout lost, int max = 8)
    {
        if (lost.IsSettled(ev) || world.Get(ev.Promotion) is not { } promo) return Array.Empty<StandIn>();
        if (world.Get(lost.Stranded) is not { } stay || !stay.IsMatchReady(ev.Date)) return Array.Empty<StandIn>();

        var booked = ForwardCalendar.Committed(world);
        foreach (var e in world.Events.Values)
            if (e.Status == EventStatus.Completed && e.Date == ev.Date)
                foreach (var f in e.Card) { booked.Add(f.RedCorner); booked.Add(f.BlueCorner); }
        booked.Add(lost.Out);
        // ...and nobody fight week took off this card tonight: a man the guard pulled because he is no longer under
        // contract is a free agent now, but he is not offered back as the stand-in for another lost bout on it.
        if (lost.Night is { } night)
            foreach (var other in night.LostList) booked.Add(other.Out);

        var list = new List<StandIn>();
        foreach (var c in Storylines.ReplacementPool(world, ev, lost.Bout, booked, lost.Stranded)
                     .OrderBy(c => c.Contract is null ? 1 : 0))   // stable: the pool's scouted order within each
        {
            if (list.Count >= max) break;
            bool fa = c.Contract is null;
            var purse = fa ? Storylines.StandInPurse(world, ev, c) : c.Contract!.PursePerFight;
            list.Add(new StandIn(c, fa, purse, Scouting.ScoutingService.PerceivedAbility(world, promo, c),
                Storylines.BeltRule(world, ev, lost.Bout, lost.Out, c, RankedOnceSigned(world, ev, c)).BeltStaysOn));
        }
        return list;
    }

    // A free agent signed for the night joins the first division he matches at the bottom of its rankings
    // (ContractLifecycle.Sign), which is ranked if it has fewer than eight names.
    private static bool RankedOnceSigned(World world, Event ev, Fighter c)
    {
        if (Storylines.Ranked(world, ev, c)) return true;
        if (c.Contract is not null || world.Get(ev.Promotion) is not { } promo) return false;
        if (world.Titles.Values.Any(t => t.CurrentChampion == c.Id)) return false;
        var div = promo.Divisions.FirstOrDefault(d => d.Matches(c));
        return div is not null && !div.Rankings.Contains(c.Id) && div.Rankings.Count < 8;
    }

    /// <summary>
    /// Can the stranded corner be given an unnamed local opponent? When he is the player's own man (signed, his deal
    /// live, match-ready) and either the man who fell out was a local or the house still books locals (City/Regional
    /// reach, <see cref="PlayerBooking.AddLocalBout"/>'s rule).
    /// </summary>
    public static bool CanBookLocal(World world, Event ev, LostBout lost)
    {
        if (lost.IsSettled(ev) || world.Get(ev.Promotion) is not { } promo) return false;
        if (world.Get(lost.Stranded) is not { LocalTalent: false } stay || stay.Contract?.Promotion != ev.Promotion
            || Contracts.DealWindow.OutOfDeal(world, stay) || !stay.IsMatchReady(ev.Date)) return false;
        bool outWasLocal = world.Get(lost.Out) is { LocalTalent: true };
        return outWasLocal || Org.OrgSizing.SizeOf(promo) <= OrgSize.Regional;
    }
}

/// <summary>A player's fight night paused between fight week and the card (in memory only).</summary>
internal sealed class PreparedNight
{
    public required World World { get; init; }
    public required Event Event { get; init; }
    public required SimRandom Rng { get; init; }
    public required FightNightReport Report { get; init; }
    public required bool Rolled { get; init; }
    public required FightNightWatch Watch { get; init; }
    // Stand-in bouts take the billing of the bout they replace.
    public readonly Dictionary<FightId, int> StandInBilling = new();
}

public sealed partial class WorldTick
{
    private World? _preparedWorld;
    private readonly Dictionary<EventId, PreparedNight> _prepared = new();

    /// <summary>
    /// Fight night on the player's card, in two steps with a pause between. This first step runs exactly the part of
    /// the night that comes before the card, in the same order and on the same keyed stream as
    /// <see cref="RunEventLive"/> (the fight-night guard, fight-week pullouts, the weigh-ins), and returns what it did
    /// to the card. The generator, in its state after those rolls, is held on this <see cref="WorldTick"/>, keyed by
    /// event; <see cref="RunEventLive"/> continues from it, so a player who answers nothing gets exactly the night the
    /// one-call <see cref="RunEventLive"/> gives. If the weekly tick reaches a paused card first, it finishes it from
    /// the same held generator (the event's keyed stream), not the week's shared stream the tick would otherwise use
    /// for that card - so it is the live night, never fight week rolled twice.
    /// <para>The contract. The pause is IN MEMORY ONLY: nothing is saved, and the world must not be saved, loaded or
    /// otherwise changed between the two steps except through the pause's own answers
    /// (<see cref="BookStandIn"/>, <see cref="BookLocalStandIn"/>). A save taken mid-pause would hold the rolled card
    /// without the held generator, and a reload would roll fight week again.</para>
    /// <para>Edge cases. Calling this again for the same event returns the same report and rolls nothing. Preparing
    /// on a different <see cref="World"/> object (a load) drops every preparation held for the old one. A card that
    /// is cancelled, completed or removed before the second step has its preparation dropped and nothing runs.
    /// There is no "un-prepare": once fight week is rolled, the night must be finished.</para>
    /// <para>Returns null (nothing held, nothing rolled) for a card this pause does not cover: not the player's, not
    /// scheduled, not in this world, or a one-night tournament (drawn on the night, it has no fight week). A card with
    /// nothing on it returns a report with <see cref="FightNightReport.EmptyBeforeFightWeek"/> and rolls nothing.</para>
    /// </summary>
    public FightNightReport? PrepareFightNight(World world, Event ev)
    {
        if (!ReferenceEquals(_preparedWorld, world)) { _prepared.Clear(); _preparedWorld = world; }
        if (_prepared.TryGetValue(ev.Id, out var held) && ReferenceEquals(held.Event, ev)) return held.Report;
        if (ev.Status != EventStatus.Scheduled || ev.Format == EventFormat.Tournament
            || ev.Promotion != world.PlayerPromotion || world.Get(ev.Promotion) is null
            || !world.Events.TryGetValue(ev.Id, out var stored) || !ReferenceEquals(stored, ev))
            return null;

        var rng = LiveStream(world, ev);
        var watch = new FightNightWatch(world, ev);
        bool rolled = ev.Card.Count > 0;   // an empty card opens and closes on the night (OpenCard), with no draw
        if (rolled) RollFightWeek(world, ev, rng, aiCard: false, watch);
        _prepared[ev.Id] = new PreparedNight { World = world, Event = ev, Rng = rng, Report = watch.Report, Rolled = rolled, Watch = watch };
        return watch.Report;
    }

    /// <summary>The report of this card's paused fight night, if one is held for this world (null otherwise).</summary>
    public FightNightReport? PreparedFightNight(World world, Event ev) => Pending(world, ev)?.Report;

    /// <summary>Tests only: the held generator's position (null if no pause is held), to prove an answer drew nothing.</summary>
    internal ulong? HeldStreamState(World world, Event ev) => Pending(world, ev)?.Rng.State;

    /// <summary>
    /// Answer a lost bout at the pause with one of <see cref="FightNight.StandIns"/>: a free agent signs a one-fight,
    /// non-exclusive deal at the short-notice price (as the AI's save does); the new bout takes the lost bout's place
    /// on the bill, its rounds and class, and the belt only under the AI's stand-in rule. It comes after the weigh-ins,
    /// so it has no scale to miss, and it draws nothing from the night's stream. False, with the reason, if there is
    /// no pause for this card, the bout is already answered, or the man is not (or no longer) a stand-in for it.
    /// </summary>
    public bool BookStandIn(World world, Event ev, LostBout lost, FighterId standIn, out string? error)
    {
        if (!CanAnswer(world, ev, lost, out var held, out error)) return false;
        var pick = FightNight.StandIns(world, ev, lost, int.MaxValue).FirstOrDefault(s => s.Fighter.Id == standIn);
        if (pick is null) { error = "He can't take this fight tonight."; return false; }
        var sub = pick.Fighter;
        if (pick.FreeAgent) Storylines.SignStandIn(world, ev, sub, ev.Date);
        var bout = Storylines.StandInBout(world, ev, lost.Bout, lost.Out, sub, out bool champOut, out bool stays);
        PutOnBill(held!, lost, bout);
        LocalCircuit.YieldTo(world, new[] { sub.Id });   // the short-notice call beats a club card
        string outName = world.Get(lost.Out)?.FullName ?? "A fighter";
        Storylines.PostStandInNews(world, ev, lost.Bout, sub, outName,
            lost.Cause == LostBoutCause.FightWeekInjury ? "" : $"{outName} {lost.Reason}. ", champOut, stays, ev.Date);
        return true;
    }

    /// <summary>
    /// Answer a lost bout at the pause with an unnamed local opponent for the stranded man
    /// (<see cref="FightNight.CanBookLocal"/>), minted by <see cref="LocalScene.CreateOpponent"/> on its own id-keyed
    /// stream, never the night's. The bout keeps the lost bout's place, rounds and class; no belt (a local is never
    /// ranked). False, with the reason, as <see cref="BookStandIn"/>.
    /// </summary>
    public bool BookLocalStandIn(World world, Event ev, LostBout lost, PrimaryStyle style, out string? error)
    {
        if (!CanAnswer(world, ev, lost, out var held, out error)) return false;
        if (!FightNight.CanBookLocal(world, ev, lost)) { error = "No local opponent can be booked for this bout."; return false; }
        var stay = world.Get(lost.Stranded)!;
        var local = LocalScene.CreateOpponent(world, world.Get(ev.Promotion), ev, style, stay.WeightClass, stay.Sex);
        var bout = Storylines.StandInBout(world, ev, lost.Bout, lost.Out, local, out _, out _);
        PutOnBill(held!, lost, bout);
        LocalCircuit.YieldTo(world, new[] { stay.Id });
        return true;
    }

    private bool CanAnswer(World world, Event ev, LostBout lost, out PreparedNight? held, out string? error)
    {
        error = null;
        held = Pending(world, ev);
        if (held is null) { error = "This card is not paused on fight night."; return false; }
        if (!held.Report.LostList.Contains(lost)) { error = "That bout did not come off this card tonight."; return false; }
        if (lost.Replacement is not null) { error = "That bout already has a stand-in."; return false; }
        if (lost.StrandedRebooked(ev) is not null)
        {
            error = $"{world.Get(lost.Stranded)?.FullName ?? "The stranded fighter"} is already back on the card.";
            return false;
        }
        return true;
    }

    // The stand-in bout goes where the lost one was billed (a replaced main event tops the bill again).
    private static void PutOnBill(PreparedNight held, LostBout lost, Fight bout)
    {
        var card = held.Event.Card;
        int Billing(Fight f) => held.StandInBilling.TryGetValue(f.Id, out var b) ? b : held.Watch.BillingOf(f);
        int at = card.Count(f => Billing(f) < lost.BillingIndex);
        card.Insert(at, bout);
        held.StandInBilling[bout.Id] = lost.BillingIndex;
        lost.Replacement = bout;
    }

    private PreparedNight? Pending(World world, Event ev) =>
        ReferenceEquals(_preparedWorld, world) && _prepared.TryGetValue(ev.Id, out var held) && ReferenceEquals(held.Event, ev)
        && ev.Status == EventStatus.Scheduled && world.Events.TryGetValue(ev.Id, out var stored) && ReferenceEquals(stored, ev)
            ? held : null;

    // True if a preparation was held for this event on this world (it is released either way); held is null when it
    // is stale (the card was cancelled, completed or removed meanwhile) and nothing should run.
    private bool TakePrepared(World world, Event ev, out PreparedNight? held)
    {
        held = null;
        if (_prepared.Count == 0) return false;
        if (!ReferenceEquals(_preparedWorld, world)) { _prepared.Clear(); _preparedWorld = null; return false; }
        if (!_prepared.Remove(ev.Id, out var entry)) return false;
        held = ReferenceEquals(entry.Event, ev) && ev.Status == EventStatus.Scheduled
               && world.Events.TryGetValue(ev.Id, out var stored) && ReferenceEquals(stored, ev) ? entry : null;
        return true;
    }

    private void FinishPrepared(World world, Event ev, PreparedNight held, bool playByPlay, WorldTickReport? report)
    {
        // An empty card rolled nothing: the night is what the one-call path does with it (OpenCard), on the untouched stream.
        if (!held.Rolled) { RunEventCore(world, ev, held.Rng, playByPlay, report); return; }
        FinishCard(world, ev, held.Rng, aiCard: false, playByPlay, report);
    }
}
