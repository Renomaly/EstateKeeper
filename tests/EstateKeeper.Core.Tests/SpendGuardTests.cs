using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Tests;

public class SpendGuardTests
{
    [Fact]
    public void EstimateAddsMarketTaxOnly()
    {
        Assert.Equal(1_000 + 2_000 + 100, SpendGuard.Estimate(1_000, 2_000));
        Assert.Equal(500, SpendGuard.Estimate(500, 0));
    }

    [Fact]
    public void LimitIsEstimatePlusTolerance() => Assert.Equal(110_000, SpendGuard.Limit(100_000, 10));

    [Fact]
    public void RefusesOverLimitOrBelowGilKept()
    {
        Assert.Null(SpendGuard.Refuse(10_000, 90_000, 110_000, 500_000, 100_000));
        Assert.Contains("over its limit", SpendGuard.Refuse(30_000, 90_000, 110_000, 500_000, 100_000), StringComparison.Ordinal);
        Assert.Contains("keep", SpendGuard.Refuse(10_000, 0, 110_000, 105_000, 100_000), StringComparison.Ordinal);
        Assert.Contains("you have", SpendGuard.Refuse(10_000, 0, 110_000, 5_000, 0), StringComparison.Ordinal);
    }

    [Fact]
    public void AffordableCountsBothLimits()
    {
        Assert.Equal(2, SpendGuard.Affordable(10_000, 85_000, 110_000, 1_000_000, 100_000)); // limit leaves 25,000
        Assert.Equal(1, SpendGuard.Affordable(10_000, 0, 110_000, 115_000, 100_000)); // gil kept leaves 15,000
        Assert.Equal(0, SpendGuard.Affordable(10_000, 0, 110_000, 100_000, 100_000));
    }

    [Fact]
    public void StartNeedsEstimatePlusGilKept()
    {
        Assert.Null(SpendGuard.RefuseStart(50_000, 150_000, 100_000));
        Assert.NotNull(SpendGuard.RefuseStart(50_001, 150_000, 100_000));
    }

    [Fact]
    public void CapComparesPricesBeforeTax()
    {
        // Universalis says 100 each before tax; a 10% cap allows 110 before tax, whatever the city's tax.
        var cap = MarketRun.Cap(100, 10);
        (int, long)[] listings = [(1, 110), (1, 111)];
        Assert.Equal(0, MarketRun.PickListing(listings, 1, cap));
        Assert.Equal(110 + 6, MarketRun.PaidWithTax(110, 1, 6));
        Assert.Equal(330 + 17, MarketRun.PaidWithTax(110, 3, 17));
    }

    [Fact]
    public void DecorateAndGoalBudgetShareOneCost()
    {
        var owned = new Dictionary<uint, int> { [1] = 2 };
        List<WishlistItem> items = [new() { ItemId = 1, Quantity = 3, EstimatedPrice = 1_000 }];
        long Cost(WishlistItem w) => DecorProjects.Left(w, owned) * w.EstimatedPrice;

        var goal = new Budget { IncludeWishlist = true };
        var plan = SavingPlan.Build(new SavingSources
        {
            Now = new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero),
            Goals = [goal],
            Characters = [],
            Entries = new EntryLedger([], new LotteryClock()),
            Furnishing = _ => items.Sum(Cost),
        });
        Assert.Equal(1_000, DecorProjects.Progress(items, owned, Cost).GilLeft);
        Assert.Equal(1_000, plan.Of(goal)!.Cost.Furnishing);
    }
}
