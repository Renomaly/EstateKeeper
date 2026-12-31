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

    // The sizes that tell how far something reaches into the way, from the widest on. vnavmesh's corners are a quarter of a
    // yalm off at most, so a path along a wall often brushes it, and the character slides on.
    private static readonly float[] Slimmer = [0.33f, 0.25f, 0.17f, 0.1f];

    /// <summary>Something a path meets.</summary>
    /// <param name="From">The number of the stride where it begins.</param>
    /// <param name="To">The number of the stride where it ends.</param>
    /// <param name="Worst">The number of the stride where the least room is left.</param>
    /// <param name="Free">The room left beside the middle of the path, in yalms: 0 when the path goes right through it.</param>
    public sealed record Meeting(int From, int To, int Worst, float Free)
    {
        /// <summary>Gets a value indicating whether the path goes right through it, and not just along it.</summary>
        public bool Through => Free <= 0;
    }

    /// <summary>What is along a whole path.</summary>
    /// <param name="Met">Everything it meets, in order.</param>
    /// <param name="Lost">The numbers of the strides without ground in sight.</param>
    public sealed record Along(IReadOnlyList<Meeting> Met, IReadOnlyList<int> Lost);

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
    /// <param name="least">The room to each side that is enough at a place; null when nothing may be touched.</param>
    /// <returns>What it saw, and the number of the stride where that is.</returns>
    public static (Sight Seen, int At) Look(ISolids solids, IReadOnlyList<Vector3> strides, float yalms, Func<Vector3, float>? least = null)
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

            if (least is not null ? Room(solids, feet, next) < least(next) : solids.Touches(feet with { Y = feet.Y + Middle }, next with { Y = next.Y + Middle }, Radius))
            {
                return (Sight.Blocked, i);
            }

            feet = next;
        }

        return (Sight.Clear, most);
    }

    /// <summary>Looks along a whole path and doesn't stop at the first thing.</summary>
    /// <param name="solids">What is solid.</param>
    /// <param name="strides">The way, from <see cref="Strides"/>.</param>
    /// <returns>All it meets, and where the ground is lost.</returns>
    public static Along Whole(ISolids solids, IReadOnlyList<Vector3> strides)
    {
        ArgumentNullException.ThrowIfNull(solids);
        ArgumentNullException.ThrowIfNull(strides);
        List<Meeting> met = [];
        List<int> lost = [];
        var feet = strides[0];
        for (var i = 1; i < strides.Count; i++)
        {
            if (Footing.Settle(solids, feet.Y, new Vector2(strides[i].X, strides[i].Z)) is not { } next)
            {
                // From here on by the path's own height.
                lost.Add(i);
                feet = strides[i];
                continue;
            }

            if (Room(solids, feet, next) is { } free)
            {
                if (met.Count > 0 && met[^1] is var last && last.To == i - 1)
                {
                    met[^1] = last with { To = i, Worst = free < last.Free ? i : last.Worst, Free = Math.Min(free, last.Free) };
                }
                else
                {
                    met.Add(new Meeting(i, i, i, free));
                }
            }

            feet = next;
        }

        return new Along(met, lost);
    }

    /// <summary>
    /// Gets the room left in the middle of one stride. Along a wall only the stride that comes up to it says so: what a ball
    /// is in when it starts doesn't show.
    /// </summary>
    /// <param name="solids">What is solid.</param>
    /// <param name="feet">Where the character stands.</param>
    /// <param name="next">Where it stands after the stride.</param>
    /// <returns>Null when nothing is in the way, else the room to each side, 0 when the middle isn't free either.</returns>
    public static float? Room(ISolids solids, Vector3 feet, Vector3 next)
    {
        ArgumentNullException.ThrowIfNull(solids);
        var (from, to) = (feet with { Y = feet.Y + Middle }, next with { Y = next.Y + Middle });

        // What the widest ball is already in doesn't show, so the slimmer ones are asked as well.
        var free = Radius;
        foreach (var size in Slimmer.Prepend(Radius))
        {
            // A slim ball at the middle would pass over a low fence, which the body meets with its lower side.
            var low = Footing.StepUp + size + 0.02f;
            if (solids.Touches(from, to, size) || (low < Middle - 0.1f && solids.Touches(feet with { Y = feet.Y + low }, next with { Y = next.Y + low }, size)))
            {
                free = Array.Find(Slimmer, s => s < size);
            }
        }

        return free < Radius ? free : null;
    }
}
