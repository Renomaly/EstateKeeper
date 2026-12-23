using System.Numerics;
using EstateKeeper.Core.Travel;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>
/// A character that walks along vnavmesh's paths in a ward whose mesh knows the plots but not the fences on them. Without
/// a way round it stands at the fence for good, as DalamudQA saw in the Lavender Beds (2026-12-23).
/// </summary>
public class WayRoundTests
{
    // A plot the mesh leaves out, with its corner at 0, 0: the shortest way round it touches that corner.
    private static readonly Box Plot = new(-20, -20, 0, 0);

    [Fact]
    public void A_fence_round_the_corner_of_a_plot_is_walked_round()
    {
        var ward = new Ward([Plot], [new Box(-20.6f, -20.6f, 0.6f, 0.6f)]);
        var (start, goal) = (new Vector3(1, 0, -15), new Vector3(-15, 0, 1));
        Assert.False(ward.Walk(start, goal, lookRound: false).Arrived);
        Assert.True(ward.Walk(start, goal, lookRound: true).Arrived);
    }

    [Fact]
    public void So_is_a_gate_post_along_the_front_of_a_plot()
    {
        var ward = new Ward([Plot], [Plot, new Box(-10, -1, -9, 1)]);
        var (start, goal) = (new Vector3(-19, 0, 0), new Vector3(15, 0, -4));
        Assert.False(ward.Walk(start, goal, lookRound: false).Arrived);
        Assert.Equal((true, 1), ward.Walk(start, goal, lookRound: true));
    }

    [Fact]
    public void And_a_rock_that_stands_on_the_way()
    {
        var ward = new Ward([], [new Box(-1.5f, -0.5f, 1.5f, 0.5f)]);
        var (start, goal) = (new Vector3(0, 0, -20), new Vector3(0, 0, 30));
        Assert.False(ward.Walk(start, goal, lookRound: false).Arrived);
        Assert.True(ward.Walk(start, goal, lookRound: true).Arrived);
    }

    [Fact]
    public void And_a_wide_hedge_and_a_pocket_that_holds_the_character_in()
    {
        var hedge = new Ward([], [new Box(-6, -0.5f, 6, 0.5f)]);
        Assert.True(hedge.Walk(new Vector3(0, 0, -20), new Vector3(0, 0, 30), lookRound: true).Arrived);

        // Open towards the character, so it has to come back out first.
        var pocket = new Ward([], [new Box(-2, 0, 2, 0.5f), new Box(-2, -3, -1.5f, 0), new Box(1.5f, -3, 2, 0)]);
        Assert.True(pocket.Walk(new Vector3(0, 0, -20), new Vector3(0, 0, 30), lookRound: true).Arrived);
    }

    [Fact]
    public void A_wall_right_across_the_way_is_given_up_after_a_few_tries()
    {
        var ward = new Ward([], [new Box(-200, -0.5f, 200, 0.5f)]);
        var (arrived, tries) = ward.Walk(new Vector3(0, 0, -20), new Vector3(0, 0, 30), lookRound: true);
        Assert.False(arrived);
        Assert.InRange(tries, 1, WayRound.MostTries);
    }

    [Fact]
    public void A_way_that_starts_into_the_same_spot_or_ends_short_of_it_is_no_way()
    {
        Vector3 me = Vector3.Zero, goal = new(0, 0, 40);
        List<Vector3> path = [me, goal, goal];
        var spot = WayRound.Blocked(me, path)!.Value;
        Assert.Equal(new Vector3(0, 0, 1), spot);

        Vector3 on = new(0, 0, 5), side = new(5, 0, 0), back = new(0, 0, -5);
        WayThrough straight = new(0, on, [me, on, on], [on, goal, goal]);
        WayThrough past = new(180, back, [me, back, back], [back, goal, goal]);
        WayThrough cutOff = new(90, side, [me, new(2, 0, 0), side], [side, goal, goal]);
        WayThrough deadEnd = new(90, side, [me, side, side], [side, new(5, 0, 9), goal]);
        Assert.Null(WayRound.Best(goal, path, [spot], 0, [straight, past, cutOff, deadEnd]));

        WayThrough beside = new(90, side, [me, side, side], [side, goal, goal]);
        Assert.Equal(beside, WayRound.Best(goal, path, [spot], 0, [straight, past, cutOff, deadEnd, beside]));
    }

    [Fact]
    public void It_keeps_to_the_side_it_tried_before()
    {
        Vector3 me = Vector3.Zero, goal = new(1, 0, 40), left = new(-5, 0, 0), right = new(5, 0, 0);
        WayThrough one = new(-90, left, [me, left, left], [left, goal, goal]), other = new(90, right, [me, right, right], [right, goal, goal]);
        Vector3[] blocked = [new(0, 0, 1)];
        Assert.Equal(other, WayRound.Best(goal, [me, goal, goal], blocked, 0, [one, other]));
        Assert.Equal(one, WayRound.Best(goal, [me, goal, goal], blocked, -55, [one, other]));
        Assert.Equal(other, WayRound.Best(goal, [me, goal, goal], blocked, -55, [other]));
    }

    [Fact]
    public void With_no_way_through_the_points_nearby_it_looks_farther_off_at_once()
    {
        static float Reach(int tries) => WayRound.Points(Vector3.Zero, [Vector3.Zero, new Vector3(3, 0, 0)], tries)[0].Through.Length();
        Assert.True(Reach(WayRound.Wider(0)) > Reach(0) + 1);
        Assert.Equal(WayRound.Wider(0), WayRound.Wider(1));
        Assert.Equal(WayRound.MostTries, WayRound.Wider(WayRound.MostTries - 1));
    }

