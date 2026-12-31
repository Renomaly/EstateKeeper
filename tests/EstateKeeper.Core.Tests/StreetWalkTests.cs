using System.Numerics;
using EstateKeeper.Core.Travel;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Walks along a street that look ahead on vnavmesh's path.</summary>
public class StreetWalkTests
{
    private static readonly Vector3 Goal = new(0, 0, -40);

    [Fact]
    public void An_open_street_is_walked_in_one_go()
    {
        var walk = Walk(new MadeUpWorld(), [new(4, 0, -10), new(4, 0, -30), Goal]);

        Assert.True(walk.Arrived, walk.ToString());
        Assert.Equal(1, walk.Goes);
        Assert.Equal(0, walk.Rounds);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(12)]
    public void What_a_player_placed_on_the_path_is_passed_without_touching_it(float speed)
    {
        var world = new MadeUpWorld();
        world.Things.Add(new(0.2f, -15, 2, 0.2f, 1.75f, Name: "fence"));
        world.Things.Add(new(-0.3f, -28, 0, 0.4f, 2.2f, Name: "post"));
        var walk = Walk(world, [Goal], speed);

        Assert.True(walk.Arrived, walk.ToString());
        Assert.Equal(1, walk.Goes);
        Assert.Equal(2, walk.Rounds);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(12)]
    public void Something_put_there_while_it_walks_stops_it_and_then_it_goes_round(float speed)
    {
        var world = new MadeUpWorld();
        var walk = Walk(world, [Goal], speed, me =>
        {
            if (me.Z < -10 && world.Things.Count == 0)
            {
                world.Things.Add(new(0, me.Z - 8, 1.5f, 0.2f, 2, Name: "stall"));
            }
        });

        Assert.True(walk.Arrived, walk.ToString());
        Assert.Equal(2, walk.Goes);
        Assert.Equal(1, walk.Rounds);
    }

    [Fact]
    public void Without_a_way_round_it_does_not_take_a_step()
    {
        var world = new MadeUpWorld();
        world.Things.Add(new(0, -20, 80, 0.3f, 3, Name: "wall"));
        var walk = Walk(world, [Goal]);

        Assert.False(walk.Arrived);
        Assert.Equal(0, walk.Goes);
        Assert.Contains("no way round", walk.Why, StringComparison.Ordinal);
    }

    [Fact]
    public void A_goal_that_is_solid_itself_is_walked_up_to()
    {
        var world = new MadeUpWorld();
        world.Things.Add(new(0, -40, 0, 1.2f, 4, Name: "shard"));
        var walk = Walk(world, [Goal]);

        Assert.True(walk.Arrived, walk.ToString());
        Assert.Equal(0, walk.Rounds);
    }

    [Fact]
    public void A_wall_the_path_runs_along_does_not_stop_it()
    {
        var world = new MadeUpWorld();
        world.Things.Add(new(0.55f, -20, 0.2f, 12, 3, Name: "wall"));
        var walk = Walk(world, [Goal]);

        Assert.True(walk.Arrived, walk.ToString());
        Assert.Equal(1, walk.Goes);
        Assert.Equal(0, walk.Rounds);
    }

    [Fact]
    public void Something_it_cannot_see_is_remembered_and_passed()
    {
        var (world, unseen) = (new MadeUpWorld(), new MadeUpWorld());
        unseen.Things.Add(new(0, -20, 0.5f, 0.3f, 2, Name: "unseen"));
        var walk = Walk(world, [Goal], unseen: unseen);

        Assert.True(walk.Arrived, walk.ToString());
        Assert.InRange(walk.Goes, 2, 4);
    }

    [Fact]
    public void Something_wide_that_it_cannot_see_is_given_up_after_a_few_tries()
    {
        var (world, unseen) = (new MadeUpWorld(), new MadeUpWorld());
        unseen.Things.Add(new(0, -20, 80, 0.3f, 2, Name: "unseen"));
        var walk = Walk(world, [Goal], unseen: unseen);

        Assert.False(walk.Arrived);
        Assert.InRange(walk.Goes, 1, 4);
    }

