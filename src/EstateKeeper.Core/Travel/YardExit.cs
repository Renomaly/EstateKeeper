using System.Numerics;

namespace EstateKeeper.Core.Travel;

/// <summary>
/// The way out of a plot's yard, which vnavmesh's mesh leaves out. A straight line to the gate works from most of a yard,
/// but from beside the gate it meets the fence (DalamudQA, 2026-12-23). Then the character goes to a place in front of the
/// gate first, and out from there. From behind the house it goes round it.
/// </summary>
/// <param name="gate">The plot's gate.</param>
/// <param name="middle">The middle of the plot on the ground plane (x, z), or null when it isn't known.</param>
public sealed class YardExit(Vector3 gate, Vector2? middle)
{
    /// <summary>How close to the gate counts as standing at it.</summary>
    public const float GateRange = 1.5f;

    // How far in from the gate the places in front of it are.
    private const float FromGate = 6f;

    // How long the character may go without getting any nearer before it's stuck.
    private const long StuckMs = 1_000;

    // How often it may run into something before it gives up. Everyone there sees it (Renomaly, 2026-12-28).
    private const int MostBumps = 3;

    // How far to the side of the house it goes round, as a share of the way from the gate to the middle of the plot.
    private const float Beside = 0.75f;

    // How near the middle of the plot the way straight to the gate passes when the house is surely in it, in the same way.
    private const float HalfWidth = 0.35f;

    // How far in it passes behind the house, in the same way: the yard's back fence is at about twice that.
    private const float Behind = 1.85f;

    // The ways to the gate still to try, and the places the one it's on goes by first.
    private Queue<Way>? ways;
    private Queue<Vector3> next = [];
    private bool round;
    private bool placesKnown;
    private Vector3? place;
    private float nearest = float.MaxValue;
    private long? nearestAt;
    private int bumps;

    // Where it ran into something, and which way it was going.
    private readonly List<(Vector2 At, Vector2 Way)> blocked = [];

    /// <summary>Gets the plot's gate.</summary>
    public Vector3 Gate => gate;

    /// <summary>Gets a value indicating whether it has ended, at the gate or without a way there.</summary>
    public bool Over { get; private set; }

    /// <summary>Gets a value indicating whether the character got to the gate.</summary>
    public bool AtGate { get; private set; }

    /// <summary>Notes that the character isn't meant to move right now.</summary>
    /// <param name="now">The time in milliseconds.</param>
    public void Wait(long now) => nearestAt = nearestAt is null ? null : now;

    /// <summary>Goes on. Called every frame until it's over.</summary>
    /// <param name="me">Where the character is.</param>
    /// <param name="now">The time in milliseconds.</param>
    /// <returns>Where to walk next in a straight line, or null to go on as before.</returns>
    public Vector3? Move(Vector3 me, long now)
    {
        if (Over || Flat(me - gate).Length() <= GateRange)
        {
            AtGate |= !Over;
            Over = true;
            return null;
        }

        // From behind the house straight on is into it, so the way round comes first.
        if (nearestAt is null)
        {
            ways = new(RoundTheHouse(me));
            return ways.Count > 0 && HouseBetween(me) ? NextWay(me, now) : Aim(now);
        }

        // What comes after each place on the way.
        if (nearestAt is not { } since || (place is { } reached && There(me, reached)))
        {
            return GoOn(me, now);
        }

        var left = Flat(me - (place ?? gate)).Length();
        if (left < nearest - 0.5f)
        {
            (nearest, nearestAt) = (left, now);
            return null;
        }

        if (now - since < StuckMs)
        {
            return null;
        }

        blocked.Add((Flat(me), Vector2.Normalize(Flat((place ?? gate) - me))));
        if (++bumps == MostBumps)
        {
            Over = true;
            return null;
        }

        // Something stands in that place too, but the next one, or the gate, may be open from here. Beside the house
        // there's no other way on.
        if (place is not null && (!round || next.Count > 1) && !IntoTheSame(me, Following))
        {
            return Aim(now);
        }

        return OtherWay(me, now);
    }

    private Vector3 Following => next.TryPeek(out var to) ? to : gate;

    private Vector3? GoOn(Vector3 me, long now) => IntoTheSame(me, Following) ? OtherWay(me, now) : Aim(now);

    private Vector3? OtherWay(Vector3 me, long now)
    {
        if (!placesKnown)
        {
            placesKnown = true;
            ways = new([.. ways ?? [], .. Places(me).Select(p => new Way([p], Round: false))]);
        }

        return NextWay(me, now);
    }

