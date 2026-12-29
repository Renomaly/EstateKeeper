using System.Globalization;
using System.Numerics;
using EstateKeeper.Core.Look.Caretaker;

namespace EstateKeeper.Core.Tests;

public class CaretakerOutfitTests
{
    private const float Scale = 23;

    public static TheoryData<CaretakerSeason> Seasons => [.. Enum.GetValues<CaretakerSeason>().Where(s => s != CaretakerSeason.None)];

    // When the events ran, from https://ffxiv.consolegameswiki.com/wiki/Event_History. Left out: the years in which two were held
    // as one or one was put off, and The Rising of 2023, which the tenth anniversary made three weeks longer.
    [Theory]
    [InlineData(CaretakerSeason.Heavensturn, "2018-12-31 2019-01-15, 2019-12-31 2020-01-14, 2020-12-31 2021-01-18, 2022-01-05 2022-01-19, 2022-12-31 2023-01-16, 2023-12-31 2024-01-15, 2024-12-31 2025-01-16, 2025-12-31 2026-01-15")]
    [InlineData(CaretakerSeason.Valentiones, "2019-01-31 2019-02-15, 2020-01-29 2020-02-17, 2022-02-08 2022-02-21, 2023-02-01 2023-02-15, 2024-02-07 2024-02-21, 2025-02-03 2025-02-17, 2026-02-02 2026-02-16")]
    [InlineData(CaretakerSeason.LittleLadies, "2019-02-28 2019-03-13, 2020-03-02 2020-03-16, 2023-03-01 2023-03-15, 2025-03-03 2025-03-17, 2026-02-26 2026-03-12")]
    [InlineData(CaretakerSeason.Hatching, "2019-04-09 2019-04-22, 2020-03-30 2020-04-13, 2021-04-14 2021-04-28, 2022-04-13 2022-04-27, 2023-03-27 2023-04-10, 2025-04-09 2025-04-24, 2026-03-23 2026-04-06")]
    [InlineData(CaretakerSeason.Moonfire, "2019-08-07 2019-08-26, 2020-08-12 2020-08-26, 2021-08-13 2021-08-26, 2022-08-10 2022-08-26, 2023-08-10 2023-08-26, 2024-08-08 2024-08-26, 2025-08-13 2025-08-26, 2026-08-12 2026-08-26")]
    [InlineData(CaretakerSeason.Rising, "2019-08-27 2019-09-17, 2020-08-27 2020-09-14, 2021-08-27 2021-09-09, 2022-08-27 2022-09-12, 2024-08-27 2024-09-11, 2025-08-27 2025-09-11, 2026-08-27 2026-09-10")]
    [InlineData(CaretakerSeason.AllSaints, "2019-10-17 2019-11-01, 2022-10-19 2022-11-01, 2023-10-27 2023-11-13, 2024-10-18 2024-11-04, 2025-10-17 2025-11-04, 2026-10-15 2026-11-02")]
    [InlineData(CaretakerSeason.Starlight, "2019-12-18 2019-12-31, 2020-12-14 2020-12-31, 2021-12-16 2021-12-31, 2022-12-15 2022-12-31, 2023-12-15 2023-12-31, 2024-12-15 2024-12-31, 2025-12-17 2025-12-31, 2026-12-17 2026-12-31")]
    public void It_knows_every_event_by_the_time_of_the_year(CaretakerSeason season, string ran)
    {
        foreach (var year in ran.Split(", "))
        {
            var days = year.Split(' ').Select(d => DateTimeOffset.Parse(d, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal)).ToList();

            // They begin in the morning, or at midnight in Japan, and end at 14:59 UTC.
            Assert.Equal(season, CaretakerWardrobe.InSeason(days[0].AddHours(15)));
            Assert.Equal(season, CaretakerWardrobe.InSeason(days[1].AddHours(14)));
        }
    }

    [Fact]
    public void It_dresses_up_only_while_an_event_runs()
    {
        CaretakerWardrobe wardrobe = new();
        var starlight = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(CaretakerSeason.None, wardrobe.At(starlight, runs: false));
        Assert.Equal(CaretakerSeason.Starlight, wardrobe.At(starlight, runs: true));

        // Not every place in the game says so. Once was enough for this event, but not for the next one.
        Assert.Equal(CaretakerSeason.Starlight, wardrobe.At(starlight.AddHours(1), runs: false));
        Assert.Equal(CaretakerSeason.None, wardrobe.At(starlight.AddDays(14), runs: false));
        Assert.Equal(CaretakerSeason.Heavensturn, wardrobe.At(starlight.AddDays(14), runs: true));

        // Another event at a time of the year without an outfit.
        Assert.Equal(CaretakerSeason.None, wardrobe.At(starlight.AddDays(160), runs: true));
    }

