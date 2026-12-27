using System.Text.Json;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Core.Tests;

/// <summary>What the player sets right in a plan's beds, and what the plan makes of it.</summary>
public partial class CrossUseTests
{
    private readonly OwnRecords records = new();

    private Planter Amber => amberdome.Garden!.Planters[0];

    // Sets something right, and has the plans follow it as they do in the game.
    private OwnRecord Correct(Func<GardenCorrections, OwnRecord?> what)
    {
        GardenCorrections corrections = new(records, log, uses, Homes, now);
        var record = what(corrections);
        Follow(corrections);
        Assert.NotNull(record);
        return record;
    }

    private bool Undo(OwnRecord record)
    {
        GardenCorrections corrections = new(records, log, uses, Homes, now);
        var all = corrections.Undo(record);
        Follow(corrections);
        return all;
    }

    private void Follow(GardenCorrections corrections)
    {
        var (_, harvested) = Shares().Observe(log);
        Course().Renew([.. harvested, .. corrections.Counted], Offer, Table);
    }

    private string Later() => string.Join("; ", Use.Plantings.Where(p => p.PlantedAt is null).Select(p => $"{p.Step} {p.Home == amberdome.Id} {p.Crop}+{p.Beside} {string.Join(",", p.Beds)} {p.From:s} {p.To:s}"));

