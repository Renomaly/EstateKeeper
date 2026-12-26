using System.Text.Json;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>What the gardens gave, and which rule counts for a bed.</summary>
public class HarvestLogTests
{
    private const int Cabbage = 9, Kukuru = 36, Mimett = 46, Krakka = 49, Onion = 50;

    private static readonly DateTimeOffset Now = new(2027, 1, 7, 19, 0, 0, TimeSpan.FromHours(11));
    private static readonly Guid Amberdome = Guid.NewGuid();
    private static readonly CrossPair Pair = new(Kukuru, Mimett, [Onion]);

    private static Planter Planted(PlanterKind kind, params int[] crops)
    {
        var planter = new Garden().Planter(kind, 1);
        for (var n = 0; n < crops.Length; n++)
        {
            planter.Plant(n + 1, Crops.Find(crops[n])!, n == 0 ? Soils.Potting : Soils.Best.Item, Now.AddDays(-6).AddMinutes(n));
        }

        return planter;
    }

    [Fact]
    public void KnowsWhichBedsTouch()
    {
        Assert.Equal([8, 2], Garden.Beside(PlanterKind.Deluxe, 1));
        Assert.Equal([7, 1], Garden.Beside(PlanterKind.Deluxe, 8));
        Assert.Equal([1, 3, 5], Garden.Beside(PlanterKind.Oblong, 2));
        Assert.Equal([4, 6, 2], Garden.Beside(PlanterKind.Oblong, 5));
        Assert.Equal([2, 4], Garden.Beside(PlanterKind.Round, 3));
        Assert.Empty(Garden.Beside(PlanterKind.Flowerpot, 1));
        Assert.Empty(Garden.Beside(PlanterKind.Round, 5));
    }

    [Fact]
    public void ACropRemembersWhatStoodBesideIt()
    {
        Assert.Equal([0, Kukuru, Mimett, Kukuru], Planted(PlanterKind.Round, Kukuru, Mimett, Kukuru, Mimett).Beds.Select(b => b.Beside));

        // Two kinds beside it: nobody can say which of them it crossed with.
        var mixed = Planted(PlanterKind.Round, Kukuru, Mimett, Krakka, Cabbage);
        Assert.Equal([0, Kukuru, Mimett, 0], mixed.Beds.Select(b => b.Beside));
        mixed.Beds[1].Clear(Now);
        Assert.Equal(0, mixed.Beds[1].Beside);
        mixed.Plant(9, Crops.Find(Krakka)!, 0, Now);
        Assert.Equal(BedLook.Empty, mixed.Beds[1].Look);
    }

    [Fact]
    public void CountsAPatchAsOneHarvest()
    {
        var log = new HarvestLog();
        var planter = Planted(PlanterKind.Round, Kukuru, Mimett, Kukuru, Mimett);
        int[] seeds = [0, Onion, Onion, 0];
        foreach (var bed in planter.Beds)
        {
            log.Add(Amberdome, planter, bed, bed.Crop == Mimett ? 9 : 5, seeds[bed.Number - 1], Now.AddMinutes(bed.Number));
            bed.Clear(Now);
        }

        var harvest = Assert.Single(log.Latest);
        Assert.Equal((4, 10, 18, 2), (harvest.Beds, harvest.Crops[Kukuru], harvest.Crops[Mimett], harvest.Seeds[Onion]));

        // Each bed on its own: what stood beside it, its soil, what came out, and whether it could cross.
        Assert.Equal(["1 36+0: 5 crops", "2 46+36: 9 crops, 50", "3 36+46: 5 crops, 50", "4 46+36: 9 crops"], harvest.Each.Select(e => $"{e.Bed} {e.Crop}+{e.Beside}: {e.Crops} crops{(e.Seed == 0 ? string.Empty : $", {e.Seed}")}"));
        Assert.Equal([false, true, true, true], harvest.Each.Select(e => e.Crosses));
        Assert.Equal([(Kukuru, 2, 10), (Mimett, 2, 18)], log.Crops.Select(c => (c.Crop, c.Beds, c.Gave)));

        // The first bed couldn't cross, so it isn't one of the tries.
        var cross = Assert.Single(log.Crosses);
        Assert.Equal((Kukuru, Mimett, Soils.Best.Item, 3, 2), (cross.One, cross.Other, cross.Soil, cross.Tried, cross.Gave[Onion]));

        log.Add(Amberdome, Planted(PlanterKind.Round, Krakka), Planted(PlanterKind.Round, Krakka).Beds[0], 9, 0, Now.AddDays(3));
        log.Add(Amberdome, planter, planter.Beds[0], 0, 0, Now.AddDays(3));
        Assert.Equal([1, 4], log.Latest.Select(h => h.Beds));

        var read = JsonSerializer.Deserialize<HarvestLog>(JsonSerializer.Serialize(log))!;
        Assert.Equal((2, 3, 2), (read.Latest.Count, read.Crops.Count, read.Crosses[0].Gave[Onion]));
        Assert.Equal(harvest.Each.Select(e => (e.Bed, e.Crop, e.Beside, e.Soil, e.Seed)), read.Latest[1].Each.Select(e => (e.Bed, e.Crop, e.Beside, e.Soil, e.Seed)));
    }

    [Fact]
    public void KeepsTheLatestAndCountsThemAll()
    {
        var log = new HarvestLog();
        for (var n = 0; n < HarvestLog.KeptAtMost + 5; n++)
        {
            var planter = Planted(PlanterKind.Round, Krakka);
            log.Add(Amberdome, planter, planter.Beds[0], 1, 0, Now.AddDays(3 * n));
        }

        Assert.Equal((HarvestLog.KeptAtMost, HarvestLog.KeptAtMost + 5), (log.Latest.Count, log.Crops[0].Beds));
        Assert.Equal(Now.AddDays(3 * (HarvestLog.KeptAtMost + 4)), log.Latest[0].At);
    }

