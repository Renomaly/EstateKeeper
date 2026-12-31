using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class PriceAgeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 0, 0, 0, TimeSpan.Zero);

    private static ItemMarket Market(params (string World, long Unit, double HoursOld)[] listings) => new()
    {
        ItemId = 7,
        Scope = "North-America",
        Listings = [.. listings.Select(l => new MarketListing(l.World, 1, l.Unit, false, 0, Now))],
        ListingsCount = listings.Length,
        LastUpload = Now,
        FetchedAt = Now,
        WorldUploads = listings.GroupBy(l => l.World).ToDictionary(g => g.Key, g => Now - TimeSpan.FromHours(g.First().HoursOld)),
    };

    [Fact]
    public void ACheaperPriceThatIsTooOldIsNamed()
    {
        var market = Market(("Leviathan", 60, 115), ("Goblin", 85, 98), ("Balmung", 289, 16), ("Jenova", 377, 0.3));

        var skipped = PriceAge.Skipped(market, FreshnessRules.Default, Now);

        Assert.Equal(("Leviathan", 60L), (skipped!.World, skipped.Unit));
        Assert.Equal("4 days ago", PriceAge.Ago(skipped.Uploaded, Now));
    }

    [Fact]
    public void NothingIsNamedWhenTheOldPriceIsDearerOrTheWorldIsOffLimits()
    {
        Assert.Null(PriceAge.Skipped(Market(("Goblin", 400, 98), ("Balmung", 289, 16)), FreshnessRules.Default, Now));
        Assert.Null(PriceAge.Skipped(Market(("Goblin", 85, 98), ("Balmung", 289, 16)), FreshnessRules.Default, Now, w => w != "Goblin"));
    }

    // DalamudQA, 2026-12-31: a list that shops at home and ignores prices over 3 days old said "No listings yet".
    [Fact]
    public void AnItemWithOnlyOldPricesWhereTheListShopsSaysSo()
    {
        var market = Market(("Malboro", 1, 10), ("Adamantoise", 100, 81), ("Adamantoise", 71, 81));
        var threeDays = PriceAge.With(FreshnessRules.Default, 72);

        var old = PriceAge.OnlyOld(market, threeDays, Now, l => l.World == "Adamantoise");

        Assert.Equal(("Adamantoise", 71L), (old!.World, old.Unit));
        Assert.Equal("3 days ago", PriceAge.Ago(old.Uploaded, Now));
    }

    [Fact]
    public void ItSaysNothingOfOldPricesWhenARecentOneCanBeUsedOrThereAreNone()
    {
        var market = Market(("Malboro", 500, 10), ("Adamantoise", 71, 81));
        var threeDays = PriceAge.With(FreshnessRules.Default, 72);

        Assert.Null(PriceAge.OnlyOld(market, threeDays, Now, _ => true));
        Assert.Null(PriceAge.OnlyOld(market, threeDays, Now, l => l.World == "Faerie"));
        Assert.Null(PriceAge.OnlyOld(market, PriceAge.With(FreshnessRules.Default, 168), Now, l => l.World == "Adamantoise"));
    }

    [Fact]
    public void OnlyPricesFromTheLastWeekMaySaveATrip()
    {
        var market = Market(("Adamantoise", 40, 30), ("Goblin", 30, 200), ("Balmung", 16, 2));

        Assert.Equal(["Adamantoise"], PriceAge.Older(market, FreshnessRules.Default, Now).Select(l => l.World));
        Assert.Empty(PriceAge.Older(market, PriceAge.With(FreshnessRules.Default, 168), Now));
    }

    [Fact]
    public void OnePieceOfAStackCostsItsShareOfTheStacksTax()
    {
        Assert.Equal(104, new MarketListing("Adamantoise", 20, 99, false, 0, Now).Each);
        Assert.Equal(103, new MarketListing("Adamantoise", 1, 99, false, 0, Now).Each);
    }

    [Fact]
    public void ALongerLimitUsesTheOldPrice()
    {
        var market = Market(("Leviathan", 60, 115), ("Balmung", 289, 16));
        var week = PriceAge.With(FreshnessRules.Default, 168);

        Assert.Null(PriceAge.Skipped(market, week, Now));
        Assert.True(FreshnessRules.Actionable(week.Of(market.UploadOf("Leviathan"), Now)));
    }

    [Fact]
    public void AShorterLimitPullsTheEarlierStepsIn()
    {
        var six = PriceAge.With(FreshnessRules.Default, 6);

        Assert.Equal(TimeSpan.FromHours(6), six.Historical);
        Assert.True(six.Stale <= six.Historical && six.Warn <= six.Stale);
        Assert.Equal("3 days", PriceAge.Label(72));
        Assert.Equal("24 hours", PriceAge.Label(24));
    }
}
