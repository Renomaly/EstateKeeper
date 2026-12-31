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
    public void Beside_a_long_wall_it_keeps_its_body_off_it_without_stopping()
    {
        var world = new MadeUpWorld();
        world.Things.Add(new(0.55f, -20, 0.2f, 12, 3, Name: "wall"));
        var walk = Walk(world, [Goal]);

        Assert.True(walk.Arrived, walk.ToString());
        Assert.Equal(1, walk.Goes);
        Assert.InRange(walk.Closest, 0.42f, 5);
    }

    [Fact]
    public void Between_two_walls_with_little_room_it_squeezes_through()
    {
        // vnavmesh knows these walls and leads close along one of them.
        var world = new MadeUpWorld();
        world.Things.Add(new(20.35f, -20, 20, 0.5f, 3, Name: "right"));
        world.Things.Add(new(-20.5f, -20, 20, 0.5f, 3, Name: "left"));
        var walk = Walk(world, [Goal]);

        Assert.True(walk.Arrived, walk.ToString());
        Assert.Equal(1, walk.Goes);
        Assert.True(walk.Looked < 2_000, $"stood {walk.Looked} ms");
    }

    [Theory]
    [InlineData(6)]
    [InlineData(12)]
    public void A_garden_piece_a_third_of_a_yalm_beside_the_path_is_given_room(float speed)
    {
        // In the game the character caught on two of these with 0.33 yalms beside the path (DalamudQA, 2026-12-31).
        var world = new MadeUpWorld();
        world.Things.Add(new(1.34f, -15, 1, 0.5f, 1.9f, Name: "garden piece"));
        world.Things.Add(new(-1.34f, -25, 1, 0.5f, 1.9f, Name: "garden piece"));
        var walk = Walk(world, [Goal], speed);

        Assert.True(walk.Arrived, walk.ToString());
        Assert.Equal(1, walk.Goes);
        Assert.InRange(walk.Closest, 0.42f, 5);
        Assert.True(walk.Looked < 1_000, $"stood {walk.Looked} ms");
    }

    [Theory]
    [InlineData(6)]
    [InlineData(12)]
    public void Between_things_on_both_sides_it_does_not_squeeze_when_there_is_a_way_round_all_of_them(float speed)
    {
        // Two garden pieces at one side and something at the other between them: there's no place to join the path again until
        // all of it is behind, and the character caught on the first piece when it took the little room (DalamudQA, 2026-12-31).
        var world = new MadeUpWorld();
        world.Things.Add(new(0.93f, -15, 0.6f, 0.4f, 1.9f, Name: "garden piece"));
        world.Things.Add(new(-1, -17.2f, 0.5f, 1.4f, 1.9f, Name: "hedge"));
        world.Things.Add(new(1.05f, -17.2f, 0.5f, 1.4f, 1.9f, Name: "hedge"));
        world.Things.Add(new(0.93f, -19.5f, 0.6f, 0.4f, 1.9f, Name: "garden piece"));
        var walk = Walk(world, [Goal], speed);

        Assert.True(walk.Arrived, walk.ToString());
        Assert.Equal(1, walk.Goes);
        Assert.InRange(walk.Closest, 0.42f, 5);
        Assert.True(walk.Looked < 1_500, $"stood {walk.Looked} ms");
    }

    [Fact]
    public void Something_right_where_the_walk_ends_has_it_stop_beside_that()
    {
        var world = new MadeUpWorld();
        world.Things.Add(new(0, -38.6f, 0.6f, 0.6f, 2.5f, Name: "pot"));
        var walk = Walk(world, [Goal]);

        Assert.True(walk.Arrived, walk.ToString());
        Assert.InRange(walk.Closest, 0.42f, 5);
    }

    [Fact]
    public void A_character_a_little_off_the_ground_does_not_stop_for_it()
    {
        var walk = Walk(new MadeUpWorld(), [Goal], lift: 0.7f);

        Assert.True(walk.Arrived, walk.ToString());
        Assert.Equal(1, walk.Goes);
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

    private static Walked Walk(MadeUpWorld world, IReadOnlyList<Vector3> path, float speed = 6, Action<Vector3>? meanwhile = null, MadeUpWorld? unseen = null, Func<bool>? blind = null, float lift = 0)
    {
        const int Ms = 33;
        var me = world.On(0, 0);
        var goal = world.On(path[^1].X, path[^1].Z);
        var street = new StreetWalk([.. path.Select(p => world.On(p.X, p.Z))], goal, 2);
        var watch = new WalkWatch();
        List<Vector3>? walking = null;
        MadeUpWorld.Thing? bumped = null;
        var goes = 0;
        var closest = float.MaxValue;
        var looked = 0L;
        for (var now = 0L; now < 60_000; now += Ms)
        {
            if (Vector3.Distance(me, goal) <= 2.3f)
            {
                return new(true, me, goes, street.Rounds, street.Why, bumped, closest, looked);
            }

            if (walking is null)
            {
                watch.Begin(now);
                looked += Ms;
            }

            var looks = 0;
            var body = walking is null ? me : me with { Y = me.Y + lift };
            switch (street.Tick(body, now, blind?.Invoke() == true ? null : world, watch.Stuck(me, Vector3.Distance(me, goal), now, false), () => looks++ < 400))
            {
                case StreetWalk.Do.Go:
                    (walking, goes) = ([.. street.Way], goes + 1);
                    break;
                case StreetWalk.Do.Stop:
                    walking = null;
                    break;
                case StreetWalk.Do.GiveUp:
                    return new(false, me, goes, street.Rounds, street.Why, bumped, closest, looked);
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

            closest = world.Things.Count == 0 ? closest : Math.Min(closest, world.Things.Min(t => t.Gap(me.X, me.Z)));
            meanwhile?.Invoke(me);
        }

        return new(false, me, goes, street.Rounds, "time: " + street.Why, bumped, closest, looked);
    }

    private sealed record Walked(bool Arrived, Vector3 End, int Goes, int Rounds, string Why, MadeUpWorld.Thing? Bumped, float Closest, long Looked);
}
