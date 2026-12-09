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
}
