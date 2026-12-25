using MmaManager.Core.Model;
using MmaManager.Core.Sim.Booking;
using MmaManager.Core.Sim.Living;

namespace MmaManager.Tests;

/// <summary>
/// A DAY-ONE founded world (the start screen's path, <see cref="WorldBuilder.Options.Founding"/>) pinned whole: the
/// strict world digest (<see cref="TickIdentityTests.Digest"/>) at build and after six weeks, one world whose founder runs
/// the women's divisions and one built without women. <see cref="TickIdentityTests"/> pins the index-player and all-AI
/// worlds only, so before this nothing in CI held the founded start still.
/// Captured on world/founding-hardening and checked equal, key by key, to the same digests computed on a
/// <c>git archive</c> export of 6871bd5 (main before PR #112 moved the day-one founding onto
/// <see cref="WorldBuilder.OpenPlayerHouse"/>): the mid-game founding left the day-one founding exactly as it was.
/// Recaptured on db/big-venues: twelve stadium rooms are added at build (after history, so no other id moves), so the
/// day-one digest moves in all four keys (w0 holds the new venue rows; w6 carries them; no stadium night is booked in six
/// weeks). Recaptured again on 51d0c8b (two stadiums renamed; the hire hashes the name). w0 equals CI's value; w6
/// captured with FOUNDED_IDENTITY_OUT on the branch.
/// When the sim changes ON PURPOSE, recapture: set FOUNDED_IDENTITY_OUT to a file path and run this class.
/// Recaptured on world/stars-main-card (an AI card's running order below its main event, Booking.RunningOrder: no draw,
/// no field). All four keys move. w0 moves already at build: the day-one calendar (ForwardCalendar.SeedOpening) fills the
/// close undercards and now sorts them, so the order of Event.Card differs (same bouts). w6 moves as in TickIdentityTests:
/// the draws fight on the main card and the fight-week rolls walk the card in its new order. The w0 values were read from
/// the CI failure log; the w6 values were recaptured locally with FOUNDED_IDENTITY_OUT (the local w0 matched CI exactly).
/// Recaptured again after review (the co-main held, the running order before the network, and day one's undercard
/// fill posting no network news, as the rest of SeedOpening posts nothing): w0 from the CI failure log, w6 locally
/// (the local w0 matched CI again).
/// Recaptured on top of main d0a4fe1 (twelve stadiums) for world/stars-main-card at d1e9109 (sticky main-card places,
/// and a belt main event that yields only to a belt): all four keys, locally with FOUNDED_IDENTITY_OUT, w0 checked
/// against the CI failure log.
/// Recaptured on engine/final-exchange-clock (a finish in the bell exchange is stamped inside the round): both w6 keys
/// move only because the digest holds FightOutcome.EndTimeSeconds; with that field left out, both equal main 591b115.
/// The w0 keys never move. Captured locally with FOUNDED_IDENTITY_OUT.
/// </summary>
public class FoundedWorldIdentityTests
{
    private static readonly Dictionary<string, string> Expected = new(StringComparer.Ordinal)
    {
        ["founded-womens-31-w0"] = "3604AA33B1F1B376440D",    // 2026-01-01, 6216 fighters
        ["founded-womens-31-w6"] = "397744301802F848E49E",    // 2026-02-12, 3924 events, 6321 fighters
        ["founded-menonly-32-w0"] = "13F482F8CB834620CE21",   // 2026-01-01, 5055 fighters
        ["founded-menonly-32-w6"] = "F5F74CA57BC6A5811268",   // 2026-02-12, 3563 events, 5159 fighters
    };

    public static IEnumerable<object[]> Cases() => new[] { "founded-womens-31", "founded-menonly-32" }.Select(k => new object[] { k });

    [Theory]
    [MemberData(nameof(Cases))]
    public void DayOneFoundedWorld_IsPinned(string key)
    {
        var parts = key.Split('-');
        bool women = parts[1] == "womens";
        var world = new WorldBuilder().Build(new WorldBuilder.Options
        {
            Seed = ulong.Parse(parts[2]),
            IncludeWomensDivisions = women,
            Founding = new WorldBuilder.FoundingSpec
            {
                Name = "Harbour Lights Fighting", Abbreviation = "HLF", Region = Region.NorthAmerica, HomeCityName = "Toronto",
                Prestige = 8, StartingBalance = new Money(100_000m),
                Divisions = new[] { WeightClass.Lightweight, WeightClass.Welterweight },
            },
        });
        Assert.True(world.HasPlayer);
        Assert.Equal(women, world.Get(world.PlayerPromotion)!.Divisions.Any(d => d.Sex == Sex.Female));

        var got = new List<(string Key, string Digest, string Note)>
        {
            ($"{key}-w0", TickIdentityTests.Digest(world), $"{world.CurrentDate:yyyy-MM-dd}, {world.Fighters.Count} fighters"),
        };
        new WorldTick().AdvanceWeeks(world, 6);
        got.Add(($"{key}-w6", TickIdentityTests.Digest(world), $"{world.CurrentDate:yyyy-MM-dd}, {world.Events.Count} events, {world.Fighters.Count} fighters"));

        string? outPath = Environment.GetEnvironmentVariable("FOUNDED_IDENTITY_OUT");
        if (outPath is not null)
        {
            foreach (var (k, d, note) in got)
                File.AppendAllText(outPath, $"        [\"{k}\"] = \"{d}\",   // {note}\n");
            return;
        }
        foreach (var (k, d, _) in got)
            Assert.True(Expected[k] == d, $"{k}: expected {Expected[k]}, got {d}");
    }
}
