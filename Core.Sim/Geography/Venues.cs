namespace MmaManager.Core.Sim.Geography;

/// <summary>
/// The buildings the sport fights in.
///
/// Every city on earth used to get the identical three rooms — "{City} Fight
/// Hall", "The {City} Forum", "{City} Arena" — which meant a poster from Osaka
/// and a poster from Lagos named the same venue, and ICF's storied New Year
/// dome show was staged in "Tokyo Arena". Named halls give each fight town its
/// own address: the sweaty club room a shoestring can afford, the mid-size
/// forum, and the big house the summit sells out.
///
/// All invented, like every other proper noun in the world — but invented to
/// sound like they've been there for fifty years.
/// </summary>
public static class Venues
{
    /// <summary>The three rooms in a named fight town, small to large.</summary>
    public static (string Hall, string Forum, string Arena) For(string city) =>
        Named.TryGetValue(city, out var v) ? v : ($"{city} Fight Hall", $"The {city} Forum", $"{city} Arena");

    /// <summary>
    /// One line of lore for a venue that has a story worth telling, by its name
    /// as <see cref="For"/> returns it. Null for the rest; text only, no effect on
    /// any roll. Lore says what the building is like, never what it has staged.
    /// </summary>
    public static string? LoreOf(string venueName) =>
        Lore.TryGetValue(venueName, out var line) ? line : null;

    /// <summary>
    /// The stadium-scale rooms, APPENDED after every city's three halls (<see cref="WorldMap.AddStadiums"/>): a few big
    /// markets whose arenas top out near 21,000 seats while the biggest houses want 28,000 on an ordinary night.
    /// A stadium is an occasion's room: an AI house books one only for a pay-per-view-tier night its crowd fills at least
    /// half of (<c>Booking.RoomFit</c>: its flagship, from the town's arena (<c>WorldMap.BiggestVenueIn</c>), and its
    /// superfights), and it is hired like one (<c>Booking.Financials.StadiumBuildOut</c>). Append-only: row order feeds venue ids.
    /// </summary>
    public static readonly IReadOnlyList<(string City, string Name, int Capacity)> Stadiums = new[]
    {
        ("Las Vegas", "The Mojave Bowl", 32_000),
        ("Los Angeles", "Coastline Stadium", 48_000),
        ("New York", "Palisades Field", 52_000),
        ("Mexico City", "Estadio Mexica", 64_000),
        ("Sao Paulo", "Estádio do Tamanduateí", 50_000),
        ("London", "Lighterman Stadium", 55_000),
        ("Paris", "Stade du Canal", 40_000),
        ("Seoul", "Hangang Riverside Stadium", 36_000),
        ("Shanghai", "Jade Bend Stadium", 60_000),
        ("Sydney", "Harbourside Stadium", 45_000),
        ("Johannesburg", "The Gold Reef Stadium", 42_000),
        ("Istanbul", "Seven Hills Stadium", 38_000),
    };

    /// <summary>Seats from which a room is a stadium, not one of a town's three traditional halls.</summary>
    public const int StadiumFloor = 25_000;

