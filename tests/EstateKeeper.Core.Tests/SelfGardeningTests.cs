using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Automatic gardening is off until the player turns it on, and until then everything is their own task (Renomaly, 2026-12-26).</summary>
public class SelfGardeningTests
{
    private const int KrakkaRoot = 49, Mimett = 46;

    private static readonly DateTimeOffset Now = new(2026, 12, 28, 19, 20, 0, TimeSpan.FromHours(11));
    private static readonly TendChoices All = new(Water: true, Harvest: true, Plant: true, Fertilize: false);

    private static Garden Garden(Action<List<Bed>> beds)
    {
        var garden = new Garden();
        beds(garden.Planter(PlanterKind.Oblong, 1).Beds);
        return garden;
    }

    private static void Grow(IEnumerable<Bed> beds, double planted, double watered)
    {
        foreach (var bed in beds)
        {
            bed.Plant(Crops.Find(KrakkaRoot)!, Soils.Potting, Now.AddHours(-planted));
            bed.Water(Now.AddHours(-watered));
        }
    }

    private static GardenPage Page(Garden garden) => new(garden, Now, TimeZoneInfo.Utc, c => $"Crop {c.Id}");

    [Theory]
    [InlineData(true, true, true, false, "When you start a round, EstateKeeper walks to your beds and waters, harvests and plants. Fertilising stays off, as you chose.")]
    [InlineData(true, false, false, false, "When you start a round, EstateKeeper walks to your beds and waters. Harvesting, planting and fertilising stay off, as you chose.")]
    [InlineData(true, true, true, true, "When you start a round, EstateKeeper walks to your beds and waters, harvests, plants and fertilises.")]
    [InlineData(false, false, false, false, "Nothing it can do is switched on. Choose what a round does in Settings, Gardening.")]
    public void TheNoticeSaysWhatItWillDo(bool water, bool harvest, bool plant, bool fertilize, string words) =>
        Assert.Equal(words, GardenNotice.Does(new(water, harvest, plant, fertilize), TendStart.OnPress));

    [Fact]
    public void TheNoticeSaysWhenItStartsByItself() =>
        Assert.StartsWith("As soon as you're in your yard, EstateKeeper walks", GardenNotice.Does(All, TendStart.InYard), StringComparison.Ordinal);

    [Fact]
    public void WhatEstateKeeperDoesntDoStaysWithThePlayer()
    {
        var garden = Garden(beds =>
        {
            Grow(beds.Take(3), 40, 23);
            Grow(beds.Skip(3), 80, 20);
        });
        var own = TendPlan.For(garden, false, All with { Harvest = false }, 0, Now);
        var left = TendRules.Left(TendPlan.For(garden, false, TendChoices.ByHand, 0, Now), own);
        Assert.Equal(3, own.Count(s => s.Job == TendJob.Water));
        Assert.Equal([(TendJob.Harvest, 4), (TendJob.Harvest, 5), (TendJob.Harvest, 6)], left.Select(s => (s.Job, s.Bed.Number)));
        Assert.Empty(TendRules.Left(own, own));
    }

    [Fact]
    public void APlanGrowsWhereEverythingMayBeDoneAndByHandAnywhere()
    {
        Estate own = new() { Garden = new() }, company = new() { Kind = EstateKind.FreeCompanyHouse, Garden = new() }, none = new();
        Assert.Equal((true, false, false), (TendRules.Plants(own, false), TendRules.Plants(company, false), TendRules.Plants(none, false)));
        Assert.Equal((true, true, false), (TendRules.Plants(own, true), TendRules.Plants(company, true), TendRules.Plants(none, true)));
        own.Garden!.Rule = TendRule.OnlyWater;
        company.Garden!.Rule = TendRule.Everything;
        Assert.Equal((false, true, true), (TendRules.Plants(own, false), TendRules.Plants(own, true), TendRules.Plants(company, false)));
    }

    [Fact]
    public void DeadCropsAreThePlayersToRemove()
    {
        // Two have been seen dead. EstateKeeper never pulls anything out that it hasn't planted for that itself.
        var garden = Garden(beds =>
        {
            Grow(beds.Take(2), 60, 50);
            Grow(beds.Skip(2), 40, 23);
            beds.Take(2).ToList().ForEach(b => b.See(BedLook.Dead, null, Now));
        });
        var steps = TendPlan.For(garden, false, TendChoices.ByHand, 0, Now);
        Assert.Equal([1, 2], steps.Where(s => s.Job == TendJob.Clear).Select(s => s.Bed.Number));
        Assert.DoesNotContain(TendPlan.For(garden, false, All, 0, Now), s => s.Job == TendJob.Clear);
        Assert.Equal("Water 4, remove 2 dead", GardenRound.Say(Page(garden), steps));

        // Alone they're the reason to go there.
        garden.Planters[0].Beds.Skip(2).ToList().ForEach(b => b.Water(Now));
        steps = [.. steps.Where(s => s.Job == TendJob.Clear)];
        Assert.Equal(("Remove 2 dead crops", new StatusText("dead crops", Tone.Lost)), (GardenRound.Say(Page(garden), steps), GardenRound.Why(Page(garden))));
        Assert.Equal("Remove 1 dead crop", GardenRound.Promise(0, 0, 0, 1));
        Assert.Equal("Harvest 1, remove 1 dead, plant 4", GardenRound.Promise(0, 1, 4, 1));
    }

