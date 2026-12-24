using System.Numerics;
using EstateKeeper.Core.Housing;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class TextInBoxTests
{
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 60, 0)]
    [InlineData(2, 120, 0)]
    [InlineData(3, 0, 3)]
    [InlineData(4, 60, 3)]
    [InlineData(5, 120, 3)]
    [InlineData(6, 0, 6)]
    [InlineData(8, 120, 6)]
    public void FollowsTheGamesNinePlaces(int alignment, float x, float y) =>
        Assert.Equal(new Vector2(x, y), TextInBox.Start(alignment, new Vector2(300, 22), new Vector2(180, 16)));

    [Fact]
    public void TextWiderThanItsBoxReachesOverTheOtherEnd() =>
        Assert.Equal(new Vector2(-40, 0), TextInBox.Start(2, new Vector2(100, 16), new Vector2(140, 16)));

    [Theory]
    [InlineData(-1)]
    [InlineData(9)]
    [InlineData(15)]
    public void AnUnknownPlaceIsTheTopLeft(int alignment) =>
        Assert.Equal(Vector2.Zero, TextInBox.Start(alignment, new Vector2(300, 22), new Vector2(180, 16)));
}
