using System.Numerics;

namespace EstateKeeper.Core.Travel;

/// <summary>A way past what a walk got stuck on: through a point beside it, and on from there.</summary>
/// <param name="Turn">How far to the side the point is, in degrees from straight on: one side counts below zero.</param>
/// <param name="Through">The point.</param>
/// <param name="There">vnavmesh's path from the character to the point.</param>
/// <param name="Onward">vnavmesh's path from the point to where the walk goes.</param>
public readonly record struct WayThrough(float Turn, Vector3 Through, IReadOnlyList<Vector3> There, IReadOnlyList<Vector3> Onward);

/// <summary>
/// Gets a walk past something that vnavmesh's mesh doesn't know, such as a fence at the corner of a plot. Asked again it
/// answers with the same path, so the character ran into the same thing until the trip was given up (DalamudQA,
/// 2026-12-23: two spots in the Lavender Beds). These rules pick a point a few yalms to the side and go on from there.
/// </summary>
public static class WayRound
{
    /// <summary>How often a walk tries another way at one spot before it's given up.</summary>
    public const int MostTries = 5;

    // What the character stands against is about a yalm ahead. The first steps go at least this far beside it (some 25
    // degrees off). The way onward keeps clear of it if it can, and never comes back as near as this.
    private const float Ahead = 1f;
    private const float Beside = 0.4f;
    private const float Clear = 2f;
    private const float TooNear = 1.2f;

    // Degrees from straight on, to both sides: past it first, back last.
    private static readonly float[] Turns = [20, 55, 90, 125, 160];

    // How far off the points are, in yalms. What is still in the way after two tries is a long wall or hedge.
    private static readonly float[] Reaches = [5, 5, 10, 16, 24];

    /// <summary>Gets the spot a walk got stuck on: just ahead of the character, the way it was going.</summary>
    /// <param name="me">Where the character is.</param>
    /// <param name="path">The path it was on.</param>
    /// <returns>The spot, or null when the path leads nowhere.</returns>
    public static Vector3? Blocked(Vector3 me, IReadOnlyList<Vector3> path) => Heading(me, path, 1.5f) is { } way ? me + (way * Ahead) : null;

    /// <summary>Gets the next try that looks farther off, for when there was no way at all through the points this near.</summary>
    /// <param name="tries">The try that found none.</param>
    /// <returns>The try to go on with, <see cref="MostTries"/> when there is none.</returns>
    public static int Wider(int tries)
    {
        var next = tries + 1;
        while (next < MostTries && Reaches[next] <= Reaches[Math.Clamp(tries, 0, MostTries - 1)])
        {
            next++;
        }

        return Math.Min(next, MostTries);
    }

    /// <summary>Gets the points to look for a way through, all about the character.</summary>
    /// <param name="me">Where the character is.</param>
    /// <param name="path">vnavmesh's path from there to where the walk goes.</param>
    /// <param name="tries">How many ways it has tried here before: the more, the farther off they are.</param>
    /// <returns>The points and how far to the side they are, none when the path leads nowhere.</returns>
    public static IReadOnlyList<(float Turn, Vector3 Through)> Points(Vector3 me, IReadOnlyList<Vector3> path, int tries)
    {
        if (Heading(me, path, 10f) is not { } on)
        {
            return [];
        }

        var reach = Reaches[Math.Clamp(tries, 0, Reaches.Length - 1)];
        return [.. Turns.SelectMany(turn => new[] { turn, -turn }).Select(turn => (turn, me + (Turned(on, turn) * reach)))];
    }

