using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>The planner's own ways, played a dozen times each. That takes a while, so it runs beside the other tests of played plans.</summary>
public class PlayedWaysTests : PlayedPlans
{
    [Theory]
    [InlineData(CrossWayKind.Balanced)]
    [InlineData(CrossWayKind.Cheapest)]
    public void ThePlannersOwnWaysGetThereForAboutWhatTheySay(CrossWayKind kind)
    {
        var ways = CrossWays.Of(Garden(0).Course().Asking(Table, TenOnions, CrossPatch.Of(Homes(), PlayedGarden.Start), i => prices.GetValueOrDefault(i) ?? new()));
        var way = ways[kind];
        List<(double Days, double Gil, double Visits)> went = [];
        for (var luck = 0; luck < 12; luck++)
        {
            var garden = Garden(luck);
            garden.Begin(TenOnions, way.Strategy.Copy(), way.Kind, ways.Day);
            garden.Play();
            Assert.NotNull(garden.Use.DoneAt);
            Assert.True(garden.Held(Crops.Find(Onion)!.Item) >= 10);
            went.Add(((garden.Now - PlayedGarden.Start).TotalDays, garden.Spent, garden.Visits));
        }

        // It learns from each harvest, so it may do better than it said at the start, but hardly worse. The average of a dozen plans
        // is off by 8% as often as not: over 80 of them it was 80 days where 78.5 were promised.
        Assert.InRange(went.Average(w => w.Days), way.Dates!.Days * 0.75, way.Dates.Days * 1.15);
        Assert.InRange(went.Average(w => w.Gil), way.Dates.Spend * 0.75, way.Dates.Spend * 1.15);
        Assert.InRange(went.Average(w => w.Visits), way.Visits * 0.75, way.Visits * 1.15);

        IReadOnlyList<Estate> Homes() => [PlayedGarden.Home("Amberdome", PlanterKind.Deluxe), PlayedGarden.Home("Frostlantern", PlanterKind.Oblong)];
    }
}
