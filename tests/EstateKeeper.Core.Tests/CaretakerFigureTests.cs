using System.Numerics;
using EstateKeeper.Core.Look.Caretaker;

namespace EstateKeeper.Core.Tests;

public class CaretakerFigureTests
{
    // How many pixels one of its units is beside the window, at 100% UI scale.
    private const float Scale = 23;

    [Fact]
    public void The_model_is_read()
    {
        var model = Model();
        Assert.All([model.Body, model.Head, model.Lantern], part =>
        {
            Assert.NotEmpty(part.Points);
            Assert.Equal(part.Triangles.Length, part.Beside.Length);
            Assert.Equal(part.Triangles.Length / 3, part.Layers.Sum(l => l.Count));
            Assert.All(part.Normals, n => Assert.Equal(1, n.Length(), 0.02f));
            Assert.All(part.Skin, s => Assert.Equal(Vector2.Clamp(s, Vector2.Zero, Vector2.One), s));
        });
    }

    [Fact]
    public void Another_file_is_refused()
    {
        var file = File();
        Assert.Throws<InvalidDataException>(() => CaretakerModel.Read(file.AsSpan(1)));
        Assert.Throws<InvalidDataException>(() => CaretakerModel.Read(file.AsSpan(0, file.Length / 2)));
        Assert.Throws<InvalidDataException>(() => CaretakerModel.Read([]));
    }

    [Fact]
    public void Its_picture_fits_one_window_and_stays_in_its_place()
    {
        CaretakerFigure figure = new(Model());
        foreach (var act in Enum.GetValues<CaretakerAct>())
        {
            CaretakerMotion motion = new();
            for (var i = 0; i < 400; i++)
            {
                motion.Move(new CaretakerCue(act) { Say = i % 3 / 3f }, 1 / 60f);
                if (i % 11 != 0)
                {
                    continue;
                }

                figure.Build(motion.Pose, new Vector2(300, 400), Scale);
                Assert.InRange(figure.Corners.Length, 1_000, ushort.MaxValue);
                Assert.Equal(0, figure.Triangles.Length % 3);
                Assert.Equal(figure.Corners.Length - 1, Highest(figure.Triangles));
                foreach (var corner in figure.Corners)
                {
                    // Its feet are at the bottom, and it's about nine units tall.
                    Assert.InRange(corner.At.X, 300 - (6.5f * Scale), 300 + (6.5f * Scale));
                    Assert.InRange(corner.At.Y, 400 - (11.5f * Scale), 400 + (1.5f * Scale));
                }
            }
        }
    }

    [Fact]
    public void It_dances_from_side_to_side_and_once_around()
    {
        CaretakerMotion motion = new();
        List<CaretakerPose> poses = [];
        for (var i = 0; i < CaretakerMotion.DanceSeconds * 60; i++)
        {
            motion.Move(new CaretakerCue(CaretakerAct.Dance), 1 / 60f);
            poses.Add(motion.Pose);
        }

        Assert.All(poses, p => Assert.True(p.Happy));
        Assert.True(poses.Min(p => p.Aside) < -0.4f && poses.Max(p => p.Aside) > 0.4f);
        Assert.True(poses.Max(p => p.Spin) > 300);
        Assert.InRange(poses.Max(p => p.Up), 1, 1.5f);
        Assert.InRange(poses[^1].Up, 0, 0.1f);
    }

    [Fact]
    public void It_tips_its_roof_and_puts_it_back()
    {
        CaretakerFigure figure = new(Model());
        CaretakerMotion motion = new();
        float Top(CaretakerPose pose)
        {
            figure.Build(pose, Vector2.Zero, Scale);
            var top = 0f;
            foreach (var corner in figure.Corners)
            {
                top = Math.Min(top, corner.At.Y);
            }

            return -top / Scale;
        }

        var before = Top(new CaretakerPose());
        for (var i = 0; i < 60; i++)
        {
            motion.Move(new CaretakerCue(CaretakerAct.TipRoof), 1 / 60f);
        }

        Assert.InRange(motion.Pose.Hat, 0.9f, 1);
        Assert.True(Top(motion.Pose) > before + 0.2f);
        for (var i = 0; i < 100; i++)
        {
            motion.Move(new CaretakerCue(CaretakerAct.TipRoof), 1 / 60f);
        }

        Assert.InRange(motion.Pose.Hat, 0, 0.01f);
        Assert.InRange(Top(motion.Pose), before - 0.2f, before + 0.2f);
    }

    [Fact]
    public void Sparks_fly_up_and_go_out()
    {
        for (var shower = 0; shower < JoySparks.Starts.Count; shower++)
        {
            Assert.True(JoySparks.Starts[shower] < CaretakerMotion.DanceSeconds);
            Assert.All(Enumerable.Range(0, JoySparks.Count), i =>
            {
                Assert.Null(JoySparks.At(shower, i, JoySparks.Starts[shower]));
                Assert.Null(JoySparks.At(shower, i, JoySparks.Starts[shower] + JoySparks.Lasting));
                var spark = JoySparks.At(shower, i, JoySparks.Starts[shower] + 0.5f);
                Assert.NotNull(spark);
                Assert.True(spark.Value.From.Y < 0.5f);
                Assert.InRange(spark.Value.Light, 0, 1);
                Assert.InRange(spark.Value.Colour, 0, JoySparks.Colours - 1);
            });
        }
    }

