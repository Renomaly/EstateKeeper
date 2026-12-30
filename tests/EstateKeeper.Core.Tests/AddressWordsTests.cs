using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Tests;

/// <summary>"Take me to Rin's house": whose house that is.</summary>
public class AddressWordsTests
{
    private static readonly DirectoryHouse Rin = new() { Name = "Rin Ashgrove" };
    private static readonly DirectoryHouse Rina = new() { Name = "Rina Dawnfall" };
    private static readonly DirectoryHouse Bar = new() { Name = "The Velvet Lantern Bar" };
    private static readonly DirectoryHouse Company = new() { Name = "FC House of the Lantern" };

    [Theory]
    [InlineData("Take me to Rins house", "Rin Ashgrove")]
    [InlineData("take me to Rin's house", "Rin Ashgrove")]
    [InlineData("Take me to Rin’s house!", "Rin Ashgrove")]
    [InlineData("travel to rin ashgrove", "Rin Ashgrove")]
    [InlineData("visit Dawnfall", "Rina Dawnfall")]
    [InlineData("take me to the velvet lantern bar", "The Velvet Lantern Bar")]
    [InlineData("take me to the velvet lantern", "The Velvet Lantern Bar, FC House of the Lantern")]
    [InlineData("take me home", "")]
    [InlineData("take me to the fc house", "")]
    [InlineData("take me to the house in the bar", "")]
    [InlineData("take me to ward 5 plot 30", "")]
    public void AFriendsHouseIsFoundByName(string text, string names) =>
        Assert.Equal(names, string.Join(", ", AddressWords.Find(text, [Rin, Rina, Bar, Company]).Select(h => h.Name)));

    [Theory]
    [InlineData("Take me to Rins house", "Rin")]
    [InlineData("take me to rin's place please", "Rin")]
    [InlineData("take me to Tataru's house", "Tataru")]
    [InlineData("take me to the house", null)]
    [InlineData("take me to my friend's house", null)]
    [InlineData("take me home", null)]
    public void SomebodyWhoIsNotInTheBookHasAName(string text, string? who) => Assert.Equal(who, AddressWords.Whose(text));
}
