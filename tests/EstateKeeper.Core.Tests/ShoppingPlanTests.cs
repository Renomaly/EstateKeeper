using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class ShoppingPlanTests
{
    private static readonly Dictionary<uint, string[]> Sellers = new()
    {
        [1] = ["Mist merchant", "City merchant"],
        [2] = ["Mist merchant"],
        [3] = ["City merchant", "Far merchant"],
        [4] = ["Nowhere merchant"],
    };

    private static int? Cost(string vendor) => vendor switch
    {
        "Mist merchant" => 1,
        "City merchant" => 2,
        "Far merchant" => 3,
        _ => null,
    };

    [Fact]
    public void UsesFewestMerchantsAndEasiestFirst()
    {
        var needs = new[]
        {
            new ShoppingNeed(1, "A", 2, 100),
            new ShoppingNeed(2, "B", 1, 50),
            new ShoppingNeed(3, "C", 1, 10),
            new ShoppingNeed(4, "D", 1, 10),
        };

        var route = ShoppingPlan.Plan(needs, id => Sellers[id], Cost);

        Assert.Equal(["Mist merchant", "City merchant"], route.Stops.Select(s => s.Vendor));
        Assert.Equal([1u, 2u], route.Stops[0].Items.Select(i => i.ItemId));
        Assert.Equal(250, route.Stops[0].Total);
        Assert.Equal([3u], route.Stops[1].Items.Select(i => i.ItemId));
        Assert.Equal([4u], route.Unreachable.Select(i => i.ItemId));
        Assert.Equal(260, route.Total);
    }

    [Fact]
    public void PrefersEasierMerchantOnTie()
    {
        var route = ShoppingPlan.Plan([new ShoppingNeed(3, "C", 1, 10)], id => Sellers[id], Cost);
        Assert.Equal("City merchant", Assert.Single(route.Stops).Vendor);
    }

    [Fact]
    public void SkipsNothingLeftToBuy()
    {
        var route = ShoppingPlan.Plan([new ShoppingNeed(1, "A", 0, 10)], id => Sellers[id], Cost);
        Assert.Empty(route.Stops);
        Assert.Empty(route.Unreachable);
    }
}