    private string Everything() => JsonSerializer.Serialize(new { Use.Plantings, Use.Grown, Use.DoneAt, Beds = Homes.Select(h => h.Garden) });

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(6)]
    public void AHarvestThatWasMissedCountsAsIfItHadBeenSeen(int seeds)
    {
        Begin();
        Plant(amberdome);
        Plant(frostlantern);
        now = now.AddDays(6);
        Shares().Mark();
        var before = JsonSerializer.Serialize(Use.Plantings);
        Harvest(amberdome, Mimett, seeds);
        var (seen, got) = (Later(), At().Sowings[0].Got);
        Assert.Equal(seeds, got);

        // The same garden once more, where EstateKeeper saw nothing of it. The seeds are in the bags all the same.
        var twin = new CrossUseTests();
        (twin.amberdome.Id, twin.frostlantern.Id, twin.hanami.Id) = (amberdome.Id, frostlantern.Id, hanami.Id);
        twin.Begin();
        twin.Plant(twin.amberdome);
        twin.Plant(twin.frostlantern);
        twin.now = twin.now.AddDays(6);
        Assert.Equal(before, JsonSerializer.Serialize(twin.Use.Plantings));
        twin.bags[Seed(Mimett)] = twin.Held(Seed(Mimett)) + seeds;
        var left = seeds;
        foreach (var bed in twin.Amber.Beds.ToList())
        {
            twin.now = twin.now.AddSeconds(5);
            var gives = bed is { Beside: not 0 } && bed.Soil != Soils.Potting && left-- > 0 ? Mimett : 0;
            twin.Correct(c => c.Harvested(twin.amberdome, twin.Amber, bed, new(bed.Growing!, twin.now, 1, gives)));
        }

        Assert.Equal((seen, got, 7), (twin.Later(), twin.At().Sowings[0].Got, twin.At().Sowings[0].Parts.Sum(p => p.Tried)));
        Assert.Equal(log.Latest[0].Seeds.GetValueOrDefault(Mimett), twin.log.Latest[0].Seeds.GetValueOrDefault(Mimett));

        // Without the last record its crop still stands, and the harvest isn't over.
        Assert.True(twin.Undo(twin.records.Latest[0]));
        Assert.Null(twin.At().Sowings[0].HarvestedAt);
        Assert.Equal(1, twin.At().Sowings[0].Parts.Sum(p => twin.At().Standing(p).Count));
    }

    [Fact]
    public void ACorrectedNumberOfSeedsCountsInThePlan()
    {
        var use = Begin();
        Plant(amberdome);
        now = now.AddDays(6);
        Harvest(amberdome, Mimett, 3);
        Assert.Equal((3, 7), (use.News!.Got, use.News.UpTo));
        var each = log.Latest[0].Each.First(e => e.Seed == Mimett);
        var record = Correct(c => c.Received(amberdome, Amber, each, each.Crops, 0));
        Assert.Equal((2, 7, 2), (At().Sowings[0].Got, At().Sowings[0].Parts.Sum(p => p.Tried), use.News!.Got));
        Assert.Equal((2, 7), (CrossRecord.Of(use, Mimett).Got, CrossRecord.Of(use, Mimett).Tried));
        Assert.True(Undo(record));
        Assert.Equal((3, 3), (At().Sowings[0].Got, use.News!.Got));
    }

    [Fact]
    public void FewerCropsThanItSaidBringAFinishedPlanBack()
    {
        var use = Begin(wanted: 8, crops: true);
        bags[Seed(Onion)] = 8;
        Course().Renew([], Offer, Table);
        Plant(amberdome);
        now = now.AddDays(11);
        Harvest(amberdome, Onion, 0);
        Assert.Equal((8, true), (use.Grown, At().Done));

        // One of the beds gave nothing: a neighbour had been there first.
        bags[Seed(Onion)] = 1;
        var record = Correct(c => c.Received(amberdome, Amber, log.Latest[0].Each[3], 0, 0));
        Assert.Equal((7, false), (use.Grown, At().Done));
        Assert.Contains(use.Plantings, p => p.PlantedAt is null && p.Grows);
        Assert.True(Undo(record));
        Assert.Equal((8, true), (use.Grown, At().Done));
    }

    [Fact]
    public void CropsNobodySawHarvestedCountUntilThePlayerSaysMore()
    {
        var use = Begin(wanted: 8, crops: true);
        bags[Seed(Onion)] = 8;
        Course().Renew([], Offer, Table);
        Plant(amberdome);
        now = now.AddDays(11);
        Amber.Beds.ForEach(b => b.See(BedLook.Empty, null, now));
        Course().Renew(Shares().Observe(log).Harvested, Offer, Table);
        Assert.Equal((8, null, 8), (use.Grown, use.Plantings[0].Got, use.Plantings[0].Unseen));

        // Bed 2 gave two, and bed 3 none. The others still count with what they usually give.
        Correct(c => c.Harvested(amberdome, Amber, Amber.Beds[1], new(Crops.Find(Onion)!, now, 2)));
        Assert.Equal((9, 2, 7), (use.Grown, use.Plantings[0].Got, use.Plantings[0].Unseen));
        var none = Correct(c => c.Harvested(amberdome, Amber, Amber.Beds[2], new(Crops.Find(Onion)!, now, 0)));
        Assert.Equal((8, 2, 6), (use.Grown, use.Plantings[0].Got, use.Plantings[0].Unseen));
        Assert.True(Undo(none));
        Assert.Equal((9, 2, 7), (use.Grown, use.Plantings[0].Got, use.Plantings[0].Unseen));
    }

    [Theory]
    [InlineData(-2)]
    [InlineData(1)]
    public void AnotherPlantingDateMovesThePlansDatesAndNothingElse(int days)
    {
        var use = Begin();
        Plant(amberdome);
        Plant(frostlantern);
        now = now.AddDays(2);
        Course().Renew([], Offer, Table);
        var before = Everything();
        var (ready, stands) = (At().ReadyAt(At().Sowings[0]), At().Standing(At().Sowings[0]).Count);
        Assert.Equal(8, stands);
        List<OwnRecord> made = [];
        foreach (var bed in Amber.Beds)
        {
            made.Add(Correct(c => c.Changed(amberdome, Amber, bed, bed.Growing!, bed.Soil, bed.PlantedAt!.Value.AddDays(days))));
            Assert.Equal(8, At().Standing(At().Sowings[0]).Count);
        }

        Assert.Equal(ready!.Value.AddDays(days), At().ReadyAt(At().Sowings[0]));
        Assert.Equal((2, 0), (use.Plantings.Where(p => p.PlantedAt is not null).Select(p => p.Home).Distinct().Count(), use.Plantings.Count(p => p.HarvestedAt is not null)));
        Assert.Equal(Start.AddDays(days).Date, use.Plantings[0].PlantedAt!.Value.Date);

        made.Reverse();
        Assert.All(made, r => Assert.True(Undo(r)));
        use.Plantings.ForEach(p => p.Since = null);
        Assert.Equal(before, Everything());
    }

    [Fact]
    public void ADateThatIsSetRightKeepsTheBedsThatWaitForSeeds()
    {
        Begin();
        bags[Seed(Krakka)] = 2;
        Plant(amberdome);
        var bare = At().Sowings[0].Parts.Sum(p => At().Bare(p).Count);
        Assert.True(bare > 0);
        now = now.AddHours(2);
        Correct(c => c.Changed(amberdome, Amber, Amber.Beds[0], Amber.Beds[0].Growing!, Soils.Potting, now.AddDays(-3)));
        Assert.Equal((bare, 8 - bare), (At().Sowings[0].Parts.Sum(p => At().Bare(p).Count), At().Standing(At().Sowings[0]).Count));
    }

    [Fact]
    public void AWrongCropInABedOfThePlanIsPlannedAnew()
    {
        Begin();
        Plant(amberdome);
        Plant(frostlantern);
        var before = Everything();
        now = now.AddHours(1);
        var record = Correct(c => c.Changed(amberdome, Amber, Amber.Beds[3], Crops.Find(Glazenut)!, 0, null));
        Assert.Equal(7, At().Standing(At().Sowings[0]).Count);
        Assert.Equal([4], record.Beds.Where(b => !b.Follows).Select(b => b.Bed));
        Assert.True(Undo(record));
        Assert.Equal(before, Everything());
    }

    [Fact]
    public void WhatWasMarkedAsPlantedCanBeTakenBack()
    {
        Begin();
        var before = Later();
        var guide = PlantGuide.Of(Amber, Shares().Wants(Use, amberdome))!;
        var record = Correct(c => c.Planted(amberdome, guide));
        Assert.Equal((8, OwnRecordKind.Planted), (At().Standing(At().Sowings[0]).Count, record.Kind));
        Assert.NotNull(Use.Plantings[0].PlantedAt);
        now = now.AddMinutes(3);
        Assert.True(Undo(record));
        Assert.All(Use.Plantings, p => Assert.Null(p.PlantedAt));
        Assert.All(Amber.Beds, b => Assert.Equal(BedLook.Empty, b.Look));
        Assert.Equal(8, Shares().In(amberdome, false).Steps.Count);
        Assert.Equal(before.Split(';').Length, Later().Split(';').Length);
    }
}
