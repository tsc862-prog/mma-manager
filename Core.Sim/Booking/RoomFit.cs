using MmaManager.Core.Model;

namespace MmaManager.Core.Sim.Booking;

/// <summary>
/// How an AI house in today's sport picks the room for a card in a given city: it reads the crowd the card will
/// draw off the box office's own model (<see cref="Financials.Demand"/>: the house's prestige and following in the
/// city and region, the headliners' popularity and pull, the belt, the feud, the market; all public facts, never
/// ability), then takes the room that nets the most at the door (<see cref="Financials.DoorNet"/>: the seats it can
/// sell against its rent and production) among the rooms that crowd fills to at least <see cref="MinFill"/>.
/// <para>The fill floor is there because a room is also a statement: a half-empty arena costs standing
/// (<c>Org.Standing</c> scores the fill), and the night's demand is an estimate. When the crowd fills no room that
/// far, the house takes the smallest room in town. Ties go to the smaller room, then the lower venue id. (A floor of
/// three quarters was tried first: a town's rooms jump from about 1,000 to 3,500 to 14,000 seats, so a Regional house
/// drawing 2,000-2,600 went back to the 1,000-seat hall, startups' gate per card fell by 30% and 51 Regional houses
/// went broke and were sold in 100 seeds x 5 years, against none on main.)</para>
/// <para>This replaced <c>WorldMap.PickVenueIn</c> for AI cards in today's mode. That estimate used a flat 900 for
/// the headliner and left out the market multipliers, so the giants sat in rooms half their crowd's size (the AFC's
/// mean room was 12,750 against 26,800 who wanted in). The player's house and Origins houses are never refitted here:
/// the player picks his own room, and Origins keeps its own rooms. The player's NEW card starts in this rule's room
/// and the Card Desk marks it (<see cref="PlayerBooking.FittedRoom"/>), but once his card has a room only he moves
/// it.</para>
/// <para>A stadium (<see cref="Financials.IsStadium"/>) is an OCCASION's room: only a card at pay-per-view tier or
/// above (<see cref="IsOccasion"/>) may be fitted to one. For an AI house that is its flagship night and a champ-vs-champ
/// superfight, both staged at its biggest tier (a National house's biggest tier is a Fight Night, so it never does);
/// an ordinary Fight Night stays in the arena even when it sells out (a sold-out arena is a top house's normal night).
/// A flagship keeps its town's biggest hall unless the town has a stadium its crowd fills and that nets more
/// (<see cref="RaiseTradition"/>). With stadium costs (<see cref="Financials.StadiumBuildOut"/>) a well-sold stadium
/// nets moderately more than the sold-out arena, so these nights add to a top house's year without running its bank
/// away (when any sold-out card could move up, the AFC's bank was 77% higher after fifteen years).</para>
/// </summary>
public static class RoomFit
{
    /// <summary>The least share of a room the night's crowd must fill for the house to book it (unless it fits no room that well).</summary>
    public const double MinFill = 0.5;

    /// <summary>
    /// Harness only (longsim shoesweep --old-rooms): a house the headless script runs as the player, kept on the
    /// player's default room (<c>WorldMap.PickVenueIn</c>) so a sweep can tell the world's effect on the climb apart
    /// from the script's own rooms. Never set by the game. (Per thread, as <c>FreeAgencyService.HarnessHandsOff</c>.)
    /// </summary>
    [ThreadStatic] public static PromotionId? HarnessOldRooms;

    /// <summary>Whether this house's cards are fitted here: an AI house in today's mode.</summary>
    public static bool AppliesTo(World world, Promotion promo) =>
        world.Mode != WorldMode.Origins && promo.Id != world.PlayerPromotion && promo.Id != HarnessOldRooms;

    /// <summary>
    /// Move <paramref name="ev"/> to the room its card fits in the city it is already in (an AI house in today's
    /// mode only; the card's own tier and headliner as they stand). Returns the room it left, or null if it stays.
    /// </summary>
    public static Venue? Refit(World world, Promotion promo, Event ev)
    {
        if (!AppliesTo(world, promo) || ev.VenueId is not { } current || world.Get(current) is not { } room) return null;
        if (Pick(world, ev, room.City) is not { } fit || fit.Id == current) return null;
        ev.VenueId = fit.Id;
        ev.Venue = fit.Name;
        if (world.Get(fit.City) is { } city) ev.Region = city.Region;
        return room;
    }

