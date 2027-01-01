using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>
/// The first cross that DalamudQA planted in the game (2026-12-28): Garlic and Voidrake for Ala Mhigan Mustard Seeds, in four
/// beds of a patch. The Voidrake is ready in half a day and the Garlic in five, so each is harvested in its turn.
/// </summary>
public class PlantedCrossTests
{
    private const int Voidrake = 78, Mustard = 24;

    private static readonly DateTimeOffset Start = new(2027, 1, 4, 11, 18, 0, TimeSpan.FromHours(11));
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("Sydney", TimeSpan.FromHours(11), "Sydney", "Sydney");
    private static readonly CropNames Names = new(c => $"Crop {c.Id}", c => $"Crops {c.Id}", c => $"Seeds {c.Id}");

    private static readonly Dictionary<uint, long> Prices = new()
    {
        [7737] = 10, [7736] = 10, [7735] = 15, [15856] = 280, [15855] = 132, [7764] = 2, [7765] = 127, [7766] = 1_444, [7738] = 1, [Soils.Potting] = 200, [7741] = 100, [7742] = 100, [7739] = 1,
    };

    private readonly Estate home = new() { Id = Guid.NewGuid(), Kind = EstateKind.FreeCompanyHouse, Garden = new() };
    private DateTimeOffset now = Start;

    private Planter Patch => home.Garden!.Planters[0];

    private static int Bags(uint item) => item != Crops.Find(Mustard)!.Seed && Prices.ContainsKey(item) ? 20 : 0;

    private static SeedOffer Offer(uint item) => Prices.TryGetValue(item, out var price) ? new(0, price) : new();

    // The four beds are planted within three minutes, in the order the plan says.
    private (CrossUse Use, CrossProgress Progress) Planted()
    {
        home.Garden!.Planter(PlanterKind.Deluxe, 1).Beds.ForEach(b => b.Clear(Start.AddHours(-1)));
        var asking = new CrossCourse([], [home], _ => 0, null, now).Asking(CrossTable.Known, new(Mustard, 1), CrossPatch.Of([home], now), Offer, long.MaxValue);
        var way = CrossWays.Of(asking).All.First(w => w.Kind != CrossWayKind.Buy && w.Strategy.Crosses[Mustard].Pair is var pair && (pair.One == Voidrake || pair.Other == Voidrake));
        CrossUse use = new() { Target = Mustard, Wanted = 1, StartedAt = now, Strategy = way.Strategy.Copy(), Limits = new() { Gil = 100_000, Each = 9_999, Homes = [home.Id], DoneBy = now.AddDays(100) } };
        CrossCourse Course() => new([use], [home], Bags, null, now);
        Course().Renew([], Offer, CrossTable.Known);
        foreach (var step in new CrossShares([use], [home], Bags, now, null).In(home, false).Steps)
        {
            now = now.AddSeconds(45);
            step.Planter.Plant(step.Bed.Number, step.Crop!, step.Soil, now);
            new CrossShares([use], [home], Bags, now, null).Observe(null);
        }

        return (use, new(use, [home], now));
    }

    [Fact]
    public void EachCropHasAHarvestOfItsOwn()
    {
        var (_, progress) = Planted();
        Assert.Equal(4, Patch.Beds.Count(b => b.Look == BedLook.Well));
        Assert.Null(progress.Next);
        Assert.Equal(2, progress.Growing.Count);
        Assert.Equal(Voidrake, progress.Growing[0].Parts.Single().Crop);
    }

    // It said "Ready Sat" beside "Tue 29 Dec" in the plan's header: the day of the Garlic.
    [Fact]
    public void TheCalendarSaysWhenTheFirstOfThemIsReady()
    {
        var (use, _) = Planted();
        string Says(DateTimeOffset at)
        {
            var calendar = CrossCalendar.Of([(use, new CrossProgress(use, [home], at))], [home], at, past: true);
            var span = CrossCalendar.Together(calendar.Lanes.Single(), TimeSpan.FromDays(2)).First(s => s.Kind == CrossSpanKind.Grows);
            Assert.Equal(2, span.Plantings.Count);
            Assert.True(span.First < span.To);
            return CrossCalendar.WordsOf(span, Names, new(at, Zone))[0];
        }

        Assert.Equal("First ready Tue", Says(now));
        Assert.Equal("Ready", Says(now.AddHours(14)));
    }

    // Beds 1 and 3 said "Stays", without their soil and their place in the order.
    [Fact]
    public void AllThatWasPlantedShowsWithItsSoil()
    {
        var shown = Planted().Progress.Shown!;
        var beds = Patch.Beds.Where(b => b.Look == BedLook.Well).Select(b => b.Number).ToList();
        Assert.Equal([1, 2, 3, 4], beds);
        Assert.Equal(beds, shown.Order(PlanterKind.Deluxe).Where(t => !t.Temporary).Select(t => t.Bed));
        Assert.All(beds, b => Assert.Equal(Patch.Beds[b - 1].Crop, shown.CropOf(b)!.Id));
        Assert.All(beds, b => Assert.Equal(Patch.Beds[b - 1].Soil, shown.SoilOf(b)));
        Assert.Equal([Soils.Potting], beds.Select(shown.SoilOf).Where(s => s == Soils.Potting));

        // Three of them have something beside them to cross with.
        Assert.Equal(3, shown.UpTo);
    }

    // A player who finds the crops hours later can't know when they were watered, and the game never says.
    [Fact]
    public void WhoDidntSeeThePlantingGetsASafeTimeAndTheReason()
    {
        var at = Start.AddHours(4).AddMinutes(17);
        Garden found = new();
        var garlic = found.Planter(PlanterKind.Deluxe, 1).Beds[0];
        garlic.See(BedLook.Well, Crops.Find(21), at);
        Assert.Equal(BedState.Growing, BedReading.Of(garlic, at).State);
        Assert.Equal(at.AddDays(1) - Bed.GameUpdate, BedReading.Of(garlic, at).WaterBy);

        var water = Fact("Water");
        Assert.Equal(("Water by tomorrow, 2 PM", GardenPage.SafeTime), (water.Text.Words, water.Why));
        Assert.Equal(GardenPage.LatestTime, Fact("Ready").Why);

        // One watering, and the rest is counting.
        garlic.Water(at);
        Assert.Equal((at.AddHours(48), at.AddHours(48) + Bed.GameUpdate), (BedReading.Of(garlic, at).WiltsFrom, BedReading.Of(garlic, at).WiltsAt));
        Assert.Null(Fact("Water").Why);

        BedFact Fact(string name)
        {
            GardenPage page = new(found, at, Zone, Names.One);
            return page.FactsOf(page.Spots[0]).Single(f => f.Name == name);
        }
    }
}
