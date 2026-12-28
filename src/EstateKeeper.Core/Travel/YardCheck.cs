using System.Numerics;

namespace EstateKeeper.Core.Travel;

/// <summary>
/// Looks at one yard: whether everything there can be seen, whether its gate can be stood at, and whether there's a way to it
/// from places all over the yard. It never moves anything (Renomaly, 2026-12-28: nobody can test every plot by hand).
/// </summary>
/// <param name="solids">What is solid.</param>
/// <param name="gate">The spot on the road in front of the yard.</param>
/// <param name="middle">The middle of the plot on the ground plane (x, z).</param>
/// <param name="what">Says what stands between two places, the middle of a ball and its size given; null for unknown.</param>
public sealed class YardCheck(ISolids solids, Vector3 gate, Vector2 middle, Func<Vector3, Vector3, float, string?>? what = null)
{
    // How far apart the places are that it tries.
    private const float Apart = 4f;

    // The ground of a yard is about as high as its gate. It looks from this far above to this far below it.
    private const float Above = 3f;
    private const float Below = 3f;

    // This much higher than most of the yard and it's the top of something.
    private const float Raised = 0.6f;

    // With less of the yard's ground in sight than this, the yard isn't loaded.
    private const float Enough = 0.7f;

    // How many places it tries to leave from, and for how many of them it looks for a second way: a look at the whole yard costs
    // the most when there's none.
    private const int MostStarts = 12;
    private const int MostSeconds = 4;

    private readonly List<Vector3> places = [];
    private readonly List<Exit> exits = [];
    private Queue<Vector2>? spots;
    private Queue<Vector3>? starts;
    private int spotted;
    private Vector3 start;
    private WaySearch? search;
    private WaySearch? second;
    private string? straight;

    /// <summary>How a try to leave from a place ended.</summary>
    public enum Outcome
    {
        /// <summary>There's a way.</summary>
        Way,

        /// <summary>It looked everywhere it could get to and there's none.</summary>
        NoWay,

        /// <summary>It stopped looking before it had seen everything.</summary>
        TooMuch,
    }

    /// <summary>What a look at a yard says.</summary>
    /// <param name="GateSeen">Whether the character could stand at the gate.</param>
    /// <param name="Seen">How much of the yard's ground is in sight, from 0 to 1.</param>
    /// <param name="OnTop">How many places it left out because they are on top of something.</param>
    /// <param name="Exits">The places it tried.</param>
    public sealed record Report(bool GateSeen, float Seen, int OnTop, IReadOnlyList<Exit> Exits)
    {
        /// <summary>Gets a value indicating whether enough is in sight to say anything about the yard.</summary>
        public bool Known => GateSeen && Seen >= Enough;
    }

    /// <summary>One place in the yard.</summary>
    /// <param name="From">The place.</param>
    /// <param name="Outcome">Whether there's a way from it.</param>
    /// <param name="Narrow">Whether the way goes through a narrow gap.</param>
    /// <param name="Other">Whether there's another way when the middle of the first is closed; null when it wasn't looked for.</param>
    /// <param name="Straight">What is in the way straight to the gate; empty when nothing is, null when that can't be seen.</param>
    /// <param name="Looked">How many places it looked at for the way.</param>
    /// <param name="Nearest">The place nearest to the gate that it got to.</param>
    /// <param name="Beyond">What is in the way from there straight to the gate, as in <paramref name="Straight"/>; only when there's no way.</param>
    public sealed record Exit(Vector3 From, Outcome Outcome, bool Narrow, bool? Other, string? Straight, int Looked, Vector3 Nearest, string? Beyond);

    /// <summary>Gets what it found, once it's done.</summary>
    public Report? Result { get; private set; }

    /// <summary>Goes on looking.</summary>
    /// <param name="goOn">Whether there's time for another look.</param>
    /// <returns>True once it's done.</returns>
    public bool Tick(Func<bool> goOn)
    {
        ArgumentNullException.ThrowIfNull(goOn);
        while (Result is null && goOn())
        {
            if (spots is null)
            {
                spots = new(Spots());
                spotted = spots.Count;
            }
            else if (spots.TryDequeue(out var spot))
            {
                if (solids.Ground(new Vector3(spot.X, gate.Y + Above, spot.Y), Above + Below) is { } ground)
                {
                    places.Add(ground);
                }
            }
            else if (starts is null)
            {
                Sort();
            }
            else if (second is not null)
            {
                if (second.Tick(goOn) is { } other)
                {
                    Add(Outcome.Way, other);
                }
            }
            else if (search is not null)
            {
                Leave(goOn);
            }
            else if (exits.Count < MostStarts && starts.TryDequeue(out start))
            {
                if (Roomy(start))
                {
                    straight = Straight(start);
                    search = new WaySearch(solids, start, gate);
                }
            }
            else
            {
                Finish();
            }
        }

        return Result is not null;
    }

