using System.Numerics;

namespace EstateKeeper.Core.Travel;

/// <summary>
/// What is solid, and besides that the places where the character got stuck on something that couldn't be seen, so it isn't
/// led there again.
/// </summary>
/// <param name="solids">What can be seen.</param>
/// <param name="spots">Where it got stuck.</param>
public sealed class BumpedInto(ISolids solids, IReadOnlyList<Vector3> spots) : ISolids
{
    private const float Wide = 0.5f;
    private const float Tall = 3f;

    /// <inheritdoc/>
    public Vector3? Ground(Vector3 above, float down) => solids.Ground(above, down);

    /// <inheritdoc/>
    public bool Touches(Vector3 from, Vector3 to, float radius) => solids.Touches(from, to, radius) || spots.Any(s => Meets(s, from, to, radius));

    // The character stands against it, so only coming nearer counts.
    private static bool Meets(Vector3 spot, Vector3 from, Vector3 to, float radius)
    {
        Vector2 at = new(spot.X, spot.Z), start = new(from.X, from.Z), way = new(to.X - from.X, to.Z - from.Z);
        var part = way.LengthSquared() > 0 ? Math.Clamp(Vector2.Dot(at - start, way) / way.LengthSquared(), 0, 1) : 0;
        var nearest = Vector2.Distance(at, start + (way * part));
        return MathF.Abs(from.Y - spot.Y) < Tall && nearest < Wide + radius && nearest < Vector2.Distance(at, start) - 0.01f;
    }
}