    private Vector3? NextWay(Vector3 me, long now)
    {
        while (ways!.TryDequeue(out var way))
        {
            if ((way.Round || !InFront(me, way.By[0])) && !IntoTheSame(me, way.By[0]))
            {
                (next, round) = (new(way.By), way.Round);
                return Aim(now);
            }
        }

        Over = true;
        return null;
    }

    // To the next place on the way, and to the gate after the last.
    private Vector3 Aim(long now)
    {
        (place, nearest, nearestAt) = (next.TryDequeue(out var to) ? to : null, float.MaxValue, now);
        return place ?? gate;
    }

    private bool There(Vector3 me, Vector3 to) => round && next.Count > 0 ? Flat(me - to).Length() <= 1f : InFront(me, to);

    // From the back garden the house is in the way (DalamudQA on PR 150, 2026-12-28): out to the side first, along the
    // house, and to the place in front of the gate. The nearer side first, then back and round the other.
    private IEnumerable<Way> RoundTheHouse(Vector3 me)
    {
        if (middle - Flat(gate) is not { } inward || inward.Length() is not (> 6f and < 60f))
        {
            yield break;
        }

        var deep = inward.Length();
        inward = Vector2.Normalize(inward);
        Vector2 across = new(-inward.Y, inward.X), at = Flat(me - gate);
        var back = Vector2.Dot(at, inward);
        if (back < deep * 0.6f)
        {
            yield break;
        }

        var near = Vector2.Dot(at, across) < 0 ? -1 : 1;
        var front = gate + On(inward * FromGate);
        foreach (var side in new[] { near, -near })
        {
            var aside = across * (side * deep * Beside);
            Vector3[] on = [gate + On((inward * FromGate) + aside), front];
            yield return new Way(
                side == near
                    ? [gate + On((inward * back) + aside), .. on]
                    : [gate + On((inward * (deep * Behind)) - aside), gate + On((inward * (deep * Behind)) + aside), .. on],
                Round: true);
        }
    }

    // Whether the line there would run into what it ran into before: it passes that spot, going about the same way. Back in
    // front of a gate that is shut, the line to it did (DalamudQA on PR 180, 2026-12-28).
    private bool IntoTheSame(Vector3 me, Vector3 to)
    {
        var line = Flat(to - me);
        var (length, way) = (line.Length(), Vector2.Normalize(line));
        return blocked.Exists(b =>
            Vector2.Dot(b.Way, way) > 0.9f
            && Vector2.Distance(b.At, Flat(me) + (way * Math.Clamp(Vector2.Dot(b.At - Flat(me), way), 0, length))) < 1f);
    }

    // Whether the way straight to the gate leads through the middle of the house.
    private bool HouseBetween(Vector3 me)
    {
        var (inward, at) = (middle!.Value - Flat(gate), Flat(me - gate));
        return Vector2.Dot(at, inward) > inward.LengthSquared() && MathF.Abs((at.X * inward.Y) - (at.Y * inward.X)) < at.Length() * inward.Length() * HalfWidth;
    }

    private static Vector3 On(Vector2 flat) => new(flat.X, 0, flat.Y);

    // The likeliest first. Beside the gate, the way in is nearly square to the line from the gate to the character.
    private IEnumerable<Vector3> Places(Vector3 me)
    {
        var toMe = Vector2.Normalize(Flat(me - gate));
        List<Vector2> sides = [Turned(toMe, 75f), Turned(toMe, -75f)];

        // The smallest yard is some 20 yalms deep, so what's right by the gate isn't its middle.
        if (middle - Flat(gate) is { } inward && inward.Length() is > 6f and < 60f)
        {
            inward = Vector2.Normalize(inward);
            sides = [inward, .. sides.Where(w => Vector2.Dot(w, inward) < 0.9f).OrderByDescending(w => Vector2.Dot(w, inward))];
        }

        return sides.Select(w => gate + (new Vector3(w.X, 0, w.Y) * FromGate));
    }

    // Within a yalm of the line from the gate to the place, and well inside the yard: straight on is out.
    private bool InFront(Vector3 me, Vector3 front)
    {
        var (way, at) = (Flat(front - gate) / FromGate, Flat(me - gate));
        return MathF.Abs((at.X * way.Y) - (at.Y * way.X)) <= 1f && Vector2.Dot(at, way) >= FromGate / 2;
    }

    private static Vector2 Flat(Vector3 p) => new(p.X, p.Z);

    private static Vector2 Turned(Vector2 way, float degrees)
    {
        var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180f);
        return new((way.X * cos) - (way.Y * sin), (way.X * sin) + (way.Y * cos));
    }

    // A way to the gate: the places it goes by first, and whether it's one round the house.
    private sealed record Way(IReadOnlyList<Vector3> By, bool Round);
}
