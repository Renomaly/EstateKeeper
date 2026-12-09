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
        Assert.Equal("Lavender Beds · W9 P33 · Adamantoise", TravelAddress.Copyable("Adamantoise", ResidentialDistrict.LavenderBeds, 9, 33));
        Assert.Equal("Mist · W1 P2 · Adamantoise", TravelAddress.Copyable("Adamantoise", ResidentialDistrict.Mist, 1, 2));
    }
}

public class ChangelogKeyTests
{
    [Fact]
    public void KeysAreStableAndDistinct()
    {
        Assert.Equal(Updates.Changelog.Key("a"), Updates.Changelog.Key("a"));
        Assert.NotEqual(Updates.Changelog.Key("a"), Updates.Changelog.Key("b"));
        Assert.Equal(Updates.Changelog.Entries.First(e => e.Release == Updates.Changelog.Latest).Changes.Count, Updates.Changelog.LatestKeys().Distinct().Count());
    }
}
