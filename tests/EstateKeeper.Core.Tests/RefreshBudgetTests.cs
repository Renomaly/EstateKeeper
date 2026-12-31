using EstateKeeper.Core.Performance;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>A long list refreshes a few at a time, and every one of them gets its turn.</summary>
public class RefreshBudgetTests
{
    [Fact]
    public void AFrameHasRoomForAFewAndOnlyThoseThatCanWaitDo()
    {
        var budget = new RefreshBudget(2);
        Assert.True(budget.Take(1, canWait: true));
        Assert.True(budget.Take(1, canWait: true));
        Assert.False(budget.Take(1, canWait: true));
        Assert.True(budget.Take(1, canWait: false));
        Assert.Equal(1, budget.HeldBack);
        Assert.True(budget.Take(2, canWait: true));
        Assert.Equal(1, budget.HeldBack);
    }

    // As the Plots list does it: each plot's numbers last a minute, and the list looks at them every 20 seconds.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheLastOfALongListIsNotLeftBehind(bool again)
    {
        var budget = new RefreshBudget(12);
        var refreshed = new double[70];
        var next = 20d;
        for (var (second, frame) = (0d, 0); second < 600; second += 0.05, frame++)
        {
            if (second < next)
            {
                continue;
            }

            var before = budget.HeldBack;
            for (var i = 0; i < refreshed.Length; i++)
            {
                if (second - refreshed[i] >= 60 && budget.Take(frame, canWait: true))
                {
                    refreshed[i] = second;
                }
            }

            next = second + (again && budget.HeldBack != before ? RefreshBudget.Retry.TotalSeconds : 20);
        }

        // Without looking again soon, the last plots kept the age they had ten minutes earlier.
        Assert.Equal(again, refreshed.Min() > 500);
        Assert.Equal(!again, refreshed[^1] == 0);
    }
}
