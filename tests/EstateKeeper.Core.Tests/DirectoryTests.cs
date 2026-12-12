using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class DirectoryTests
{
    private static DirectoryHouse Lyra() => new()
    {
        Name = "Lyra's house",
        Group = DirectoryGroup.Friend,
        World = "Adamantoise",
        District = ResidentialDistrict.Goblet,
        Ward = 14,
        Plot = 7,
        Note = "Birthday party Sat",
    };

    [Theory]
    [InlineData("")]
    [InlineData("lyra")]
    [InlineData("goblet")]
    [InlineData("w14")]
    [InlineData("party adamantoise")]
    [InlineData("P7")]
    public void SearchFindsNameNoteWorldAndAddress(string search) => Assert.True(Lyra().Matches(search));

    [Theory]
    [InlineData("mist")]
    [InlineData("lyra cactuar")]
    public void SearchNeedsEveryWord(string search) => Assert.False(Lyra().Matches(search));

    [Fact]
    public void WardAddressHasNoPlot() =>
        Assert.Equal("Adamantoise, Goblet, W14", TravelAddress.Ward("Adamantoise", ResidentialDistrict.Goblet, 14));

    [Fact]
    public void GroupNames()
    {
        Assert.Equal("Free Companies", DirectoryHouse.GroupName(DirectoryGroup.FreeCompany));
        Assert.Equal("FC", DirectoryHouse.TagName(DirectoryGroup.FreeCompany));
    }
}
