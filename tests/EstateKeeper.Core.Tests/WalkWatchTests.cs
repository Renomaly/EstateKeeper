using System.Numerics;
using EstateKeeper.Core.Travel;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>When a walk counts as stuck (Renomaly, 2026-12-28: "running into too many obstacles").</summary>
public class WalkWatchTests
{
    private readonly WalkWatch watch = new();

    [Fact]
    public void Pushing_at_a_fence_shows_within_two_seconds() =>
        Assert.InRange(StuckAfter(_ => Vector3.Zero) ?? long.MaxValue, 1_500, 2_000);

    [Fact]
    public void Sliding_a_little_along_it_does_too() =>
        Assert.InRange(StuckAfter(at => new Vector3(MathF.Sin(at / 300f), 0, 0)) ?? long.MaxValue, 1_500, 3_000);

    [Theory]
    [InlineData(6)]
    [InlineData(2.4f)]
    public void Walking_and_running_are_fine_even_away_from_the_goal(float speed)
    {
        Assert.Null(StuckAfter(at => new Vector3(at / 1000f * speed, 0, 0)));
        Assert.Null(StuckAfter(at => new Vector3(-at / 1000f * speed, 0, 0)));
    }

    [Fact]
    public void Standing_while_a_path_is_looked_for_does_not_count() =>
        Assert.InRange(StuckAfter(_ => Vector3.Zero, at => at < 5_000) ?? long.MaxValue, 6_400, 7_000);

    [Fact]
    public void A_walk_asked_for_again_and_again_is_stuck_all_the_same() =>
        Assert.InRange(StuckAfter(_ => Vector3.Zero, at => at % 500 < 100) ?? long.MaxValue, 1_500, 2_500);

    [Fact]
    public void After_a_loading_screen_it_starts_over()
    {
        watch.Begin(0);
        Assert.False(watch.Stuck(Vector3.Zero, 50, 33, false));
        Assert.False(watch.Stuck(Vector3.Zero, 50, 20_000, false));
        Assert.True(watch.Stuck(Vector3.Zero, 50, 21_000, false) || watch.Stuck(Vector3.Zero, 50, 21_600, false));
    }

    private long? StuckAfter(Func<long, Vector3> walk, Func<long, bool>? searching = null)
    {
        Vector3 goal = new(100, 0, 0);
        watch.Begin(0);
        for (var at = 0L; at < 15_000; at += 33)
        {
            if (watch.Stuck(walk(at), Vector3.Distance(walk(at), goal), at, searching?.Invoke(at) == true))
            {
                return at;
            }
        }

        return null;
    }

    [Fact]
    public void A_walk_that_ends_on_its_way_ran_into_something()
    {
        var watch = new WalkWatch();
        var goal = new Vector3(25, 0, 0);
        watch.Begin(0);
        Assert.False(watch.EndedEarly(new(5, 0, 0), goal, 20, 2.5f));

        watch.Sent(Vector3.Zero, goal);
        Assert.False(watch.EndedEarly(new(0.5f, 0, 0), goal, 20, 2.5f));
        Assert.True(watch.EndedEarly(new(5, 0, 0), goal, 20, 2.5f));
        Assert.False(watch.EndedEarly(new(20, 0, 0), goal, 5, 2.5f));

        Assert.False(watch.EndedEarly(new(5, 0, 0), new(0, 0, 25), 25, 2.5f));

        // A way round that is over without a step is blocked too.
        watch.Sent(new(5, 0, 0), goal, wayRound: true);
        Assert.True(watch.EndedEarly(new(5, 0, 0), goal, 20, 2.5f));

        // Stopped on purpose, such as a pause: the player may have walked somewhere else since.
        watch.Stopped();
        Assert.False(watch.EndedEarly(new(5, 0, 0), goal, 20, 2.5f));
    }
}
