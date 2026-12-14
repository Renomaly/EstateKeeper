using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class MerchantDecisionTests
{
    [Fact]
    public void BuysWhatIsNeededUpToAStack()
    {
        Assert.Equal(3, MerchantDecision.Decide(3, 500, 99, 0, 1_000_000, 1_000_000, 0).Amount);
        Assert.Equal(1, MerchantDecision.Decide(3, 500, 1, 0, 1_000_000, 1_000_000, 0).Amount);
        Assert.Equal(99, MerchantDecision.Decide(500, 5, 999, 0, 1_000_000, 1_000_000, 0).Amount);
    }

    [Fact]
    public void BuysFewerWhenTheLimitOrTheGilToKeepSaysSo()
    {
        Assert.Equal(2, MerchantDecision.Decide(5, 500, 99, 0, 1_000, 1_000_000, 0).Amount);
        Assert.Equal(1, MerchantDecision.Decide(5, 500, 99, 0, 1_000_000, 1_100, 500).Amount);
    }

    [Fact]
    public void StopsWithTheReasonWhenNotEvenOneFits()
    {
        var over = MerchantDecision.Decide(1, 500, 99, 900, 1_000, 1_000_000, 0);
        Assert.Equal(0, over.Amount);
        Assert.Contains("over its limit", over.Reason);
        var poor = MerchantDecision.Decide(1, 500, 99, 0, 1_000_000, 700, 500);
        Assert.Contains("leave you under", poor.Reason);
    }

    [Fact]
    public void NeverGoesPastTheLimitOrBelowTheGilToKeep()
    {
        var random = new Random(11);
        for (var round = 0; round < 500; round++)
        {
            var unit = random.Next(1, 2_000);
            var spent = random.Next(0, 5_000);
            var limit = random.Next(0, 10_000);
            var gil = random.Next(0, 10_000);
            var keep = random.Next(0, 3_000);
            var left = random.Next(1, 150);
            var decision = MerchantDecision.Decide(left, unit, random.Next(1, 120), spent, limit, gil, keep);
            Assert.InRange(decision.Amount, 0, Math.Min(left, 99));
            if (decision.Amount > 0)
            {
                Assert.True(spent + (decision.Amount * unit) <= limit);
                Assert.True(gil - (decision.Amount * unit) >= keep);
            }
            else
            {
                Assert.NotNull(decision.Reason);
            }
        }
    }
}
