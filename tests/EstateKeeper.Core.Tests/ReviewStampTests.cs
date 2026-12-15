using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class ReviewStampTests
{
    private static readonly ReviewedLine[] Buys = [new("Alpha", 100, 2, 500), new("Beta", 200, 1, 1_000)];

    private static string Stamp(
        long limit = 2_200,
        ShoppingPreferences? preferences = null,
        ReviewedLine[]? buys = null,
        (ulong, uint, int)[]? collects = null,
        uint[]? leftOut = null,
        string[]? terms = null,
        string name = "List") =>
        ReviewStamp.Of(name, limit, preferences ?? new ShoppingPreferences(), buys ?? Buys, collects ?? [], leftOut ?? [], terms ?? []);

    [Fact]
    public void TheSameReviewedRunKeepsItsStamp() => Assert.Equal(Stamp(), Stamp());

    [Fact]
    public void AChangeWithTheSameLimitGivesAnotherStamp()
    {
        var first = Stamp();

        // Quantities that swap so the total, and so the limit, stays the same.
        Assert.NotEqual(first, Stamp(buys: [new("Alpha", 100, 4, 250), new("Beta", 200, 1, 1_000)]));

        // Another world at the same price.
        Assert.NotEqual(first, Stamp(buys: [new("Gamma", 100, 2, 500), new("Beta", 200, 1, 1_000)]));

        // Another item at the same price.
        Assert.NotEqual(first, Stamp(buys: [new("Alpha", 101, 2, 500), new("Beta", 200, 1, 1_000)]));

        // The same stops in another order.
        Assert.NotEqual(first, Stamp(buys: [Buys[1], Buys[0]]));

        // One line fewer, as when a continued run keeps its carried limit.
        Assert.NotEqual(first, Stamp(buys: [Buys[0]]));
    }

    [Fact]
    public void TermsCollectingAndLeftOutItemsCount()
    {
        var first = Stamp();
        Assert.NotEqual(first, Stamp(preferences: new ShoppingPreferences { ReturnHome = false }));
        Assert.NotEqual(first, Stamp(preferences: new ShoppingPreferences { KeepGil = 5 }));
        Assert.NotEqual(first, Stamp(preferences: new ShoppingPreferences { ExcludedWorlds = ["Alpha"] }));
        Assert.NotEqual(first, Stamp(collects: [(7UL, 100u, 1)]));
        Assert.NotEqual(first, Stamp(leftOut: [300]));
        Assert.NotEqual(first, Stamp(terms: ["bags:stop"]));
        Assert.NotEqual(first, Stamp(name: "Other list"));
        Assert.NotEqual(first, Stamp(limit: 2_201));
    }
}
