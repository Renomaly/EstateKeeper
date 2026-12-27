using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>What Fish Meal saves, and how plans count on it (Renomaly, 2026-12-27: "Ensure you take these calculations into account when doing plans").</summary>
public class FishMealTests
{
    private const int Krakka = 49, Cabbage = 9, Mimett = 46, Apple = 17, Fig = 65, Kukuru = 36, Onion = 50;

    private static readonly DateTimeOffset Now = new(2027, 1, 2, 11, 0, 0, TimeSpan.FromHours(11));
    private static readonly CrossTable Table = new([(Mimett, Krakka, Cabbage), (Cabbage, Krakka, Cabbage), (Kukuru, Apple, Fig), (Onion, Mimett, Kukuru)]);

    private readonly CrossPatch deluxe = new(new Estate { Id = Guid.NewGuid(), Nickname = "Amberdome" }, PlanterKind.Deluxe), oblong = new(new Estate { Id = Guid.NewGuid(), Nickname = "Frostlantern" }, PlanterKind.Oblong);

    private readonly Dictionary<uint, SeedOffer> offers = new()
    {
        [Seed(Krakka)] = new(0, 3_480, true),
        [Seed(Cabbage)] = new(0, 900, true),
        [Seed(Apple)] = new(0, 700, true),
        [Seed(Fig)] = new(0, 1_500, true),
        [Soils.Best.Item] = new(0, 1_190),
        [Soils.Potting] = new(0, 120, true),
        [Crops.Find(Onion)!.Item] = new(0, 127_000),
        [TendPlan.Fertilizer] = new(0, 21, true),
    };

    private static uint Seed(int crop) => Crops.Find(crop)!.Seed;

    private CrossAsking Asking(CrossFeeding feeds, bool keeps = false) =>
        new(Table, new(Onion, keeps ? 0 : 10, Crops: true) { Keeps = keeps }, [deluxe, oblong], new(Now, c => offers.GetValueOrDefault(Seed(c))?.Owned ?? 0, []), i => offers.GetValueOrDefault(i) ?? new(), CrossOutlook.Even) { Feeds = feeds };

    // From the table on https://www.ffxivgardening.com/fertilizer-analysis: a ten-day crop with ten of them, one an hour, saves 22 hours.
    [Theory]
    [InlineData(240, CrossFeeding.Start, 1, 22.5, 10)]
    [InlineData(120, CrossFeeding.Start, 1, 11.0, 10)]
    [InlineData(240, CrossFeeding.Daily, 1, 12.0, 9)]
    [InlineData(240, CrossFeeding.Daily, 2, 7.0, 5)]
    [InlineData(24, CrossFeeding.Daily, 1, 0, 0)]
    [InlineData(240, CrossFeeding.None, 1, 0, 0)]
    public void SavesAHundredthOfTheTimeThatsLeft(double hours, CrossFeeding feeds, int every, double saves, int meals)
    {
        var fed = FishMeal.Grows(hours, feeds, every);
        Assert.InRange(hours - fed.Hours, saves * 0.95, (saves * 1.05) + 0.01);
        Assert.Equal(meals, fed.Meals);
    }

    [Fact]
    public void ACropInTheGroundCountsWithWhatItsStillToGet()
    {
        Bed bed = new() { Number = 1 };
        bed.Plant(Crops.Find(Onion)!, Soils.Potting, Now);
        var ready = bed.ReadyAt!.Value;
        Assert.Equal((ready, 0), FishMeal.Left(bed, CrossFeeding.None, 1, Now));
        var whole = FishMeal.Left(bed, CrossFeeding.Daily, 1, Now);
        Assert.Equal(9, whole.Meals);

        // Each one brings the real date closer, and the likely one stays where it is.
        for (var day = 0; day < 9; day++)
        {
            Assert.True(FishMeal.Due(bed, CrossFeeding.Daily, Now.AddDays(day)));
            bed.Fertilize(Now.AddDays(day));
            Assert.False(FishMeal.Due(bed, CrossFeeding.Daily, Now.AddDays(day).AddHours(2)));
            var left = FishMeal.Left(bed, CrossFeeding.Daily, 1, Now.AddDays(day));
            Assert.Equal(8 - day, left.Meals);
            Assert.InRange((left.Ready!.Value - whole.Ready!.Value).Duration(), TimeSpan.Zero, TimeSpan.FromMinutes(1));
        }

        Assert.Equal(bed.ReadyAt!.Value, whole.Ready!.Value, TimeSpan.FromMinutes(1));
        Assert.InRange((ready - bed.ReadyAt.Value).TotalHours, 11, 13);
        Assert.False(FishMeal.Due(bed, CrossFeeding.Daily, bed.ReadyAt.Value.AddHours(-20)));
    }

