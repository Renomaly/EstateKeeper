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
        Assert.Equal(15, GardenRules.Crops.Count);
        Assert.All(GardenRules.Crops, crop =>
        {
            var known = Crops.OfSeed(crop.Seed);
            Assert.NotNull(known);
            Assert.Equal((crop.Fruit, crop.Grows, crop.Wilts), (known.Item, known.GrowHours, known.WiltHours));
        });
        Assert.Equal((Soils.Potting, Soils.Best.Item, TendPlan.Fertilizer), (GardenRules.PottingSoil, GardenRules.BestSoil, GardenRules.FishMeal));
        Assert.All(Soils.All, s => Assert.Equal(Soils.ForCrossing.FirstOrDefault(c => c.Item == s)?.CrossesIn100 ?? 0, GardenRules.TakeIn100(s)));
        Assert.Equal(TimeSpan.FromMinutes(GardenRules.MinutesBetweenLooks), Bed.GameUpdate);
    }

    [Fact]
    public void The_world_and_the_planner_cross_the_same_pairs()
    {
        var table = CrossTable.Known;
        var checkedPairs = 0;
        foreach (var one in GardenRules.Crops)
        {
            foreach (var other in GardenRules.Crops.Where(c => c.Seed != one.Seed))
            {
                if (GardenRules.Cross(one.Seed, other.Seed) is not { } gives)
                {
                    continue;
                }

                // Every crop the list says comes of these two, and no other.
                var (a, b) = (Crops.OfSeed(one.Seed)!.Id, Crops.OfSeed(other.Seed)!.Id);
                var listed = table.Crossed.Where(c => table.For(c).Any(p => (p.One, p.Other) == (a, b) || (p.One, p.Other) == (b, a))).Select(c => Crops.Find(c)!.Seed);
                Assert.Equal(gives.Order(), listed.Order());
                checkedPairs++;
            }
        }

        Assert.Equal(2 * 72, checkedPairs);
    }

    [Fact]
    public void The_world_and_the_planner_have_the_same_beds_side_by_side()
    {
        foreach (var (world, planner) in new[] { (WorldPatchKind.Round, PlanterKind.Round), (WorldPatchKind.Oblong, PlanterKind.Oblong), (WorldPatchKind.Deluxe, PlanterKind.Deluxe) })
        {
            Assert.Equal(GardenRules.Beds(world), Garden.BedsIn(planner));
            Assert.All(Enumerable.Range(1, GardenRules.Beds(world)), bed => Assert.Equal(GardenRules.Beside(world, bed).Order(), Garden.Beside(planner, bed).Order()));
        }
    }
}
#endif
