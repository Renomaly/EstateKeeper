using System.Numerics;

namespace EstateKeeper.Core.Travel;

/// <summary>
/// A way that was looked for before the first step, while the character walks it. What stands there can change after that, so
/// the next few yalms are looked at again and again. Unknown ground ahead stops it too.
/// </summary>
/// <param name="solids">What is solid.</param>
/// <param name="from">Where the character set off.</param>
/// <param name="way">The corners, from <see cref="WaySearch"/>.</param>
public sealed class FollowedWay(ISolids solids, Vector3 from, IReadOnlyList<Vector3> way)
{
    // At 6 yalms a second on foot this leaves half a second to stop.
    private const float Ahead = 3f;

    // Where it set off it may have leaned on something, which isn't in its way.
    private const float SettingOff = 1.2f;

    // It can get past a few corners from one look to the next.
    private const int MostTurns = 4;

    private int next;

    /// <summary>Gets the corners it hasn't got to yet, as of the last look.</summary>
    public IReadOnlyList<Vector3> Left => [.. way.Skip(next)];

    /// <summary>Looks at the next few yalms.</summary>
    /// <param name="me">Where the character is.</param>
    /// <param name="ahead">How far to look, in yalms.</param>
    /// <param name="least">The room to each side that is enough at a place; null when nothing may be touched.</param>
    /// <returns>Whether they are still free.</returns>
    public LookAhead.Sight Look(Vector3 me, float ahead = Ahead, Func<Vector3, float>? least = null)
    {
        // It's on the leg nearest to it. At a corner that is the later one.
        var last = Math.Min(way.Count - 1, next + MostTurns);
        next = Enumerable.Range(next, last - next + 1).OrderBy(i => MathF.Round(Beside(me, i == 0 ? from : way[i - 1], way[i]), 1)).ThenByDescending(i => i).First();
        return Flat(me - from) < SettingOff ? LookAhead.Sight.Clear : LookAhead.Look(solids, LookAhead.Strides(OnGround(me), Left), ahead, least).Seen;
    }

    // On a slope the character is a little above or below the ground while it moves, and from there none would be in reach.
    private Vector3 OnGround(Vector3 me) => solids.Ground(me with { Y = me.Y + 1.2f }, 3) ?? me;

    // How far a place is from a leg, on the ground plane.
    private static float Beside(Vector3 me, Vector3 start, Vector3 end)
    {
        var (leg, off) = (new Vector2(end.X - start.X, end.Z - start.Z), new Vector2(me.X - start.X, me.Z - start.Z));
        var part = leg.LengthSquared() > 0 ? Math.Clamp(Vector2.Dot(off, leg) / leg.LengthSquared(), 0, 1) : 0;
        return Vector2.Distance(off, leg * part);
    }

    private static float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();
}
