using System.Text.Json;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Core.Tests;

public sealed class GardenCorrectionsTests
{
    private const int Mimett = 46, Kukuru = 36, Onion = 50;

    private static readonly DateTimeOffset Now = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero);

    private readonly Estate home = new() { Id = Guid.NewGuid(), Kind = EstateKind.PersonalHouse, Garden = new() };
    private readonly OwnRecords records = new();
    private readonly HarvestLog log = new();
    private readonly Planter patch;

    public GardenCorrectionsTests()
    {
        patch = home.Garden!.Planter(PlanterKind.Deluxe, 1);
        patch.Beds.ForEach(b => b.See(BedLook.Empty, null, Now.AddDays(-20)));
        foreach (var number in Enumerable.Range(1, 8))
        {
            patch.Plant(number, Crop(number % 2 == 1 ? Mimett : Kukuru), Soils.Best.Item, Now.AddDays(-2).AddMinutes(number));
        }
    }

    private static Crop Crop(int id) => Crops.Find(id)!;

    private Bed Bed(int number) => patch.Beds[number - 1];

    private GardenCorrections At(double hours = 0) => new(records, log, [], [home], Now.AddHours(hours));

    private static string Facts(Bed bed) => JsonSerializer.Serialize(bed);

    // Everything a record changed is as it was.
    private void Undone(OwnRecord? record, Bed bed, string before)
    {
        Assert.NotEqual(before, Facts(bed));
        Assert.True(At(1).Undo(record!));
        Assert.Equal(before, Facts(bed));
        Assert.DoesNotContain(record, records.Latest);
    }

    [Fact]
    public void WateringCountsFromNow()
    {
        Bed(3).See(BedLook.Wilting, Crop(Mimett), Now.AddHours(-3));
        var before = Facts(Bed(3));
        var record = At().Watered(home, [Bed(3), Bed(4)]);
        Assert.Equal((Now, BedLook.Well, Now.AddHours(-3)), (Bed(3).WateredAt, Bed(3).Look, Bed(3).SeenAt));
        Assert.Equal([3, 4], record!.Beds.Select(b => b.Bed));
        Undone(record, Bed(3), before);

        // What's empty can't have been watered, and that's no record.
        Bed(5).See(BedLook.Empty, null, Now);
        Assert.Null(At().Watered(home, [Bed(5)]));
        Assert.Empty(records.Latest);
    }

    [Fact]
    public void AnotherSoilOrDayChangesOnlyThat()
    {
        var before = Facts(Bed(2));
        var soil = At().Changed(home, patch, Bed(2), Crop(Kukuru), Soils.Potting, null);
        Assert.Equal((Soils.Potting, Now.AddDays(-2).AddMinutes(2), Mimett), (Bed(2).Soil, Bed(2).PlantedAt, Bed(2).Beside));
        Assert.False(Assert.Single(soil!.Beds).Follows);
        Undone(soil, Bed(2), before);

        var day = At().Changed(home, patch, Bed(2), Crop(Kukuru), Soils.Best.Item, Now.AddDays(-3));
        Assert.Equal((Now.AddDays(-3), Now.AddDays(-3) + Crop(Kukuru).Grows), (Bed(2).PlantedAt, Bed(2).ReadyAt));
        Undone(day, Bed(2), before);

        // The same again is no record.
        Assert.Null(At().Changed(home, patch, Bed(2), Crop(Kukuru), Soils.Best.Item, null));
    }

    [Fact]
    public void AFertilizedCropStaysAsMuchSooner()
    {
        Bed(2).Fertilize(Now.AddDays(-1));
        var sooner = Bed(2).PlantedAt + Crop(Kukuru).Grows - Bed(2).ReadyAt;
        At().Changed(home, patch, Bed(2), Crop(Kukuru), Soils.Best.Item, Now.AddDays(-1.5));
        Assert.Equal(sooner, Now.AddDays(-1.5) + Crop(Kukuru).Grows - Bed(2).ReadyAt);
    }

    [Fact]
    public void AnotherCropAlsoSaysWhatItsNeighboursWereCrossedWith()
    {
        var before = patch.Beds.Select(Facts).ToList();
        var record = At().Changed(home, patch, Bed(1), Crop(Onion), 0, Bed(1).PlantedAt);
        Assert.Equal((Onion, 0u, 0), (Bed(1).Crop, Bed(1).Soil, Bed(1).Beside));

        // Bed 2 stands beside beds 1 and 3, and was planted second. Bed 8 came last, beside 7 and 1.
        Assert.Equal((Onion, 0), (Bed(2).Beside, Bed(8).Beside));
        Assert.Equal([(1, false), (2, true), (8, true)], record!.Beds.Select(b => (b.Bed, b.Follows)));
        Assert.True(record.IsAbout(home.Id, patch, 1));
        Assert.False(record.IsAbout(home.Id, patch, 2));
        Assert.True(At(1).Undo(record));
        Assert.Equal(before, patch.Beds.Select(Facts));
    }

    [Fact]
    public void ACropTheGameHasShownKeepsItsLook()
    {
        // The game shows that it's ripe before it says what it is.
        Bed(3).See(BedLook.Empty, null, Now.AddDays(-1));
        Bed(3).See(BedLook.Ready, null, Now.AddHours(-1));
        var before = Facts(Bed(3));
        var record = At().Changed(home, patch, Bed(3), Crop(Mimett), Soils.Potting, Now.AddDays(-9));
        Assert.Equal((Mimett, BedLook.Ready, Now.AddDays(-9), BedState.Ready), (Bed(3).Crop, Bed(3).Look, Bed(3).PlantedAt, BedReading.Of(Bed(3), Now).State));
        Undone(record, Bed(3), before);
    }

    [Fact]
    public void WhatStillGrewWhenItWasSeenWasNotReadyThen()
    {
        Bed(3).See(BedLook.Well, Crop(Mimett), Now.AddHours(-1));
        At().Changed(home, patch, Bed(3), Crop(Mimett), Soils.Best.Item, Now.AddDays(-20));
        Assert.True(Bed(3).RipeBy > Bed(3).SeenAt);
        Assert.Equal(Bed(3).SeenAt, Bed(3).ReadyAt);
    }

    [Fact]
    public void AMissedHarvestCountsLikeAnyOther()
    {
        var before = Facts(Bed(4));
        var span = At().Span(home.Id, patch, Bed(4), Crop(Kukuru));
        Assert.Equal((Bed(4).PlantedAt, Now), (span.From, span.To));
        var record = At().Harvested(home, patch, Bed(4), new(Crop(Kukuru), Now.AddDays(-1), 7, Onion));
        var each = Assert.Single(Assert.Single(log.Latest).Each);
        Assert.Equal((4, Kukuru, Mimett, Soils.Best.Item, 7, Onion, true, Now.AddDays(-1)), (each.Bed, each.Crop, each.Beside, each.Soil, each.Crops, each.Seed, each.Yours, each.At));
        Assert.Equal((1, 1, 1), (log.Crosses[0].Tried, log.Crosses[0].Yours, log.Crosses[0].Gave[Onion]));
        Assert.Equal((BedLook.Empty, Now.AddDays(-1), null), (Bed(4).Look, Bed(4).EmptySince, Bed(4).Had));
        Assert.Null(log.Missed(home.Id, patch, Bed(4)));
        Undone(record, Bed(4), before);
        Assert.Equal((0, 0, 0), (log.Latest.Count, log.Crops.Count, log.Crosses.Count));
    }

    [Fact]
    public void AHarvestCanBeWrittenDownAfterTheBedWasSeenEmpty()
    {
        Assert.Null(log.Missed(home.Id, patch, Bed(4)));
        Bed(4).See(BedLook.Empty, null, Now.AddDays(4));
        Assert.Equal((Kukuru, Mimett), (log.Missed(home.Id, patch, Bed(4))!.Crop, log.Missed(home.Id, patch, Bed(4))!.Beside));
        var empty = Facts(Bed(4));

        // It was gone by then, so a later day can't be right.
        var record = At(24 * 6).Harvested(home, patch, Bed(4), new(Crop(Kukuru), Now.AddDays(5), 7, 0, Crop(Mimett)));
        var each = Assert.Single(log.Latest[0].Each);
        Assert.Equal((Now.AddDays(4), Soils.Best.Item, 1), (each.At, each.Soil, log.Crosses[0].Tried));
        Assert.Equal(BedLook.Empty, Bed(4).Look);
        Undone(record, Bed(4), empty);
        Assert.NotNull(log.Missed(home.Id, patch, Bed(4)));

        // A crop that was pulled out long before it was ripe gave nothing.
        Bed(6).See(BedLook.Empty, null, Now);
        Assert.Null(log.Missed(home.Id, patch, Bed(6)));
    }

    [Fact]
    public void ABedCanBeHarvestedAndPlantedAgain()
    {
        var before = Facts(Bed(4));
        var record = At().Harvested(home, patch, Bed(4), new(Crop(Kukuru), Now, 7, 0, Crop(Kukuru)));
        Assert.Equal((Kukuru, Now, 0u), (Bed(4).Crop, Bed(4).PlantedAt, Bed(4).Soil));
        Assert.True(log.Latest[0].Each[0].At < Bed(4).PlantedAt);
        Undone(record, Bed(4), before);
    }

    [Fact]
    public void OtherNumbersReplaceTheOldOnesEverywhere()
    {
        var bed = Bed(4);
        log.Add(home.Id, patch, bed, 7, Onion, Now.AddHours(-5));
        log.Add(home.Id, patch, Bed(3), 11, 0, Now.AddHours(-5));
        var before = JsonSerializer.Serialize(log);
        var each = log.LastOf(home.Id, patch, 4)!;
        Assert.Null(At().Received(home, patch, each, 7, Onion));
        var record = At().Received(home, patch, each, 9, 0)!;
        var harvest = Assert.Single(log.Latest);
        Assert.Equal((9, 11, 0), (harvest.Crops[Kukuru], harvest.Crops[Mimett], harvest.Seeds.Count));
        Assert.Equal((9, 1, 0), (log.Crops.Single(c => c.Crop == Kukuru).Gave, log.Crops.Single(c => c.Crop == Kukuru).Yours, log.Crops.Single(c => c.Crop == Mimett).Yours));
        Assert.Equal((2, 0, 1), (log.Crosses[0].Tried, log.Crosses[0].Gave.Count, log.Crosses[0].Yours));
        Assert.True(record.IsAbout(home.Id, patch, 4));

        // A second correction goes before the first: undoing the older one leaves the newer numbers.
        var second = At(1).Received(home, patch, each, 8, 0)!;
        Assert.False(At(2).Undo(record));
        Assert.Equal((8, 1), (each.Crops, records.Latest.Count));
        Assert.True(At(2).Undo(second));
        Assert.Equal((9, 0), (each.Crops, each.Seed));
        log.Correct(each, 7, Onion, yours: false);
        Assert.Equal(before.Length, JsonSerializer.Serialize(log).Length);
    }

    [Fact]
    public void WhatTheGameHasShownSinceStays()
    {
        // The player says it's empty, and then the game shows a crop there.
        var emptied = At().Emptied(home, Bed(5))!;
        Bed(5).See(BedLook.Well, Crop(Onion), Now.AddHours(2));
        var shown = Facts(Bed(5));
        Assert.False(At(3).Undo(emptied));
        Assert.Equal(shown, Facts(Bed(5)));

        // The player says it's watered, and it's watered again.
        var watered = At().Watered(home, [Bed(3)])!;
        Bed(3).Water(Now.AddHours(5));
        Assert.False(At(6).Undo(watered));
        Assert.Equal(Now.AddHours(5), Bed(3).WateredAt);

        // The player corrects the soil, and the bed is planted again.
        var soil = At().Changed(home, patch, Bed(7), Crop(Mimett), Soils.Potting, null)!;
        Bed(7).Clear(Now.AddHours(7));
        patch.Plant(7, Crop(Mimett), Soils.Potting, Now.AddHours(7));
        Assert.False(At(8).Undo(soil));
        Assert.Equal((Soils.Potting, Now.AddHours(7)), (Bed(7).Soil, Bed(7).PlantedAt));

        // It has only been looked at. The game never says which soil it is, so the undo counts.
        soil = At().Changed(home, patch, Bed(2), Crop(Kukuru), Soils.Potting, null)!;
        Bed(2).See(BedLook.Well, Crop(Kukuru), Now.AddHours(2));
        Assert.True(At(3).Undo(soil));
        Assert.Equal((Soils.Best.Item, Now.AddHours(2)), (Bed(2).Soil, Bed(2).LookedAt));
        Assert.Empty(records.Latest);
    }

    [Fact]
    public void RecordsCanBeUndoneInAnyOrder()
    {
        var before = Facts(Bed(2));
        var soil = At().Changed(home, patch, Bed(2), Crop(Kukuru), Soils.Potting, null)!;
        var first = At(1).Changed(home, patch, Bed(2), Crop(Kukuru), Soils.Potting, Now.AddDays(-3))!;
        var second = At(2).Changed(home, patch, Bed(2), Crop(Kukuru), Soils.Potting, Now.AddDays(-4))!;
        Assert.Equal([second, first, soil], records.Latest);
        Assert.True(At(3).Undo(soil));
        Assert.Equal((Soils.Best.Item, Now.AddDays(-4)), (Bed(2).Soil, Bed(2).PlantedAt));

        // The later one stands. Without it, too, the day is the one from before all of them.
        At(3).Undo(first);
        Assert.Equal(Now.AddDays(-4), Bed(2).PlantedAt);
        Assert.True(At(3).Undo(second));
        Assert.Equal(before, Facts(Bed(2)));
    }

    [Fact]
    public void TheLast20AreKept()
    {
        for (var n = 0; n < 23; n++)
        {
            At(n).Watered(home, [Bed(1 + (n % 8))]);
        }

        Assert.Equal((20, Now.AddHours(22)), (records.Latest.Count, records.Latest[0].At));

        // They survive being saved.
        var read = JsonSerializer.Deserialize<OwnRecords>(JsonSerializer.Serialize(records))!;
        var newest = read.Latest[0];
        Assert.True(new GardenCorrections(read, log, [], [home], Now.AddHours(24)).Undo(newest));
        Assert.Equal(Now.AddHours(14), Bed(7).WateredAt);
    }

    [Fact]
    public void AGardenIsCheckedOnceEveryBedHasBeenSeenAgain()
    {
        var garden = home.Garden!;
        Assert.False(garden.Checking);
        garden.ChecksFrom = Now;
        Assert.True(garden.Checking);

        // What the player says about a bed doesn't count: they asked for it because they weren't sure.
        At(1).Watered(home, patch.Beds);
        Assert.True(patch.Beds.TrueForAll(garden.Checks));
        foreach (var bed in patch.Beds)
        {
            Assert.True(garden.Checking);
            bed.See(BedLook.Well, bed.Growing, Now.AddHours(2));
        }

        Assert.False(garden.Checking);
    }

    [Fact]
    public void TheRecordsSayWhatTheyChanged()
    {
        OwnRecordText says = new(new(c => $"Crop {c.Id}", c => $"Crops {c.Id}", c => $"Seeds {c.Id}"), i => $"Soil {i}", new(Now, TimeZoneInfo.Utc));
        At().Watered(home, [Bed(3)]);
        At().Watered(home, [Bed(1), Bed(2)]);
        At().Changed(home, patch, Bed(2), Crop(Kukuru), Soils.Potting, null);
        At().Changed(home, patch, Bed(2), Crop(Kukuru), Soils.Potting, Now.AddDays(-3));
        At().Changed(home, patch, Bed(2), Crop(Kukuru), 0, Now.AddDays(-4));
        At().Changed(home, patch, Bed(1), Crop(Onion), 0, null);
        At().Emptied(home, Bed(1));
        At().Harvested(home, patch, Bed(4), new(Crop(Kukuru), Now.AddHours(-3), 7, Onion));
        At().Harvested(home, patch, Bed(5), new(Crop(Mimett), Now.AddHours(-3), 1));
        At().Received(home, patch, log.LastOf(home.Id, patch, 4)!, 6, 0);
        Assert.Equal(
        [
            "Harvest corrected: 6 Crops 36", "Harvest: 1 Crop 46", "Harvest: 7 Crops 36, 1 seed", "Marked as empty", "Crop changed to Crop 50", "Soil and planting date changed",
            "Planting date changed to Wed 23 Dec", $"Soil changed to Soil {Soils.Potting}", "2 beds marked as watered", "Marked as watered",
        ],
            records.Latest.Select(says.Title));
        Assert.Equal(("Today, 6 AM", "Today, 9 AM"), (says.When(records.Latest[1]), says.When(records.Latest[3])));
        Assert.Equal("Counts towards Ten Onions and your own results. The plan is recalculated within its limits.", OwnRecordText.Counts("Ten Onions"));
    }

    [Fact]
    public void TheTableKnowsEveryPairFromBothSides()
    {
        var table = CrossTable.Known;
        var pairs = table.Crossed.SelectMany(table.For).Distinct().ToList();
        Assert.All(pairs, p => Assert.Equal((p, p), (table.Of(p.One, p.Other), table.Of(p.Other, p.One))));
        Assert.Equal(2 * pairs.Count, Crops.All.Sum(c => table.With(c.Id).Count()));
        Assert.Null(table.Of(Mimett, Mimett));
    }
}
