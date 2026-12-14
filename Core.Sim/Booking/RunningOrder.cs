using MmaManager.Core.Model;

namespace MmaManager.Core.Sim.Booking;

/// <summary>
/// An AI house's running order: the bouts people will tune in for go on the main card, so the broadcast window
/// (<see cref="Event.MainCardFights"/>, the top of the card) carries the house's draws and the prelims carry the rest.
/// Before this the undercard went in below the announced headliners in the order the matchmaker CHOSE it (eliminators
/// and the most idle first, so the earliest-chosen ran first), which had nothing to do with who the public knows: a
/// well-known man could open the prelims while unknowns filled the main card, where he would have earned the screen's
/// fame (Geography.BroadcastFame) and the full main-card popularity gain.
///
/// The rule, top of the card down:
/// <list type="number">
/// <item>The main event and the bout second from the top stay where they are. Second from the top is the announced
/// co-main, or the main event the network moved down (Living.ForwardCalendar.HeadlineForTheNetwork leaves it there),
/// or a stand-in who took either slot (Storylines.SaveBout replaces a bout in place).</item>
/// <item>MAIN-CARD MEMBERSHIP IS STICKY. A bout that is inside the broadcast window when a pass begins stays inside it:
/// it may be reordered among the window's other places, never moved out. So an announced co-main pushed to third by
/// the network, or a main event pushed down by two network moves, is still on the main card on the night. Only bouts
/// outside the window (a fresh undercard, the prelims) compete, and only for places nobody holds: at a card's first
/// fill the window holds just the announced top two, so the rest of it goes to the best draws; afterwards a place
/// opens only when a window bout comes off the card (the best prelim bout then moves up). The network only ever
/// lifts a bout that is already inside the window, so it cannot change who is on the main card either.</item>
/// <item>Each side is sorted the same way: a belt first, then a bout between two signed men above one with
/// local-scene filler in it, then the better-known man's popularity, then the pair's combined popularity, then the
/// fight id. Popularity and titles are public facts; nothing here reads ability.</item>
/// </list>
/// The window is the house's broadcast window (MediaService.BroadcastWindow: five fights or more for every AI house
/// on television, so third from the top is always on it); a house nobody airs fights its whole card as the main card.
/// A card that had no co-main when its undercard went in (announced with a main event only, or whose co-main came off
/// before the fill, or an emptied card rebuilt from scratch) is sorted with only the main event held
/// (<c>holdCoMain</c> false): its second bout was nobody's choice, so the best draw takes it.
///
/// Only positions change: nobody is added, removed or re-paired, and no bout's distance changes. Left alone: the
/// player's cards (his to order), a one-night bracket, the 1993 world (Origins books through its own shows).
/// Deterministic; draws nothing.
/// </summary>
public static class RunningOrder
{
    /// <summary>The broadcast window this card is fought under (the whole card when nobody airs the house).</summary>
    public static int Window(World world, Event ev) =>
        world.Get(ev.Promotion) is { } promo && Finance.MediaService.BroadcastWindow(promo) is { } w
            ? Math.Min(ev.Card.Count, w) : ev.Card.Count;

    /// <summary>The bouts inside the window right now: the top <see cref="Window"/> of the card.</summary>
    public static List<Fight> WindowNow(World world, Event ev) => ev.Card.Skip(ev.Card.Count - Window(world, ev)).ToList();

    /// <summary>
    /// Order the card. <paramref name="members"/> are the bouts that hold a main-card place going into this pass
    /// (default: the window as the card stands); <c>FillUndercards</c> passes the window as it stood before it
    /// inserted the undercard, so the fresh bouts compete for the open places rather than inherit them.
    /// </summary>
    public static void Arrange(World world, Event ev, bool holdCoMain = true, IReadOnlyCollection<Fight>? members = null)
    {
        if (ev.Card.Count < 3 || ev.Promotion == world.PlayerPromotion || world.Mode == WorldMode.Origins) return;
        if (ev.Format != EventFormat.Card || ev.Status != EventStatus.Scheduled) return;
        if (world.Get(ev.Promotion) is null) return;

        int fixedTop = holdCoMain ? 2 : 1;
        int window = Window(world, ev);
        var held = new HashSet<Fight>(members ?? WindowNow(world, ev), ReferenceEqualityComparer.Instance);
        var top = ev.Card.Skip(ev.Card.Count - fixedTop).ToList();
        var rest = ev.Card.Take(ev.Card.Count - fixedTop).ToList();
        int places = Math.Max(0, window - fixedTop);

        int Pop(FighterId id) => world.Get(id)?.Intangibles.Popularity.Value ?? 0;
        bool Filler(Fight f) => world.Get(f.RedCorner)?.LocalTalent == true || world.Get(f.BlueCorner)?.LocalTalent == true;
        List<Fight> Best(IEnumerable<Fight> bouts) => bouts
            .OrderByDescending(f => f.IsTitleFight)
            .ThenBy(f => Filler(f))
            .ThenByDescending(f => Math.Max(Pop(f.RedCorner), Pop(f.BlueCorner)))
            .ThenByDescending(f => Pop(f.RedCorner) + Pop(f.BlueCorner))
            .ThenBy(f => f.Id.Value)
            .ToList();

        // Who has a main-card place: the bouts that held one, then the best of the rest for any place left open.
        // (More holders than places only when the window narrowed since, a media deal changing: the best keep theirs.)
        var main = Best(rest.Where(held.Contains));
        var prelims = Best(rest.Where(f => !held.Contains(f)));
        if (main.Count > places) { prelims = Best(prelims.Concat(main.Skip(places))); main = main.Take(places).ToList(); }
        else if (main.Count < places)
        {
            int open = places - main.Count;
            main = Best(main.Concat(prelims.Take(open)));
            prelims = prelims.Skip(open).ToList();
        }

        // Laid out bottom up: the prelims, worst first; then the main card below the held top.
        prelims.Reverse();
        main.Reverse();
        ev.Card.Clear();
        ev.Card.AddRange(prelims);
        ev.Card.AddRange(main);
        ev.Card.AddRange(top);
    }
}
