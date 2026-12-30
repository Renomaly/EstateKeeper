using System.Numerics;
using EstateKeeper.Core.Look.Caretaker;

namespace EstateKeeper.Core.Tests;

/// <summary>
/// Caretaker while EstateKeeper's window reaches out of the game's: the system then draws that one over everything in the
/// game's, so Caretaker was hidden behind it, and calling it brought it back to the same place (DalamudQA, 2026-12-30).
/// </summary>
public class CaretakerOutsideTests
{
    private static readonly (Vector2 At, Vector2 Size) Game = (Vector2.Zero, new(1920, 1080));
    private static readonly (Vector2 At, Vector2 Size) Wide = (Vector2.Zero, new(3840, 1440));

    public static TheoryData<float, float> Sizes() => CaretakerSizeTests.Sizes();

    /// <summary>Wherever it was put and wherever the window goes, all of it and its bubble are clear of the window or within it.</summary>
    [Theory]
    [MemberData(nameof(Sizes))]
    public void ItIsNeverBehindTheWindow(float scale, float size)
    {
        var window = new Vector2(1000, 700) * scale;
        foreach (var screen in new[] { Game, Wide })
        {
            foreach (var put in new Vector2?[] { null, new(300, 1000), new(960, 700), new(1700, 1000), new(1850, 500) })
            {
                foreach (var tall in new[] { 0, 190 * scale, 320 * scale })
                {
                    for (var x = -window.X * 0.4f; x < 1900; x += 110)
                    {
                        foreach (var y in new[] { 0, 500, 900 })
                        {
                            Check((new(x, y), window), put, tall, screen);
                        }
                    }
                }
            }
        }

        void Check((Vector2 At, Vector2 Size) over, Vector2? put, float tall, (Vector2 At, Vector2 Size) screen)
        {
            var (place, within) = CaretakerPlace.FindClear(put, over, over, put is null ? screen : Game, screen, scale, tall, 0, size);
            var (from, to) = place.Body(scale);
            var words = $"window {over.At}, put {put}, bubble {tall}, screen {screen.Size}: {from} to {to}";
            if (within is not var (at, room))
            {
                // Clear of it, but for the hand that reaches over its edge. At twice the scale a large one can have no room anywhere.
                var stage = put is null ? screen : Game;
                var (wide, high) = (230 * scale * size, 226 * scale * size);
                var beside = MathF.Max(over.At.X - stage.At.X, stage.At.X + stage.Size.X - over.At.X - over.Size.X);
                if (scale >= 2 && beside < wide + (382 * scale) && over.At.Y - stage.At.Y < MathF.Max(high, tall + (40 * scale)))
                {
                    return;
                }

                var (end, which) = place.Bubble(scale);
                var paper = end - (new Vector2(366 * scale, tall) * which);
                Assert.True(!Meets(from, to, over, scale) && (tall <= 0 || !Meets(paper, paper + new Vector2(366 * scale, tall), over, scale)), words);
                return;
            }

            Assert.True(from.X >= at.X - 1 && from.Y >= at.Y - 1 && to.X <= at.X + room.X + 1 && to.Y <= at.Y + room.Y + 1, words);
            Assert.True(at.X >= screen.At.X && at.X + room.X <= screen.At.X + screen.Size.X, words);

            // The bubble too, wherever the part that can be seen has room for both.
            if (tall > 0 && room.X >= (366 + 16 + ((104 + 126 + 14) * size)) * scale && room.Y >= (320 + 16) * scale)
            {
                var (corner, side) = place.Bubble(scale);
                var start = corner.X - (366 * scale * side.X);
                Assert.True(start >= at.X - 1 && start + (366 * scale) <= at.X + room.X + 1, $"{words}, bubble from {start} in {at} {room}");
            }
        }
    }

    /// <summary>As DalamudQA saw it: put down on the right at 160%, then the window is dragged over it past the game's edge.</summary>
    [Fact]
    public void ItKeepsItsPlaceInFrontOfTheWindow()
    {
        var window = (new Vector2(1000, 250), new Vector2(1000, 800));
        var (place, within) = CaretakerPlace.FindClear(new(1500, 1000), window, window, Game, Wide, 1, 0, 0, 1.6f);

        Assert.Equal((new Vector2(1000, 250), new Vector2(1000, 800)), within);
        Assert.Equal(new Vector2(1500, 1000), place.Feet);
    }

    /// <summary>
    /// Put down somewhere, it stays there while the window is dragged past behind it, from every side (Renomaly, 2026-12-30:
    /// "He moves with the EstateKeeper window before going back to where I've dropped him").
    /// </summary>
    [Theory]
    [InlineData(1f, 0)]
    [InlineData(1f, 190)]
    [InlineData(1.6f, 190)]
    [InlineData(0.6f, 320)]
    public void ItStaysWhileTheWindowIsDraggedPast(float size, float bubble)
    {
        var put = new Vector2(960, 800);
        var (behind, moved) = (0, 0);
        for (var step = -1200; step <= 1200; step += 10)
        {
            foreach (var way in new Vector2[] { new(1, 0), new(0, 1), new(1, 0.5f) })
            {
                var window = (At: new Vector2(460, 300) + (way * step), Size: new Vector2(1000, 700));
                var (place, within) = CaretakerPlace.FindClear(put, window, window, Game, Wide, 1, bubble, 0, size, dragged: true);
                Assert.Equal(CaretakerPlace.Find(put, window, Game, 1, bubble, 0, size), place);
                Assert.Equal(put, place.Feet);
                behind += within is null ? 0 : 1;
                moved += CaretakerPlace.FindClear(put, window, window, Game, Wide, 1, bubble, 0, size).Place.Feet == put ? 0 : 1;
                if (within is var (at, room))
                {
                    var (from, to) = place.Body(1);
                    Assert.True(from.X >= at.X && from.Y >= at.Y && to.X <= at.X + room.X && to.Y <= at.Y + room.Y, $"{window.At}");
                }
            }
        }

        // It shows in front of the window where that's behind all of it, and once the window is let go it does step aside.
        Assert.True(behind > 0 && moved > 0, $"{behind}, {moved}");
    }