    private static readonly Dictionary<string, string> Lore =
        new(StringComparer.Ordinal)
        {
            ["The Sunrise Dome"] = "Tokyo's biggest room, and the one a nation books its New Year around. Matsuda's nine defenses hang from the rafters in banners nobody is allowed to dust.",
            ["The Chao Phraya Dome"] = "Bangkok's big house on the river, where the temple-fair kids come to see what they could become.",
            ["Arena Guanabara"] = "Rio's big room, where the street noise gets in whether or not the doors are open.",
            ["Arena Bandeirantes"] = "São Paulo's grand old arena, still hung with Cage Kings banners from the vale tudo days.",
            ["The Falcon Dome"] = "Abu Dhabi's biggest fight room, built to impress. It is still learning what a home crowd sounds like.",
            // The narratives pass: the small rooms the stories keep starting in.
            ["Kelly's Gym"] = "Chicago's sweat room: a corner gym with a ring bolted to the floor and a bell older than most of the people who have rung it.",
            ["The Bukom Room"] = "Accra's boxing quarter in one room, where the fans arrive early to argue about the undercard and stay late to argue about the verdict.",
            ["The Dockside"] = "A room below Table Mountain between a fish market and a shipping office, where the township arguments get sold tickets.",
            ["The Woolshed"] = "A converted wool store on the Sydney harbour, with a floor that still smells of lanolin and a bar that closes when the main event begins.",
            ["El Galpón de Boedo"] = "A Boedo warehouse with a ring and a balcony that sings; the PA man has been told to turn the crowd down and cannot win the argument.",
            ["O Barracão"] = "Rio's small room: a tin-roofed shed where the rain on the roof is the second announcer.",
            ["Källaren"] = "A vaulted cellar in Stockholm where the ferry crowds queue down the stairs, with a ceiling low enough that heavyweights stoop to come in.",
            ["Soi Nine Stadium"] = "A walled stadium behind a Bangkok market where the ring is rebuilt for each festival and the best seats are the ones nearest the music.",
            // The stadium rooms: appended after the arenas, one for the fight towns whose biggest houses outgrew them.
            ["The Mojave Bowl"] = "A sunken bowl in the desert outside Las Vegas, floodlit like a landing strip. The crowd arrives by shuttle and the walk in is half the show.",
            ["Coastline Stadium"] = "Los Angeles' open-air giant, where the sun is still on the ring at the walkout and the marine layer rolls in before the main event.",
            ["Palisades Field"] = "A riverside stadium across the water from Manhattan, built for football and happiest when a title is on the line. The skyline is the best seat in it.",
            ["Estadio Mexica"] = "Mexico City's concrete colossus, loud enough that the ring announcer hands the microphone to the crowd and waits.",
            ["Estádio do Tamanduateí"] = "São Paulo's river-valley stadium, a bowl of tiered concrete that fills from the top down and sings from the first bell.",
            ["Lighterman Stadium"] = "A steel-and-glass stadium on the old London docks. The roof closes for the big nights and the noise has nowhere to go.",
            ["Stade du Canal"] = "A stadium on Paris's northern canal, built for a continental final and kept busy since. Even with the roof open it holds the noise.",
            ["Hangang Riverside Stadium"] = "Seoul's riverside bowl, where the fan clubs arrive in matching colours and the chanting is choreographed down to the bar.",
            ["Jade Bend Stadium"] = "A Shanghai stadium on the river bend, the biggest room the sport has been offered in Asia. The lights are the first thing a visitor sees from the water.",
            ["Harbourside Stadium"] = "A Sydney stadium that looks out on the water. The southerly buster is the one opponent nobody has ever solved.",
            ["The Gold Reef Stadium"] = "A Johannesburg stadium that sits on the old mine dumps, with the thin air and the roar the Highveld is known for.",
            ["Seven Hills Stadium"] = "Istanbul's stadium on the ridge, a bowl that rings the ring with flags. The pre-fight drums start an hour before the doors do.",
        };

