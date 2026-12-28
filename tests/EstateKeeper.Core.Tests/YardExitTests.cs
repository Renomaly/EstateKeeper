using System.Numerics;
using EstateKeeper.Core.Travel;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>
/// A character in a fenced yard that walks in straight lines, as vnavmesh does when it's told where to go. The posts of the
/// fence hold it when it slides along (DalamudQA, 2026-12-23: stuck beside the gate of Ward 27, Plot 14).
/// </summary>
public class YardExitTests
{
    // The gate is at the front of the yard, three yalms wide. The yard goes back 24 yalms, with the house in the middle.
    private static readonly Vector3 Gate = Vector3.Zero;
    private static readonly Vector2 Middle = new(0, -12);

    [Theory]
    [InlineData(0, -5)]
    [InlineData(1, -9)]
    [InlineData(-6, -14)]
    public void From_most_of_the_yard_it_goes_straight_out(float x, float z) =>
        Assert.Equal((true, 1), Walk(new(Gate, Middle), new(x, 0, z), Yard()));

    [Theory]
    [InlineData(8, -0.6f)]
    [InlineData(-8, -0.6f)]
    [InlineData(5, -1.2f)]
    [InlineData(-3, -0.6f)]
    public void Beside_the_gate_it_goes_in_front_of_it_first(float x, float z)
    {
        Assert.Equal((true, 3), Walk(new(Gate, Middle), new(x, 0, z), Yard()));

        // Without the middle of the plot it can try the road side of the fence first, and then it's given up.
        Assert.InRange(Walk(new(Gate, null), new(x, 0, z), Yard()).Lines, 3, 4);
    }

    [Theory]
    [InlineData(0, -22)]
    [InlineData(3, -20)]
    [InlineData(-4, -22.5f)]
    [InlineData(10, -23)]
    public void From_the_back_garden_it_goes_round_the_house(float x, float z)
    {
        // DalamudQA on PR 150, 2026-12-28: it pushed at the back of the house and never left the yard.
        Assert.True(Walk(new(Gate, Middle), new(x, 0, z), Yard()).AtGate);
    }

    [Theory]
    [InlineData(5, 12)]
    [InlineData(-12, -5)]
    public void With_one_side_of_the_house_shut_it_goes_round_the_other(float left, float right)
    {
        var x = left > 0 ? 2 : -2;
        Assert.True(Walk(new(Gate, Middle), new(x, 0, -22), [.. Yard(), new(left, -15, right, -14.6f)]).AtGate);
    }

    [Fact]
    public void With_a_middle_that_is_wrong_it_still_ends_soon()
    {
        foreach (var wrong in new Vector2[] { new(0, 12), new(2, 1), new(300, 40), new(-20, 0) })
        {
            Assert.InRange(Walk(new(Gate, wrong), new(8, 0, -0.6f), Yard()).Lines, 3, 5);
        }
    }

    [Fact]
    public void With_a_hedge_right_across_the_yard_it_ends_after_a_while()
    {
        var exit = new YardExit(Gate, Middle);
        var (atGate, lines) = Walk(exit, new(8, 0, -4), [.. Yard(), new(-12, -2.6f, 12, -2.2f)]);
        Assert.False(atGate);
        Assert.InRange(lines, 3, 7);
        Assert.True(exit.Over);
        Assert.Null(exit.Move(Gate, 60_000));
        Assert.False(exit.AtGate);
    }

    [Theory]
    [InlineData(0, -22)]
    [InlineData(3, -20)]
    [InlineData(-4, -22.5f)]
    public void Right_behind_the_house_it_does_not_try_straight_on_first(float x, float z) =>
        Assert.NotEqual(Gate, new YardExit(Gate, Middle).Move(new(x, 0, z), 0));

    [Fact]
    public void Where_nothing_gives_it_stops_within_four_seconds()
    {
        // Everyone on the street sees it (Renomaly, 2026-12-28): it used to try for some 20 seconds.
        var exit = new YardExit(Gate, Middle);
        var now = 0L;
        for (; !exit.Over; now += 33)
        {
            exit.Move(new(2, 0, -21), now);
        }

        Assert.False(exit.AtGate);
        Assert.InRange(now, 1_000, 4_000);
    }

