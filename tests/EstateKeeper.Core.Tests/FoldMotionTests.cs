using System.Numerics;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Core.Tests;

public sealed class FoldMotionTests
{
    private static readonly (Vector2 At, Vector2 Size) Window = (new Vector2(100, 50), new Vector2(1000, 640));
    private static readonly (Vector2 At, Vector2 Size) Bar = (new Vector2(840, 58), new Vector2(256, 44));

    [Fact]
    public void A_window_draws_in_to_its_bar_without_a_jump()
    {
        var motion = new FoldMotion();
        motion.Go(true);
        var (last, wasSmall, frames) = (Window, false, 0);
        while (motion.Moving)
        {
            motion.Step(1 / 60f);
            var now = motion.Between(Window, Bar);
            Assert.True(now.Size.X <= last.Size.X && now.Size.Y <= last.Size.Y);
            Assert.True(last.Size.X - now.Size.X < 0.25f * Window.Size.X, $"{last.Size.X} to {now.Size.X}");
            Assert.True(motion.Small || !wasSmall);
            (last, wasSmall, frames) = (now, motion.Small, frames + 1);
        }

        Assert.Equal(Bar, last);
        Assert.True(motion.Small);
        Assert.InRange(frames, 12, 20);
    }

    [Fact]
    public void What_is_on_it_is_out_of_sight_when_the_window_becomes_the_bar()
    {
        var motion = new FoldMotion();
        Assert.Equal(1, motion.Shown);
        motion.Go(true);
        var least = 1f;
        while (motion.Moving)
        {
            var before = (motion.Small, motion.Shown);
            motion.Step(1 / 240f);
            least = Math.Min(least, motion.Shown);
            if (before.Small != motion.Small)
            {
                Assert.InRange(motion.Shown, 0, 0.15f);
            }
        }

        Assert.InRange(least, 0, 0.1f);
        Assert.Equal(1, motion.Shown);
    }

    [Fact]
    public void One_that_turns_round_goes_back_from_where_it_is()
    {
        var motion = new FoldMotion();
        motion.Go(true);
        motion.Step(0.03f);
        motion.Step(0.03f);
        var there = motion.Share;
        motion.Go(false);
        Assert.Equal(there, motion.Share);
        Assert.True(motion.Moving);
        motion.Step(0.03f);
        Assert.InRange(motion.Share, 0, there);
        motion.Step(0.03f);
        motion.Step(0.03f);
        Assert.False(motion.Moving);
        Assert.Equal(Window, motion.Between(Window, Bar));
    }

    [Fact]
    public void A_slow_frame_does_not_skip_the_way()
    {
        var motion = new FoldMotion();
        motion.Go(true);
        motion.Step(5);
        Assert.True(motion.Moving);
        Assert.False(motion.Small);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void It_can_be_there_at_once(bool bar)
    {
        var motion = new FoldMotion();
        motion.Go(!bar);
        motion.Step(0.03f);
        motion.Jump(bar);
        Assert.False(motion.Moving);
        Assert.Equal(bar, motion.Small);
        Assert.Equal(1, motion.Shown);
    }
}
