using System.Numerics;
using EstateKeeper.Core.Travel;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>What the look-only check says about yards whose answer is known.</summary>
public class YardCheckTests
{
    private static readonly Vector3 Gate = new(0, 0, 1.5f);
    private static readonly Vector2 Middle = new(0, -12);

    [Fact]
    public void An_open_yard_has_ways_from_everywhere_and_second_ones_too()
    {
        var report = Check(Fenced(gate: 6));

        Assert.True(report.Known);
        Assert.Equal(1, report.Seen);
        Assert.True(report.Exits.Count == 12);
        Assert.All(report.Exits, e => Assert.Equal(YardCheck.Outcome.Way, e.Outcome));
        Assert.DoesNotContain(report.Exits, e => e.Narrow);
        Assert.Contains(report.Exits, e => e.Other == true);
        Assert.Contains(report.Exits, e => e.Straight == string.Empty);
    }

    [Fact]
    public void A_narrow_gate_is_named_as_one()
    {
        var report = Check(Fenced(gate: 0.65f));

        // The first row of places is in the gate itself.
        var inside = report.Exits.Where(e => e.From.Z < -2).ToList();
        Assert.NotEmpty(inside);
        Assert.All(inside, e => Assert.True(e is { Outcome: YardCheck.Outcome.Way, Narrow: true }));
    }

    [Fact]
    public void A_shut_yard_has_no_way_and_says_what_is_in_the_way()
    {
        var world = Fenced(gate: 3);
        world.Things.Add(new(0, -1, 14, 0.3f, 3, Name: "hedge"));
        var report = Check(world, (_, _, radius) => $"a hedge met by {radius}");

        Assert.True(report.Known);
        var inside = report.Exits.Where(e => e.From.Z < -2).ToList();
        Assert.NotEmpty(inside);
        Assert.All(inside, e => Assert.Equal(YardCheck.Outcome.NoWay, e.Outcome));
        Assert.Contains(report.Exits, e => e.Straight == "a hedge met by 0.42");
    }

    [Fact]
    public void The_top_of_a_shed_is_not_a_place_in_the_yard()
    {
        var world = Fenced(gate: 3);
        world.Things.Add(new(0, -12, 4, 4, 3, Name: "shed"));
        var report = Check(world);

        Assert.True(report.OnTop > 0);
        Assert.All(report.Exits, e => Assert.InRange(e.From.Y, -0.1f, 0.6f));
    }

    [Fact]
    public void A_yard_that_is_not_loaded_is_unknown_and_not_open()
    {
        var report = Check(new Unloaded(Fenced(gate: 3), beyond: -8));

        Assert.False(report.Known);
        Assert.InRange(report.Seen, 0.1f, 0.69f);
        Assert.Empty(report.Exits);
    }

    [Fact]
    public void With_something_on_the_gates_spot_the_yard_is_unknown()
    {
        var world = Fenced(gate: 3);
        world.Things.Add(new(0, 1.5f, 1.5f, 1.5f, 5));
        var report = Check(world);

        Assert.False(report.GateSeen);
        Assert.False(report.Known);
    }

    [Fact]
    public void A_path_onto_ground_that_is_not_loaded_is_unknown_and_not_clear()
    {
        var world = new Unloaded(new MadeUpWorld(), beyond: -8);
        var strides = LookAhead.Strides(Vector3.Zero, [new(0, 0, -20)]);
        var (sight, at) = LookAhead.Look(world, strides, 100);

        Assert.Equal(LookAhead.Sight.Unknown, sight);
        Assert.InRange(strides[at].Z, -9, -8);
        Assert.Equal(LookAhead.Sight.Clear, LookAhead.Look(world, strides, 5).Seen);
    }

    [Fact]
    public void A_wall_along_the_path_is_told_from_one_across_it()
    {
        // A long wall 0.3 yalms beside the path, then a fence right across it.
        var world = new MadeUpWorld();
        world.Things.Add(new(0.4f, -5, 0.1f, 2, 3, Name: "wall"));
        world.Things.Add(new(0, -15, 3, 0.1f, 3, Name: "fence"));
        var strides = LookAhead.Strides(Vector3.Zero, [new(0, 0, -20)]);
        var along = LookAhead.Whole(world, strides);

        Assert.Empty(along.Lost);
        Assert.Equal(2, along.Met.Count);
        Assert.False(along.Met[0].Through);
        Assert.Equal(0.25f, along.Met[0].Free);
        Assert.InRange(strides[along.Met[0].From].Z, -4, -2.4f);
        Assert.True(along.Met[1].Through);
        Assert.InRange(strides[along.Met[1].Worst].Z, -15.6f, -14.4f);
    }