    [Fact]
    public void Looking_for_a_path_does_not_count_as_stuck()
    {
        var exit = new YardExit(Gate, Middle);
        Vector3 me = new(2, 0, -5);
        exit.Move(me, 0);
        for (var now = 33L; now < 10_000; now += 33)
        {
            exit.Wait(now);
        }

        Assert.Null(exit.Move(me, 10_000));
    }

    [Fact]
    public void At_the_gate_there_is_nothing_to_do()
    {
        var exit = new YardExit(Gate, Middle);
        Assert.Null(exit.Move(new(0.5f, 2, -1), 0));
        Assert.True(exit is { Over: true, AtGate: true });
    }

    // DalamudQA's yards on PR 180, 2026-12-28: with the ground inside the gate closed off it walked into the same thing twice.
    [Theory]
    [InlineData(0, -8)]
    [InlineData(1, -9)]
    [InlineData(-6, -14)]
    [InlineData(7, -5)]
    [InlineData(0, -22)]
    [InlineData(10, -23)]
    public void With_the_gate_shut_it_never_walks_into_the_same_thing_twice(float x, float z)
    {
        List<(Vector3 At, Vector3 To)> bumps = [];
        var exit = new YardExit(Gate, Middle);
        Assert.False(Walk(exit, new(x, 0, z), [.. Yard(), new(-12, -2.6f, 12, -2.2f)], bumps).AtGate);
        Assert.True(exit.Over);
        Assert.InRange(bumps.Count, 1, 3);
        foreach (var (a, i) in bumps.Select((b, i) => (b, i)))
        {
            Assert.DoesNotContain(bumps.Skip(i + 1), b => Vector3.Distance(a.At, b.At) < 1
                && Vector3.Dot(Vector3.Normalize(a.To - a.At), Vector3.Normalize(b.To - b.At)) > 0.9f);
        }
    }

    private static List<Box> Yard()
    {
        // The fence with its posts, which reach a little into the yard, then the house.
        List<Box> yard = [new(-12, -0.3f, -1.5f, 0), new(1.5f, -0.3f, 12, 0), new(-12.3f, -24, -12, 0), new(12, -24, 12.3f, 0), new(-12, -24.3f, 12, -24)];
        for (var x = 1.5f; x < 12; x += 2.5f)
        {
            yard.Add(new(x, -0.9f, x + 0.3f, 0));
            yard.Add(new(-x - 0.3f, -0.9f, -x, 0));
        }

        yard.Add(new(-5, -19, 5, -10));
        return yard;
    }

    // Whether it got to the gate, and in how many straight lines.
    private static (bool AtGate, int Lines) Walk(YardExit exit, Vector3 me, List<Box> real, List<(Vector3 At, Vector3 To)>? bumps = null)
    {
        Vector3? aim = null;
        var still = 0;
        var lines = 0;
        for (var now = 0L; !exit.Over && now < 60_000; now += 33)
        {
            if (exit.Move(me, now) is { } next)
            {
                (aim, lines) = (next, lines + 1);
            }

            if (aim is { } to && Vector3.Distance(me, to) > 0.25f)
            {
                var step = Vector3.Normalize((to - me) with { Y = 0 }) * 0.2f;
                var made = new[] { step, step with { X = 0 }, step with { Z = 0 } }.FirstOrDefault(s => !real.Exists(b => b.Holds(me + s)));
                me += made;
                still = made.Length() < 0.01f ? still + 1 : 0;
                if (still == 10)
                {
                    bumps?.Add((me, to));
                }
            }
        }

        return (exit.AtGate, lines);
    }

    // A rectangle on the ground (x and z), with room for the character's own width.
    private sealed record Box(float Left, float Back, float Right, float Front)
    {
        public bool Holds(Vector3 p) => p.X > Left - 0.2f && p.X < Right + 0.2f && p.Z > Back - 0.2f && p.Z < Front + 0.2f;
    }
}
