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

    private CrossAsking Asking(bool keeps = false, long purse = long.MaxValue) =>
        new(Table, new(Onion, keeps ? 0 : 10, Crops: true) { Keeps = keeps }, [deluxe, oblong], new(Now, c => offers.GetValueOrDefault(Seed(c))?.Owned ?? 0, []), i => offers.GetValueOrDefault(i) ?? new(), CrossOutlook.Even) { Purse = purse };

    private CrossFed Ways(bool keeps = false) => new(Asking(keeps), CrossWays.Of(Asking(keeps)));

    private static Bed Planted(int number = 1)
    {
        Bed bed = new() { Number = number };
        bed.Plant(Crops.Find(Onion)!, Soils.Potting, Now);
        return bed;
    }

    // From the table on https://www.ffxivgardening.com/fertilizer-analysis: a ten-day crop with ten of them, one an hour, saves 22 hours.
    [Theory]
    [InlineData(240, CrossFeeding.Start, 22.5, 10)]
    [InlineData(120, CrossFeeding.Start, 11.0, 10)]
    [InlineData(240, CrossFeeding.Daily, 12.0, 9)]
    [InlineData(240, (CrossFeeding)2, 22.4, 17)]
    [InlineData(24, CrossFeeding.Daily, 0, 0)]
    [InlineData(240, CrossFeeding.None, 0, 0)]
    public void SavesAHundredthOfTheTimeThatsLeft(double hours, CrossFeeding feeds, double saves, int meals)
    {
        var fed = FishMeal.Grows(hours, feeds);
        Assert.InRange(hours - fed.Hours, saves * 0.95, (saves * 1.05) + 0.01);
        Assert.Equal(meals, fed.Meals);
    }

    [Fact]
    public void MoreOftenIsAlwaysSoonerAndTakesMore()
    {
        Assert.Equal([0, 1, 2, 3, 4, 6, 8, 12, 24, null], FishMeal.Choices.Select(FishMeal.TimesOf));
        Assert.Null(FishMeal.TimesOf(CrossFeeding.Worth));
        foreach (var hours in Crops.All.Select(c => (double)c.GrowHours).Where(h => h > 48).Distinct())
        {
            var grows = FishMeal.Choices.Where(f => f != CrossFeeding.Start).Select(f => FishMeal.Grows(hours, f)).ToList();
            Assert.All(grows.Zip(grows.Skip(1)), g => Assert.True(g.Second.Hours < g.First.Hours && g.Second.Meals > g.First.Meals));

            // Ten at the start are more than one a day, and less than one an hour until the end.
            Assert.InRange(FishMeal.Grows(hours, CrossFeeding.Start).Hours, grows[^1].Hours, grows[1].Hours);
        }
    }

    // The buttons beside the number go from one choice to the next, also when the player typed one that isn't there.
    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(4, 5, 6)]
    [InlineData(6, 5, 4)]
    [InlineData(12, 13, 24)]
    [InlineData(24, 23, 12)]
    [InlineData(2, 7, 8)]
    [InlineData(1, 0, 0)]
    public void TheNumberStepsThroughTheChoices(int from, int to, int next) => Assert.Equal(next, FishMeal.Step(from, to));

    [Theory]
    [InlineData(1, 9)]
    [InlineData(3, 24)]
    [InlineData(24, 101)]
    public void ACropInTheGroundCountsWithWhatItsStillToGet(int times, int meals)
    {
        var (bed, feeds) = (Planted(), FishMeal.Times(times));
        var ready = bed.ReadyAt!.Value;
        Assert.Equal((ready, 0), FishMeal.Left(bed, CrossFeeding.None, Now));
        var whole = FishMeal.Left(bed, feeds, Now);
        Assert.Equal((meals, meals), (whole.Meals, FishMeal.Grows(240, feeds).Meals));
        Assert.Equal(FishMeal.Grows(240, feeds).Hours, (whole.Ready!.Value - Now).TotalHours, 0.001);

        // Each one brings the real date closer, and the likely one stays where it is.
        for (var meal = 0; meal < whole.Meals; meal++)
        {
            var at = Now.AddHours(24.0 / times * meal);
            Assert.True(FishMeal.Due(bed, feeds, at));
            bed.Fertilize(at);
            Assert.False(FishMeal.Due(bed, feeds, at.AddMinutes(30)));
            var left = FishMeal.Left(bed, feeds, at);
            Assert.Equal(whole.Meals - 1 - meal, left.Meals);
            Assert.InRange((left.Ready!.Value - whole.Ready!.Value).Duration(), TimeSpan.Zero, TimeSpan.FromMinutes(1));
        }

        Assert.Equal(bed.ReadyAt!.Value, whole.Ready!.Value, TimeSpan.FromMinutes(1));
        Assert.Null(FishMeal.Next(bed, feeds, bed.ReadyAt.Value.AddHours(-20)));
    }

    [Fact]
    public void NobodyHasToComeOnTheMinute()
    {
        var bed = Planted();
        Assert.Equal(Now, FishMeal.Next(bed, CrossFeeding.Daily, Now));
        bed.Fertilize(Now);
        Assert.Equal(Now.AddHours(20), FishMeal.Next(bed, CrossFeeding.Daily, Now));
        Assert.Equal(Now.AddHours(10), FishMeal.Next(bed, FishMeal.Times(2), Now));
        Assert.Equal(Now.AddHours(1), FishMeal.Next(bed, CrossFeeding.Hourly, Now));
        Assert.Null(FishMeal.Next(bed, CrossFeeding.None, Now));

        // Who comes later than that is due at once, and nothing is made up for.
        Assert.Equal(Now.AddDays(2), FishMeal.Next(bed, FishMeal.Times(2), Now.AddDays(2)));

        // A dead one or an empty bed takes none.
        Assert.Null(FishMeal.Next(new() { Number = 3 }, CrossFeeding.Hourly, Now));
    }

    [Fact]
    public void TenAtTheStartAreForTheFirstHours()
    {
        var bed = Planted();
        Assert.Equal(10, FishMeal.Left(bed, CrossFeeding.Start, Now).Meals);
        for (var hour = 0; hour < 10; hour++)
        {
            Assert.True(FishMeal.Due(bed, CrossFeeding.Start, Now.AddHours(hour)));
            bed.Fertilize(Now.AddHours(hour));
            Assert.False(FishMeal.Due(bed, CrossFeeding.Start, Now.AddHours(hour + 0.5)));
        }

        Assert.False(FishMeal.Due(bed, CrossFeeding.Start, Now.AddHours(10)));
        Assert.Equal(0, FishMeal.Left(bed, CrossFeeding.Start, Now.AddHours(10)).Meals);

        // Who comes too late for them has missed them.
        var late = Planted(2);
        Assert.False(FishMeal.Due(late, CrossFeeding.Start, Now.AddHours(13)));
        Assert.Equal((late.ReadyAt, 0), FishMeal.Left(late, CrossFeeding.Start, Now.AddHours(13)));
    }

    [Fact]
    public void OnlyTheFishMealMovesAPlansFigures()
    {
        var ways = Ways();
        Assert.Null(ways.With(CrossFeeding.None));
        var none = ways.Work(CrossFeeding.None);
        double days = double.MaxValue, spend = 0;
        foreach (var feeds in FishMeal.Choices.Where(f => f != CrossFeeding.Start))
        {
            var fed = ways.Work(feeds);
            Assert.Equal(feeds, fed.Feeds);
            Assert.All(fed.All.Where(w => w.Kind != CrossWayKind.Buy), w => Assert.Equal(feeds, w.Strategy.Feeds));
            Assert.Equal(none.Best!.Kind, fed.Best!.Kind);
            Assert.Equal(none.Best.Strategy.Crosses.Keys.Order(), fed.Best.Strategy.Crosses.Keys.Order());
            Assert.True(fed.Best.Dates!.Days < days && fed.Best.Spend > spend);
            (days, spend) = (fed.Best.Dates.Days, fed.Best.Spend);
            Assert.Equal(fed.Best.Dates.Growths.Sum(g => g.Meals * g.Beds.Count), fed.Best.Needs.Where(n => n.Item == TendPlan.Fertilizer).Sum(n => n.Need));

            // Once it's worked out, it's there at once.
            Assert.True(ways.Knows(fed.Best, feeds));
            Assert.Same(fed.Best.Dates, ways.With(feeds)!.Best!.Dates);
        }

        // Ten at the start go to every crop that grows for longer than two days.
        var start = ways.Work(CrossFeeding.Start).Best!;
        Assert.All(start.Dates!.Growths.Where(g => Crops.Find(g.Crop)!.GrowHours > 48), g => Assert.Equal(FishMeal.AtStart, g.Meals));
        Assert.InRange(GrowPage.Gain(start, none.Best!), GrowPage.Gain(ways.Work(CrossFeeding.Daily).Best!, none.Best!), GrowPage.Gain(ways.Work(CrossFeeding.Hourly).Best!, none.Best!));
    }

    [Fact]
    public void WhoLeavesItToEstateKeeperHasOneADayWhereItsWorthIt()
    {
        // Ten onions are worth more than a million gil.
        Assert.Equal(CrossFeeding.Daily, Ways().Work(CrossFeeding.Worth).Best!.Strategy.Feeds);

        // When it's dear it isn't worth it, but whoever chose it gets it all the same.
        offers[TendPlan.Fertilizer] = new(0, 5_000);
        var ways = Ways();
        Assert.Equal(CrossFeeding.None, ways.Work(CrossFeeding.Worth).Best!.Strategy.Feeds);
        Assert.Equal(CrossFeeding.Daily, ways.Work(CrossFeeding.Daily).All[0].Strategy.Feeds);
    }

    [Fact]
    public void AWayThatCostsMoreThanThePlayerHasIsntRecommended()
    {
        var none = Ways().Work(CrossFeeding.None).Best!;
        var asked = Asking(purse: none.Spend + 2_000);
        CrossFed ways = new(asked, CrossWays.Of(asked));
        Assert.NotNull(ways.Work(CrossFeeding.None).Best);
        Assert.True(ways.Work(CrossFeeding.Hourly).Best is not { } best || best.Spend <= asked.Gil);
    }

    [Fact]
    public void NobodySellingItHoldsNothingUp()
    {
        offers.Remove(TendPlan.Fertilizer);
        var ways = Ways().Work(CrossFeeding.Start);
        Assert.True(ways.Best!.Works);
        Assert.Equal(0, ways.Best.Unpriced);
    }

    [Fact]
    public void ThePageSaysWhatItDoesForAPlan()
    {
        var ways = Ways();
        CrossWay Of(CrossFeeding feeds) => ways.Work(feeds).Best!;
        var none = Of(CrossFeeding.None);
        var (gain, costs) = GrowPage.Fertilised(Of(FishMeal.Times(2)), none, "Fish Meal");
        Assert.Matches("^\\d\\.\\d days sooner with fertiliser$", gain[0]);
        Assert.Matches("^[\\d,]+ of it for [\\d,]+ Fish Meal$", costs[0]);
        Assert.Equal("Without fertiliser", GrowPage.Fertilised(none, none, "Fish Meal").Gain[0]);

        Assert.StartsWith("Each day you start a round, and EstateKeeper waters, harvests and plants.", GrowPage.EachDay(none, automatic: true), StringComparison.Ordinal);
        Assert.StartsWith("Each day you start a round, and EstateKeeper waters, fertilises, harvests and plants.", GrowPage.EachDay(Of(CrossFeeding.Daily), automatic: true), StringComparison.Ordinal);
        Assert.StartsWith("Twice a day EstateKeeper shows you what to water, fertilise, harvest and plant", GrowPage.EachDay(Of(FishMeal.Times(2)), automatic: false), StringComparison.Ordinal);
        Assert.StartsWith("Each hour ", GrowPage.EachDay(Of(CrossFeeding.Hourly), automatic: false), StringComparison.Ordinal);
        Assert.Contains("plan uses about ", GrowPage.MealsOf(Of(CrossFeeding.Start), "Fish Meal"), StringComparison.Ordinal);
        Assert.Equal("This plan uses no Fish Meal.", GrowPage.MealsOf(none, "Fish Meal"));
        Assert.Equal("waters, fertilises and plants", TendPlan.Does(new(true, false, true, true)));
    }

    [Theory]
    [InlineData(2.34, false, "2.3 days sooner")]
    [InlineData(0.99, false, "1.0 days sooner")]
    [InlineData(0.6, false, "14 hours sooner")]
    [InlineData(0.04, false, "1 hour sooner")]
    [InlineData(0.01, false, "Not sooner")]
    [InlineData(-3, false, "Not sooner")]
    [InlineData(0.72, true, "0.7 more a month")]
    [InlineData(0.04, true, "About as many")]
    public void AGainIsSaidAsAPlayerWouldSayIt(double gain, bool keeps, string says) => Assert.Equal(says, GrowPage.Gains(gain, keeps));

    [Fact]
    public void GrowsMoreAMonthWhenItKeepsGrowing()
    {
        var ways = Ways(keeps: true);
        var none = ways.Work(CrossFeeding.None).Best!;
        double gain = 0;
        foreach (var feeds in new[] { 1, 2, 6, 24 }.Select(FishMeal.Times))
        {
            var fed = ways.Work(feeds).Best!;
            Assert.True(GrowPage.Gain(fed, none) > gain);
            gain = GrowPage.Gain(fed, none);
        }

        var (more, each) = GrowPage.Fertilised(ways.Work(CrossFeeding.Daily).Best!, none, "Fish Meal");
        Assert.Matches("^\\d\\.\\d more a month with fertiliser$", more[0]);
        Assert.Matches("^[\\d,]+ of it for fertiliser$", each[0]);
        Assert.Matches("^This plan uses about [\\d,]+ Fish Meal a week\\.$", GrowPage.MealsOf(ways.Work(CrossFeeding.Daily).Best!, "Fish Meal"));
        Assert.EndsWith(", two visits a day", KeepPage.About(ways.Work(FishMeal.Times(2)).Best!), StringComparison.Ordinal);
    }
}