    [Fact]
    public void Its_face_shows_only_from_the_front()
    {
        CaretakerFigure figure = new(Model());
        figure.Build(new CaretakerPose { Spin = 0 }, Vector2.Zero, Scale);
        Assert.True(Shining(figure) > 100);
        figure.Build(new CaretakerPose { Spin = 180 }, Vector2.Zero, Scale);
        Assert.Equal(0, Shining(figure));
    }

    [Fact]
    public void Its_lantern_hangs_beside_it()
    {
        CaretakerFigure figure = new(Model());
        figure.Build(new CaretakerPose(), Vector2.Zero, Scale);
        Assert.InRange(figure.Flame.X, 2 * Scale, 5 * Scale);
        Assert.InRange(figure.Flame.Y, -3 * Scale, 0);
    }

    [Fact]
    public void It_moves_alike_however_fast_the_game_runs()
    {
        CaretakerMotion slow = new(), fast = new();
        CaretakerCue cue = new(CaretakerAct.Talk) { Say = 0.5f };
        for (var i = 0; i < 40; i++)
        {
            slow.Move(cue, 1 / 20f);
        }

        for (var i = 0; i < 288; i++)
        {
            fast.Move(cue, 1 / 144f);
        }

        Assert.Equal(slow.Pose.HandL.X, fast.Pose.HandL.X, 0.02f);
        Assert.Equal(slow.Pose.Tilt, fast.Pose.Tilt, 0.3f);
        Assert.Equal(slow.Pose.Swing, fast.Pose.Swing, 2f);
    }

    [Fact]
    public void It_follows_the_pointer_and_blinks()
    {
        CaretakerMotion motion = new();
        var blinked = false;
        for (var i = 0; i < 600; i++)
        {
            motion.Move(new CaretakerCue(CaretakerAct.Wait) { Pointer = new Vector2(1, -1) }, 1 / 60f);
            blinked |= motion.Pose.Open < 0.4f;
        }

        Assert.True(blinked);
        Assert.Equal(30, motion.Pose.Turn, 0.5f);
        Assert.True(motion.Pose.Look is { X: > 0.3f, Y: > 0.2f });
    }

    [Fact]
    public void Its_lantern_swings_when_it_is_carried_and_comes_to_rest()
    {
        CaretakerMotion motion = new();
        for (var i = 0; i < 20; i++)
        {
            motion.Move(new CaretakerCue(CaretakerAct.Carried) { Speed = 8 }, 1 / 60f);
        }

        Assert.True(motion.Pose.Swing < -10, $"{motion.Pose.Swing}");
        for (var i = 0; i < 400; i++)
        {
            motion.Move(new CaretakerCue(CaretakerAct.Wait), 1 / 60f);
        }

        Assert.Equal(0, motion.Pose.Swing, 1f);
    }

    [Fact]
    public void A_twirl_is_one_whole_turn()
    {
        CaretakerMotion motion = new();
        var most = 0f;
        for (var i = 0; i < 80; i++)
        {
            motion.Move(new CaretakerCue(CaretakerAct.Delight), 1 / 60f);
            most = Math.Max(most, motion.Pose.Spin);
        }

        Assert.InRange(most, 330, 360);
        Assert.InRange(motion.Pose.Spin, -11, -9);
        Assert.True(motion.Pose.Happy);
    }

    /// <summary>Put down, it lands with a small bounce and straightens itself (Renomaly, 2026-12-29).</summary>
    [Fact]
    public void It_lands_with_a_small_bounce_and_straightens_itself()
    {
        CaretakerMotion motion = new();
        for (var i = 0; i < 30; i++)
        {
            motion.Move(new CaretakerCue(CaretakerAct.Carried), 1 / 60f);
        }

        var (most, lands) = (0f, 0);
        for (var i = 0; i < 180; i++)
        {
            var before = motion.Pose.Up;
            motion.Move(new CaretakerCue(CaretakerAct.Settle), 1 / 60f);
            most = Math.Max(most, motion.Pose.Up);
            lands += before > 0.02f && motion.Pose.Up <= 0.02f ? 1 : 0;
        }

        Assert.InRange(most, 0.3f, 0.7f);
        Assert.Equal(0, motion.Pose.Up, 0.01f);
        Assert.True(lands >= 1);
        Assert.InRange(motion.Pose.Tilt, -3, 3);
    }

    private static int Highest(ReadOnlySpan<ushort> triangles)
    {
        var most = 0;
        foreach (var corner in triangles)
        {
            most = Math.Max(most, corner);
        }

        return most;
    }

    private static int Shining(CaretakerFigure figure)
    {
        var count = 0;
        foreach (var corner in figure.Corners)
        {
            count += corner.Colour == 0xFFC6EE93 ? 1 : 0;
        }

        return count;
    }

    internal static CaretakerModel Model() => CaretakerModel.Read(File());

    /// <summary>Reads one of its files as it is in the repository.</summary>
    internal static byte[] File(string name = "caretaker.bin")
    {
        var folder = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(folder, "src", "EstateKeeper")))
        {
            folder = Path.GetDirectoryName(folder) ?? throw new DirectoryNotFoundException("The repository isn't above the tests.");
        }

        return System.IO.File.ReadAllBytes(Path.Combine(folder, "src", "EstateKeeper", "images", "caretaker", name));
    }
}
