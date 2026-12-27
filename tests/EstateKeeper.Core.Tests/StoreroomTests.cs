using System.Text.Json;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Core.Tests;

/// <summary>
/// "A patch that's stored for any number of days comes back with the same crops and the same time left, and the plan's dates
/// have moved by as many days" (specification approved by Renomaly, 2026-12-26).
/// </summary>
public sealed class StoreroomTests
{
    private const int Mimett = 46, Kukuru = 36, Onion = 50;

    private static readonly DateTimeOffset Now = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero);

    private readonly Estate home = new() { Id = Guid.NewGuid(), Kind = EstateKind.PersonalHouse, Garden = new() };
    private readonly OwnRecords records = new();
    private readonly HarvestLog log = new();
    private readonly List<CrossUse> plans = [];

    private PatchBook Book => new(plans, log, records);

    private static Crop Crop(int id) => Crops.Find(id)!;

    // Crops of every kind of state: well, wilting, about to wilt, ripe, fertilized, of an unknown age, and an empty bed.
    private Planter Mixed(int number = 1)
    {
        var patch = home.Garden!.Planter(PlanterKind.Deluxe, number);
        patch.Beds.ForEach(b => b.See(BedLook.Empty, null, Now.AddDays(-20)));
        for (var bed = 1; bed <= 6; bed++)
        {
            patch.Plant(bed, Crop(bed % 2 == 1 ? Mimett : Kukuru), Soils.Best.Item, Now.AddDays(-2).AddMinutes(bed));
        }

        patch.Beds[1].Water(Now.AddHours(-3));
        patch.Beds[2].See(BedLook.Wilting, Crop(Mimett), Now.AddHours(-1));
        patch.Beds[3].Fertilize(Now.AddHours(-5));
        patch.Beds[4].See(BedLook.Ready, Crop(Mimett), Now.AddHours(-2));
        patch.Beds[6].See(BedLook.Well, Crop(Onion), Now.AddHours(-4));
        return patch;
    }

    private static string LeftIn(Planter patch, DateTimeOffset now) => string.Join("\n", patch.Beds.Select(b =>
    {
        var reading = BedReading.Of(b, now);
        return $"{b.Number} {b.Crop} {b.Look} {reading.State} {reading.ReadyAt - now} {reading.WiltsAt - now} {reading.DiesAt - now} {reading.Grown:0.0000}";
    }));

    [Theory]
    [InlineData(.5)]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(300)]
    public void ItComesBackWithTheSameCropsAndTheSameTimeLeft(double days)
    {
        var patch = Mixed();
        var (before, back) = (LeftIn(patch, Now), Now.AddDays(days));
        Storeroom.Put(home, patch, Now);
        Assert.Empty(home.Garden!.Planters);

        // Nothing is to be done there meanwhile, and nobody is told anything about it.
        Assert.Empty(TendPlan.For(home.Garden, false, new(true, true, true, true), 9, back, held: _ => 99));
        Assert.Equal(0, GardenCounts.Of(home.Garden, back).ToWater);

        // The player may look at a plan any number of times until then.
        Storeroom.Keep([home], Book, Now.AddDays(days / 3));
        Storeroom.Keep([home], Book, Now.AddDays(days / 2));
        Storeroom.Back(home, patch, 1, Book, back);
        Assert.Equal(patch, Assert.Single(home.Garden.Planters));
        Assert.Empty(home.Garden.Stored);
        Assert.Equal(before, LeftIn(patch, back));
    }

    [Fact]
    public void ItsDatesAreStillTheRealOnesForThePlayer()
    {
        var patch = Mixed();
        var planted = patch.Beds[0].PlantedAt!.Value;
        foreach (var (from, to) in new[] { (0, 10), (12, 15), (20, 21) })
        {
            Storeroom.Put(home, patch, Now.AddDays(from));
            Storeroom.Back(home, patch, 1, Book, Now.AddDays(to));
            Assert.Equal(planted, patch.Really(patch.Beds[0].PlantedAt!.Value));
        }

        Assert.Equal(planted.AddDays(14), patch.Beds[0].PlantedAt);
        foreach (var day in new[] { -5, -1, 11, 11.5, 16, 19.9, 22, 30 })
        {
            Assert.Equal(Now.AddDays(day), patch.Really(patch.Counted(Now.AddDays(day))));
        }

        // Nobody can plant anything in the storeroom, so a day in between counts as the one it came back.
        Assert.Equal(patch.Counted(Now.AddDays(15).AddTicks(1)).AddTicks(-1), patch.Counted(Now.AddDays(13)));
        patch.Beds[1].Water(Now.AddDays(23));
        Assert.Equal(Now.AddDays(23), patch.Really(patch.Beds[1].WateredAt!.Value));
        GardenPage page = new(home.Garden!, Now.AddDays(23), TimeZoneInfo.Utc, c => c.Id.ToString());
        Assert.Contains(page.FactsOf(page.Spots[1]), f => f.Name == "Planted" && f.Text.Words == new GardenClock(Now.AddDays(23), TimeZoneInfo.Utc).Past(planted.AddMinutes(1)));
    }

    [Fact]
    public void WhatThePlayerSetRightCanStillBeTakenBack()
    {
        var patch = Mixed();
        var bed = patch.Beds[1];
        var before = (bed.Soil, bed.PlantedAt, bed.ReadyAt);
        var record = new GardenCorrections(records, log, plans, [home], Now).Changed(home, patch, bed, Crop(Kukuru), Soils.Potting, Now.AddDays(-4))!;
        OwnRecordText text = new(new CropNames(c => $"crop {c.Id}", c => $"crops {c.Id}", c => $"seeds {c.Id}"), i => $"{i}", new GardenClock(Now, TimeZoneInfo.Utc));
        var says = text.Title(record);
        Storeroom.Put(home, patch, Now.AddDays(1));
        Storeroom.Back(home, patch, 1, Book, Now.AddDays(11));
        Assert.Equal(says, text.Title(record));
        Assert.True(new GardenCorrections(records, log, plans, [home], Now.AddDays(11)).Undo(record));
        Assert.Equal((before.Soil, before.PlantedAt!.Value.AddDays(10), before.ReadyAt!.Value.AddDays(10)), (bed.Soil, bed.PlantedAt, bed.ReadyAt));

        // A day that they tell afterwards is a real one as well.
        new GardenCorrections(records, log, plans, [home], Now.AddDays(12)).Changed(home, patch, bed, Crop(Kukuru), Soils.Potting, Now.AddDays(-3));
        Assert.Equal(Now.AddDays(-3), patch.Really(bed.PlantedAt!.Value));
        Assert.Equal(Now.AddDays(7) + Crop(Kukuru).Grows, bed.ReadyAt);
    }

    [Fact]
    public void ThePlansDatesMoveByAsManyDays()
    {
        var patch = Mixed();
        var use = Plan(patch.Number);
        Storeroom.Put(home, patch, Now);
        Storeroom.Keep([home], Book, Now.AddDays(4));
        Storeroom.Back(home, patch, 1, Book, Now.AddDays(10));
        Assert.Equal((Now.AddDays(40), Now.AddDays(50), Now.AddDays(70)), (use.Early, use.Late, use.Limits!.DoneBy));
        Assert.Equal([Now.AddDays(-2), Now.AddDays(15)], use.Plantings.Select(p => p.From));
        Assert.Equal([Now.AddDays(13), Now.AddDays(25)], use.Plantings.Select(p => p.To));

        // It was planted when it was planted. Nothing else has to be worked out again.
        Assert.Equal(Now.AddDays(-2), use.Plantings[0].PlantedAt);
        Assert.False(use.Corrected);
    }

    [Fact]
    public void APlanThatGoesOnInOtherPatchesIsWorkedOutAgain()
    {
        var (patch, other) = (Mixed(), Mixed(2));
        var use = Plan(patch.Number);
        use.Plantings.Add(new() { Home = home.Id, Patch = other.Number, Crop = Mimett, Beds = [1], PlantedAt = Now.AddDays(-2), From = Now.AddDays(-2), To = Now.AddDays(3) });
        Storeroom.Put(home, patch, Now);
        Storeroom.Back(home, patch, 1, Book, Now.AddDays(10));
        Assert.True(use.Corrected);
        Assert.Equal(Now.AddDays(40), use.Late);
        Assert.Equal(Now.AddDays(3), use.Plantings[2].To);
    }

    // "A second patch can take the first one's place between two stages."
    [Fact]
    public void AnotherPatchCanTakeItsPlaceAndItsNumber()
    {
        var patch = Mixed();
        var use = Plan(patch.Number);
        log.Latest.Add(new() { At = Now.AddDays(-1), Home = home.Id, Patch = 1, Beds = 1 });
        new GardenCorrections(records, log, plans, [home], Now).Changed(home, patch, patch.Beds[1], Crop(Kukuru), Soils.Potting, null);
        Storeroom.Put(home, patch, Now);
        Storeroom.MakeRoom(home, 1, Book);
        var second = home.Garden!.Planter(PlanterKind.Oblong, 1);
        Assert.Equal((2, 1), (patch.Number, second.Number));
        Assert.All(use.Plantings, p => Assert.Equal(2, p.Patch));
        Assert.Equal((2, 2), (log.Latest[0].Patch, records.Latest[0].Beds[0].Patch));
        CrossProgress progress = new(use, [home], Now);
        Assert.Same(patch, progress.PlanterOf(home.Id, 2));
        Assert.True(progress.Stored(home.Id, 2));
        Assert.False(progress.Stored(home.Id, 1));

        // Back in its place, with the other one stored instead.
        Storeroom.Put(home, second, Now.AddDays(5));
        Storeroom.Back(home, patch, 1, Book, Now.AddDays(5));
        Assert.Equal((1, 2), (patch.Number, second.Number));
        Assert.All(use.Plantings, p => Assert.Equal(1, p.Patch));
        Assert.Equal((1, 1), (log.Latest[0].Patch, records.Latest[0].Beds[0].Patch));
    }

    [Fact]
    public void OneThatWontComeBackIsNoPartOfThePlanAnyMore()
    {
        var patch = Mixed();
        var use = Plan(patch.Number);
        Storeroom.Put(home, patch, Now);
        Storeroom.Forget(home, patch, Book, Now.AddDays(2));
        Assert.False(home.Garden!.Any);
        Assert.True(use.Corrected);
        Assert.Equal(Now.AddDays(2), Assert.Single(use.Plantings).HarvestedAt);
    }

    // "If the patch is swapped you don't have to worry about keeping it free" (Renomaly, 2026-12-27).
    [Fact]
    public void ALargerPatchTakesItsPlaceAndThePlanGoesOnThere()
    {
        var patch = Mixed();
        var (use, before) = (Plan(patch.Number), LeftIn(patch, Now));
        var larger = Storeroom.Swap(home, patch, PlanterKind.Deluxe, Book, Now)!;
        Assert.Equal((1, 2), (larger.Number, patch.Number));
        Assert.Equal((larger, patch), (Assert.Single(home.Garden!.Planters), Assert.Single(home.Garden.Stored)));
        Assert.All(larger.Beds, b => Assert.Equal((BedLook.Empty, Now), (b.Look, b.EmptySince)));

        // What the plan was going to plant there is worked out again, and it counts on none of the stored crops.
        var planted = Assert.Single(use.Plantings);
        Assert.Equal((2, Now, true), (planted.Patch, planted.HarvestedAt, use.Corrected));
        Assert.Empty(new CrossProgress(use, [home], Now).Observe(log: log).Harvested);
        Assert.Equal(Now, planted.HarvestedAt);

        // It wasn't swapped after all.
        Assert.True(Storeroom.SwapBack(home, patch, larger, Book, Now.AddSeconds(5)));
        Assert.Equal((patch, 1, 0), (Assert.Single(home.Garden.Planters), patch.Number, home.Garden.Stored.Count));
        Assert.Equal(before, LeftIn(patch, Now.AddSeconds(5)));
        new CrossProgress(use, [home], Now.AddSeconds(5)).Observe(log: log);
        Assert.Equal((1, (DateTimeOffset?)null), (planted.Patch, planted.HarvestedAt));
    }

    [Fact]
    public void AnEmptyPatchThatMadeWayIsForgotten()
    {
        var patch = home.Garden!.Planter(PlanterKind.Round, 1);
        patch.Beds.ForEach(b => b.Clear(Now.AddDays(-1)));
        home.Garden.Planter(PlanterKind.Oblong, 2);
        var larger = Storeroom.Swap(home, patch, PlanterKind.Deluxe, Book, Now)!;
        Assert.Equal([(PlanterKind.Deluxe, 1), (PlanterKind.Oblong, 2)], home.Garden.Planters.Select(p => (p.Kind, p.Number)));
        Assert.Empty(home.Garden.Stored);
        Assert.Null(Storeroom.Swap(home, patch, PlanterKind.Deluxe, Book, Now));

        // Once something grows in the new one, it does stand there.
        larger.Plant(1, Crop(Mimett), Soils.Potting, Now);
        Assert.False(Storeroom.SwapBack(home, patch, larger, Book, Now));
        larger.Beds[0].Clear(Now);
        Assert.True(Storeroom.SwapBack(home, patch, larger, Book, Now));
        Assert.Equal([PlanterKind.Round, PlanterKind.Oblong], home.Garden.Planters.Select(p => p.Kind));
    }

    [Fact]
    public void ItIsSavedWithTheTimeItHasBeenThere()
    {
        var patch = Mixed();
        var before = LeftIn(patch, Now);
        Storeroom.Put(home, patch, Now);
        Storeroom.Keep([home], Book, Now.AddDays(3));
        home.Garden = JsonSerializer.Deserialize<Garden>(JsonSerializer.Serialize(home.Garden));
        Storeroom.Back(home, home.Garden!.Stored[0], 1, Book, Now.AddDays(8));
        Assert.Equal(before, LeftIn(home.Garden.Planters[0], Now.AddDays(8)));
    }

    // What's planted first is in the ground, and the next step follows.
    private CrossUse Plan(int patch)
    {
        CrossUse use = new()
        {
            Target = Onion, Wanted = 10, Crops = true, StartedAt = Now.AddDays(-2), Early = Now.AddDays(30), Late = Now.AddDays(40),
            Limits = new() { Gil = 1000, Each = 1000, Homes = [home.Id], DoneBy = Now.AddDays(60) },
            Plantings =
            [
                new() { Step = 1, Home = home.Id, Patch = patch, Crop = Mimett, Beside = Kukuru, Gives = Onion, Beds = [1, 3, 5], From = Now.AddDays(-2), To = Now.AddDays(3), PlantedAt = Now.AddDays(-2) },
                new() { Step = 2, Home = home.Id, Patch = patch, Crop = Onion, Gives = Onion, Beds = [1, 3, 5], From = Now.AddDays(5), To = Now.AddDays(15) },
            ],
        };
        plans.Add(use);
        return use;
    }
}
