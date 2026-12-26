using System.Text.Json;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>A crossbreeding plan in use: what Tend the garden plants for it, and how far it is.</summary>
public class CrossUseTests
{
    private const int Krakka = 49, Cabbage = 9, Mimett = 46, Apple = 17, Fig = 65, Kukuru = 36, Onion = 50, Glazenut = 42;

    private static readonly DateTimeOffset Start = new(2026, 12, 28, 11, 0, 0, TimeSpan.FromHours(11));
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("Sydney", TimeSpan.FromHours(11), "Sydney", "Sydney");
    private static readonly CrossTable Table = new([(Mimett, Krakka, Cabbage), (Kukuru, Apple, Fig), (Onion, Mimett, Kukuru)]);

    private readonly Estate amberdome = Home("Amberdome", PlanterKind.Deluxe), frostlantern = Home("Frostlantern", PlanterKind.Oblong);
    private readonly Dictionary<uint, int> bags = [];
    private DateTimeOffset now = Start;

    private Estate[] Homes => [amberdome, frostlantern];

    private static uint Seed(int crop) => Crops.Find(crop)!.Seed;

    private static Estate Home(string name, PlanterKind kind)
    {
        var home = new Estate { Id = Guid.NewGuid(), Nickname = name, World = "Gilgamesh", District = ResidentialDistrict.Goblet, Ward = 3, Plot = 9, Garden = new() };
        home.Garden.Planter(kind, 1).Beds.ForEach(b => b.Clear(Start.AddDays(-1)));
        return home;
    }

    private CrossUse Use(int wanted = 10)
    {
        var patches = CrossPatch.Of(Homes, now);
        var request = new CrossRequest(Onion, wanted, CrossGoal.FewestDays, patches, Offer, _ => new(), now) { Where = new Dictionary<int, CrossPatch> { [Mimett] = patches[0], [Onion] = patches[0] } };
        return CrossUse.Of(CrossPlanner.Plan(Table, request)!, CrossGoal.FewestDays, now)!;

        SeedOffer Offer(int crop) => new(0, crop is Mimett or Kukuru ? null : 100);
    }

    private CrossProgress At(CrossUse use) => new(use, Homes, now);

    private int Held(uint item) => bags.GetValueOrDefault(item);

    // What the first round takes, and the soils of both.
    private void Fill()
    {
        (bags[Seed(Krakka)], bags[Seed(Cabbage)], bags[Seed(Apple)], bags[Seed(Fig)]) = (4, 4, 3, 3);
        (bags[Soils.Best.Item], bags[Soils.Potting]) = (40, 6);
    }

    private void Plant(CrossUse use, Estate home)
    {
        foreach (var step in At(use).In(home, false, Held).Steps)
        {
            now = now.AddSeconds(5);
            bags[step.Crop!.Seed]--;
            bags[step.Soil]--;
            At(use).Observe();
            step.Bed.Plant(step.Crop, step.Soil, now);
            At(use).Observe();
        }
    }

    private void Harvest(Estate home)
    {
        now = now.AddSeconds(5);
        home.Garden!.Planters[0].Beds.ForEach(b => b.Clear(now));
    }

    private static string Say(CrossTending tending) => string.Join(" ", tending.Steps.Select(s => $"{s.Bed.Number}:{s.Crop!.Id}"));

    [Fact]
    public void EachStepIsPlantedWhenItsTurnComes()
    {
        var use = Use();
        Assert.Equal((2, 4, 6), (use.StepsInRound, At(use).Steps, use.Plantings.Count));
        Fill();

        // Both patches of step 1, by turns, with a plain soil for the first bed: it has no neighbour yet.
        var first = At(use).In(amberdome, false, Held);
        Assert.Equal("1:9 2:49 3:9 4:49 5:9 6:49 7:9 8:49", Say(first));
        Assert.Equal([Soils.Potting, Soils.Best.Item], first.Steps.Take(2).Select(s => s.Soil));
        Assert.Equal([1], first.Patches);
        Assert.Equal((4, 7), (first.Takes(Seed(Krakka)), first.Takes(Soils.Best.Item)));
        Assert.Equal("1:17 2:65 3:17 4:65 5:17 6:65", Say(At(use).In(frostlantern, false, Held)));

        Plant(use, amberdome);
        Assert.Empty(At(use).In(amberdome, false, Held).Steps);
        Plant(use, frostlantern);
        Assert.Equal((1, null), (At(use).Step, At(use).Next));

        // Step 2 needs the seeds of both, so it waits until both are harvested.
        now = now.AddDays(7);
        Harvest(amberdome);
        (bags[Seed(Mimett)], bags[Seed(Kukuru)]) = (6, 0);
        Assert.Empty(At(use).In(amberdome, false, Held).Steps);
        Harvest(frostlantern);
        bags[Seed(Kukuru)] = 5;
        Assert.Equal((2, amberdome), (At(use).Step, At(use).Next));
        Assert.Equal("1:36 2:46 3:36 4:46 5:36 6:46 7:36 8:46", Say(At(use).In(amberdome, false, Held)));
        Plant(use, amberdome);

        // Then the same once more, and that's the end of it.
        now = now.AddDays(11);
        Harvest(amberdome);
        Assert.Equal(3, At(use).Step);
        Fill();
        Plant(use, amberdome);
        Plant(use, frostlantern);
        now = now.AddDays(7);
        Harvest(amberdome);
        Harvest(frostlantern);
        (bags[Seed(Mimett)], bags[Seed(Kukuru)]) = (6, 5);
        Plant(use, amberdome);
        Assert.False(At(use).Done);
        now = now.AddDays(11);
        Harvest(amberdome);
        Assert.True(At(use).Done);
        Assert.Equal(CrossTending.None, At(use).In(amberdome, false, Held));
    }