    /// <summary>
    /// The room in <paramref name="city"/> for <paramref name="ev"/> as it stands (main event known; the undercard
    /// does not move the crowd). Null when the city has no rooms. <paramref name="stadiums"/> false leaves the
    /// stadiums out whatever the tier (the player's default room: he books a stadium himself or not at all).
    /// </summary>
    public static Venue? Pick(World world, Event ev, CityId city, bool stadiums = true)
    {
        var rooms = world.Venues.Values.Where(v => v.City == city && (stadiums || !Financials.IsStadium(v)))
            .OrderBy(v => v.Id.Value).ToList();
        if (rooms.Count == 0) return null;
        // The night's own model. In the card's own city that is exactly what the box office will compute (the
        // clash with a rival's card that week included); in another city, the same card staged there.
        int demand = ev.VenueId is { } vid && world.Get(vid) is { } at && at.City == city
            ? Financials.Demand(world, ev)
            : Financials.DemandAt(world, ev, rooms[0]);
        return Choose(world, ev, rooms, demand);
    }

    /// <summary>
    /// Whether a card is an occasion a stadium may be booked for: pay-per-view tier or above. (An AI house stages only
    /// its flagship and its superfights there; the player sets his own card's tier.)
    /// </summary>
    public static bool IsOccasion(Event ev) => ev.Tier >= EventTier.Ppv;

    /// <summary>
    /// A flagship night (an AI house in today's mode) moves from its town's biggest hall
    /// (<see cref="Geography.WorldMap.BiggestVenueIn"/>, the tradition's address) up to a stadium in the same town when
    /// the night is an occasion (<see cref="IsOccasion"/>), its crowd fills the stadium to <see cref="MinFill"/> and
    /// the stadium nets more at the door; else it goes back to (or stays in) the hall. Never to a smaller room: the
    /// tradition keeps its big house. Returns the room it left, or null if it stays.
    /// </summary>
    public static Venue? RaiseTradition(World world, Promotion promo, Event ev)
    {
        if (!AppliesTo(world, promo) || ev.VenueId is not { } current || world.Get(current) is not { } room) return null;
        if (Geography.WorldMap.BiggestVenueIn(world, room.City) is not { } hall) return null;
        var rooms = new List<Venue> { hall };
        rooms.AddRange(world.Venues.Values.Where(v => v.City == room.City && Financials.IsStadium(v)).OrderBy(v => v.Id.Value));
        // (Choose falls back to the smallest room, the hall, when the crowd fills none of them to half.)
        var fit = rooms.Count == 1 ? hall : Choose(world, ev, rooms, Financials.Demand(world, ev)) ?? hall;
        if (fit.Id == current) return null;
        ev.VenueId = fit.Id;
        ev.Venue = fit.Name;
        if (world.Get(fit.City) is { } city) ev.Region = city.Region;
        return room;
    }

    /// <summary>
    /// The rule on its own: the best-netting room the crowd fills to <see cref="MinFill"/>, else the smallest. A stadium
    /// is a candidate only for an occasion (<see cref="IsOccasion"/>).
    /// </summary>
    internal static Venue? Choose(World world, Event ev, IReadOnlyList<Venue> rooms, int demand)
    {
        if (!IsOccasion(ev) && rooms.Any(Financials.IsStadium)) rooms = rooms.Where(v => !Financials.IsStadium(v)).ToList();
        var fills = rooms.Where(v => demand >= MinFill * v.Capacity).ToList();
        if (fills.Count == 0)
            return rooms.OrderBy(v => v.Capacity).ThenBy(v => v.Id.Value).FirstOrDefault();
        return fills
            .Select(v => (Room: v, Net: Financials.DoorNet(world, ev, v, demand)))
            .OrderByDescending(x => x.Net).ThenBy(x => x.Room.Capacity).ThenBy(x => x.Room.Id.Value)
            .First().Room;
    }
}
