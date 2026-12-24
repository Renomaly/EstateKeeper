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

    private static Storage.EstateData WithCompanyHouse(out Estate fc)
    {
        fc = new Estate { Kind = EstateKind.FreeCompanyHouse, World = "Adamantoise", District = ResidentialDistrict.Empyreum, Ward = 20, Plot = 55 };
        var data = new Storage.EstateData();
        data.Estates.Add(fc);
        data.Estates.Add(new Estate { Kind = EstateKind.PersonalHouse, World = "Adamantoise", District = ResidentialDistrict.Mist, Ward = 1, Plot = 1 });
        return data;
    }

    [Fact]
    public void CompanyHouseIsListedOnce()
    {
        var data = WithCompanyHouse(out var fc);
        Assert.True(DirectoryBook.SyncOwned(data, DateTimeOffset.UnixEpoch));
        Assert.False(DirectoryBook.SyncOwned(data, DateTimeOffset.UnixEpoch));
        var house = Assert.Single(data.Directory);
        Assert.Equal(fc.Id, house.EstateId);
        Assert.Equal(DirectoryGroup.FreeCompany, house.Group);
    }

    [Fact]
    public void CompanyHouseTakesTheHomesNewName()
    {
        var data = WithCompanyHouse(out var fc);
        DirectoryBook.SyncOwned(data, DateTimeOffset.UnixEpoch);
        var house = Assert.Single(data.Directory);
        Assert.Equal("Your Free Company house", house.Name);

        fc.Nickname = "Amberdome";
        DirectoryBook.Rename(data, fc, string.Empty);
        Assert.Equal("Amberdome", house.Name);
        fc.Nickname = string.Empty;
        DirectoryBook.Rename(data, fc, "Amberdome");
        Assert.Equal("Your Free Company house", house.Name);

        // The player's own words for it in the Address Book stay.
        house.Name = "Guild hall";
        fc.Nickname = "Amberdome";
        DirectoryBook.Rename(data, fc, string.Empty);
        Assert.Equal("Guild hall", house.Name);
    }

    [Fact]
    public void RemovedCompanyHouseStaysOutUntilRestored()
    {
        var data = WithCompanyHouse(out var fc);
        DirectoryBook.SyncOwned(data, DateTimeOffset.UnixEpoch);
        DirectoryBook.Remove(data, data.Directory[0]);
        Assert.False(DirectoryBook.SyncOwned(data, DateTimeOffset.UnixEpoch));
        Assert.Empty(data.Directory);
        Assert.Equal(fc.Id, Assert.Single(DirectoryBook.Hidden(data)).Id);

        DirectoryBook.Restore(data, fc.Id, DateTimeOffset.UnixEpoch);
        Assert.Single(data.Directory);
        Assert.Empty(DirectoryBook.Hidden(data));
    }

    [Fact]
    public void SameAddressIsNotAddedTwice()
    {
        var data = new Storage.EstateData();
        Assert.True(DirectoryBook.Add(data, Lyra()).Added);
        var again = Lyra();
        again.FriendContentId = 42;
        var (house, added) = DirectoryBook.Add(data, again);
        Assert.False(added);
        Assert.Equal(42ul, house.FriendContentId);
        Assert.True(DirectoryBook.HasFriend(data, 42));
        Assert.Equal(1, DirectoryBook.RemoveFriend(data, 42));
        Assert.Empty(data.Directory);
    }

    [Theory]
    [InlineData("Lyra Moon", false, "Lyra's house")]
    [InlineData("Lyra Moon", true, "Lyra's Free Company")]
    [InlineData("Kas Rin", false, "Kas' house")]
    public void FriendHousesAreNamedAfterTheFriend(string friend, bool fc, string expected) =>
        Assert.Equal(expected, DirectoryBook.FriendHouseName(friend, fc));

    [Fact]
    public void OwnedPlacardAddressIsRead() =>
        Assert.Equal((ResidentialDistrict.Mist, 5, 12), PlacardReader.ParseAddress(["Starlight Cafe", "Plot 12, 5th Ward, Mist", "Welcome!"]));

    [Fact]
    public void EstateProfileAddressWithSizeIsRead() =>
        Assert.Equal((ResidentialDistrict.Mist, 9, 8), PlacardReader.ParseAddress(["--W--9-8", "Plot 8, 9th Ward, Mist (Small)", "No greeting has been written."]));
}