    /// <summary>
    /// Picks the way to take: the shortest that keeps clear of every spot the walk got stuck on, else the one that stays
    /// farthest from them. It keeps to the side it tried before, so it gets to the end of a long hedge.
    /// </summary>
    /// <param name="goal">Where the walk goes.</param>
    /// <param name="path">vnavmesh's path there from the character.</param>
    /// <param name="blocked">The spots it got stuck on.</param>
    /// <param name="side">The side it tried before: the turn of that way, or 0.</param>
    /// <param name="ways">The ways vnavmesh found.</param>
    /// <returns>The way, or null when none of them will do.</returns>
    public static WayThrough? Best(Vector3 goal, IReadOnlyList<Vector3> path, IReadOnlyList<Vector3> blocked, float side, IEnumerable<WayThrough> ways)
    {
        ArgumentNullException.ThrowIfNull(ways);

        // Where it goes can be off the mesh, such as a shard's own crystal: a way there ends as near to it as the path does.
        var near = Gap(path, goal) + 1f;
        (WayThrough Way, bool SameSide, float Room, float Length)? best = null;
        foreach (var way in ways)
        {
            var there = Length(way.There);
            if (Gap(way.There, way.Through) > 1f || there > (Vector3.Distance(Flat(way.There[0]), Flat(way.Through)) * 2) + 1f || Gap(way.Onward, goal) > near || blocked.Any(b => Distance(b, way.There) < Beside))
            {
                continue;
            }

            var room = Math.Min(Clear, blocked.Select(b => Distance(b, way.Onward)).DefaultIfEmpty(Clear).Min());
            var found = (Way: way, SameSide: side * way.Turn >= 0, Room: MathF.Round(room, 1), Length: there + Length(way.Onward));
            if (room >= TooNear && (best is not { } other || (found.SameSide, found.Room, -found.Length).CompareTo((other.SameSide, other.Room, -other.Length)) > 0))
            {
                best = found;
            }
        }

        return best?.Way;
    }

    /// <summary>Gets how long a path is on the ground plane.</summary>
    /// <param name="path">Its points.</param>
    /// <returns>The length in yalms.</returns>
    public static float Length(IReadOnlyList<Vector3> path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var length = 0f;
        for (var i = 1; i < path.Count; i++)
        {
            length += Vector3.Distance(Flat(path[i - 1]), Flat(path[i]));
        }

        return length;
    }

    // Heights count for nothing here: vnavmesh walks by the ground plane too.
    private static Vector3 Flat(Vector3 point) => point with { Y = 0 };

    // How far from the goal the part that can be walked ends. vnavmesh adds the goal itself as the last point.
    private static float Gap(IReadOnlyList<Vector3> path, Vector3 goal)
    {
        if (path.Count == 0)
        {
            return float.MaxValue;
        }

        var end = path.Count > 1 && Vector3.Distance(path[^1], goal) < 0.01f ? path[^2] : path[^1];
        return Vector3.Distance(Flat(end), Flat(goal));
    }

    private static float Distance(Vector3 point, IReadOnlyList<Vector3> path) => Closest(point, path).Distance;

    // The place on a path nearest a point: after which of its points, and where.
    private static (int After, Vector3 Place, float Distance) Closest(Vector3 point, IReadOnlyList<Vector3> path)
    {
        var at = Flat(point);
        var best = (After: 0, Place: path.Count > 0 ? Flat(path[0]) : at, Distance: path.Count > 0 ? Vector3.Distance(at, Flat(path[0])) : float.MaxValue);
        for (var i = 1; i < path.Count; i++)
        {
            var (from, to) = (Flat(path[i - 1]), Flat(path[i]));
            var leg = to - from;
            var part = leg.LengthSquared() < 1e-6f ? 0 : Math.Clamp(Vector3.Dot(at - from, leg) / leg.LengthSquared(), 0, 1);
            var place = from + (leg * part);
            if (Vector3.Distance(at, place) is var distance && distance < best.Distance)
            {
                best = (i - 1, place, distance);
            }
        }

        return best;
    }

    // The way a path leads from a point beside it: towards the place this far along it.
    private static Vector3? Heading(Vector3 me, IReadOnlyList<Vector3> path, float along)
    {
        if (path.Count == 0)
        {
            return null;
        }

        var (after, at, _) = Closest(me, path);
        for (var i = after + 1; i < path.Count && along > 0; i++)
        {
            var leg = Flat(path[i]) - at;
            var length = leg.Length();
            at = length > along ? at + (leg / length * along) : Flat(path[i]);
            along -= length;
        }

        var way = at - Flat(me);
        return way.Length() < 0.05f ? null : Vector3.Normalize(way);
    }

    private static Vector3 Turned(Vector3 way, float degrees)
    {
        var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180);
        return new Vector3((way.X * cos) - (way.Z * sin), 0, (way.X * sin) + (way.Z * cos));
    }
}
