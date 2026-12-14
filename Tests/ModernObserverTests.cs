using MmaManager.Core.Model;
using MmaManager.Core.Sim.Booking;
using MmaManager.Core.Sim.Living;

namespace MmaManager.Tests;

/// <summary>
/// Watching today's sport (New Game > Watch the sport, <see cref="WorldBuilder.Options.ModernObserver"/>): the world
/// is today's with no house of the player's, every designed house is the AI's (front office, face, opening
/// calendar), it ticks, and it saves and loads back as the same kind of world. Cheap: weeks, not years.
/// </summary>
public class ModernObserverTests
{
    [Fact]
    public void ModernObserver_BuildsTodaysWorldWithNoPlayerHouse()
    {
        var world = new WorldBuilder().Build(WorldBuilder.Options.ModernObserver(42));

        Assert.Equal(WorldMode.Modern, world.Mode);
        Assert.False(world.HasPlayer);
        Assert.DoesNotContain(world.Promotions.Values, p => p.IsPlayerControlled);
        // Built as the AI's, the AFC included (the slot a player world hands the player).
        var afc = world.Promotions.Values.Single(p => p.Abbreviation == "AFC");
        Assert.NotEmpty(afc.Staff);
        Assert.NotNull(afc.FaceOfCompany);
        Assert.Contains(world.Events.Values, e => e.Promotion == afc.Id && e.Status == EventStatus.Scheduled);
    }

    [Fact]
    public void ModernObserver_TicksAndRoundTripsAsAWatcher()
    {
        var world = new WorldBuilder().Build(WorldBuilder.Options.ModernObserver(7));
        var tick = new WorldTick();
        for (int w = 0; w < 4; w++) tick.AdvanceWeek(world);
        Assert.Contains(world.Events.Values, e => e.Status == EventStatus.Completed && e.Date > world.StartDate);

        var path = Path.Combine(Path.GetTempPath(), $"modern-observer-{Guid.NewGuid():N}.db");
        try
        {
            MmaManager.Persistence.SaveGame.Save(world, path);
            var loaded = MmaManager.Persistence.SaveGame.Load(path);
            Assert.Equal(WorldMode.Modern, loaded.Mode);
            Assert.False(loaded.HasPlayer);
            Assert.DoesNotContain(loaded.Promotions.Values, p => p.IsPlayerControlled);
            Assert.Equal(world.CurrentDate, loaded.CurrentDate);
            tick.AdvanceWeek(loaded);   // and it keeps going
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