    [Fact]
    public void OnceItsTurnedOnEachBedIsLookedAtFirst()
    {
        // What the player did by hand may have been missed.
        var garden = Garden(beds => Grow(beds, 40, 23));
        garden.LooksFrom = Now;
        var planter = garden.Planters[0];
        Assert.All(planter.Beds, b => Assert.True(garden.Looks(b)));
        Assert.Equal("Look at 6 beds again", GardenRound.Say(Page(garden), [.. planter.Beds.Select(b => new TendStep(planter, b, TendJob.Look, null))]));

        // Flowerpots are called that, and it says on which side of the door they are.
        var pot = new Planter { Kind = PlanterKind.Flowerpot, Beds = [new Bed()] };
        TendStep[] pots = [new(pot, pot.Beds[0], TendJob.Look, null)];
        TendStep[] beds = [new(planter, planter.Beds[0], TendJob.Look, null)];
        Assert.Equal(("Look at 1 flowerpot again", "The flowerpots are indoors. Go inside to start it."), (GardenRound.Say(Page(garden), pots), GardenRound.OtherSide(pots)));
        Assert.Equal(("Look at 1 bed again", "The garden is outdoors. Go outside to start it."), (GardenRound.Say(Page(garden), beds), GardenRound.OtherSide(beds)));
        Assert.Equal("Look at 2 beds again", GardenRound.Say(Page(garden), [.. pots, .. beds]));
        planter.Beds[0].LookedAt = planter.Beds[0].SeenAt = Now.AddMinutes(1);
        Assert.Equal([2, 3, 4, 5, 6], planter.Beds.Where(garden.Looks).Select(b => b.Number));
        garden.LooksFrom = null;
        Assert.DoesNotContain(planter.Beds, garden.Looks);
    }

    [Fact]
    public void ABedThatIsPlantedTwiceSaysSo()
    {
        // The first bed has nothing beside it yet to cross with, so its seed is pulled out and planted again.
        var planter = Garden(beds => beds.ForEach(b => b.Clear(Now))).Planters[0];
        var (one, other, best) = (Crops.Find(KrakkaRoot)!, Crops.Find(Mimett)!, Soils.Best.Item);
        List<TendStep> steps =
        [
            Step(1, TendJob.Lend, one, Soils.Potting), Step(2, TendJob.Plant, other, best), Step(3, TendJob.Plant, one, best),
            Step(1, TendJob.Remove, one), Step(1, TendJob.Plant, one, best),
        ];
        var guide = PlantGuide.Of(planter, steps)!;
        Assert.Equal("Plant in this order, 1 to 3", guide.Title);
        Assert.Equal("Bed 1 is planted twice: once the others are done, pull its seed out and plant it again.", guide.Note);
        Assert.Equal([("beds 1, 3", 3), ("bed 2", 1), ("bed 1 at first", 1), ("beds 1 to 3", 3)], guide.Lines.Select(l => (l.Beds, l.Takes)));
        Assert.Equal([(one.Seed, 2), (best, 3)], guide.Missing(i => i == best ? 0 : 1));
        guide.Mark(Now);
        Assert.Equal(new[] { (KrakkaRoot, best, Mimett), (Mimett, best, KrakkaRoot), (KrakkaRoot, best, Mimett) }, planter.Beds.Take(3).Select(b => (b.Crop, b.Soil, b.Beside)));

        // Whoever stopped in between only has that left.
        guide = PlantGuide.Of(planter, [Step(1, TendJob.Remove, one), Step(1, TendJob.Plant, one, best)])!;
        Assert.Equal(("Plant bed 1", "First pull out what's in bed 1. It was only there for the beds beside it."), (guide.Title, guide.Note));
        Assert.Null(PlantGuide.Of(planter, [Step(1, TendJob.Water, one)]));

        TendStep Step(int bed, TendJob job, Crop crop, uint soil = 0) => new(planter, planter.Beds[bed - 1], job, crop, soil);
    }

    [Fact]
    public void FlowerpotsArePlantedInOneGo()
    {
        Garden garden = new();
        List<Planter> pots = [.. Enumerable.Range(1, 4).Select(n => garden.Planter(PlanterKind.Flowerpot, n))];
        pots.ForEach(p => p.Beds.ForEach(b => b.Clear(Now)));
        var (onion, best) = (Crops.Find(50)!, Soils.Potting);
        var guides = pots.Select(p => PlantGuide.Of(p, [new(p, p.Beds[0], TendJob.Plant, onion, best)])!).ToList();
        Assert.Equal("Plant flowerpot 3", guides[2].Title);
        var all = PlantGuide.Of(guides, _ => 9)!;
        Assert.Equal("Plant flowerpots 1 to 4", all.Title);
        Assert.Equal([("flowerpots 1 to 4", 4), ("flowerpots 1 to 4", 4)], all.Lines.Select(l => (l.Beds, l.Takes)));
        Assert.Equal(pots, all.Planters);

        // As many as there are seeds for.
        var three = PlantGuide.Of(guides, i => i == onion.Seed ? 3 : 9)!;
        Assert.Equal([1, 2, 3], three.Beds.Select(b => b.Number));
        Assert.Null(PlantGuide.Of(guides, i => i == best ? 0 : 9));
        three.Mark(Now);
        Assert.Equal(new[] { 50, 50, 50, 0 }, pots.Select(p => p.Beds[0].Crop));
    }
}
