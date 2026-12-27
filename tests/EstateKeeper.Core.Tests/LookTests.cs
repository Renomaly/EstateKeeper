using System.IO.Compression;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Core.Tests;

/// <summary>The Daylight look: colours that stay readable, headers that fold away, and the light on the pictures.</summary>
public class LookTests
{
    public static TheoryData<string> PaletteNames => [.. Palette.All.Keys];

    public static TheoryData<HeaderKind> Kinds => [.. Enum.GetValues<HeaderKind>()];

    [Fact]
    public void The_Goblets_tones_are_the_approved_ones()
    {
        // Worked out by the approved mock-ups from the three colours Renomaly chose.
        var goblet = Palette.Goblet;
        Assert.Equal("#311D22", goblet.Page.ToString());
        Assert.Equal("#49232D", goblet.Panel.ToString());
        Assert.Equal("#65393A", goblet.Line.ToString());
        Assert.Equal("#D9C8AD", goblet.Quiet.ToString());
        Assert.Equal("#251116", goblet.OnBright.ToString());
        Assert.Equal("#2B1118", goblet.Ink.ToString());
        Assert.Equal("#613538", goblet.Raised.ToString());
    }

    [Theory]
    [MemberData(nameof(PaletteNames))]
    public void Every_word_can_be_read_in_every_palette(string name)
    {
        var palette = Palette.All[name];
        Rgb[] grounds = [palette.Page, palette.Panel, palette.Raised];
        foreach (var ground in grounds)
        {
            Assert.True(Rgb.Contrast(new Rgb(255, 255, 255), ground) >= 7, $"white on {ground}");
            foreach (var words in Enum.GetValues<Tone>().Select(Meanings.Of).Prepend(palette.Quiet))
            {
                var contrast = Rgb.Contrast(words, ground);
                Assert.True(contrast >= 4.5, $"{words} on {ground} in {name} reads at {contrast:F1}");
            }

        }

        // Section names and the least important details stay off the chosen row; the blue is for bars and large numbers.
        foreach (var words in new[] { palette.Pale, palette.Faint })
        {
            Assert.True(Rgb.Contrast(words, palette.Page) >= 4.5, $"{words} on {palette.Page} in {name}");
            Assert.True(Rgb.Contrast(words, palette.Panel) >= 4.5, $"{words} on {palette.Panel} in {name}");
        }

        Assert.True(Rgb.Contrast(Meanings.Here, palette.Page) >= 3, $"{Meanings.Here} on {palette.Page} in {name} reads at {Rgb.Contrast(Meanings.Here, palette.Page):F1}");
        Assert.True(Rgb.Contrast(palette.OnBright, Meanings.Pick) >= 7);
        Assert.True(Rgb.Contrast(palette.OnBright, Meanings.Plain) >= 7);
    }

    [Fact]
    public void Words_on_a_picture_can_be_read_wherever_they_stand()
    {
        foreach (var district in Enum.GetValues<ResidentialDistrict>())
        {
            Reads(Palette.For(district).Ink, Skies.For(district), district.ToString());
        }

        Reads(Palette.Mist.Ink, Skies.Sea, "sea");
        Reads(Palette.Mist.Ink, Skies.Dawn, "dawn");
        Reads(Palette.Mist.Ink, Skies.Place, "place");
        Reads(Palette.Project.Ink, Skies.Project, "project");
        Reads(new Rgb(255, 255, 255), Skies.HomeNight, "home at night");

        // The night sea starts below the words, so its sky only counts down to there.
        Reads(Palette.Night.Ink, Skies.Night, "night", 0.7f);

        static void Reads(Rgb ink, IReadOnlyList<SkyStop> sky, string name, float down = 1)
        {
            for (var height = 0f; height <= down; height += 0.05f)
            {
                var behind = Skies.At(sky, height);
                var contrast = Rgb.Contrast(ink, behind);
                Assert.True(contrast >= 4.5, $"{ink} on the {name} sky at {height:P0} reads at {contrast:F1}");

                // A badge with a number stands 22 px down or more, in a header of 254 px at most.
                var inBadge = Rgb.Contrast(ink, behind.Mix(ink, Skies.Badge));
                Assert.True(height < 0.08f || inBadge >= 4.5, $"{ink} in a badge on the {name} sky at {height:P0} reads at {inBadge:F1}");
            }
        }
    }

