using EstateKeeper.Core.Housing;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class EntrySubmittedTests
{
    [Fact]
    public void ReadsTheConfirmation()
    {
        var parsed = PlacardReader.ParseEntrySubmitted("You have submitted a lottery entry for plot 1, ward 6, Empyreum. Your lottery number is 5. Results will be available from 2:00 a.m. 13/12/2026.");
        Assert.Equal((ResidentialDistrict.Empyreum, 6, 1, (int?)5), parsed);
    }

    [Fact]
    public void ReadsDistrictsWithThe()
    {
        var parsed = PlacardReader.ParseEntrySubmitted("You have submitted a lottery entry for plot 33, ward 9, the Lavender Beds. Your lottery number is 12.");
        Assert.Equal(ResidentialDistrict.LavenderBeds, parsed?.District);
        Assert.Equal(12, parsed?.Number);
    }

    [Fact]
    public void IgnoresOtherMessages() =>
        Assert.Null(PlacardReader.ParseEntrySubmitted("The status of your lottery entry can be confirmed at any time via the Estate tab of the Timers interface."));
}

public class LotteryResultTests
{
    [Fact]
    public void ReadsALoss() =>
        Assert.Equal((1, (bool?)false), PlacardReader.ParseResult("The winning number is...1. May you have better luck in the future!"));

    [Fact]
    public void ReadsALossWithALongerNumber() =>
        Assert.Equal((102, (bool?)false), PlacardReader.ParseResult("The winning number is...102. May you have better luck in the future!"));

    [Theory]
    [InlineData("You obtain 47,500,000 gil.", 47_500_000L)]
    [InlineData("You obtain 3,750,000 gil.", 3_750_000L)]
    [InlineData("You obtain a potion.", null)]
    public void ReadsTheRefundedAmount(string message, long? gil) => Assert.Equal(gil, PlacardReader.ParseGilObtained(message));

    // Renomaly's win, 2026-12-21 (Plot 48, 20th Ward, The Goblet).
    private const string WinPrompt = "The winning number is...4!\n\nCongratulations! You are the winner of this lottery. Finalize your purchase and claim your plot of land?\n※Plot available until 1:59 a.m. 26/12/2026.";

    [Fact]
    public void ReadsAWin() => Assert.Equal((4, (bool?)true), PlacardReader.ParseResult(WinPrompt));

    [Fact]
    public void ReadsTheWinnerLineAlone() =>
        Assert.Equal((12, (bool?)true), PlacardReader.ParseResult("The winning number is...12! You are the winner of this lottery."));

    [Fact]
    public void ReadsTheClaimDeadline() => Assert.Equal("1:59 a.m. 26/12/2026", PlacardReader.ParseClaimDeadline(WinPrompt));

    [Fact]
    public void ReadsAClaimDeadlineInAnotherDateOrder() =>
        Assert.Equal("1:59 a.m. 12/26/2026", PlacardReader.ParseClaimDeadline("※Plot available until 1:59 a.m. 12/26/2026."));

    [Fact]
    public void ALossHasNoClaimDeadline() =>
        Assert.Null(PlacardReader.ParseClaimDeadline("The winning number is...1. May you have better luck in the future!"));

    [Fact]
    public void ReadsTheDeedPurchase() =>
        Assert.Equal((ResidentialDistrict.Goblet, 20, 48), PlacardReader.ParseDeedPurchased("You purchase the deed to plot 48, ward 20, the Goblet."));

    [Fact]
    public void ReadsTheDeedPurchaseWithoutThe() =>
        Assert.Equal((ResidentialDistrict.Mist, 5, 12), PlacardReader.ParseDeedPurchased("You purchase the deed to plot 12, ward 5, Mist."));

    [Fact]
    public void IgnoresOtherPurchases() => Assert.Null(PlacardReader.ParseDeedPurchased("You purchase a potion."));

    [Theory]
    [InlineData("Confirm the purchase of this free company plot?※The amount of your deposit will be applied in full to your purchase, and you will receive no refund.", BuyerType.FreeCompany)]
    [InlineData("Confirm the purchase of this personal plot?", BuyerType.Personal)]
    [InlineData("Log out and exit the game?", null)]
    public void ReadsWhoTheWonPlotIsBoughtFor(string message, BuyerType? buyer) => Assert.Equal(buyer, PlacardReader.ParsePurchaseBuyer(message));

    [Fact]
    public void UnknownWordingLeavesTheOutcomeOpen() =>
        Assert.Equal((7, (bool?)null), PlacardReader.ParseResult("The winning number is...7."));

    [Fact]
    public void IgnoresOtherPrompts() => Assert.Null(PlacardReader.ParseResult("Do you wish to deposit 3,750,000 gil?"));
}