    /// <summary>One that was never put anywhere goes along with the window, also while that's dragged.</summary>
    [Fact]
    public void BesideTheWindowItGoesAlongWithIt()
    {
        for (var x = 0; x < 1900; x += 50)
        {
            var window = (new Vector2(x, 200), new Vector2(1000, 700));
            Assert.Equal(CaretakerPlace.FindClear(null, window, window, Wide, Wide, 1, 190), CaretakerPlace.FindClear(null, window, window, Wide, Wide, 1, 190, dragged: true));
        }
    }

    [Fact]
    public void ADragLastsUntilTheButtonIsLetGo()
    {
        var drag = default(WindowDrag).Next(new(100, 100), true);
        Assert.False(drag.Going);
        drag = drag.Next(new(110, 100), true);
        Assert.True(drag.Going);
        drag = drag.Next(new(110, 100), true);
        Assert.True(drag.Going);
        drag = drag.Next(new(110, 100), false);
        Assert.False(drag.Going);
        Assert.False(drag.Next(new(300, 100), false).Going);
        Assert.False(drag.Next(null, true).Next(new(300, 100), true).Going);
    }

    /// <summary>Beside the window it isn't behind it, so nothing changes there.</summary>
    [Fact]
    public void BesideTheWindowNothingChanges()
    {
        var window = (new Vector2(1000, 200), new Vector2(1000, 700));
        foreach (var (put, screen) in new (Vector2?, (Vector2, Vector2))[] { (null, Wide), (new(500, 800), Game) })
        {
            var (place, within) = CaretakerPlace.FindClear(put, window, window, screen, Wide, 1, 200);

            Assert.Null(within);
            Assert.Equal(CaretakerPlace.Find(put, window, screen, 1, 200), place);
        }
    }

    /// <summary>With the window right of it, its bubble goes to the left, and it stays where it was put.</summary>
    [Fact]
    public void TheBubbleGoesToTheOtherSide()
    {
        var window = (new Vector2(1000, 200), new Vector2(1000, 700));
        var (place, within) = CaretakerPlace.FindClear(new(850, 800), window, window, Game, Wide, 1, 200);

        Assert.Null(within);
        Assert.True(place.Mirrored);
        Assert.Equal(new Vector2(850, 800), place.Feet);
    }

    /// <summary>
    /// Dragged down over the screen's lower edge, too little of the window is left to stand in: it steps up over the window
    /// (DalamudQA, 2026-12-30: only the star on its hat still showed).
    /// </summary>
    [Theory]
    [InlineData(1.6f, 0)]
    [InlineData(1.6f, 190)]
    [InlineData(1f, 190)]
    [InlineData(0.6f, 320)]
    public void OverTheLowerEdgeItStepsAside(float size, float bubble)
    {
        for (var top = 700; top < 1060; top += 20)
        {
            var window = (At: new Vector2(700, top), Size: new Vector2(1000, 800));
            foreach (var put in new Vector2?[] { new(1500, 1060), new(900, 1060), null })
            {
                var (place, within) = CaretakerPlace.FindClear(put, window, window, Game, Game, 1, bubble, 0, size);
                var (from, to) = place.Body(1);

                Assert.True(from.Y >= 0 && to.Y <= 1080 && from.X >= 0 && to.X <= 1920, $"{top}, {put}: {from} to {to}");
                Assert.True(within is not null || !Meets(from, to, window, 1), $"{top}, {put}: {from} to {to}");
                if (within is var (at, room))
                {
                    Assert.True(from.Y >= at.Y && to.Y <= at.Y + room.Y && room.Y >= bubble, $"{top}, {put}: {from} to {to} in {at} {room}");
                }
            }
        }
    }

    /// <summary>The bar of a minimised window is too small to stand in as well.</summary>
    [Fact]
    public void ItStepsOffTheBarOfAMinimisedWindow()
    {
        var bar = (At: new Vector2(1500, 900), Size: new Vector2(300, 48));
        var (place, within) = CaretakerPlace.FindClear(new(1650, 1000), bar, bar, Game, Wide, 1, 0);
        var (from, to) = place.Body(1);

        Assert.Null(within);
        Assert.False(Meets(from, to, bar, 1));
    }

    private static bool Meets(Vector2 from, Vector2 to, (Vector2 At, Vector2 Size) over, float scale) =>
        from.X + (13 * scale) < over.At.X + over.Size.X && to.X - (13 * scale) > over.At.X && from.Y < over.At.Y + over.Size.Y && to.Y > over.At.Y;
}