    private static readonly Dictionary<string, (string, string, string)> Named =
        new(StringComparer.Ordinal)
        {
            // North America
            ["Las Vegas"] = ("The Sandbox", "Silverline Hall", "The Monarch Grand Garden"),
            ["New York"] = ("The Boiler Room", "Hudson Armory", "Cathedral Square Garden"),
            ["Los Angeles"] = ("The Bell House", "Sunset Forum", "The Pacific Colosseum"),
            ["Chicago"] = ("Kelly's Gym", "The Stockyard", "Lakeshore Coliseum"),
            ["Toronto"] = ("The Icehouse", "Dominion Hall", "Maple Crown Arena"),
            ["Montreal"] = ("Salle Bercy", "Le Forum St-Laurent", "Le Grand Vieux-Port"),
            ["Mexico City"] = ("Arena Chica", "Palacio de los Puños", "El Coloso de Anáhuac"),

            // South America
            ["Sao Paulo"] = ("Ginásio da Vila", "Pavilhão Paulista", "Arena Bandeirantes"),
            ["Rio de Janeiro"] = ("O Barracão", "Ginásio da Lagoa", "Arena Guanabara"),
            ["Curitiba"] = ("O Galpão", "Pavilhão Araucária", "Arena do Pinhão"),
            ["Buenos Aires"] = ("El Galpón de Boedo", "Palacio Rivadavia", "Estadio del Plata"),
            ["Santiago"] = ("La Bodega", "Teatro Caupolicán Nuevo", "Arena Cordillera"),
            ["Bogota"] = ("El Cuadrilátero", "Palacio Muisca", "Coliseo El Dorado"),
            ["Lima"] = ("La Casona", "Coliseo Miraflores", "Gran Arena Pacífico"),

            // Europe
            ["London"] = ("The Bethnal Green Institute", "Ironmongers Hall", "The Empire Dome"),
            ["Manchester"] = ("The Ardwick Baths", "Cotton Exchange Hall", "Northern Powerhouse Arena"),
            ["Paris"] = ("La Cave", "Palais des Sports Vaugirard", "Le Grand Zénith"),
            ["Amsterdam"] = ("De Kelder", "Het Concertgebouw Sportpaleis", "Oranje Dome"),
            ["Stockholm"] = ("Källaren", "Kungshallen", "Nordkronan Arena"),
            ["Warsaw"] = ("Hala Mokotów", "Pałac Sportu", "Arena Wisła"),
            ["Moscow"] = ("Zal Number Four", "Dinamo Sports Palace", "The Krasny Dome"),

            // Asia
            ["Tokyo"] = ("Korakuen Basement", "Ryōgoku Hall", "The Sunrise Dome"),
            ["Seoul"] = ("Dongdaemun Gym", "Jangchung Hall", "Han River Dome"),
            ["Shanghai"] = ("The Bund Room", "Jing'an Sports Hall", "Pearl Tower Arena"),
            ["Bangkok"] = ("Soi Nine Stadium", "Rajadamnern New Hall", "The Chao Phraya Dome"),
            ["Manila"] = ("The Cockpit", "Araneta Hall", "Pearl of the Orient Arena"),
            ["Singapore"] = ("The Shophouse", "Kallang Hall", "Marina Bay Dome"),
            ["Mumbai"] = ("The Akhara", "Worli Sports Palace", "Gateway Arena"),

            // Oceania
            ["Sydney"] = ("The Woolshed", "Harbour Pavilion", "The Southern Cross Dome"),
            ["Melbourne"] = ("Festival Hall Annexe", "Flinders Pavilion", "Yarra Grand Arena"),
            ["Auckland"] = ("The Boatshed", "Ponsonby Hall", "Sky Tower Arena"),
            ["Brisbane"] = ("The Tin Shed", "Riverside Hall", "Sunstate Arena"),
            ["Perth"] = ("The Goldfields Room", "Swan Pavilion", "Indian Ocean Arena"),
            ["Adelaide"] = ("The Cellar", "Torrens Hall", "Festival State Arena"),
            ["Wellington"] = ("The Windbreak", "Cuba Street Hall", "Cook Strait Arena"),

            // Africa
            ["Johannesburg"] = ("The Reef Room", "Gold Exchange Hall", "Highveld Dome"),
            ["Lagos"] = ("The Yard", "Surulere Sports Hall", "Eko Grand Arena"),
            ["Cape Town"] = ("The Dockside", "Table Mountain Hall", "Cape Point Arena"),
            ["Nairobi"] = ("The Tin Roof", "Kasarani Hall", "Rift Valley Arena"),
            ["Accra"] = ("The Bukom Room", "Independence Hall", "Black Star Arena"),
            ["Casablanca"] = ("La Medina", "Palais Mohammedia", "Atlantique Arena"),
            ["Dakar"] = ("L'Arène Sablé", "Palais des Sports Dakar", "Teranga Grand Arena"),

            // Middle East
            ["Abu Dhabi"] = ("The Majlis Room", "Corniche Hall", "The Falcon Dome"),
            ["Dubai"] = ("The Warehouse District", "Creek Hall", "Skyline Grand Arena"),
            ["Riyadh"] = ("The Diriyah Room", "Kingdom Hall", "Desert Crown Arena"),
            ["Doha"] = ("The Souq Room", "Pearl Hall", "Al Bayt Grand Arena"),
            ["Manama"] = ("The Harbour Room", "Pearl Diver Hall", "Bahrain Bay Arena"),
            ["Amman"] = ("The Citadel Room", "Al-Hussein Hall", "Petra Grand Arena"),
            ["Istanbul"] = ("The Bosphorus Room", "Beşiktaş Hall", "Golden Horn Arena"),
        };
}
