using EstateKeeper.Core.Look;

namespace EstateKeeper.Core.Tests;

/// <summary>The player's own picture of a home: how it's made smaller, and where it goes (approved mock-ups, 2026-12-23).</summary>
public class OwnPictureTests
{
    [Theory]
    [InlineData(1920, 1080, 1920)]
    [InlineData(3840, 2160, 1920)]
    [InlineData(1280, 720, 1280)]
    [InlineData(5120, 1440, 1920)]
    [InlineData(2160, 3840, 1080)]
    [InlineData(1080, 1920, 1080)]
    public void ACopyIsNeverLargerThanItHasToBe(int width, int height, int kept) => Assert.Equal(kept, OwnPicture.WidthToKeep(width, height));

    [Fact]
    public void APictureIsMadeSmallerByHalvesAndThenToItsSize()
    {
        Assert.Equal([(1920, 1080)], OwnPicture.Steps(3840, 2160, 1920));
        Assert.Equal([(1280, 720), (1024, 576)], OwnPicture.Steps(2560, 1440, 1024));
        Assert.Equal([(960, 540), (480, 270), (256, 144)], OwnPicture.Steps(1920, 1080, 256));
        Assert.Equal([(1920, 1080)], OwnPicture.Steps(2560, 1440, 1920));
    }

    [Fact]
    public void ASmallPictureStaysAsItIs()
    {
        Assert.Empty(OwnPicture.Steps(1280, 720, 1920));
        Assert.Empty(OwnPicture.Steps(1920, 1080, 1920));
        Assert.Equal((64, 1), OwnPicture.Steps(4000, 2, 64)[^1]);
    }

    [Fact]
    public void NoStepIsLessThanHalfOfTheOneBefore()
    {
        foreach (var width in new[] { 1001, 1920, 2559, 3440, 3841, 7680 })
        {
            foreach (var across in new[] { 64, 100, 128, 256, 512, 1000, 1024 })
            {
                var before = width;
                foreach (var (step, _) in OwnPicture.Steps(width, 1080, across))
                {
                    Assert.True((step + 1) * 2 > before, $"{width} to {across}: {before} to {step}");
                    before = step;
                }

                Assert.Equal(Math.Min(width, across), before);
            }
        }
    }

    // The approved picture of Amberdome: 1,200 by 254, and its words end at 412.
    [Fact]
    public void InAHeaderItStandsAtTheRightAndFadesOutUnderTheWords()
    {
        var spot = OwnPicture.Beside(1200, 254, OwnPicture.Usual, 412 + 110);
        Assert.Equal(1200, spot.X + spot.Width, 2);
        Assert.Equal(876.36f, spot.Width, 2);
        Assert.Equal(876.36f * 9 / 16, spot.Height, 2);
        Assert.Equal(-71.69f, spot.Y, 2);
        Assert.Equal(365.4f, spot.FadeFrom, 1);
        Assert.Equal(584.6f, spot.FadeTo, 1);
    }

    [Theory]
    [InlineData(1200, 254, 520)]
    [InlineData(1200, 104, 760)]
    [InlineData(860, 254, 560)]
    [InlineData(560, 170, 330)]
    [InlineData(460, 118, 300)]
    [InlineData(2400, 254, 520)]
    public void ItCoversTheHeaderWhateverItsShape(float width, float height, float end)
    {
        foreach (var shape in new[] { 0.5f, 0.75f, 1, 4 / 3f, OwnPicture.Usual, 21 / 9f, 32 / 9f })
        {
            var spot = OwnPicture.Beside(width, height, shape, end);
            Assert.True(spot.Y <= 0.001f, $"{shape}: a gap above of {spot.Y}");
            Assert.True(spot.Y + spot.Height >= height - 0.001f, $"{shape}: a gap below");
            Assert.Equal(width, spot.X + spot.Width, 2);
            Assert.Equal(shape, spot.Width / spot.Height, 3);
            Assert.True(spot.FadeFrom >= spot.X && spot.FadeTo >= spot.FadeFrom + 150 - 0.001f);
        }
    }

    [Theory]
    [InlineData(228, 134)]
    [InlineData(80, 38)]
    [InlineData(300, 84)]
    public void OnACardItFillsTheWholePicture(float width, float height)
    {
        foreach (var shape in new[] { 0.5f, 1, OwnPicture.Usual, 32 / 9f })
        {
            var spot = OwnPicture.Filling(width, height, shape);
            Assert.True(spot.X <= 0.001f && spot.Y <= 0.001f);
            Assert.True(spot.X + spot.Width >= width - 0.001f && spot.Y + spot.Height >= height - 0.001f);
            Assert.Equal(shape, spot.Width / spot.Height, 3);
        }
    }
}