    [Fact]
    public void OwnHarvestsCountMoreAndMore()
    {
        var log = new HarvestLog();
        Assert.Equal(0.445, log.Odds()(Pair, Soils.Best.Item, Onion), 6);
        log.Crosses.Add(new() { One = Kukuru, Other = Mimett, Soil = Soils.Best.Item, Tried = 14, Gave = new() { [Onion] = 7 } });
        Assert.Equal((0.445 + 0.5) / 2, log.Odds()(Pair with { One = Mimett, Other = Kukuru }, Soils.Best.Item, Onion), 6);
        Assert.Equal(0.355, log.Odds()(Pair, Soils.ForCrossing[1].Item, Onion), 6);

        // What it was asked before stays as it was, so it can be asked beside the game.
        var before = log.Odds();
        log.Crosses[0].Tried = 1400;
        log.Crosses[0].Gave[Onion] = 700;
        Assert.InRange(log.Odds()(Pair, Soils.Best.Item, Onion), 0.499, 0.5);
        Assert.Equal((0.445 + 0.5) / 2, before(Pair, Soils.Best.Item, Onion), 6);
    }

    [Fact]
    public void ALockedBedComesFirstThenThePlanThenTheBedThenTheGarden()
    {
        TendChoices all = new(true, true, true, true), water = new(true, false, false, false);
        Garden garden = new();
        Bed bed = new();
        Assert.Equal("Water, Harvest, Plant, Fertilize", Jobs(false, all));
        Assert.Equal("Water", Jobs(false, water));

        garden.Rule = TendRule.OnlyWater;
        Assert.Equal("Water", Jobs(false, all));
        Assert.Equal("Water", Jobs(true, all));
        bed.Rule = TendRule.Everything;
        Assert.Equal("Water, Harvest, Plant, Fertilize", Jobs(false, all));
        bed.Rule = TendRule.WaterAndFertilize;
        Assert.Equal("Water, Fertilize", Jobs(false, water));
        bed.Rule = TendRule.HarvestOnly;
        Assert.Equal("Harvest", Jobs(false, all));
        bed.Rule = null;
        garden.Rule = TendRule.LeaveAlone;
        Assert.Equal(string.Empty, Jobs(false, all));
        Assert.Equal(string.Empty, Jobs(true, all));
        garden.Rule = TendRule.Everything;
        Assert.Equal("Water, Harvest, Plant, Fertilize", Jobs(true, all));
        Assert.Equal("Water", Jobs(true, water));
        bed.Rule = TendRule.OnlyWater;
        Assert.Equal("Water, Harvest, Plant, Fertilize", Jobs(true, all));
        bed.Rule = TendRule.LeaveAlone;
        Assert.Equal(string.Empty, Jobs(true, all));
        Assert.True(TendRules.Allow(TendJob.Look, garden, bed, false, all));

        // None of that is about what players do themselves.
        // By hand, a plan that counts on Fish Meal has it as a task. Elsewhere it's nobody's task.
        Assert.Equal(("Water, Harvest, Plant, Fertilize, Clear", "Water, Harvest, Plant, Clear"), (Jobs(true, TendChoices.ByHand), Jobs(false, TendChoices.ByHand)));

        string Jobs(bool inPlan, TendChoices choices) => string.Join(", ", Enum.GetValues<TendJob>().Where(j => j is not (TendJob.Look or TendJob.Lend or TendJob.Remove) && TendRules.Allow(j, garden, bed, inPlan, choices)));
    }

    [Fact]
    public void AsksFirstWhereOthersMayHavePlanted()
    {
        Estate own = new() { Garden = new() }, company = new() { Kind = EstateKind.FreeCompanyHouse, Garden = new() }, empty = new() { Kind = EstateKind.FreeCompanyHouse };
        Assert.Equal((false, true, false), (TendRules.Asks(own), TendRules.Asks(company), TendRules.Asks(empty)));
        company.Garden!.Rule = TendRule.Everything;
        Assert.False(TendRules.Asks(company));
    }

    [Fact]
    public void ABedCanHaveACropOfItsOwn()
    {
        var garden = new Garden();
        var beds = garden.Planter(PlanterKind.Round, 1).Beds;
        beds.ForEach(b => b.Clear(Now));
        (beds[1].Then, beds[1].ThenSoil) = (Krakka, Soils.Best.Item);
        beds[2].Then = 0;
        beds[3].Rule = TendRule.OnlyWater;
        Dictionary<uint, int> bags = new() { [Crops.Find(Krakka)!.Seed] = 1, [Soils.Best.Item] = 1 };
        var steps = Plan();
        Assert.Equal([(1, Cabbage, Soils.Potting), (2, Krakka, Soils.Best.Item)], steps.Select(s => (s.Bed.Number, s.Crop!.Id, s.Soil)));

        bags.Clear();
        Assert.Equal([1], Plan().Select(s => s.Bed.Number));

        // Without a crop for the garden only that bed gets one.
        bags[Crops.Find(Krakka)!.Seed] = bags[Soils.Best.Item] = 2;
        Assert.Equal([2], TendPlan.For(garden, false, new(true, true, true, false), 0, Now, null, null, i => bags.GetValueOrDefault(i)).Select(s => s.Bed.Number));

        IReadOnlyList<TendStep> Plan() => TendPlan.For(garden, false, new(true, true, true, false), 0, Now, new(Crops.Find(Cabbage)!, Soils.Potting, 9, 9), null, i => bags.GetValueOrDefault(i));
    }
}
