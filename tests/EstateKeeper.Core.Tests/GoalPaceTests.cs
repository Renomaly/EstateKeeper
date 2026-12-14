using EstateKeeper.Core.Money;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class GoalPaceTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void RecordsOncePerDay()
    {
        var points = new List<GoalProgressPoint>();
        Assert.True(GoalPace.Record(points, 100, Start.AddHours(3)));
        Assert.False(GoalPace.Record(points, 150, Start.AddHours(9)));
        Assert.Single(points);
        Assert.Equal(150, points[0].Available);
        Assert.True(GoalPace.Record(points, 200, Start.AddDays(1)));
        Assert.Equal(2, points.Count);
    }

    [Fact]
    public void PaceNeedsAWeekOfGrowingHistory()
    {
        var points = new List<GoalProgressPoint>();
        GoalPace.Record(points, 1_000_000, Start);
        GoalPace.Record(points, 2_000_000, Start.AddDays(3));
        Assert.Null(GoalPace.DaysToGo(points, 5_000_000, Start.AddDays(3)));

        GoalPace.Record(points, 11_000_000, Start.AddDays(10));
        Assert.Equal(5, GoalPace.DaysToGo(points, 5_000_000, Start.AddDays(10)));
        Assert.Null(GoalPace.DaysToGo(points, 0, Start.AddDays(10)));

        var falling = new List<GoalProgressPoint>();
        GoalPace.Record(falling, 9_000_000, Start);
        GoalPace.Record(falling, 4_000_000, Start.AddDays(10));
        Assert.Null(GoalPace.DaysToGo(falling, 5_000_000, Start.AddDays(10)));
    }

    [Fact]
    public void OnlyTheLastThirtyDaysCount()
    {
        var points = new List<GoalProgressPoint>();
        GoalPace.Record(points, 0, Start);
        GoalPace.Record(points, 50_000_000, Start.AddDays(5));
        GoalPace.Record(points, 50_000_000, Start.AddDays(40));
        GoalPace.Record(points, 60_000_000, Start.AddDays(50));
        Assert.Equal(10, GoalPace.DaysToGo(points, 10_000_000, Start.AddDays(50)));
    }
}