    [Theory]
    [InlineData(HeaderKind.Title, DisplayOption.Immersive, 1200, 800, 190)]
    [InlineData(HeaderKind.Title, DisplayOption.Immersive, 560, 680, 124)]
    [InlineData(HeaderKind.Title, DisplayOption.Immersive, 460, 480, 112)]
    [InlineData(HeaderKind.Title, DisplayOption.Compact, 1200, 800, 104)]
    [InlineData(HeaderKind.Title, DisplayOption.Minimal, 560, 680, 78)]
    [InlineData(HeaderKind.Countdown, DisplayOption.Immersive, 860, 800, 300)]
    [InlineData(HeaderKind.Countdown, DisplayOption.Immersive, 560, 680, 246)]
    [InlineData(HeaderKind.Countdown, DisplayOption.Immersive, 460, 480, 128)]
    [InlineData(HeaderKind.Countdown, DisplayOption.Compact, 1200, 800, 118)]
    [InlineData(HeaderKind.Islands, DisplayOption.Immersive, 1200, 800, 446)]
    [InlineData(HeaderKind.LowCountdown, DisplayOption.Immersive, 1200, 800, 246)]
    [InlineData(HeaderKind.PagesAndLine, DisplayOption.Immersive, 1200, 800, 166)]
    [InlineData(HeaderKind.PagesAndLine, DisplayOption.Immersive, 560, 680, 146)]
    [InlineData(HeaderKind.Behind, DisplayOption.Immersive, 1200, 800, 212)]
    [InlineData(HeaderKind.Behind, DisplayOption.Immersive, 560, 680, 150)]
    [InlineData(HeaderKind.PagesAndTitle, DisplayOption.Immersive, 560, 680, 146)]
    [InlineData(HeaderKind.PagesAndTitle, DisplayOption.Minimal, 460, 480, 84)]
    [InlineData(HeaderKind.Settings, DisplayOption.Immersive, 900, 660, 112)]
    [InlineData(HeaderKind.Home, DisplayOption.Immersive, 1200, 800, 254)]
    [InlineData(HeaderKind.Home, DisplayOption.Immersive, 560, 680, 172)]
    [InlineData(HeaderKind.Home, DisplayOption.Immersive, 460, 480, 116)]
    [InlineData(HeaderKind.Home, DisplayOption.Compact, 1200, 800, 124)]
    [InlineData(HeaderKind.Home, DisplayOption.Compact, 560, 680, 104)]
    [InlineData(HeaderKind.Home, DisplayOption.Minimal, 460, 480, 74)]
    [InlineData(HeaderKind.Homes, DisplayOption.Immersive, 1200, 800, 158)]
    [InlineData(HeaderKind.Homes, DisplayOption.Immersive, 560, 680, 118)]
    [InlineData(HeaderKind.Homes, DisplayOption.Compact, 1200, 800, 104)]
    public void The_approved_windows_get_the_approved_heights(HeaderKind kind, DisplayOption option, float width, float height, float expected)
    {
        var shape = HeaderShape.For(kind, option, width, height);
        Assert.Equal(expected, shape.Height, 0.01);
        Assert.Equal(option == DisplayOption.Immersive, shape.Roomy);
    }