    [Fact]
    public void TheSeedsDecideHowFarItGoesAndTheRestFollows()
    {
        var use = Use();
        Fill();
        bags[Seed(Krakka)] = 1;

        // Bed 4 has to wait for a seed, and so do the ones after it.
        var tending = At(use).In(amberdome, false, Held);
        Assert.Equal("1:9 2:49 3:9", Say(tending));
        Assert.Equal(Seed(Krakka), tending.Lacks);
        Plant(use, amberdome);
        bags[Seed(Krakka)] = 3;
        Assert.Equal("4:49 5:9 6:49 7:9 8:49", Say(At(use).In(amberdome, false, Held)));

        // What has been harvested since isn't planted again.
        now = now.AddDays(4);
        amberdome.Garden!.Planters[0].Beds[1].Clear(now);
        Assert.Equal("4:49 5:9 6:49 7:9 8:49", Say(At(use).In(amberdome, false, Held)));

        // One bed alone can't be crossed.
        bags[Seed(Fig)] = 0;
        Assert.Empty(At(use).In(frostlantern, false, Held).Steps);
        Assert.Equal(Seed(Fig), At(use).In(frostlantern, false, Held).Lacks);
    }

    [Fact]
    public void APatchHasToBeFreeOrIsHarvestedOnTheWay()
    {
        var beds = amberdome.Garden!.Planters[0].Beds;
        beds[2].Plant(Crops.Find(Krakka)!, 0, Start.AddDays(-4));
        beds[2].Water(Start.AddHours(-1));
        var use = Use();
        Fill();
        Assert.Equal(BedState.Ready, BedReading.Of(beds[2], now).State);
        Assert.Empty(At(use).In(amberdome, harvests: false, Held).Steps);
        Assert.Equal(8, At(use).In(amberdome, harvests: true, Held).Steps.Count);

        // A growing crop stays where it is, and the plan waits for it.
        beds[2].Plant(Crops.Find(Glazenut)!, 0, Start.AddDays(-1));
        beds[2].Water(Start.AddHours(-1));
        var waits = At(use).In(amberdome, harvests: true, Held);
        Assert.Empty(waits.Steps);
        Assert.Equal([1], waits.Patches);
        Assert.False(At(use).Observe());
    }

    [Fact]
    public void WhatThePlayerPlantsByHandCounts()
    {
        var use = Use();
        var beds = amberdome.Garden!.Planters[0].Beds;
        now = now.AddHours(1);
        for (var i = 0; i < 8; i++)
        {
            beds[i].Plant(Crops.Find(i % 2 == 0 ? Cabbage : Krakka)!, 0, now);
        }

        Assert.True(At(use).Observe());
        Assert.False(At(use).Observe());
        Assert.Equal(now, use.Plantings.First(p => p.Home == amberdome.Id).PlantedAt);
    }

    [Fact]
    public void OtherFreeBedsStillGetTheChosenCrop()
    {
        amberdome.Garden!.Planter(PlanterKind.Round, 2).Beds.ForEach(b => b.Clear(Start.AddDays(-1)));
        var use = Use();
        Fill();
        var crosses = At(use).In(amberdome, true, Held);
        Assert.DoesNotContain(2, crosses.Patches);
        amberdome.Garden.FreeBedsGet = Krakka;
        bags[Seed(Krakka)] = 6;
        var steps = TendPlan.For(amberdome.Garden, false, new(true, true, true, false), 0, now, Planting.Of(amberdome.Garden, i => Held(i) - crosses.Takes(i)), crosses);

        // The plan's seeds come first, and two are left for the other patch.
        Assert.Equal(["8 in 1", "2 in 2"], steps.GroupBy(s => s.Planter.Number).Select(g => $"{g.Count()} in {g.Key}"));
    }