    [Fact]
    public void Lost_ground_is_counted_and_the_rest_is_still_looked_at()
    {
        var world = new Unloaded(new MadeUpWorld(), beyond: -8);
        var strides = LookAhead.Strides(Vector3.Zero, [new(0, 0, -10), new(0, 0, 0)]);
        var along = LookAhead.Whole(world, strides);

        Assert.Empty(along.Met);
        Assert.InRange(along.Lost.Count, 7, 9);
    }

    [Fact]
    public void Without_a_way_it_says_how_near_it_got()
    {
        var world = Fenced(gate: 3);
        world.Things.Add(new(0, -1, 14, 0.3f, 3, Name: "hedge"));
        var report = Check(world, (_, _, _) => "a hedge");

        var shut = report.Exits.Where(e => e.Outcome == YardCheck.Outcome.NoWay).ToList();
        Assert.NotEmpty(shut);
        Assert.All(shut, e => Assert.InRange(e.Nearest.Z, -2.6f, -1.8f));
        Assert.All(shut, e => Assert.Equal("a hedge", e.Beyond));
    }

    [Fact]
    public void It_only_takes_the_time_it_gets()
    {
        var world = Fenced(gate: 3);
        var check = new YardCheck(world, Gate, Middle);
        Assert.False(check.Tick(() => false));
        Assert.Equal(0, world.Looks);

        var frames = 0;
        var most = 0;
        while (Result(check) is null)
        {
            var (looks, left) = (world.Looks, 3);
            check.Tick(() => left-- > 0);
            most = Math.Max(most, world.Looks - looks);
            Assert.True(++frames < 100_000);
        }

        Assert.True(frames > 100);
        Assert.InRange(most, 1, 900);
    }

    [Fact]
    public void In_made_up_yards_the_places_it_tries_are_free_and_their_ways_touch_nothing()
    {
        for (var seed = 0; seed < 25; seed++)
        {
            var world = WaySearchTests.Yard(new Random(seed), 28, 32, 7);
            var report = Check(world, gate: world.On(0, 1.5f), middle: new(0, -16));
            Assert.All(report.Exits, e => Assert.True(world.Things.Find(t => t.Bottom(world) + t.Tall > e.From.Y + 0.1f && t.Gap(e.From.X, e.From.Z) < 0) is null, $"yard {seed}: {e.From} is inside {string.Join(' ', world.Things.Where(t => t.Gap(e.From.X, e.From.Z) < 0))}"));
            foreach (var exit in report.Exits.Where(e => e.Outcome == YardCheck.Outcome.Way).Take(5))
            {
                var search = new WaySearch(world, exit.From, world.On(0, 1.5f));
                Assert.True(search.Tick(() => true));
                var (end, bumped) = world.Walk(exit.From, search.Way!);
                Assert.True(bumped is null, $"yard {seed}: from {exit.From} walked into {bumped} at {end}, by {string.Join(' ', search.Way!)}; there: {string.Join(' ', world.Things.Where(t => t.Gap(end.X, end.Z) < 1))}");
            }
        }
    }

    private static YardCheck.Report? Result(YardCheck check) => check.Result;

    private static YardCheck.Report Check(ISolids world, Func<Vector3, Vector3, float, string?>? what = null, Vector3? gate = null, Vector2? middle = null)
    {
        var check = new YardCheck(world, gate ?? Gate, middle ?? Middle, what);
        Assert.True(check.Tick(() => true));
        return check.Result!;
    }

    // 28 yalms wide and 26 deep, with a gap of twice the given size in the front fence.
    private static MadeUpWorld Fenced(float gate)
    {
        var world = new MadeUpWorld();
        world.Things.Add(new(-(14 + gate) / 2, 0, (14 - gate) / 2, 0.15f, 3, Name: "fence"));
        world.Things.Add(new((14 + gate) / 2, 0, (14 - gate) / 2, 0.15f, 3, Name: "fence"));
        world.Things.Add(new(0, -26, 14, 0.15f, 3, Name: "fence"));
        world.Things.Add(new(-14, -13, 0.15f, 13, 3, Name: "fence"));
        world.Things.Add(new(14, -13, 0.15f, 13, 3, Name: "fence"));
        return world;
    }

    // Beyond a line nothing has loaded: no ground and nothing solid.
    private sealed class Unloaded(MadeUpWorld world, float beyond) : ISolids
    {
        public Vector3? Ground(Vector3 above, float down) => above.Z < beyond ? null : world.Ground(above, down);

        public bool Touches(Vector3 from, Vector3 to, float radius) => from.Z >= beyond && world.Touches(from, to, radius);
    }
}
