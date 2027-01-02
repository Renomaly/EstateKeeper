using System.Numerics;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Core.Tests;

/// <summary>Walks to a garden patch. Someone may be watching, so the character never pushes at things (Renomaly, 2026-12-28).</summary>
public class YardWalkTests
{
    private static readonly Vector3 Patch = new(20, 0, 0);

    [Fact]
    public void It_goes_straight_to_where_the_beds_are_in_reach()
    {
        var (end, last, seconds, _) = Walk(new(), new(Patch, 4.2f, [1.6f, 3]));
        Assert.Equal(YardWalk.Do.Arrived, last);
        Assert.InRange(Vector3.Distance(end, Patch), 0, 2.1f);
        Assert.InRange(seconds, 2, 4);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(9)]
    public void It_goes_round_what_stands_in_the_way(float half)
    {
        var world = new MadeUpWorld();
        world.Things.Add(new(9, 0, 1, half, 3, Name: "stable"));
        var (end, last, _, stops) = Walk(world, new(Patch, 4.2f, [1.6f, 3]));
        Assert.Equal((YardWalk.Do.Arrived, 0), (last, stops));
        Assert.InRange(Vector3.Distance(end, Patch), 0, 2.1f);
    }

    [Fact]
    public void It_gets_as_close_as_anyone_can()
    {
        // Something built round the patch keeps everyone 2.5 yalms from its middle.
        var world = new MadeUpWorld();
        world.Things.Add(new(20, 0, 2, 2, 3, Name: "trellis"));
        var (end, last, _, _) = Walk(world, new(Patch, 4.2f, [1.6f, 3]));
        Assert.Equal(YardWalk.Do.Arrived, last);
        Assert.InRange(Vector3.Distance(end, Patch), 2.4f, 3.5f);
    }

    [Fact]
    public void Without_a_way_it_takes_no_step()
    {
        var world = new MadeUpWorld();
        world.Things.Add(new(14, 0, 0.3f, 7, 3, Name: "fence"));
        world.Things.Add(new(26, 0, 0.3f, 7, 3, Name: "fence"));
        world.Things.Add(new(20, 7, 6.5f, 0.3f, 3, Name: "fence"));
        world.Things.Add(new(20, -7, 6.5f, 0.3f, 3, Name: "fence"));
        var (end, last, _, _) = Walk(world, new(Patch, 4.2f, [1.6f, 3]));
        Assert.Equal((Vector3.Zero, YardWalk.Do.GiveUp), (end, last));
    }

    [Fact]
    public void It_stops_before_something_new_and_goes_round_it()
    {
        var world = new MadeUpWorld();
        var (_, last, _, stops) = Walk(world, new(Patch, 4.2f, [1.6f, 3]), me =>
        {
            if (me.X > 4 && world.Things.Count == 0)
            {
                world.Things.Add(new(12, 0, 0.5f, 2, 3, Name: "stall"));
            }
        });
        Assert.Equal((YardWalk.Do.Arrived, 1), (last, stops));
    }

    [Fact]
    public void It_gives_up_at_once_when_it_got_stuck_and_when_it_cant_see()
    {
        var walk = new YardWalk(Patch, 4.2f, [1.6f, 3]);
        var world = new MadeUpWorld();
        while (walk.Tick(Vector3.Zero, 0, world, false, () => true) == YardWalk.Do.Wait)
        {
        }

        Assert.True(walk.Walking);
        Assert.Equal(YardWalk.Do.GiveUp, walk.Tick(Vector3.UnitX, 50, world, true, () => true));

        var blind = new YardWalk(Patch, 4.2f, []);
        Assert.Equal(YardWalk.Do.Wait, blind.Tick(Vector3.Zero, 0, null, false, () => true));
        Assert.Equal(YardWalk.Do.Wait, blind.Tick(Vector3.Zero, 2_900, null, false, () => true));
        Assert.Equal(YardWalk.Do.GiveUp, blind.Tick(Vector3.Zero, 3_000, null, false, () => true));
    }

    // In made-up yards full of things, which are the ones the ways out of yards are tried in.
    [Fact]
    public void It_touches_nothing_in_any_yard()
    {
        var (arrived, stayed) = (0, 0);
        for (var seed = 0; seed < 300; seed++)
        {
            var world = WaySearchTests.Yard(new Random(seed), 28, 32, 7);
            var me = world.On(((seed * 7) % 24) - 12, -29);
            var goal = world.On(((seed * 5) % 20) - 10, -6);
            if (world.Things.Exists(t => t.Gap(me.X, me.Z) < 0.5f))
            {
                continue;
            }

            var (_, last, _, _) = Walk(world, new(goal, 4.2f, [1.6f, 3]), from: me);
            (arrived, stayed) = last == YardWalk.Do.Arrived ? (arrived + 1, stayed) : (arrived, stayed + 1);
        }

        Assert.True(arrived > 200 && arrived > stayed * 8, $"{arrived} arrived, {stayed} stayed");
    }

    // 30 frames a second. It fails when the character touches anything.
    private static (Vector3 End, YardWalk.Do Last, double Seconds, int Stops) Walk(MadeUpWorld world, YardWalk walk, Action<Vector3>? meanwhile = null, Vector3? from = null)
    {
        var me = from ?? Vector3.Zero;
        var start = me;
        var (way, corner, stops, now) = ((IReadOnlyList<Vector3>)[], 0, 0, 0L);
        for (; now < 60_000; now += 33)
        {
            var left = 400;
            var what = walk.Tick(me, now, world, false, () => left-- > 0);
            switch (what)
            {
                case YardWalk.Do.Arrived or YardWalk.Do.GiveUp:
                    return (me, what, now / 1000.0, stops);
                case YardWalk.Do.SetOff:
                    (way, corner) = (walk.Way, 0);
                    break;
                case YardWalk.Do.Stop:
                    (way, stops) = ([], stops + 1);
                    break;
            }

            while (corner < way.Count && new Vector2(way[corner].X - me.X, way[corner].Z - me.Z).Length() <= 0.25f)
            {
                corner++;
            }

            if (corner < way.Count)
            {
                me = world.Stride(me, new(way[corner].X - me.X, way[corner].Z - me.Z));
                Assert.Null(world.Bump(me, Vector3.Distance(me, start) < 1.5f ? 0.38f : 0.45f));
                meanwhile?.Invoke(me);
            }
        }

        return (me, YardWalk.Do.Wait, now / 1000.0, stops);
    }
}
