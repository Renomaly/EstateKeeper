using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class StallWatchTests
{
    [Fact]
    public void ATripThatKeepsMovingNeverStalls()
    {
        var watch = new StallWatch();
        for (var now = 0L; now < 120_000; now += 250)
        {
            Assert.False(watch.Stalled(busy: now % 9_000 < 500, now));
        }
    }

    [Fact]
    public void TenQuietSecondsIsAStall()
    {
        var watch = new StallWatch();
        Assert.False(watch.Stalled(true, 0));
        Assert.False(watch.Stalled(false, 1_000));
        Assert.False(watch.Stalled(false, 10_999));
        Assert.True(watch.Stalled(false, 11_000));

        // The wait starts over after a stall.
        Assert.False(watch.Stalled(false, 11_250));
        Assert.False(watch.Stalled(false, 21_000));
        Assert.True(watch.Stalled(false, 21_250));
    }

    [Fact]
    public void AStallAtTimeZeroStillNeedsTheFullWait()
    {
        var watch = new StallWatch();
        Assert.False(watch.Stalled(false, 0));
        Assert.False(watch.Stalled(false, 9_999));
        Assert.True(watch.Stalled(false, 10_000));
    }

    [Fact]
    public void ACancelledTeleportIsSentAgainThreeTimesThenGivenUp()
    {
        var watch = new StallWatch();
        Assert.True(watch.Retry());
        Assert.True(watch.Retry());
        Assert.True(watch.Retry());
        Assert.False(watch.Retry());
        Assert.Equal(4, watch.Retries);
        watch.Reset();
        Assert.Equal(0, watch.Retries);
        Assert.True(watch.Retry());
    }

    [Fact]
    public void SendingAgainStartsTheWaitOver()
    {
        var watch = new StallWatch();
        Assert.False(watch.Stalled(false, 0));
        watch.Sent();
        Assert.False(watch.Stalled(false, 9_000));
        Assert.False(watch.Stalled(false, 18_999));
        Assert.True(watch.Stalled(false, 19_000));
    }
}
