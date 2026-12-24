using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>What a project is for and how far it is, in words.</summary>
public class ProjectTextTests
{
    private static DecorProject Project(LayoutHome? home = null, LayoutSide side = LayoutSide.Both) => new() { Name = "Larkmoor S", MadeFor = home, Side = side };

    private static DecorProgress Progress(int needed, int have) => new(3, needed, have, 0);

    [Theory]
    [InlineData(LayoutHome.Small, "For a small house, 312 pieces", "for a small house, 81%")]
    [InlineData(LayoutHome.Medium, "For a medium house, 312 pieces", "for a medium house, 81%")]
    [InlineData(LayoutHome.Large, "For a large house, 312 pieces", "for a large house, 81%")]
    [InlineData(LayoutHome.Apartment, "For an apartment, 312 pieces", "for an apartment, 81%")]
    [InlineData(null, "312 pieces", "312 pieces, 81%")]
    public void SaysWhichHomeALayoutIsFor(LayoutHome? home, string about, string row)
    {
        var project = Project(home);
        Assert.Equal(about, ProjectText.About(project, Progress(312, 254)));
        Assert.Equal(row, ProjectText.Row(project, Progress(312, 254)));
    }

    [Theory]
    [InlineData(LayoutSide.Interior, 268, "Interior, 268 pieces")]
    [InlineData(LayoutSide.Exterior, 1, "Yard, 1 piece")]
    [InlineData(LayoutSide.Both, 1204, "1,204 pieces")]
    [InlineData(LayoutSide.Interior, 0, "")]
    public void SaysWhatItHolds(LayoutSide side, int pieces, string words) => Assert.Equal(words, ProjectText.Holds(side, pieces));

    [Fact]
    public void AProjectWithoutAKnownHomeSaysWhichSideItIsFor() =>
        Assert.Equal("Yard, 40 pieces", ProjectText.About(Project(side: LayoutSide.Exterior), Progress(40, 0)));

    [Fact]
    public void AnEmptyProjectSaysSo()
    {
        Assert.Equal("Nothing in it yet", ProjectText.About(Project(), Progress(0, 0)));
        Assert.Equal("For a small house, nothing in it yet", ProjectText.About(Project(LayoutHome.Small), Progress(0, 0)));
        Assert.Equal("Empty", ProjectText.Row(Project(), Progress(0, 0)));
    }

    [Theory]
    [InlineData(312, 311, "99%")]
    [InlineData(312, 312, "100%")]
    [InlineData(312, 0, "0%")]
    public void OnlyAFinishedProjectIsAtAHundredPercent(int needed, int have, string percent) => Assert.Equal(percent, ProjectText.Percent(Progress(needed, have)));

    [Fact]
    public void TheUnsortedWishlistCountsItsPieces() => Assert.Equal("12 pieces, 50%", ProjectText.Row(null, Progress(12, 6)));
}