    [Fact]
    public void TheSameCrossCanFollowItself()
    {
        // One patch and one step, twice: the second round grows the same crops in the same beds.
        frostlantern.Garden = null;
        var request = new CrossRequest(Mimett, 14, CrossGoal.FewestDays, CrossPatch.Of(Homes, now), _ => new(0, 100), _ => new(), now);
        var use = CrossUse.Of(CrossPlanner.Plan(Table, request)!, CrossGoal.FewestDays, now)!;
        Assert.Equal(2, use.Plantings.Count);
        for (var round = 1; round <= 2; round++)
        {
            Assert.Equal(round, At(use).Step);
            Fill();
            Plant(use, amberdome);
            Assert.All(amberdome.Garden!.Planters[0].Beds, b => Assert.Equal(BedLook.Well, b.Look));
            now = now.AddDays(6);
            Harvest(amberdome);
        }

        Assert.True(At(use).Done);
    }

    [Fact]
    public void ABedBelongsToThePlanOnceNothingElseGrowsInIt()
    {
        var use = Use();
        Fill();
        var beds = frostlantern.Garden!.Planters[0].Beds;
        IReadOnlySet<int> Own() => new CrossShares([use], Homes, Held, now).BedsOf(use, frostlantern.Id, 1);
        Assert.Equal(beds.Select(b => b.Number), Own().Order());

        // An onion that was there before the plan keeps its bed until it's harvested.
        beds[2].Plant(Crops.Find(Onion)!, Soils.Potting, now.AddDays(-1));
        Assert.Equal(beds.Select(b => b.Number).Where(n => n != 3), Own().Order());
        beds[2].Clear(now);
        Plant(use, frostlantern);
        Assert.Equal(beds.Count, Own().Count);
        Assert.Empty(new CrossShares([use], Homes, Held, now).BedsOf(use, frostlantern.Id, 9));
    }

    [Fact]
    public void ThePageShowsTheRoundItsIn()
    {
        var use = Use();
        Fill();
        Assert.Equal("Step 1 of 4 · Plant in Frostlantern", Page(use).Starts);
        Assert.Equal((2, 7, "What it still takes"), (Page(use).Plan.Rounds, Page(use).Plan.PerRound, Page(use).NeedsTitle));
        Assert.Equal("Then both steps once more, because one round gives 7 seeds at most", Page(use).Again);
        Plant(use, frostlantern);
        Assert.Equal("Step 1 of 4 · Plant in Amberdome", Page(use).Starts);
        Assert.DoesNotContain(Page(use).Plan.Needs, n => n.Crop?.Id is Apple or Fig);
        Plant(use, amberdome);
        Assert.Equal("Step 1 of 4 · Ready 2 Jan", Page(use).Starts);

        // Both patches of the next step's seeds come from this one.
        Assert.DoesNotContain(Page(use).Plan.Needs, n => n.Crop is not null);
        now = now.AddDays(7);
        Assert.Equal("Step 1 of 4 · Ready to harvest", Page(use).Starts);

        // Without one of its patches there's no plan to show.
        frostlantern.Garden = null;
        Assert.Null(At(use).Plan(Table, _ => new(), _ => new()));
    }

    [Fact]
    public void APlanNeedsPatchesThatAreThereAndIsSavedWhole()
    {
        var none = CrossPlanner.Plan(Table, new(Onion, 3, CrossGoal.FewestDays, [new(null, PlanterKind.Deluxe)], _ => new(9, 1), _ => new(), now))!;
        Assert.Null(CrossUse.Of(none, CrossGoal.FewestDays, now));

        var use = Use();
        use.Plantings[0].PlantedAt = now;
        var read = JsonSerializer.Deserialize<CrossUse>(JsonSerializer.Serialize(use))!;
        Assert.Equal(JsonSerializer.Serialize(use), JsonSerializer.Serialize(read));
    }

    private CrossPage Page(CrossUse use) => new(At(use).Plan(Table, c => new(Held(Seed(c))), i => new(Held(i)))!, new GardenClock(now, Zone), c => $"{c.Id} Seeds", c => $"{c.Id}", At(use));
}
