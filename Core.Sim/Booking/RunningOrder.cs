using MmaManager.Core.Model;

namespace MmaManager.Core.Sim.Booking;

/// <summary>
/// An AI house's running order below its main event: the bouts people will tune in for go up the card, so the
/// broadcast window (<see cref="Event.MainCardFights"/>, the top of the card) carries the house's draws and the
/// prelims carry the rest. Before this the undercard went in below the announced headliners in the order the
/// matchmaker CHOSE it (eliminators and the most idle first, so the earliest-chosen ran first), which had nothing to
/// do with who the public knows: a well-known man could open the prelims while unknowns filled the main card, where
/// he would have earned the screen's fame (Geography.BroadcastFame) and the full main-card popularity gain.
///
/// The rule, top of the card down: the main event stays where the house's own rules put it (the belt, the feud,
/// the network's star clause, an authored booking), and so does the bout second from the top. That bout is the
/// announced co-main (the feed named it, Living.ForwardCalendar.Announcement), or the main event the network moved
/// down for a bigger name (Living.ForwardCalendar.HeadlineForTheNetwork, which leaves it there), or a stand-in who
/// took either slot (Storylines.SaveBout replaces a bout in place). Held there, neither can fall to the prelims: every
/// broadcast window an AI house runs is five fights or more (MediaService.BroadcastWindow), so a star sorted to third
/// from the top is always on the main card. Below that: a belt first (a title fight never goes to the prelims), then
/// a bout between two signed men above one with local-scene filler in it, then the better-known man's popularity,
/// then the pair's combined popularity, then the fight id. Popularity and titles are public facts; nothing here
/// reads ability.
///
/// A card that had no co-main when its undercard went in (announced with a main event only, or whose co-main came
/// off before the fill, or an emptied card rebuilt from scratch) is sorted once with only the main event held
/// (<paramref name="holdCoMain"/> false, from ForwardCalendar.FillUndercards): its second bout was nobody's choice,
/// so the best draw takes the co-main, and is held there afterwards like an announced one.
///
/// Only positions change: nobody is added, removed or re-paired, and no bout's distance changes. Left alone: the
/// player's cards (his to order), a one-night bracket, the 1993 world (Origins books through its own shows).
/// Deterministic; draws nothing.
/// </summary>
public static class RunningOrder
{
    public static void Arrange(World world, Event ev, bool holdCoMain = true)
    {
        if (ev.Card.Count < 3 || ev.Promotion == world.PlayerPromotion || world.Mode == WorldMode.Origins) return;
        if (ev.Format != EventFormat.Card || ev.Status != EventStatus.Scheduled) return;
        if (world.Get(ev.Promotion) is null) return;

        // The top that stays put: the main event, and (unless nobody chose it) the bout second from the top.
        int fixedTop = holdCoMain ? 2 : 1;
        int movable = ev.Card.Count - fixedTop;
        if (movable < 2) return;

        int Pop(FighterId id) => world.Get(id)?.Intangibles.Popularity.Value ?? 0;
        bool Filler(Fight f) => world.Get(f.RedCorner)?.LocalTalent == true || world.Get(f.BlueCorner)?.LocalTalent == true;

        // Sorted best first, then laid out bottom up (the card runs first bout to last).
        var sorted = ev.Card.Take(movable)
            .OrderByDescending(f => f.IsTitleFight)
            .ThenBy(f => Filler(f))
            .ThenByDescending(f => Math.Max(Pop(f.RedCorner), Pop(f.BlueCorner)))
            .ThenByDescending(f => Pop(f.RedCorner) + Pop(f.BlueCorner))
            .ThenBy(f => f.Id.Value)
            .ToList();
        sorted.Reverse();
        for (int i = 0; i < movable; i++) ev.Card[i] = sorted[i];
    }
}
