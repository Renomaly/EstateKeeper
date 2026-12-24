using System.Numerics;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Core.Tests;

/// <summary>Where a window opens beside another one.</summary>
public class WindowPlaceTests
{
    private static readonly Vector2 Layout = new(420, 640);
    private static readonly (Vector2 At, Vector2 Size) Screen = (new Vector2(0, 0), new Vector2(1920, 1080));

    [Theory]
    [InlineData(100, 120, 1200, 1308, 120)] // It has room at the right.
    [InlineData(700, 120, 1200, 272, 120)] // Only at the left.
    [InlineData(300, 120, 1200, 1500, 120)] // On neither side: the right one has more.
    [InlineData(420, 120, 1200, 0, 120)] // Here the left one.
    [InlineData(100, 700, 1200, 1308, 440)] // Its foot stays on the screen.
    [InlineData(100, -40, 1200, 1308, 0)]
    public void It_opens_beside_the_other_one(float x, float y, float width, float opensX, float opensY) =>
        Assert.Equal(new Vector2(opensX, opensY), WindowPlace.Beside((new Vector2(x, y), new Vector2(width, 700)), Layout, Screen, 8));

    [Fact]
    public void A_second_screen_can_start_anywhere() =>
        Assert.Equal(new Vector2(-1000, 300), WindowPlace.Beside((new Vector2(-572, 300), new Vector2(500, 500)), Layout, (new Vector2(-1920, 100), new Vector2(1920, 1080)), 8));
}
