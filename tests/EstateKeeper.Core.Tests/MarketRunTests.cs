using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class MarketRunTests
{
    private static string Dc(string world) => world is "Behemoth" ? "Primal" : "Aether";

    [Fact]
    public void VisitsCurrentWorldThenDataCentreThenOthers()
    {
        var needs = new[]
        {
            new MarketNeed(1, "Pillar", 24, 38_000, "Behemoth"),
            new MarketNeed(2, "Barstool", 3, 4_100, "Gilgamesh"),
            new MarketNeed(3, "Lantern", 2, 98_000, "Adamantoise"),
            new MarketNeed(4, "Back Bar", 4, 32_865, "Gilgamesh"),
        };

        var stops = MarketRun.ByWorld(needs, "Adamantoise", Dc);

        Assert.Equal(["Adamantoise", "Gilgamesh", "Behemoth"], stops.Select(s => s.World));
        Assert.Equal(["Back Bar", "Barstool"], stops[1].Items.Select(i => i.Name));
        Assert.Equal("Primal", stops[2].DataCentre);
        Assert.Equal((4 * 32_865) + (3 * 4_100), stops[1].Total);
    }

    [Fact]
    public void CapAddsPercent() => Assert.Equal(110, MarketRun.Cap(100, 10));

    [Fact]
    public void PicksCheapestListingThatFits()
    {
        (int, long)[] listings = [(1, 120), (5, 90), (1, 100), (2, 105)];
        Assert.Equal(2, MarketRun.PickListing(listings, 2, 110));
        Assert.Equal(-1, MarketRun.PickListing(listings, 2, 99));
    }

    [Fact]
    public void ExportsTextAndCsv()
    {
        (string, string, int, long)[] lines = [("Gilgamesh", "Glade Barstool", 3, 4_100), ("Housing Merchant, Mist", "Oak Bench, large", 2, 500)];
        var text = MarketRun.ToText(lines);
        Assert.Contains("Gilgamesh (12,300 gil)", text, StringComparison.Ordinal);
        Assert.Contains("  2x Oak Bench, large at 500", text, StringComparison.Ordinal);
        Assert.EndsWith("Total: 13,300 gil", text, StringComparison.Ordinal);

        var csv = MarketRun.ToCsv(lines);
        Assert.Contains("\"Oak Bench, large\",2,\"Housing Merchant, Mist\",500,1000", csv, StringComparison.Ordinal);
    }
}
