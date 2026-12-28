using System.Numerics;

namespace EstateKeeper.Core.Travel;

/// <summary>
/// Looks along a path for something solid that the path goes through. Where the ground is lost it says that it doesn't know:
/// what isn't loaded looks just like open ground.
/// </summary>
public static class LookAhead
{
    /// <summary>Half the width it looks at.</summary>
    public const float Radius = 0.42f;

    /// <summary>How far above the ground the middle of it is.</summary>
    public const float Middle = 1.05f;

    /// <summary>What it saw.</summary>
    public enum Sight
    {
        /// <summary>Nothing is in the way as far as it looked.</summary>
        Clear,

        /// <summary>Something is in the way.</summary>
        Blocked,

        /// <summary>There's no ground to see from some place on.</summary>
        Unknown,
    }

    /// <summary>Cuts a path into places a stride apart, from the one nearest the character on.</summary>
    /// <param name="me">Where the character is.</param>
    /// <param name="path">The corners still to come.</param>
    /// <returns>The places, the character's own first.</returns>
    public static List<Vector3> Strides(Vector3 me, IReadOnlyList<Vector3> path)
    {
        ArgumentNullException.ThrowIfNull(path);
        List<Vector3> strides = [me];
        var at = me;
        foreach (var corner in path)
        {
            var leg = new Vector2(corner.X - at.X, corner.Z - at.Z).Length();
            var count = (int)MathF.Ceiling(leg / Footing.Stride);
            for (var i = 1; i <= count; i++)
            {
                strides.Add(Vector3.Lerp(at, corner, i / (float)count));
            }

            at = corner;
        }

        return strides;
    }

    /// <summary>Finds the first thing in the way. What is only brushed past doesn't count.</summary>
    /// <param name="solids">What is solid.</param>
    /// <param name="strides">The way, from <see cref="Strides"/>.</param>
    /// <param name="yalms">How far to look.</param>
    /// <returns>What it saw, and the number of the stride where that is.</returns>
    public static (Sight Seen, int At) Look(ISolids solids, IReadOnlyList<Vector3> strides, float yalms)
    {
        ArgumentNullException.ThrowIfNull(solids);
        ArgumentNullException.ThrowIfNull(strides);
        var feet = strides[0];
        var most = Math.Min(strides.Count - 1, (int)(yalms / Footing.Stride));
        for (var i = 1; i <= most; i++)
        {
            if (Footing.Settle(solids, feet.Y, new Vector2(strides[i].X, strides[i].Z)) is not { } next)
            {
                return (Sight.Unknown, i);
            }

            if (solids.Touches(feet with { Y = feet.Y + Middle }, next with { Y = next.Y + Middle }, Radius))
            {
                return (Sight.Blocked, i);
            }

            feet = next;
        }

        return (Sight.Clear, most);
    }
}
