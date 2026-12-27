#if QA_BUILD
using EstateKeeper.Core.Gardening;
using EstateKeeper.QA;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// The pretend world has the game's rules a second time, written down apart from the planner's. Where the two say something
/// different, one of them is wrong.
/// </summary>
public sealed class GardenRulesTests
{
    [Fact]
    public void The_world_and_the_planner_know_the_same_crops()
    {
        Assert.Equal(Crops.All.Count(c => !c.PotOnly), GardenRules.Crops.Count);
        Assert.All(GardenRules.Crops, crop =>
        {
            var known = Crops.OfSeed(crop.Seed);
            Assert.NotNull(known);
            Assert.Equal((crop.Fruit, crop.Grows, crop.Wilts), (known.Item, known.GrowHours, known.WiltHours));
            Assert.All(Soils.All, soil => Assert.Equal(known.YieldIn(soil), GardenRules.YieldIn(crop, soil)));
        });
        Assert.Equal((Soils.Potting, Soils.Best.Item, TendPlan.Fertilizer), (GardenRules.PottingSoil, GardenRules.BestSoil, GardenRules.FishMeal));
        Assert.All(Soils.All, s => Assert.Equal(Soils.ForCrossing.FirstOrDefault(c => c.Item == s)?.CrossesIn100 ?? 0, GardenRules.TakeIn100(s)));
        Assert.Equal(TimeSpan.FromMinutes(GardenRules.MinutesBetweenLooks), Bed.GameUpdate);
    }

    // The world works out what two crops give from their families and ranks, and the planner looks it up in the list of FFXIV
    // Gardening. All 3,240 pairs of the world's crops come out the same, and each seed as often.
    [Fact]
    public void The_world_and_the_planner_cross_the_same_pairs()
    {
        var table = CrossTable.Known.Crossed.SelectMany(CrossTable.Known.For).DistinctBy(p => (p.One, p.Other)).ToDictionary(p => (p.One, p.Other));
        var crossing = 0;
        foreach (var one in GardenRules.Crops)
        {
            foreach (var other in GardenRules.Crops.Where(c => c.Seed != one.Seed))
            {
                var gives = GardenRules.Cross(one.Seed, other.Seed)!;
                var (a, b) = (Crops.OfSeed(one.Seed)!.Id, Crops.OfSeed(other.Seed)!.Id);
                var pair = table.GetValueOrDefault((Math.Min(a, b), Math.Max(a, b)));
                Assert.Equal(
                    gives.Where(g => g != 0).Distinct().Order().Select(g => (Seed: g, Share: (double)gives.Count(x => x == g) / gives.Count)),
                    (pair?.Gives ?? []).Select(g => (Crops.Find(g)!.Seed, pair!.Share(g))).OrderBy(g => g.Seed));
                crossing += gives.Count > 0 ? 1 : 0;
            }
        }

        // Nothing ever comes of the others, such as a fig beside an apricot or a Mimett Gourd beside a Sylkis Bud.
        Assert.Equal(2 * 2_795, crossing);
    }

    [Fact]
    public void The_world_and_the_planner_have_the_same_beds_side_by_side()
    {
        foreach (var (world, planner) in new[] { (WorldPatchKind.Round, PlanterKind.Round), (WorldPatchKind.Oblong, PlanterKind.Oblong), (WorldPatchKind.Deluxe, PlanterKind.Deluxe), (WorldPatchKind.Flowerpot, PlanterKind.Flowerpot) })
        {
            Assert.Equal(GardenRules.Beds(world), Garden.BedsIn(planner));
            Assert.All(Enumerable.Range(1, GardenRules.Beds(world)), bed => Assert.Equal(GardenRules.Beside(world, bed).Order(), Garden.Beside(planner, bed).Order()));
        }
    }
}
#endif
