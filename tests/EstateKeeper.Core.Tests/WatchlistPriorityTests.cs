using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Watchlist;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Overview watchlist order (audit 2026-12-20, mock-up A).</summary>
public class WatchlistPriorityTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Cycle = new(2026, 12, 17, 0, 0, 0, TimeSpan.Zero);

    private static WatchStatus Status(int plot, bool forSale = false, bool fits = false, bool isNew = false, int? added = null, PlotWant want = PlotWant.Normal) =>
        new(new WatchedPlot { Plot = plot, Want = want }, forSale, fits, null, isNew, added);

    [Fact]
    public void ForSaleAndFitsGoalComeFirstThenChangesThenForSale()
    {
        var quiet = Status(1);
        var forSale = Status(2, forSale: true);
        var jumped = Status(3, forSale: true, added: 5);
        var fits = Status(4, forSale: true, fits: true);
        var favourite = Status(5, want: PlotWant.Favourite);

        var order = WatchlistPriority.Order([quiet, forSale, jumped, fits, favourite]).Select(s => s.Plot.Plot);

        Assert.Equal([4, 3, 2, 5, 1], order);
    }

    [Fact]
    public void TiesKeepThePlayersOrder()
    {
        var order = WatchlistPriority.Order([Status(7), Status(3), Status(9)]).Select(s => s.Plot.Plot);
        Assert.Equal([7, 3, 9], order);
    }

    [Fact]
    public void SmallJumpsAreNotAChange()
    {
        Assert.False(Status(1, added: WatchlistPriority.SignificantJump - 1).Changed);
        Assert.True(Status(1, added: WatchlistPriority.SignificantJump).Changed);
        Assert.True(Status(1, isNew: true).Changed);
        Assert.False(Status(1).Notable);
        Assert.True(Status(1, forSale: true).Notable);
    }

    private static LotteryObservation Seen(int entries, DateTimeOffset at, DateTimeOffset? cycle = null, int plot = 8) => new()
    {
        World = "Adamantoise",
        District = ResidentialDistrict.Goblet,
        Ward = 3,
        Plot = plot,
        CycleStart = cycle ?? Cycle,
        ObservedAt = at,
        Entries = entries,
    };

    private static int? Added(IEnumerable<LotteryObservation> seen, int? now) =>
        WatchlistPriority.EntriesAdded(seen, "adamantoise", ResidentialDistrict.Goblet, 3, 8, Cycle, now, Now);

    [Fact]
    public void EntriesAddedComparesWithTheLastCountFromADayAgo()
    {
        var seen = new[] { Seen(1, Now.AddDays(-2)), Seen(4, Now.AddHours(-30)), Seen(9, Now.AddHours(-2)) };
        Assert.Equal(7, Added(seen, 11));
    }

    [Fact]
    public void EntriesAddedNeedsACountFromADayAgoInTheSamePeriod()
    {
        Assert.Null(Added([Seen(2, Now.AddHours(-3))], 10));
        Assert.Null(Added([Seen(2, Now.AddDays(-2), cycle: Cycle.AddDays(-9))], 10));
        Assert.Null(Added([Seen(2, Now.AddDays(-2), plot: 9)], 10));
        Assert.Null(Added([Seen(2, Now.AddDays(-2))], null));
    }
}