    [Theory]
    [InlineData(1200, 800, 124)]
    [InlineData(560, 680, 114)]
    [InlineData(460, 480, 110)]
    public void A_page_that_needs_the_room_has_its_line_beside_the_title(float width, float height, float expected)
    {
        var shape = HeaderShape.For(HeaderKind.PagesAndLowTitle, DisplayOption.Immersive, width, height);
        Assert.Equal((expected, false), (shape.Height, shape.Roomy));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void House_hunts_pages_stand_on_a_strip_under_the_picture(HeaderKind kind)
    {
        // Renomaly chose "1. Pages on their own strip", 2026-12-25. The pages behind another have their way back instead.
        var pages = kind is HeaderKind.PagesAndTitle or HeaderKind.PagesAndLowTitle or HeaderKind.PagesAndLine or HeaderKind.Countdown or HeaderKind.LowCountdown or HeaderKind.Islands;
        foreach (var (width, height) in new[] { (460f, 480f), (560, 680), (1200, 480), (1200, 800) })
        {
            var full = HeaderShape.For(kind, DisplayOption.Immersive, width, height);
            Assert.Equal(pages ? 40 : 0, full.Strip);
            Assert.Equal(full.Height, full.Picture + full.Strip);
            Assert.True(!pages || full.Picture >= 64, $"{kind} leaves {full.Picture} px at {width}");
            Assert.Equal(pages ? 34 : 0, HeaderShape.For(kind, DisplayOption.Compact, width, height).Strip);
            Assert.Equal(0, HeaderShape.For(kind, DisplayOption.Minimal, width, height).Strip);
        }
    }

    [Fact]
    public void A_large_window_has_an_island_for_each_of_up_to_three_characters()
    {
        Assert.Equal(HeaderKind.Islands, HeaderShape.ForHunt(DisplayOption.Immersive, 1200, 800, 3, more: false));
        Assert.Equal(HeaderKind.Islands, HeaderShape.ForHunt(DisplayOption.Immersive, 980, 720, 1, more: false));

        // Four characters, a smaller window, less picture, or nobody: rows under the time left.
        Assert.Equal(HeaderKind.LowCountdown, HeaderShape.ForHunt(DisplayOption.Immersive, 1200, 800, 4, more: false));
        Assert.Equal(HeaderKind.Countdown, HeaderShape.ForHunt(DisplayOption.Immersive, 979, 800, 3, more: false));
        Assert.Equal(HeaderKind.Countdown, HeaderShape.ForHunt(DisplayOption.Immersive, 1200, 719, 3, more: false));
        Assert.Equal(HeaderKind.Countdown, HeaderShape.ForHunt(DisplayOption.Immersive, 1200, 800, 3, more: true));
        Assert.Equal(HeaderKind.Countdown, HeaderShape.ForHunt(DisplayOption.Immersive, 1200, 800, 0, more: false));
        Assert.Equal(HeaderKind.Countdown, HeaderShape.ForHunt(DisplayOption.Compact, 1200, 800, 3, more: false));

        // The page under the islands always keeps 334 px: the goals, the characters, the watchlist and the foot.
        for (var height = 720f; height < 1400; height++)
        {
            Assert.InRange(HeaderShape.For(HeaderKind.Islands, DisplayOption.Immersive, 1200, height).Height, 380, height - 334);
        }
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void The_picture_follows_the_window_without_jumps(HeaderKind kind)
    {
        foreach (var option in Enum.GetValues<DisplayOption>())
        {
            // The islands take over from the plain countdown at 980 px, when the rows under it become columns.
            for (var width = 460f; width < (kind == HeaderKind.Islands ? 979 : 1000); width++)
            {
                var step = Math.Abs(HeaderShape.For(kind, option, width + 1, 720).Height - HeaderShape.For(kind, option, width, 720).Height);
                Assert.True(step < 1.5f, $"{kind} {option} jumps {step} px at {width}");
            }

            for (var height = 360f; height < 1000; height++)
            {
                var step = Math.Abs(HeaderShape.For(kind, option, 970, height + 1).Height - HeaderShape.For(kind, option, 970, height).Height);
                Assert.True(step < 0.5f, $"{kind} {option} jumps {step} px at a height of {height}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void A_short_window_keeps_most_of_its_height_for_the_page(HeaderKind kind)
    {
        foreach (var width in new[] { 460f, 560, 700, 1200 })
        {
            var tall = HeaderShape.For(kind, DisplayOption.Immersive, width, 900);
            var shallow = HeaderShape.For(kind, DisplayOption.Immersive, width, 480);
            var compact = HeaderShape.For(kind, DisplayOption.Compact, width, 480);
            Assert.True(shallow.Height <= tall.Height);
            Assert.True(shallow.Height >= compact.Height);
            Assert.True(shallow.Height <= 480 * 0.4f);
        }
    }

    [Fact]
    public void Each_option_leaves_more_room_than_the_one_before()
    {
        foreach (var kind in Enum.GetValues<HeaderKind>())
        {
            foreach (var width in new[] { 460f, 560, 800 })
            {
                var heights = Enum.GetValues<DisplayOption>().Select(o => HeaderShape.For(kind, o, width, 720).Height).ToList();
                Assert.True(heights[0] >= heights[1] && heights[1] >= heights[2], $"{kind} at {width}: {string.Join(", ", heights)}");
            }
        }
    }

    [Fact]
    public void The_sun_rises_on_the_left_stands_highest_at_noon_and_sets_on_the_right()
    {
        var rise = SunPath.Point(0, 1000, 100, 300, 50);
        var noon = SunPath.Point(0.5f, 1000, 100, 300, 50);
        var set = SunPath.Point(1, 1000, 100, 300, 50);
        Assert.Equal((50f, 300f), (rise.X, rise.Y));
        Assert.Equal((500f, 100f), (noon.X, noon.Y));
        Assert.Equal((950f, 300f), (set.X, set.Y));
        Assert.Equal([0, 0.2f, 0.4f, 0.6f, 0.8f, 1], SunPath.Marks(TimeSpan.FromDays(5)));
        Assert.Equal(5, SunPath.Marks(TimeSpan.FromDays(4)).Count);
    }

    [Fact]
    public void An_Eorzean_day_takes_seventy_minutes()
    {
        // Midnight in Eorzea falls on every 70 minutes since 1970.
        var midnight = DateTimeOffset.FromUnixTimeSeconds(4_200L * 425_000);
        Assert.Equal(0, EorzeaTime.HourAt(midnight), 0.001);
        Assert.Equal(6, EorzeaTime.HourAt(midnight.AddSeconds(1_050)), 0.001);
        Assert.Equal(12, EorzeaTime.HourAt(midnight.AddMinutes(35)), 0.001);
        Assert.True(EorzeaTime.IsNight(midnight));
        Assert.True(EorzeaTime.IsNight(midnight.AddSeconds(1_049)));
        Assert.False(EorzeaTime.IsNight(midnight.AddSeconds(1_050)));
        Assert.False(EorzeaTime.IsNight(midnight.AddSeconds(3_149)));
        Assert.True(EorzeaTime.IsNight(midnight.AddSeconds(3_150)));
        Assert.True(EorzeaTime.IsNight(PictureLight.Night, midnight.AddMinutes(35)));
        Assert.False(EorzeaTime.IsNight(PictureLight.Day, midnight));
        Assert.True(EorzeaTime.IsNight(PictureLight.EorzeaTime, midnight));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_painting_reads_the_same_whatever_filter_its_rows_use(int filter)
    {
        // Six by four pixels in five colours, the last two partly and wholly see-through.
        byte[] indices = [0, 1, 2, 3, 4, 0, 1, 1, 2, 2, 3, 3, 4, 3, 2, 1, 0, 4, 0, 0, 0, 4, 4, 4];
        byte[] colours = [10, 20, 30, 200, 0, 0, 0, 200, 0, 0, 0, 200, 90, 90, 90];
        byte[] alphas = [255, 255, 255, 128, 0];
        var painting = Painting.Read(Png(6, 4, indices, colours, alphas, filter));
        Assert.Equal((6, 4), (painting.Width, painting.Height));
        for (var i = 0; i < indices.Length; i++)
        {
            var c = indices[i];
            Assert.Equal([colours[c * 3], colours[(c * 3) + 1], colours[(c * 3) + 2], alphas[c]], painting.Pixels[(i * 4)..((i * 4) + 4)]);
        }
    }

    [Fact]
    public void Other_files_are_refused()
    {
        Assert.Throws<InvalidDataException>(() => Painting.Read("not a picture at all"u8));
        var full = Png(2, 1, [0, 1], [1, 2, 3, 4, 5, 6], [], 0);
        full[25] = 6;
        Assert.Throws<InvalidDataException>(() => Painting.Read(full));
    }

    [Fact]
    public void Halving_keeps_the_colour_of_a_soft_edge()
    {
        // Two red pixels above two see-through black ones: half as solid, and still red rather than brown.
        var half = new Painting(2, 2, [200, 40, 0, 255, 200, 40, 0, 255, 0, 0, 0, 0, 0, 0, 0, 0]).Half();
        Assert.Equal((1, 1), (half.Width, half.Height));
        Assert.Equal([200, 40, 0, 128], half.Pixels);
    }

    [Theory]
    [InlineData(1600, 1600, 0)]
    [InlineData(1600, 900, 0)]
    [InlineData(1600, 800, 1)]
    [InlineData(1600, 586, 1)]
    [InlineData(1600, 334, 2)]
    [InlineData(1600, 2400, 0)]
    [InlineData(96, 40, 1)]
    [InlineData(96, 12, 1)]
    public void A_smaller_copy_is_never_smaller_than_the_picture_is_drawn(int width, float drawn, int halvings) =>
        Assert.Equal(halvings, Painting.HalvingsFor(width, drawn));

    private static byte[] Png(int width, int height, byte[] indices, byte[] colours, byte[] alphas, int filter)
    {
        var rows = new MemoryStream();
        using (var zip = new ZLibStream(rows, CompressionLevel.Fastest, leaveOpen: true))
        {
            for (var y = 0; y < height; y++)
            {
                zip.WriteByte((byte)filter);
                for (var x = 0; x < width; x++)
                {
                    int At(int column, int row) => column < 0 || row < 0 ? 0 : indices[(row * width) + column];
                    int left = At(x - 1, y), up = At(x, y - 1), corner = x == 0 ? 0 : At(x - 1, y - 1);
                    var guess = left + up - corner;
                    var nearest = Math.Abs(guess - left) <= Math.Abs(guess - up) && Math.Abs(guess - left) <= Math.Abs(guess - corner) ? left
                        : Math.Abs(guess - up) <= Math.Abs(guess - corner) ? up : corner;
                    var from = filter switch { 1 => left, 2 => up, 3 => (left + up) / 2, 4 => nearest, _ => 0 };
                    zip.WriteByte((byte)(At(x, y) - from));
                }
            }
        }

        var file = new MemoryStream();
        file.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        void Chunk(string kind, byte[] data)
        {
            file.Write([(byte)(data.Length >> 24), (byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length]);
            file.Write(System.Text.Encoding.ASCII.GetBytes(kind));
            file.Write(data);
            file.Write([0, 0, 0, 0]);
        }

        Chunk("IHDR", [0, 0, 0, (byte)width, 0, 0, 0, (byte)height, 8, 3, 0, 0, 0]);
        Chunk("PLTE", colours);
        Chunk("tRNS", alphas);
        Chunk("IDAT", rows.ToArray());
        Chunk("IEND", []);
        return file.ToArray();
    }
}
