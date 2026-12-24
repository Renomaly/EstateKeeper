using EstateKeeper.Core.Housing;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class TravelAddressTests
{
    [Theory]
    [InlineData(ResidentialDistrict.Mist, "Adamantoise, Mist, W5, P12")]
    [InlineData(ResidentialDistrict.LavenderBeds, "Adamantoise, Lavender Beds, W5, P12")]
    [InlineData(ResidentialDistrict.Goblet, "Adamantoise, Goblet, W5, P12")]
    [InlineData(ResidentialDistrict.Shirogane, "Adamantoise, Shirogane, W5, P12")]
    [InlineData(ResidentialDistrict.Empyreum, "Adamantoise, Empyreum, W5, P12")]
    public void BuildsLifestreamAddresses(ResidentialDistrict district, string expected) =>
        Assert.Equal(expected, TravelAddress.For("Adamantoise", district, 5, 12));

    [Fact]
    public void CopiesShortAddresses()
    {
        Assert.Equal("Lavender Beds · W9 P33", TravelAddress.Copyable(ResidentialDistrict.LavenderBeds, 9, 33));
        Assert.Equal("Mist · W1 P2", TravelAddress.Copyable(ResidentialDistrict.Mist, 1, 2));
    }

    [Theory]
    [InlineData(ResidentialDistrict.Mist, "Mist, Ward 9, Plot 12", "Mist, W9 P12")]
    [InlineData(ResidentialDistrict.LavenderBeds, "Lavender Beds, Ward 9, Plot 12", "Lavender Beds, W9 P12")]
    [InlineData(ResidentialDistrict.Goblet, "Goblet, Ward 9, Plot 12", "Goblet, W9 P12")]
    [InlineData(ResidentialDistrict.Shirogane, "Shirogane, Ward 9, Plot 12", "Shirogane, W9 P12")]
    [InlineData(ResidentialDistrict.Empyreum, "Empyreum, Ward 9, Plot 12", "Empyreum, W9 P12")]
    public void Every_page_writes_an_address_the_same_way(ResidentialDistrict district, string address, string small)
    {
        Assert.Equal(address, HousingInfo.Address(district, 9, 12));
        Assert.Equal(small, HousingInfo.ShortAddress(district, 9, 12));

        // Only the longest name has a shorter form, for the smallest rows.
        Assert.Equal(small.Replace("Lavender Beds", "Lavender", StringComparison.Ordinal), HousingInfo.BriefAddress(district, 9, 12));
    }
}

public class ChangelogKeyTests
{
    [Fact]
    public void KeysAreStableAndDistinct()
    {
        Assert.Equal(Updates.Changelog.Key("a"), Updates.Changelog.Key("a"));
        Assert.NotEqual(Updates.Changelog.Key("a"), Updates.Changelog.Key("b"));
        Assert.Equal(Updates.Changelog.Entries.First(e => e.Release == Updates.Changelog.Latest).Changes.Count(), Updates.Changelog.LatestKeys().Distinct().Count());
    }
}