    [Fact]
    public void TenAtTheStartAreForTheFirstHours()
    {
        Bed bed = new() { Number = 1 };
        bed.Plant(Crops.Find(Onion)!, Soils.Potting, Now);
        Assert.Equal(10, FishMeal.Left(bed, CrossFeeding.Start, 1, Now).Meals);
        for (var hour = 0; hour < 10; hour++)
        {
            Assert.True(FishMeal.Due(bed, CrossFeeding.Start, Now.AddHours(hour)));
            bed.Fertilize(Now.AddHours(hour));
            Assert.False(FishMeal.Due(bed, CrossFeeding.Start, Now.AddHours(hour + 0.5)));
        }

        Assert.False(FishMeal.Due(bed, CrossFeeding.Start, Now.AddHours(10)));
        Assert.Equal(0, FishMeal.Left(bed, CrossFeeding.Start, 1, Now.AddHours(10)).Meals);

        // Who comes too late for them has missed them.
        Bed late = new() { Number = 2 };
        late.Plant(Crops.Find(Onion)!, Soils.Potting, Now);
        Assert.False(FishMeal.Due(late, CrossFeeding.Start, Now.AddHours(13)));
        Assert.Equal((late.ReadyAt, 0), FishMeal.Left(late, CrossFeeding.Start, 1, Now.AddHours(13)));
    }

    [Fact]
    public void ThePlannerUsesItWhereItPaysOff()
    {
        // Ten onions are worth more than a million gil, so days count.
        var ways = CrossWays.Of(Asking(CrossFeeding.Worth));
        var best = ways[CrossWayKind.Balanced];
        Assert.Equal(CrossFeeding.Daily, best.Strategy.Feeds);
        Assert.InRange(CrossWays.Of(Asking(CrossFeeding.None))[CrossWayKind.Balanced].Dates!.Days - best.Dates!.Days, 1, 8);
        var need = Assert.Single(best.Needs, n => n.Item == TendPlan.Fertilizer);
        Assert.Equal(best.Dates!.Growths.Sum(g => g.Meals * g.Beds.Count), need.Need);
        Assert.InRange(need.Need, 100, 600);

        // The same plan costs the Fish Meal more, on average.
        var plain = best.Strategy.Copy();
        plain.Feeds = CrossFeeding.None;
        var search = new CrossSearch(Asking(CrossFeeding.Daily));
        Assert.InRange(search.Tried(best.Strategy, 400)!.Spend - search.Tried(plain, 400)!.Spend, 1_000, 21 * 700);

        // Who wants none gets none.
        Assert.All(CrossWays.Of(Asking(CrossFeeding.None)).All, w => Assert.Equal((CrossFeeding.None, 0), (w.Strategy.Feeds, w.Meals)));

        // When it's dear it isn't worth it, but whoever chose it gets it all the same.
        offers[TendPlan.Fertilizer] = new(0, 1_000);
        Assert.Equal(CrossFeeding.None, CrossWays.Of(Asking(CrossFeeding.Worth))[CrossWayKind.Balanced].Strategy.Feeds);
        Assert.All(CrossWays.Of(Asking(CrossFeeding.Daily)).All.Where(w => w.Kind != CrossWayKind.Buy), w => Assert.Equal(CrossFeeding.Daily, w.Strategy.Feeds));
    }

