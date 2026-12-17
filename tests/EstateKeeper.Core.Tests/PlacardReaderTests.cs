using EstateKeeper.Core.Housing;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class PlacardReaderTests
{
    // Text nodes captured in game from a Lavender Beds placard (address and price changed).
    private static readonly string[] Loaded =
    [
        "For Sale", "Cancel", "Enter Lottery",
        "Available to free companies. Available to private buyers.",
        "Plot Details", "Large", "Plot Size", "Plot 27, 14th Ward, The Lavender Beds ", "Address",
        "Next Devaluation", "44,800,000 Gil", "Price", "2,842,515", "Cancel",
        "Sub 2", "Sub 1", "Main", "Tag", "No greeting has been written.", "Greeting", "Address",
        "There is no information on the occupant.", "Owner", "There are no details to display.",
        "Estate hall not constructed.", "Name",
    ];

    [Fact]
    public void ReadsALoadedPlacard()
    {
        var info = PlacardReader.Parse(Loaded);

        Assert.NotNull(info);
        Assert.Equal(ResidentialDistrict.LavenderBeds, info.District);
        Assert.Equal(14, info.Ward);
        Assert.Equal(27, info.Plot);
        Assert.Equal(PlotSize.Large, info.Size);
        Assert.Equal(44_800_000, info.Price);
        Assert.True(info.AllowsFreeCompany);
        Assert.True(info.AllowsPersonal);
        Assert.Equal(BuyerType.Personal, info.DefaultBuyer);
        Assert.Equal("The Lavender Beds, Ward 14, Plot 27", info.Label);
    }

    [Fact]
    public void WaitsUntilThePriceHasLoaded()
    {
        // The first refresh has the address but not the price yet.
        var partial = Loaded.Where(l => l != "44,800,000 Gil").ToArray();
        Assert.Null(PlacardReader.Parse(partial));
    }

    [Fact]
    public void ReturnsNullForLabelsOnly()
    {
        Assert.Null(PlacardReader.Parse(["Plot Details", "Plot Size", "Address", "Price"]));
    }

    [Theory]
    [InlineData("Plot 1, 1st Ward, Mist", ResidentialDistrict.Mist, 1, 1)]
    [InlineData("Plot 42, 22nd Ward, The Goblet", ResidentialDistrict.Goblet, 22, 42)]
    [InlineData("Plot 3, 23rd Ward, Shirogane", ResidentialDistrict.Shirogane, 23, 3)]
    [InlineData("Plot 60, 30th Ward (Subdivision), Empyreum", ResidentialDistrict.Empyreum, 30, 60)]
    public void ReadsEveryDistrict(string address, ResidentialDistrict district, int ward, int plot)
    {
        var info = PlacardReader.Parse([address, "Small", "3,000,000 Gil", "Available to free companies."]);

        Assert.NotNull(info);
        Assert.Equal(district, info.District);
        Assert.Equal(ward, info.Ward);
        Assert.Equal(plot, info.Plot);
        Assert.Equal(PlotSize.Small, info.Size);
        Assert.Equal(BuyerType.FreeCompany, info.DefaultBuyer);
    }

    [Fact]
    public void IgnoresOutOfRangeAddresses()
    {
        Assert.Null(PlacardReader.Parse(["Plot 61, 9th Ward, Mist", "3,000,000 Gil"]));
    }

    [Fact]
    public void ReadsTheEntryCountFromTheLotteryLine()
    {
        var info = PlacardReader.Parse(["Plot 44, 29th Ward, The Goblet", "Small", "3,750,000 Gil",
            "Available to free companies. Available to private buyers.\nSelling via lottery. (Current participants: 2)\nAccepting entries until 1:59 a.m. 13/12/2026."]);

        Assert.NotNull(info);
        Assert.Equal(2, info.Participants);
        Assert.True(info.AllowsPersonal);
    }

    [Fact]
    public void HasNoEntryCountWithoutALotteryLine()
    {
        Assert.Null(PlacardReader.Parse(["Plot 1, 1st Ward, Mist", "Small", "3,000,000 Gil"])!.Participants);
    }

    [Theory]
    [InlineData("Do you wish to deposit 18,000,000 gil to enter the lottery for this \u0002H\u0001personal plot\u0003? Please note that you may only enter the lottery for one plot of land during each lottery period.", BuyerType.Personal)]
    [InlineData("Do you wish to deposit 18,000,000 gil to enter the lottery for this free company plot? Please note that you may only enter the lottery for one plot of land during each lottery period.", BuyerType.FreeCompany)]
    public void ParseDepositBuyerReadsWhoTheEntryIsFor(string prompt, BuyerType expected)
    {
        Assert.Equal(expected, PlacardReader.ParseDepositBuyer(prompt));
    }

    [Theory]
    [InlineData("Do you wish to deposit 18,000,000 gil?")]
    [InlineData("Purchase this personal plot?")]
    public void ParseDepositBuyerIgnoresOtherPrompts(string prompt)
    {
        Assert.Null(PlacardReader.ParseDepositBuyer(prompt));
    }
}
