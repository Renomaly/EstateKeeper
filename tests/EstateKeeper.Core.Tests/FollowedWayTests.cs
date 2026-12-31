using System.Numerics;
using EstateKeeper.Core.Travel;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>A way out that is looked at again while the character walks it.</summary>
public class FollowedWayTests
{
    [Fact]
    public void In_yards_where_nothing_changes_it_hardly_ever_stops()
    {
        // A step right at the highest it takes can look too high from a little beside the way. Then it looks for a way once more.
        var walked = 0;
        List<string> stops = [];
        for (var seed = 0; seed < 600; seed++)
        {
            var world = WaySearchTests.Yard(new Random(seed), 28, 32, 7);
            var me = world.On(((seed * 7) % 24) - 12, -29);
            var gate = world.On(0, 1.5f);
            var search = new WaySearch(world, me, gate);
            if (world.Things.Exists(t => t.Gap(me.X, me.Z) < 0.5f) || search.Tick(() => true) != true)
            {
                continue;
            }

            var (end, seen) = Walk(world, me, search.Way!, _ => { });
            if (seen != LookAhead.Sight.Clear)
            {
                stops.Add($"yard {seed}: {seen} at {end}, by {string.Join(' ', search.Way!)}");
            }

            walked++;
        }

        Assert.True(walked > 300, $"only {walked}");
        Assert.True(stops.Count <= walked / 100, string.Join(Environment.NewLine, stops));
    }

    [Fact]
    public void Something_put_down_on_the_way_stops_it_before_it_gets_there()
    {
        var world = new MadeUpWorld();
        Vector3[] way = [new(0, 0, -10), new(0, 0, -20)];
        var (end, seen) = Walk(world, Vector3.Zero, way, me =>
        {
            if (me.Z < -5 && world.Things.Count == 0)
            {
                world.Things.Add(new(0, -15, 3, 0.2f, 3, Name: "stall"));
            }
        });

        Assert.Equal(LookAhead.Sight.Blocked, seen);
        Assert.InRange(end.Z, -13.9f, -11);
    }

    [Fact]
    public void Ground_that_can_no_longer_be_seen_stops_it()
    {
        var world = new Lost();
        var (end, seen) = Walk(world, Vector3.Zero, [new(0, 0, -20)], me => world.Gone |= me.Z < -5);

        Assert.Equal(LookAhead.Sight.Unknown, seen);
        Assert.InRange(end.Z, -10, -5);
    }

    // At 6 yalms a second, 30 frames a second, with a look every 200 ms.
    private static (Vector3 End, LookAhead.Sight Seen) Walk(ISolids solids, Vector3 me, IReadOnlyList<Vector3> way, Action<Vector3> meanwhile)
    {
        var following = new FollowedWay(solids, me, way);
        var ground = new MadeUpWorld();
        var frame = 0;
        foreach (var corner in way)
        {
            while (new Vector2(corner.X - me.X, corner.Z - me.Z) is var left && left.Length() > 0.25f)
            {
                me = (solids as MadeUpWorld ?? ground).Stride(me, left);
                meanwhile(me);
                if (++frame % 6 == 0 && following.Look(me) is var seen && seen != LookAhead.Sight.Clear)
                {
                    return (me, seen);
                }
            }
        }

        return (me, LookAhead.Sight.Clear);
    }

    // Level ground that is gone from one moment to the next.
    private sealed class Lost : ISolids
    {
        public bool Gone { get; set; }

        public Vector3? Ground(Vector3 above, float down) => Gone ? null : above with { Y = 0 };

        public bool Touches(Vector3 from, Vector3 to, float radius) => false;
    }
}
