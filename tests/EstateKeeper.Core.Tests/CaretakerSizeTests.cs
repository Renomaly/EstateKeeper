using System.Numerics;
using EstateKeeper.Core.Look.Caretaker;

namespace EstateKeeper.Core.Tests;

/// <summary>Caretaker in the size the player wants (Renomaly, 2026-12-29).</summary>
public class CaretakerSizeTests
{
    private static readonly (Vector2 At, Vector2 Size) Screen = (Vector2.Zero, new(1920, 1080));

    public static TheoryData<float, float> Sizes()
    {
        TheoryData<float, float> sizes = [];
        for (var percent = CaretakerPlace.Smallest; percent <= CaretakerPlace.Largest; percent += CaretakerPlace.Notch)
        {
            foreach (var scale in new[] { 1f, 1.5f, 2f })
            {
                sizes.Add(scale, percent / 100f);
            }
        }

        return sizes;
    }

    /// <summary>Wherever it's put, all of it stays on the screen, however large it is.</summary>
    [Theory]
    [MemberData(nameof(Sizes))]
    public void AllOfItStaysOnTheScreen(float scale, float size)
    {
        foreach (var put in new Vector2[] { new(-50, -50), new(0, 1080), new(1920, 0), new(4000, 4000), new(960, 540) })
        {
            var (from, to) = CaretakerPlace.Find(put, null, Screen, scale, 200, 0, size).Body(scale);
            Assert.True(from.X >= -1 && from.Y >= -1 && to.X <= 1921 && to.Y <= 1081, $"{put}: {from} to {to}");
        }
    }

    /// <summary>Beside the window it's at home in every size, so it follows the window again.</summary>
    [Theory]
    [MemberData(nameof(Sizes))]
    public void BesideTheWindowItIsAtHome(float scale, float size)
    {
        (Vector2 At, Vector2 Size) window = (new(100, 60), new(700, 600));
        var place = CaretakerPlace.Find(null, window, Screen, scale, 200, 0, size);

        Assert.True(CaretakerPlace.IsHome(place.Feet, window, Screen, scale, size));
        Assert.False(CaretakerPlace.IsHome(place.Feet + new Vector2(0, -400 * scale), window, Screen, scale, size));
    }

    [Fact]
    public void ItGrowsFromItsFeet()
    {
        var (small, large) = (new CaretakerPlace(new(500, 800), false, false, false, Size: 0.6f).Body(1), new CaretakerPlace(new(500, 800), false, false, false, Size: 1.6f).Body(1));

        Assert.Equal((800f, 800f), (small.To.Y, large.To.Y));
        Assert.Equal(1.6f / 0.6f, (large.To.Y - large.From.Y) / (small.To.Y - small.From.Y), 3);
    }
}
