using System.Numerics;

namespace EstateKeeper.Core.Travel;

/// <summary>What is solid around the character: walls, ground, fences, and what players have placed.</summary>
public interface ISolids
{
    /// <summary>Gets the ground straight below a place, or null when there's none that can be stood on.</summary>
    /// <param name="above">The place to look down from.</param>
    /// <param name="down">How far down, in yalms.</param>
    /// <returns>The ground.</returns>
    Vector3? Ground(Vector3 above, float down);

    /// <summary>Whether a ball going from one place to another touches something.</summary>
    /// <param name="from">Where its middle starts.</param>
    /// <param name="to">Where its middle ends.</param>
    /// <param name="radius">How big it is.</param>
    /// <returns>True when something is in the way.</returns>
    bool Touches(Vector3 from, Vector3 to, float radius);
}

/// <summary>
/// Where a character can walk. It's about a yalm wide, steps up half a yalm without jumping, and walks slopes up to some 55
/// degrees (the sizes MappingTheRealm walks with, 2026-12-28).
/// </summary>
public static class Footing
{
    /// <summary>Half the character's width.</summary>
    public const float Body = 0.5f;

    /// <summary>The least it fits through, and that only just.</summary>
    public const float Fits = 0.48f;

    /// <summary>The room it has while it leans against something.</summary>
    public const float Leans = 0.4f;

    /// <summary>The highest step it takes.</summary>
    public const float StepUp = 0.51f;

    // How much it goes up or down for each yalm on the steepest slope it walks.
    private const float Steepest = 1.5f;

    private const float Thin = 0.1f;

    // How far the ground halfway is from an even slope at a ledge.
    private const float Ledge = 0.1f;

    /// <summary>How far apart the places on a way are that are looked at.</summary>
    public const float Stride = 0.5f;

    /// <summary>Takes one stride, half a yalm or a little more.</summary>
    /// <param name="solids">What is solid.</param>
    /// <param name="feet">Where the character stands.</param>
    /// <param name="to">Where to, on the ground plane (x, z).</param>
    /// <param name="radius">Half the width to keep free.</param>
    /// <returns>Where it stands then, or null when it can't go there.</returns>
    public static Vector3? Step(ISolids solids, Vector3 feet, Vector2 to, float radius)
    {
        ArgumentNullException.ThrowIfNull(solids);

        // The place halfway tells a slope from a ledge that is too high.
        var from = new Vector2(feet.X, feet.Z);
        if (Settle(solids, feet.Y, (from + to) / 2) is not { } half || Settle(solids, half.Y, to) is not { } there)
        {
            return null;
        }

        if (MathF.Abs(there.Y - feet.Y) > Math.Max(StepUp, Steepest * Vector2.Distance(from, to)) + 0.02f)
        {
            return null;
        }

        // Over a ledge the body is low as soon as it leaves the upper side, or until it's on it, not halfway as on a slope.
        var low = Math.Min(feet.Y, there.Y);
        if (MathF.Abs(half.Y - ((feet.Y + there.Y) / 2)) > Ledge
            && Touches(solids, feet with { Y = low }, there with { Y = low }, Math.Min(radius, Body)))
        {
            return null;
        }

        return Touches(solids, feet, there, radius) ? null : there;
    }

    /// <summary>Walks a straight line.</summary>
    /// <param name="solids">What is solid.</param>
    /// <param name="feet">Where the character stands.</param>
    /// <param name="to">Where to.</param>
    /// <param name="radius">Half the width to keep free.</param>
    /// <returns>Where it stands at the end, or null when something is in the way.</returns>
    public static Vector3? Line(ISolids solids, Vector3 feet, Vector3 to, float radius)
    {
        Vector2 start = new(feet.X, feet.Z), end = new(to.X, to.Z);
        var strides = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(start, end) / Stride));
        for (var i = 1; i <= strides; i++)
        {
            if (Step(solids, feet, Vector2.Lerp(start, end, i / (float)strides), radius) is not { } next)
            {
                return null;
            }

            feet = next;
        }

        return feet;
    }

    /// <summary>
    /// Whether a place is inside something, such as a house. From there nothing seems to be in the way, since what a look starts
    /// in isn't noticed; coming from outside it is.
    /// </summary>
    /// <param name="solids">What is solid.</param>
    /// <param name="feet">The place, on the ground.</param>
    /// <returns>True when it is.</returns>
    public static bool Inside(ISolids solids, Vector3 feet)
    {
        ArgumentNullException.ThrowIfNull(solids);
        var chest = feet with { Y = feet.Y + 1 };
        foreach (var far in new[] { 2f, 4f, 6f, 8f, 12f })
        {
            foreach (var way in new Vector3[] { new(1, 0, 0), new(-1, 0, 0), new(0, 0, 1), new(0, 0, -1) })
            {
                var outside = chest + (way * far);
                if (solids.Touches(outside, chest, Thin) && !solids.Touches(chest, outside, Thin))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Gets the ground at a place, a step up or down from here at most.</summary>
    /// <param name="solids">What is solid.</param>
    /// <param name="height">The height it stands at now.</param>
    /// <param name="to">The place on the ground plane (x, z).</param>
    /// <returns>The ground, or null when there's none.</returns>
    public static Vector3? Settle(ISolids solids, float height, Vector2 to)
    {
        ArgumentNullException.ThrowIfNull(solids);

        // What is too high to step on can hide the ground beneath it here, but the body touches its side.
        return solids.Ground(new Vector3(to.X, height + StepUp + 0.01f, to.Y), (2 * StepUp) + 0.02f);
    }

    // The game doesn't notice what the ball is in already when it starts, so where it stands with less room than asked for,
    // smaller balls still say what the body would walk into. The thinnest is there for a character that already
    // leans against a house: without it the way straight through the house looked free.
    private static bool Touches(ISolids solids, Vector3 feet, Vector3 there, float radius) =>
        solids.Touches(Middle(feet, radius), Middle(there, radius), radius)
        || (radius > Fits && solids.Touches(Middle(feet, Fits), Middle(there, Fits), Fits))
        || (radius > Leans && solids.Touches(Middle(feet, Leans), Middle(there, Leans), Leans))
        || solids.Touches(Middle(feet, Leans), Middle(there, Leans), Thin);

    // The ball of the body begins above what can be stepped on.
    private static Vector3 Middle(Vector3 feet, float radius) => feet with { Y = feet.Y + StepUp + radius + 0.02f };
}
