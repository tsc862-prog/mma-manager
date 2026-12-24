using System.Globalization;
using MmaManager.Core.Model;
using MmaManager.Core.Sim.Booking;
using MmaManager.Core.Sim.Finance;

namespace MmaManager.Tests;

/// <summary>
/// The post-show mail for a missed partner clause says what the card delivered next to the target
/// ("average fight rating 41.9 against their 42+"), and a miss can never read as on the line.
/// </summary>
public class DealComplianceMissTests
{
    [Theory]
    [InlineData(41.96, "41.9")]
    [InlineData(45.0, "45")]
    [InlineData(39.44, "39.4")]
    [InlineData(39.0001, "39")]
    public void RatingText_CutsToATenth_NeverRoundsUp(double rating, string shown) =>
        Assert.Equal(shown, DealCompliance.RatingText(rating));

    [Fact]
    public void AMissedQualityClause_ShowsTheCardsAverage_AndNeverReadsAsAPass()
    {
        var world = new WorldBuilder().Build(new WorldBuilder.Options { Seed = 7 });
        // A finished card whose average rounds UP to a whole number: the clause set at that number is
        // missed, and the shown figure must still sit under it.
        var (ev, avg) = world.Events.Values
            .Where(e => e.Status == EventStatus.Completed)
            .OrderBy(e => e.Id.Value)
            .Select(e => (Ev: e, Avg: DealCompliance.CardAverage(e)))
            .Where(x => x.Avg is { } a && a - Math.Floor(a) >= 0.5)
            .Select(x => (x.Ev, x.Avg!.Value))
            .First();
        int target = (int)Math.Ceiling(avg);
        // the naive rounding would have read "target against target+" (away from zero: an exact .5 rounds up too)
        Assert.Equal(target, (int)Math.Round(avg, MidpointRounding.AwayFromZero));
        var req = new DealRequirement(DealRequirementKind.MinCardQuality, target);
        Assert.False(DealCompliance.Meets(world, ev, req));

        string text = DealCompliance.DescribeMiss(world, ev, req);
        Assert.StartsWith("average fight rating ", text);
        Assert.EndsWith($"against their {target}+", text);
        string shown = text["average fight rating ".Length..text.IndexOf(" against", StringComparison.Ordinal)];
        Assert.Equal(DealCompliance.RatingText(avg), shown);
        Assert.True(double.Parse(shown, CultureInfo.InvariantCulture) < target, $"'{text}' reads as a pass");

        // A clause that was met, or one with no figure to show, reads as on the term sheet.
        var easy = new DealRequirement(DealRequirementKind.MinCardQuality, 1);
        Assert.Equal(DealCompliance.Describe(easy), DealCompliance.DescribeMiss(world, ev, easy));
    }

    [Fact]
    public void AMissedHouseClause_ShowsTheAttendance()
    {
        var world = new WorldBuilder().Build(new WorldBuilder.Options { Seed = 7 });
        var ev = world.Events.Values.Where(e => e.Status == EventStatus.Completed).OrderBy(e => e.Id.Value).First();
        ev.Financials ??= new EventFinancials { Attendance = 2350 };   // (the back-dated history keeps no box office)
        var req = new DealRequirement(DealRequirementKind.MinAttendance, ev.Financials!.Attendance + 1000);
        Assert.False(DealCompliance.Meets(world, ev, req));
        Assert.Equal($"{ev.Financials.Attendance:N0} through the door against their {req.Threshold:N0}+",
            DealCompliance.DescribeMiss(world, ev, req));
    }
}
