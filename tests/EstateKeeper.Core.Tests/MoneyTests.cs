using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Money;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class MoneyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 6, 0, 0, TimeSpan.Zero);

    private static List<TrackedCharacter> Characters() =>
    [
        new() { ContentId = 1, Name = "Alex", AccountTag = "Main" },
        new() { ContentId = 2, Name = "Bo", AccountTag = "Main" },
        new() { ContentId = 3, Name = "Cy", AccountTag = "Alt" },
    ];

    private static List<GilSnapshot> Gil() =>
    [
        new() { CharacterId = 1, Gil = 5_000_000, RetainerGil = 2_000_000, GilAt = Now },
        new() { CharacterId = 2, Gil = 1_000_000, GilAt = Now },
    ];

    [Fact]
    public void CountsGilRetainersAndUnsettledDeposits()
    {
        var budget = new Budget { GoalGil = 16_000_000, Lines = [new BudgetLine { Title = "Permit", Amount = 1_000_000 }] };
        List<LotteryEntry> entries =
        [
            new() { CharacterId = 1, Deposit = 3_000_000, Outcome = EntryOutcome.Entered },
            new() { CharacterId = 2, Deposit = 3_000_000, Outcome = EntryOutcome.Refunded },
        ];
        List<WishlistItem> wishlist = [new() { Quantity = 3, Acquired = 1, EstimatedPrice = 250_000 }];

        var status = BudgetMath.Status(budget, Characters(), Gil(), entries, wishlist);

        Assert.Equal(8_000_000, status.OnHand);
        Assert.Equal(3_000_000, status.InLottery);
        Assert.Equal(1_500_000, status.Planned);
        Assert.Equal(17_500_000, status.Needed);
        Assert.Equal(6_500_000, status.Shortfall);
        Assert.Equal(1, status.StaleCharacters); // Cy has never been seen with gil
    }

    [Fact]
    public void ScopesToAnAccountOrCharacter()
    {
        var account = new Budget { Scope = BudgetScope.Account, AccountTag = "main", IncludeRetainers = false };
        Assert.Equal(6_000_000, BudgetMath.Status(account, Characters(), Gil(), [], []).OnHand);

        var one = new Budget { Scope = BudgetScope.Character, CharacterId = 2 };
        Assert.Equal(1_000_000, BudgetMath.Status(one, Characters(), Gil(), [], []).OnHand);
    }

    [Fact]
    public void ProgressIsCapped()
    {
        var status = new BudgetStatus(OnHand: 30, InLottery: 0, Goal: 10, Planned: 0, StaleCharacters: 0);
        Assert.Equal(1f, status.Progress);
        Assert.Equal(0, status.Shortfall);
    }

    [Fact]
    public void KnowsHousingCosts()
    {
        Assert.Equal((16_000_000, 20_000_000), HousingCosts.PlotPrice(PlotSize.Medium));
        Assert.Equal(3_000_000, HousingCosts.Permit(PlotSize.Large));
    }

    [Fact]
    public void ParsesUniversalisSingleAndMulti()
    {
        var single = UniversalisPrices.Parse("""{ "itemID": 6541, "minPrice": 1200, "listings": [] }""");
        Assert.Equal(1200, single[6541]);

        var multi = UniversalisPrices.Parse("""
            { "itemIDs": [6541, 6542, 6543], "items": {
                "6541": { "itemID": 6541, "minPrice": 1200 },
                "6542": { "itemID": 6542, "minPrice": 0 },
                "6543": { "itemID": 6543, "minPrice": 99000 } }, "unresolvedItems": [] }
            """);
        Assert.Equal(2, multi.Count);
        Assert.Equal(99000, multi[6543]);
    }

    [Fact]
    public void FindsCheapestListingsOnOtherWorlds()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var fresh = now.AddHours(-2).ToUnixTimeSeconds();
        var stale = now.AddDays(-10).ToUnixTimeSeconds();
        var json = $$"""
            { "itemIDs": [6541, 6542], "items": {
                "6541": { "itemID": 6541, "listings": [
                    { "pricePerUnit": 900, "worldName": "Homeworld", "lastReviewTime": {{fresh}} },
                    { "pricePerUnit": 100, "worldName": "Oldworld", "lastReviewTime": {{stale}} },
                    { "pricePerUnit": 1500, "worldName": "Farworld", "lastReviewTime": {{fresh}} },
                    { "pricePerUnit": 1300, "worldName": "Nearworld", "lastReviewTime": {{fresh}} },
                    { "pricePerUnit": 1100, "worldName": "Nearworld", "lastReviewTime": {{fresh}} },
                    { "pricePerUnit": 2000, "worldName": "Lastworld", "lastReviewTime": {{fresh}} } ] },
                "6542": { "itemID": 6542, "listings": [ { "pricePerUnit": 50, "worldName": "Homeworld" } ] } } }
            """;
        var elsewhere = UniversalisPrices.CheapestElsewhere(json, "homeworld", now);
        Assert.Equal(["Nearworld", "Farworld"], elsewhere[6541].Select(p => p.World));
        Assert.Equal(1100, elsewhere[6541][0].Price);
        Assert.False(elsewhere.ContainsKey(6542));

        var single = UniversalisPrices.CheapestElsewhere("""{ "itemID": 7, "listings": [ { "pricePerUnit": 10, "worldName": "Farworld" } ] }""", "Homeworld", now);
        Assert.Equal(10, single[7][0].Price);
        Assert.Equal("North-America", UniversalisPrices.RegionName("Aether"));
        Assert.Equal("Europe", UniversalisPrices.RegionName("Somewhere", 3));
    }

    [Fact]
    public void PlotPricesComeInFiveTiers()
    {
        Assert.Equal([3_750_000L, 3_562_500, 3_375_000, 3_187_500, 3_000_000], HousingCosts.PlotTiers(PlotSize.Small));
        Assert.Equal([50_000_000L, 47_500_000, 45_000_000, 42_500_000, 40_000_000], HousingCosts.PlotTiers(PlotSize.Large));
        Assert.Equal(PlotSize.Medium, HousingCosts.SizeForPrice(19_000_000));
        Assert.Null(HousingCosts.SizeForPrice(500_000));
    }
}