    [Theory]
    [MemberData(nameof(Seasons))]
    public void Every_outfit_is_read_and_fits(CaretakerSeason season)
    {
        var outfit = Outfit(season);
        Assert.True(outfit.TakesOff(CaretakerPiece.Scarf) && outfit.Body.Triangles.Length > 0, "Every one has its own scarf.");
        Assert.All([outfit.Body, outfit.Head, outfit.Lantern, outfit.Hand, outfit.Ground], part =>
        {
            Assert.Equal(part.Points.Length, part.Colours.Length);
            Assert.Equal(part.Triangles.Length / 3, part.Layers.Sum(l => l.Count));
            Assert.All(part.Normals, n => Assert.Equal(1, n.Length(), 0.02f));
            Assert.All(part.Skin, s => Assert.InRange(s.Y, 0.8f, 1));
        });

        CaretakerFigure figure = new(CaretakerFigureTests.Model(), outfit);
        foreach (var act in Enum.GetValues<CaretakerAct>())
        {
            CaretakerMotion motion = new();
            for (var i = 0; i < 260; i++)
            {
                motion.Move(new CaretakerCue(act) { Say = i % 3 / 3f }, 1 / 60f);
                if (i % 13 != 0)
                {
                    continue;
                }

                figure.Build(motion.Pose, new Vector2(300, 400), Scale);
                Assert.InRange(figure.Corners.Length, 1_000, ushort.MaxValue / 2);
                foreach (var corner in figure.Corners)
                {
                    Assert.InRange(corner.At.X, 300 - (6.5f * Scale), 300 + (6.5f * Scale));
                    Assert.InRange(corner.At.Y, 400 - ((11.5f + outfit.Taller) * Scale), 400 + (1.5f * Scale));
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(Seasons))]
    public void What_it_wears_on_its_roof_is_tipped_along(CaretakerSeason season)
    {
        // The highest point goes up with the roof, and what's on its face stays there.
        CaretakerFigure figure = new(CaretakerFigureTests.Model(), Outfit(season));
        CaretakerPose still = new();
        figure.Build(still, default, Scale);
        var (high, corners) = (Highest(figure), figure.Corners.ToArray());
        figure.Build(still with { Hat = 1 }, default, Scale);
        Assert.InRange(high - Highest(figure), 0.25f * Scale, 1.6f * Scale);

        var tipped = figure.Corners.ToArray().Select(c => c.At).ToHashSet();
        var face = corners.Where(c => c.At.Y is > -4.7f * Scale and < -3.9f * Scale && MathF.Abs(c.At.X) < 1.6f * Scale).ToList();
        Assert.True(face.Count > 20 && face.TrueForAll(c => tipped.Contains(c.At)), "Something on its face went up with the roof.");
    }

    [Fact]
    public void The_bubble_makes_room_for_its_ears()
    {
        Assert.InRange(Outfit(CaretakerSeason.Hatching).Taller, 2, 2.6f);
        Assert.Equal(0, Outfit(CaretakerSeason.Moonfire).Taller);
        var (window, screen) = ((new Vector2(200, 200), new Vector2(900, 700)), (Vector2.Zero, new Vector2(1920, 1080)));
        var (plain, tall) = (CaretakerPlace.Find(null, window, screen, 1, 200), CaretakerPlace.Find(null, window, screen, 1, 200, 50));
        Assert.Equal(plain.Feet, tall.Feet);
        Assert.Equal(plain.Bubble(1).At.Y - 50, tall.Bubble(1).At.Y);
    }

    // Without a menu, that's how it goes back to the window (Renomaly, 2026-12-29: "Remove the right click on caretaker").
    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    public void Put_down_beside_the_window_it_stays_with_the_window_again(float scale)
    {
        var (window, screen) = ((new Vector2(200, 100), new Vector2(900, 700)), (Vector2.Zero, new Vector2(2560, 1440)));
        var home = CaretakerPlace.Find(null, window, screen, scale, 0).Feet;
        Assert.True(CaretakerPlace.IsHome(home, window, screen, scale));
        Assert.True(CaretakerPlace.IsHome(home + (new Vector2(40, -40) * scale), window, screen, scale));
        Assert.False(CaretakerPlace.IsHome(home + (new Vector2(100, 0) * scale), window, screen, scale));

        // The window was moved since, or it's closed.
        Assert.False(CaretakerPlace.IsHome(home, (new Vector2(600, 100), new Vector2(900, 700)), screen, scale));
        Assert.False(CaretakerPlace.IsHome(home, null, screen, scale));
    }

    [Fact]
    public void Its_eggs_stay_where_they_are_while_it_dances()
    {
        var outfit = Outfit(CaretakerSeason.Hatching);
        CaretakerFigure figure = new(CaretakerFigureTests.Model(), outfit);
        CaretakerPose still = new();
        figure.Build(still, default, Scale);
        var eggs = figure.Corners.ToArray();

        // After a turn it stands as before, and so do they. In a leap they're gone.
        figure.Build(still with { Spin = still.Spin + 360 }, default, Scale);
        Assert.Equal(eggs.Length, figure.Corners.Length);
        Assert.Equal(eggs.Min(c => c.At.X), figure.Corners.ToArray().Min(c => c.At.X), 0.05f);
        Assert.Equal(eggs.Average(c => c.At.X), figure.Corners.ToArray().Average(c => c.At.X), 0.05f);
        figure.Build(still with { Up = 1 }, default, Scale);
        Assert.True(figure.Corners.Length < eggs.Length - outfit.Ground.Points.Length);
        Assert.InRange(outfit.Beside.X, -3.6f, -2.5f);
    }

    [Fact]
    public void Another_file_is_refused()
    {
        var file = File(CaretakerSeason.Rising);
        Assert.Throws<InvalidDataException>(() => CaretakerOutfit.Read(file.AsSpan(1)));
        Assert.Throws<InvalidDataException>(() => CaretakerOutfit.Read(file.AsSpan(0, file.Length / 2)));
        Assert.Null(CaretakerOutfit.File(CaretakerSeason.None));
    }

    private static float Highest(CaretakerFigure figure)
    {
        var high = float.MaxValue;
        foreach (var corner in figure.Corners)
        {
            high = Math.Min(high, corner.At.Y);
        }

        return high;
    }

    private static CaretakerOutfit Outfit(CaretakerSeason season) => CaretakerOutfit.Read(File(season));

    private static byte[] File(CaretakerSeason season) => CaretakerFigureTests.File(Path.Combine("outfits", CaretakerOutfit.File(season)!));
}