    [Fact]
    public void ThePageSaysWhatItDoesForAPlan()
    {
        var (none, daily, start) = (CrossWays.Of(Asking(CrossFeeding.None)).Best!, CrossWays.Of(Asking(CrossFeeding.Daily)).Best!, CrossWays.Of(Asking(CrossFeeding.Start)).Best!);
        Assert.Matches("^With one Fish Meal for each crop at every visit, the plan is done about [\\w ]+ sooner and costs about [\\d,]+ gil more\\.$", GrowPage.Feeding(none, daily, "Fish Meal"));
        Assert.Matches("^About [\\d,]+ Fish Meal for [\\w-]+ crops, one each at every visit\\. Without it the plan takes about [\\w ]+ longer and costs about [\\d,]+ gil less\\.$", GrowPage.Feeding(daily, none, "Fish Meal"));
        Assert.Matches("^About [\\d,]+ Fish Meal for [\\w-]+ crops, one an hour each in the first ten hours\\. Without it ", GrowPage.Feeding(start, none, "Fish Meal"));

        // The page compares with what the player would get, or with the same plan where that would say nothing about Fish Meal.
        Assert.Equal(daily.Strategy.Key, CrossWays.Other(Asking(CrossFeeding.None), none)!.Strategy.Key);
        Assert.Equal(none.Strategy.Key, CrossWays.Other(Asking(CrossFeeding.Worth), daily)!.Strategy.Key);
        Assert.Null(CrossWays.Other(Asking(CrossFeeding.None), CrossWays.Buying(Asking(CrossFeeding.None))));
        Assert.EndsWith(" the plan takes about as long.", GrowPage.Feeding(daily, daily, "Fish Meal"), StringComparison.Ordinal);
        Assert.Contains("waters, fertilises, harvests and plants", GrowPage.EachDay(daily, automatic: true), StringComparison.Ordinal);
        Assert.Contains("water, fertilise, harvest and plant", GrowPage.EachDay(daily, automatic: false), StringComparison.Ordinal);
        Assert.Contains("waters, harvests and plants", GrowPage.EachDay(none, automatic: true), StringComparison.Ordinal);
        Assert.Equal("waters, fertilises and plants", TendPlan.Does(new(true, false, true, true)));
    }

    [Fact]
    public void TenAtTheStartAreAlwaysUsedWhenThePlayerSaysSo()
    {
        var ways = CrossWays.Of(Asking(CrossFeeding.Start));
        Assert.All(ways.All.Where(w => w.Kind != CrossWayKind.Buy), w => Assert.Equal(CrossFeeding.Start, w.Strategy.Feeds));
        Assert.All(ways.Best!.Dates!.Growths.Where(g => Crops.Find(g.Crop)!.GrowHours > 48), g => Assert.Equal(FishMeal.AtStart, g.Meals));
    }

    [Fact]
    public void NobodySellingItHoldsNothingUp()
    {
        offers.Remove(TendPlan.Fertilizer);
        var ways = CrossWays.Of(Asking(CrossFeeding.Start));
        Assert.True(ways.Best!.Works);
        Assert.Equal(0, ways.Best.Unpriced);
    }

    [Fact]
    public void GrowsMoreAWeekWhenItKeepsGrowing()
    {
        var strategy = CrossWays.Of(Asking(CrossFeeding.None, keeps: true)).Best!.Strategy.Copy();
        CrossSearch search = new(Asking(CrossFeeding.Daily, keeps: true));
        var without = search.Whole(strategy, CrossWayKind.Balanced)!.Dates!.Flow!;
        strategy.Feeds = CrossFeeding.Daily;
        Assert.InRange(search.Whole(strategy, CrossWayKind.Balanced)!.Dates!.Flow!.Weekly / without.Weekly, 1.005, 1.12);
    }
}
