using System.Numerics;

namespace EstateKeeper.Core.Travel;

/// <summary>
/// The way out of a plot's yard, which vnavmesh's mesh leaves out. A straight line to the gate works from most of a yard,
/// but from beside the gate it meets the fence (DalamudQA, 2026-12-23). Then the character goes to a place in front of the
/// gate first, and out from there.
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
    private const long StuckMs = 2_000;

    private Queue<Vector3>? places;
    private Vector3? place;
    private float nearest = float.MaxValue;
    private long? nearestAt;

    /// <summary>Gets the plot's gate.</summary>
    public Vector3 Gate => gate;

    /// <summary>Gets a value indicating whether it has ended, at the gate or without a way there.</summary>
    public bool Over { get; private set; }

    /// <summary>Gets a value indicating whether the character got to the gate.</summary>
    public bool AtGate { get; private set; }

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

        // The first thing to try, and what comes after each place in front of the gate.
        if (nearestAt is not { } since || (place is { } front && InFront(me, front)))
        {
            return Aim(null, now);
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

        // Something stands in that place too, but the gate may be open from here.
        if (place is not null)
        {
            return Aim(null, now);
        }

        places ??= new(Places(me));
        while (places.TryDequeue(out var next))
        {
            if (!InFront(me, next))
            {
                return Aim(next, now);
            }
        }

        Over = true;
        return null;
    }

    private Vector3 Aim(Vector3? next, long now)
    {
        (place, nearest, nearestAt) = (next, float.MaxValue, now);
        return next ?? gate;
    }

    // The likeliest first. Beside the gate, the way in is nearly square to the line from the gate to the character.
    private IEnumerable<Vector3> Places(Vector3 me)
    {
        var toMe = Vector2.Normalize(Flat(me - gate));
        List<Vector2> ways = [Turned(toMe, 75f), Turned(toMe, -75f)];

        // The smallest yard is some 20 yalms deep, so what's right by the gate isn't its middle.
        if (middle - Flat(gate) is { } inward && inward.Length() is > 6f and < 60f)
        {
            inward = Vector2.Normalize(inward);
            ways = [inward, .. ways.Where(w => Vector2.Dot(w, inward) < 0.9f).OrderByDescending(w => Vector2.Dot(w, inward))];
        }

        return ways.Select(w => gate + (new Vector3(w.X, 0, w.Y) * FromGate));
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
}
