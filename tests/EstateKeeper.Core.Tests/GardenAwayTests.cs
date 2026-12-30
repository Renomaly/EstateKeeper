using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>"What if I'm away for five days?" (Renomaly, 2026-12-27).</summary>
public class GardenAwayTests
{
    // The onion wilts after 24 hours and grows for 10 days.
    private const int ThavnairianOnion = 50;

    private static readonly DateTimeOffset Now = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(1, -3.0, -1, AwayFate.Grows)]
    [InlineData(1, -3.0, -26, AwayFate.LivesWatered)] // Without water before leaving, it would die after 22 hours.
    [InlineData(1, -9.8, -1, AwayFate.Ready)]
    [InlineData(5, -3.0, -1, AwayFate.Dies)]
    [InlineData(5, -8.5, -30, AwayFate.LivesWatered)] // Watered, it's ready before it could die.
    [InlineData(5, -9.0, -1, AwayFate.Ready)]
    public void Tells_what_becomes_of_a_crop(double days, double planted, double watered, AwayFate fate)
    {
        var garden = new Garden();
        var bed = garden.Planter(PlanterKind.Deluxe, 1).Beds[0];
        bed.Plant(Crops.Find(ThavnairianOnion)!, 0, Now.AddDays(planted));
        bed.Water(Now.AddHours(watered));

        var crop = Assert.Single(GardenAway.Of(new GardenPage(garden, Now, TimeZoneInfo.Utc, c => $"Crop {c.Id}"), Now.AddDays(days)));

        Assert.Equal(fate, crop.Fate);

        // Watered right before leaving, it lasts two days: one until it wilts and one more until it dies.
        Assert.Equal(fate == AwayFate.Dies ? Now.AddHours(48) : null, crop.WaterBy);
    }

    [Fact]
    public void Free_dead_and_ready_beds_are_no_worry()
    {
        var garden = new Garden();
        var beds = garden.Planter(PlanterKind.Deluxe, 1).Beds;
        beds[0].Plant(Crops.Find(ThavnairianOnion)!, 0, Now.AddDays(-11));
        beds[1].Plant(Crops.Find(ThavnairianOnion)!, 0, Now.AddDays(-5));
        beds[1].Water(Now.AddDays(-3));

        Assert.Empty(GardenAway.Of(new GardenPage(garden, Now, TimeZoneInfo.Utc, c => $"Crop {c.Id}"), Now.AddDays(9)));
    }
}
