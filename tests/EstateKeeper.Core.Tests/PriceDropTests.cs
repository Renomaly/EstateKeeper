using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Wishlist price drop alerts.</summary>
public class PriceDropTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private static readonly Dictionary<uint, string> Worlds = new() { [1] = "Adamantoise", [2] = "Cactuar", [3] = "Faerie", [4] = "Exodus", [5] = "Lamia", [6] = "Kraken", [7] = "Ultros" };

    private static WishlistItem Line(uint id, long price, string name = "Riviera Armoire", int quantity = 2) =>
        new() { ItemId = id, Name = name, EstimatedPrice = price, Quantity = quantity };

    private static AggregatedPrice Price(uint id, long region, uint regionWorld = 4, long? dc = null, long? world = null, long? regionHq = null) => new()
    {
        ItemId = id,
        MinRegion = new AggregatedEntry(region, regionWorld),
        MinDataCentre = dc is { } d ? new AggregatedEntry(d, 2) : null,
        MinWorld = world is { } w ? new AggregatedEntry(w, null) : null,
        MinRegionHq = regionHq is { } h ? new AggregatedEntry(h, 3) : null,
    };

    private static IReadOnlyList<PriceDropAlert> Check(IEnumerable<WishlistItem> lines, IEnumerable<AggregatedPrice> prices, PriceDropScope scope = PriceDropScope.Region, int percent = 15, ItemQuality quality = ItemQuality.Any, DateTimeOffset? now = null) =>
        PriceDrops.Check(
            lines.Select(l => (l, l.Remaining)),
            prices.ToDictionary(p => p.ItemId),
            scope,
            percent,
            _ => quality,
            id => Worlds.GetValueOrDefault(id),
            "Adamantoise",
            now ?? Now);

    // A plan's list of small things is bought on one world, so the cheapest of each in the whole region is far too little.
    [Fact]
    public void ATripPaysWhatTheHomeWorldAsksUnlessAnotherSavesEnough()
    {
        Assert.Equal(900, Price(10, 50, dc: 200, world: 900).Likely!.Price);
        Assert.Equal(4_000, Price(10, 50, dc: 4_000, world: 9_000).Likely!.Price);
        Assert.Equal(8_999, Price(10, 50, dc: 4_000, world: 8_999).Likely!.Price);
        Assert.Equal(200, Price(10, 50, dc: 200).Likely!.Price);
        Assert.Equal(50, Price(10, 50).Likely!.Price);
        Assert.Null(new AggregatedPrice { ItemId = 10 }.Likely);

        // High quality does as well.
        AggregatedPrice price = new() { ItemId = 10, MinWorld = new(900, null), MinWorldHq = new(700, null), MinDataCentre = new(300, 2) };
        Assert.Equal(700, price.Likely!.Price);
    }

    [Fact]
    public void AlertsWhenCheaperByThePercentage()
    {
        var line = Line(10, 18_400);
        var alerts = Check([line], [Price(10, 14_350, 2)]);

        var alert = Assert.Single(alerts);
        Assert.Equal(14_350, alert.Price);
        Assert.Equal("Cactuar", alert.World);
        Assert.Equal(22, alert.PercentOff);
        Assert.Equal(2, alert.Missing);
        Assert.Equal((18_400 - 14_350) * 2, alert.Saving);
        Assert.NotNull(line.PriceDrop);
        Assert.Equal(22, line.PriceDrop!.PercentOff);
    }

    [Fact]
    public void SmallDropsDoNotAlert()
    {
        var line = Line(10, 10_000);
        Assert.Empty(Check([line], [Price(10, 9_000)]));
        Assert.Null(line.PriceDrop);
    }

    [Fact]
    public void ExactlyThePercentageAlerts()
    {
        Assert.Single(Check([Line(10, 10_000)], [Price(10, 8_500)]));
    }

    [Fact]
    public void AlertsOncePerDrop()
    {
        var line = Line(10, 10_000);
        Assert.Single(Check([line], [Price(10, 8_000)]));
        Assert.Empty(Check([line], [Price(10, 8_000)]));
        Assert.Empty(Check([line], [Price(10, 7_500)]));

        // Another 15% below the price it alerted at.
        var again = Assert.Single(Check([line], [Price(10, 6_800)]));
        Assert.Equal(6_800, again.Price);
    }

    [Fact]
    public void ChangingTheListPriceRearms()
    {
        var line = Line(10, 10_000);
        Assert.Single(Check([line], [Price(10, 8_000)]));
        line.EstimatedPrice = 9_800;
        Assert.Single(Check([line], [Price(10, 8_000)]));
    }

    [Fact]
    public void TagStaysForTheDropAlreadyHeardAbout()
    {
        var line = Line(10, 10_000);
        Assert.Single(Check([line], [Price(10, 8_000)]));

        // Back up a little but still below the list: no alert, tag stays with the new price.
        Assert.Empty(Check([line], [Price(10, 9_200)]));
        Assert.Equal(9_200, line.PriceDrop!.Price);

        // Back above the list price: tag goes.
        Assert.Empty(Check([line], [Price(10, 10_500)]));
        Assert.Null(line.PriceDrop);
    }

    [Fact]
    public void TargetPriceComparesWithTax()
    {
        // 9,500 before tax is 9,975 with tax: only 5% off, but at or below the player's 10,000 target.
        var line = Line(10, 10_000);
        line.PriceAlertTarget = 10_000;
        var alert = Assert.Single(Check([line], [Price(10, 9_500)]));
        Assert.True(alert.ByTarget);

        var high = Line(11, 10_000);
        high.PriceAlertTarget = 9_900;
        Assert.Empty(Check([high], [Price(11, 9_500)]));
    }

    [Fact]
    public void TargetWorksWithoutAListPrice()
    {
        var line = Line(10, 0);
        line.PriceAlertTarget = 5_000;
        var alert = Assert.Single(Check([line], [Price(10, 4_000)]));
        Assert.Equal(0, alert.PercentOff);
        Assert.Equal(0, alert.Saving);
    }

    [Fact]
    public void NewTargetRearms()
    {
        var line = Line(10, 10_000);
        Assert.Single(Check([line], [Price(10, 8_000)]));
        line.PriceAlertTarget = 9_000;
        Assert.Single(Check([line], [Price(10, 8_000)]));
    }

    [Fact]
    public void SkipsLinesWithNothingMissing()
    {
        var line = Line(10, 10_000);
        line.Acquired = 2;
        Assert.Empty(Check([line], [Price(10, 1_000)]));
        Assert.Null(line.PriceDrop);
    }

    [Fact]
    public void NoAnswerLeavesTheLineAlone()
    {
        var line = Line(10, 10_000);
        Assert.Single(Check([line], [Price(10, 8_000)]));
        Assert.Empty(Check([line], []));
        Assert.NotNull(line.PriceDrop);
    }

    [Fact]
    public void ScopeChoosesTheLevel()
    {
        var price = Price(10, 5_000, 4, dc: 7_000, world: 8_000);
        Assert.Equal("Exodus", Assert.Single(Check([Line(10, 10_000)], [price])).World);
        Assert.Equal("Cactuar", Assert.Single(Check([Line(10, 10_000)], [price], PriceDropScope.DataCentre)).World);
        var home = Assert.Single(Check([Line(10, 10_000)], [price], PriceDropScope.HomeWorld));
        Assert.Equal("Adamantoise", home.World);
        Assert.Equal(8_000, home.Price);
    }

    [Fact]
    public void QualityIsHonoured()
    {
        var price = Price(10, 9_500, regionHq: 7_000);
        Assert.Equal(7_000, Assert.Single(Check([Line(10, 10_000)], [price])).Price);
        Assert.Empty(Check([Line(10, 10_000)], [price], quality: ItemQuality.NqOnly));
        Assert.Equal("Faerie", Assert.Single(Check([Line(10, 10_000)], [price], quality: ItemQuality.HqOnly)).World);
    }

    [Fact]
    public void BiggestSavingFirst()
    {
        var alerts = Check(
            [Line(10, 18_400, "Riviera Armoire", 2), Line(11, 3_000, "Highland Partition", 46), Line(12, 500, "Maple Lumber", 5)],
            [Price(10, 14_350), Price(11, 2_100), Price(12, 420)]);
        Assert.Equal(["Highland Partition", "Riviera Armoire", "Maple Lumber"], alerts.Select(a => a.Name));
    }

    [Fact]
    public void UseWritesThePriceAndClearsTheTag()
    {
        var line = Line(10, 18_400);
        Check([line], [Price(10, 14_350, 2)]);
        Assert.True(PriceDrops.Use(line, Now));
        Assert.Equal(14_350, line.EstimatedPrice);
        Assert.Equal("Cactuar", line.PriceWorld);
        Assert.Null(line.PriceDrop);
        Assert.False(PriceDrops.Use(line, Now));
    }

    [Fact]
    public void The_cheaper_price_counts_until_listings_are_known()
    {
        var line = Line(10, 18_400);
        line.PriceWorld = "Faerie";
        Assert.Equal((18_400, "Faerie", null), PriceDrops.Saved(line));

        Check([line], [Price(10, 14_350, 2)]);
        Assert.Equal((14_350, "Cactuar", Now), PriceDrops.Saved(line));
        Assert.Equal((14_350, "Cactuar", Now), PriceDrops.Saved(line, new HashSet<string> { "Cactuar", "Faerie" }));

        // A list that doesn't shop on that world keeps its own price.
        Assert.Equal((18_400, "Faerie", null), PriceDrops.Saved(line, new HashSet<string> { "Faerie" }));

        // The list's price went lower since.
        line.EstimatedPrice = 14_000;
        Assert.Equal((14_000, "Faerie", null), PriceDrops.Saved(line));

        // A price without a world says nothing about where to buy it.
        Assert.Null(PriceDrops.Saved(Line(11, 900)));
    }

    [Fact]
    public void ParsesHqWorldAndDataCentre()
    {
        const string json = """{"results":[{"itemId":5,"nq":{"minListing":{"world":{"price":100},"dc":{"price":90,"worldId":2}}},"hq":{"minListing":{"world":{"price":150},"dc":{"price":140,"worldId":3},"region":{"price":130,"worldId":4}}}}]}""";
        var parsed = UniversalisMarket.ParseAggregated(json).Prices[5];
        Assert.Equal(150, parsed.MinWorldHq!.Price);
        Assert.Equal(140, parsed.MinDataCentreHq!.Price);
        Assert.Equal(3u, parsed.MinDataCentreHq.WorldId);
        Assert.Equal(130, parsed.MinRegionHq!.Price);
    }

    private static ItemMarket Listings(uint id, params MarketListing[] listings) => new()
    {
        ItemId = id,
        Scope = "North-America",
        Listings = listings,
        WorldUploads = listings.Select(l => l.World).Distinct().ToDictionary(w => w, w => w == "Lamia" ? Now.AddDays(-3) : Now.AddMinutes(-20)),
        LastUpload = Now.AddMinutes(-20),
    };

    private static MarketListing L(string world, long unit, bool hq = false) => new(world, 1, unit, hq, 0, Now);

    private static uint? WorldId(string name) => Worlds.FirstOrDefault(w => w.Value == name).Key is var id && id != 0 ? id : null;

    [Fact]
    public void CandidatesAreOnlyLinesThatWouldAlert()
    {
        var lines = new[] { Line(10, 10_000), Line(11, 10_000), Line(12, 10_000) };
        lines[2].Acquired = 2;
        var ids = PriceDrops.Candidates(lines.Select(l => (l, l.Remaining)), new[] { Price(10, 8_000), Price(11, 9_500), Price(12, 1_000) }.ToDictionary(p => p.ItemId), PriceDropScope.Region, 15, _ => ItemQuality.Any);
        Assert.Equal([10u], ids);
        Assert.Null(lines[0].PriceDrop);
    }

    [Fact]
    public void LiveListingsOverruleAStaleSummary()
    {
        // The summary said 2 on Lamia; the live listings have Lamia's data three days old, and 14 on Kraken.
        var line = Line(10, 100);
        var live = PriceDrops.FromListings(Listings(10, L("Lamia", 2, hq: true), L("Kraken", 14, hq: true), L("Ultros", 95)), WorldId, FreshnessRules.Default, Now);
        var alert = Assert.Single(Check([line], [live], quality: ItemQuality.HqOnly));
        Assert.Equal(14, alert.Price);
        Assert.Equal("Kraken", alert.World);
    }

    [Fact]
    public void NoFreshListingsMeansNoDrop()
    {
        var line = Line(10, 100);
        var live = PriceDrops.FromListings(Listings(10, L("Lamia", 2)), WorldId, FreshnessRules.Default, Now);
        Assert.Empty(Check([line], [live]));
        Assert.Null(line.PriceDrop);
    }

    [Fact]
    public void ShopInWorldsLimitTheListings()
    {
        // A list that shops only in Aether: a cheaper listing on another data centre doesn't count.
        var line = Line(10, 14);
        var market = Listings(10, L("Malboro", 2, hq: true), L("Cactuar", 13, hq: true));
        var aether = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Cactuar", "Adamantoise" };
        var live = PriceDrops.FromListings(market, WorldId, FreshnessRules.Default, Now, aether);
        Assert.Empty(Check([line], [live], quality: ItemQuality.HqOnly));
        Assert.Null(line.PriceDrop);

        var cheaper = PriceDrops.FromListings(Listings(10, L("Malboro", 2, hq: true), L("Cactuar", 10, hq: true)), WorldId, FreshnessRules.Default, Now, aether);
        Assert.Equal("Cactuar", Assert.Single(Check([line], [cheaper], quality: ItemQuality.HqOnly)).World);
    }
}