    private void Leave(Func<bool> goOn)
    {
        if (search!.Tick(goOn) is not { } found)
        {
            return;
        }

        if (!found)
        {
            Add(search.Unfinished ? Outcome.TooMuch : Outcome.NoWay, other: null);
            return;
        }

        if (exits.Count(e => e.Other is not null) >= MostSeconds)
        {
            Add(Outcome.Way, other: null);
            return;
        }

        second = new WaySearch(new Closed(solids, Halfway(start, search.Way!)), start, gate);
    }

    private void Add(Outcome outcome, bool? other)
    {
        exits.Add(new Exit(start, outcome, search!.Narrow, other, straight, search.Looked, search.Nearest, outcome == Outcome.Way ? null : Straight(search.Nearest)));
        (search, second) = (null, null);
    }

    // Places all over the yard, which reaches as far from its middle as the gate is, and no farther out than the gate.
    private IEnumerable<Vector2> Spots()
    {
        var front = new Vector2(gate.X, gate.Z) - middle;
        var reach = front.Length() - 1;
        front = Vector2.Normalize(front);
        var side = new Vector2(-front.Y, front.X);
        var steps = (int)(reach / Apart);
        for (var a = -steps; a <= steps; a++)
        {
            for (var b = -steps; b <= steps; b++)
            {
                yield return middle + (front * a * Apart) + (side * b * Apart);
            }
        }
    }

    private void Sort()
    {
        if (places.Count == 0 || !GateSeen() || Seen < Enough)
        {
            starts = [];
            return;
        }

        var level = places.Select(p => p.Y).Order().ElementAt(places.Count / 2);

        // The farthest from the gate first, then every so many of the rest.
        var all = places.Where(p => p.Y - level <= Raised).OrderByDescending(p => Vector3.Distance(p, gate)).ToList();
        var every = Math.Max(1, all.Count / MostStarts);
        starts = new(all.Where((_, i) => i % every == 0).Concat(all.Where((_, i) => i % every != 0)));
    }

    private float Seen => spotted == 0 ? 0 : places.Count / (float)spotted;

    private bool GateSeen() => solids.Ground(gate with { Y = gate.Y + 1 }, 2.5f) is { } ground && Roomy(ground);

    private void Finish()
    {
        var level = places.Count == 0 ? 0 : places.Select(p => p.Y).Order().ElementAt(places.Count / 2);
        Result = new Report(GateSeen(), Seen, places.Count(p => p.Y - level > Raised), exits);
    }

    // There and back in three of four directions: what the body is already in only shows on the way back.
    private bool Roomy(Vector3 ground)
    {
        Vector2[] around = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];
        var spot = new Vector2(ground.X, ground.Z);
        return around.Count(a => Footing.Step(solids, ground, spot + (a * Footing.Stride), Footing.Fits) is { } there
            && Footing.Step(solids, there, spot, Footing.Fits) is not null) >= 3 && !Footing.Inside(solids, ground);
    }

    private string? Straight(Vector3 from)
    {
        var strides = LookAhead.Strides(from, [gate]);
        var (seen, at) = LookAhead.Look(solids, strides, 1_000);
        if (seen != LookAhead.Sight.Blocked)
        {
            return seen == LookAhead.Sight.Clear ? string.Empty : null;
        }

        var ground = Footing.Settle(solids, strides[at - 1].Y, new Vector2(strides[at - 1].X, strides[at - 1].Z)) ?? strides[at - 1];
        var chest = ground with { Y = ground.Y + LookAhead.Middle };
        return what?.Invoke(chest, strides[at] with { Y = chest.Y }, LookAhead.Radius) ?? "something";
    }

    private static Vector3 Halfway(Vector3 from, IReadOnlyList<Vector3> way)
    {
        var strides = LookAhead.Strides(from, way);
        return strides[strides.Count / 2];
    }

    // The same yard with one place closed off.
    private sealed class Closed(ISolids solids, Vector3 place) : ISolids
    {
        private const float Wide = 1f;

        public Vector3? Ground(Vector3 above, float down) => solids.Ground(above, down);

        public bool Touches(Vector3 from, Vector3 to, float radius)
        {
            var (way, off) = (new Vector2(to.X - from.X, to.Z - from.Z), new Vector2(place.X - from.X, place.Z - from.Z));
            var part = way.LengthSquared() > 0 ? Math.Clamp(Vector2.Dot(off, way) / way.LengthSquared(), 0, 1) : 0;
            return Vector2.Distance(off, way * part) < Wide + radius || solids.Touches(from, to, radius);
        }
    }
}