    [Fact]
    public void Without_a_path_there_is_nothing_to_go_round()
    {
        Assert.Empty(WayRound.Points(Vector3.Zero, [], 0));
        Assert.Empty(WayRound.Points(Vector3.Zero, [Vector3.Zero, Vector3.Zero], 0));
        Assert.Null(WayRound.Blocked(Vector3.Zero, [Vector3.Zero]));
        Assert.All(WayRound.Points(Vector3.Zero, [Vector3.Zero, new Vector3(3, 0, 0)], 0), p => Assert.Equal(5, p.Through.Length(), 3));
    }

    // A rectangle on the ground (x and z).
    private sealed record Box(float Left, float Back, float Right, float Front)
    {
        public bool Holds(Vector3 p) => p.X > Left && p.X < Right && p.Z > Back && p.Z < Front;

        public Vector3[] Corners => [new(Left, 0, Back), new(Right, 0, Back), new(Right, 0, Front), new(Left, 0, Front)];

        // Whether a straight line goes through it; along its edge is fine.
        public bool Cuts(Vector3 from, Vector3 to)
        {
            var (first, last) = (0f, 1f);
            var way = to - from;
            foreach (var (start, step, low, high) in new[] { (from.X, way.X, Left + 0.001f, Right - 0.001f), (from.Z, way.Z, Back + 0.001f, Front - 0.001f) })
            {
                if (MathF.Abs(step) < 1e-6f)
                {
                    if (start <= low || start >= high)
                    {
                        return false;
                    }

                    continue;
                }

                var (a, b) = ((low - start) / step, (high - start) / step);
                first = Math.Max(first, Math.Min(a, b));
                last = Math.Min(last, Math.Max(a, b));
            }

            return first < last;
        }
    }

    /// <summary>A ward: what the mesh leaves out, and what really stands there.</summary>
    private sealed class Ward(Box[] known, Box[] real)
    {
        public (bool Arrived, int Tries) Walk(Vector3 me, Vector3 goal, bool lookRound)
        {
            List<Vector3> blocked = [], path = Path(me, goal), ahead = [.. path];
            var (tries, still, from, side) = (0, 0, me, 0f);
            for (var i = 0; i < 5_000; i++)
            {
                if (Vector3.Distance(me, goal) < 1f)
                {
                    return (true, tries);
                }

                me = Step(me, ahead);
                still++;
                if (Vector3.Distance(me, from) > 1f)
                {
                    (from, still) = (me, 0);
                }

                // Twenty steps are four yalms: it stands against something.
                if (still < 20)
                {
                    continue;
                }

                if (!lookRound || tries == WayRound.MostTries)
                {
                    return (false, tries);
                }

                blocked.Add(WayRound.Blocked(me, path)!.Value);
                var plain = Path(me, goal);
                WayThrough? found = null;
                while (found is null && tries < WayRound.MostTries)
                {
                    var ways = WayRound.Points(me, plain, tries).Select(p => new WayThrough(p.Turn, p.Through, Path(me, p.Through), Path(p.Through, goal)));
                    found = WayRound.Best(goal, plain, blocked, side, ways);
                    tries = found is null ? WayRound.Wider(tries) : tries + 1;
                }

                if (found is not { } way)
                {
                    return (false, tries);
                }

                path = [.. way.There, .. way.Onward];
                (ahead, side, from, still) = ([.. path], way.Turn, me, 0);
            }

            return (false, tries);
        }

        // As vnavmesh does: straight to the next point, which is behind once it's a quarter of a yalm away. The character
        // slides along what it touches.
        private Vector3 Step(Vector3 me, List<Vector3> ahead)
        {
            while (ahead.Count > 0 && Vector3.Distance(me, ahead[0]) < 0.25f)
            {
                ahead.RemoveAt(0);
            }

            if (ahead.Count == 0)
            {
                return me;
            }

            var step = Vector3.Normalize(ahead[0] - me) * 0.2f;
            foreach (var part in new[] { step, step with { X = 0 }, step with { Z = 0 } })
            {
                if (!real.Any(b => b.Holds(me + part)))
                {
                    return me + part;
                }
            }

            return me;
        }

        // The shortest way over the mesh, from corner to corner, ending at the nearest place on it with the goal added.
        private List<Vector3> Path(Vector3 from, Vector3 to)
        {
            var (start, end) = (OnMesh(from), OnMesh(to));
            List<Vector3> places = [start, end, .. known.SelectMany(b => b.Corners)];
            var length = places.ConvertAll(_ => float.MaxValue);
            var before = places.ConvertAll(_ => -1);
            var open = Enumerable.Range(0, places.Count).ToHashSet();
            length[0] = 0;
            while (open.Count > 0)
            {
                var at = open.MinBy(i => length[i]);
                open.Remove(at);
                foreach (var next in open.Where(n => length[at] < float.MaxValue && !known.Any(b => b.Cuts(places[at], places[n]))))
                {
                    if (length[at] + Vector3.Distance(places[at], places[next]) is var way && way < length[next])
                    {
                        (length[next], before[next]) = (way, at);
                    }
                }
            }

            List<Vector3> path = [to];
            for (var i = 1; i >= 0; i = before[i])
            {
                path.Insert(0, places[i]);
            }

            return path;
        }

        private Vector3 OnMesh(Vector3 p)
        {
            if (known.FirstOrDefault(b => b.Holds(p)) is not { } box)
            {
                return p;
            }

            Vector3[] edges = [p with { X = box.Left }, p with { X = box.Right }, p with { Z = box.Back }, p with { Z = box.Front }];
            return edges.MinBy(e => Vector3.Distance(e, p));
        }
    }
}
