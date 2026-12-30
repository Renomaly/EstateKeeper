using EstateKeeper.Core.Money;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class PriceRetryTests
{
    [Theory]
    [InlineData(1, 15)]
    [InlineData(2, 30)]
    [InlineData(3, 60)]
    [InlineData(5, 240)]
    [InlineData(6, 300)]
    [InlineData(int.MaxValue, 300)]
    public void Waits_longer_after_each_failure_up_to_five_minutes(int failures, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), PriceRetry.Wait(failures));
}