    [Fact]
    public void When_it_cannot_see_it_stops_and_gives_up()
    {
        var blind = false;
        var walk = Walk(new MadeUpWorld(), [Goal], meanwhile: me => blind |= me.Z < -10, blind: () => blind);

        Assert.False(walk.Arrived);
        Assert.Equal(1, walk.Goes);
        Assert.InRange(walk.End.Z, -17, -10);
        Assert.Contains("can't see", walk.Why, StringComparison.Ordinal);
    }

    [Fact]
    public void A_moment_without_sight_does_not_stop_it()
    {
        var frame = 0;
        var walk = Walk(new MadeUpWorld(), [Goal], blind: () => ++frame % 40 < 8);

        Assert.True(walk.Arrived, walk.ToString());
        Assert.Equal(1, walk.Goes);
    }

    [Fact]
    public void Down_streets_full_of_things_it_never_walks_into_one()
    {
        var arrived = 0;
        List<string> others = [];
        for (var seed = 0; seed < 150; seed++)
        {
            var random = new Random(seed);
            var world = new MadeUpWorld(random.NextSingle() * 0.3f);
            for (var i = 0; i < 9; i++)
            {
                var (x, z) = ((random.NextSingle() * 10) - 5, -5 - (random.NextSingle() * 30));
                world.Things.Add(new(x, z, random.NextSingle() * 2, 0.2f + random.NextSingle(), 0.8f + (random.NextSingle() * 2), random.NextSingle() * 3, Name: $"thing {i}"));
            }

            var walk = Walk(world, [Goal], random.Next(2) == 0 ? 6 : 11);
            Assert.True(walk.Bumped is null, $"street {seed}: {walk}");
            arrived += walk.Arrived ? 1 : 0;
            if (!walk.Arrived)
            {
                others.Add($"street {seed}: {walk}");
            }
        }

        Assert.True(arrived >= 145, $"only {arrived}: {string.Join(Environment.NewLine, others)}");
    }

    private static Walked Walk(MadeUpWorld world, IReadOnlyList<Vector3> path, float speed = 6, Action<Vector3>? meanwhile = null, MadeUpWorld? unseen = null, Func<bool>? blind = null)
    {
        const int Ms = 33;
        var me = world.On(0, 0);
        var goal = world.On(path[^1].X, path[^1].Z);
        var street = new StreetWalk([.. path.Select(p => world.On(p.X, p.Z))], goal, 2);
        var watch = new WalkWatch();
        List<Vector3>? walking = null;
        MadeUpWorld.Thing? bumped = null;
        var goes = 0;
        for (var now = 0L; now < 60_000; now += Ms)
        {
            if (Vector3.Distance(me, goal) <= 2.3f)
            {
                return new(true, me, goes, street.Rounds, street.Why, bumped);
            }

            if (walking is null)
            {
                watch.Begin(now);
            }

            var looks = 0;
            switch (street.Tick(me, now, blind?.Invoke() == true ? null : world, watch.Stuck(me, Vector3.Distance(me, goal), now, false), () => looks++ < 400))
            {
                case StreetWalk.Do.Go:
                    (walking, goes) = ([.. street.Way], goes + 1);
                    break;
                case StreetWalk.Do.Stop:
                    walking = null;
                    break;
                case StreetWalk.Do.GiveUp:
                    return new(false, me, goes, street.Rounds, street.Why, bumped);
            }

            for (var left = speed * Ms / 1000; walking is { Count: > 0 } && left > 0; left -= 0.2f)
            {
                var way = new Vector2(walking[0].X - me.X, walking[0].Z - me.Z);
                if (way.Length() <= 0.25f)
                {
                    walking.RemoveAt(0);
                    continue;
                }

                var next = world.Stride(me, Vector2.Normalize(way) * Math.Min(left, way.Length()));
                if (unseen?.Bump(next) is null)
                {
                    me = next;
                }

                // Brushing past a corner is fine, as beside the walls vnavmesh leads along: the character slides on.
                bumped ??= world.Bump(me, 0.2f);
            }

            meanwhile?.Invoke(me);
        }

        return new(false, me, goes, street.Rounds, "time: " + street.Why, bumped);
    }

    private sealed record Walked(bool Arrived, Vector3 End, int Goes, int Rounds, string Why, MadeUpWorld.Thing? Bumped);
}
