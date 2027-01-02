using System.Numerics;

namespace EstateKeeper.Core.Travel;

/// <summary>
/// The way to something in a yard or a room, such as a garden patch. vnavmesh's mesh leaves yards out and knows none of the
/// furnishings, so a whole way past everything solid is looked for before the first step, and the next few yalms again and
/// again while the character walks it. Without a way, or when it can't see, the character stays where it is: it never pushes at
/// things (Renomaly, 2026-12-28).
/// </summary>
/// <param name="goal">Where to go.</param>
/// <param name="enough">How near to it will do, in yalms.</param>
/// <param name="better">How near is better, the best first. Only a few yalms more are walked for that.</param>
public sealed class YardWalk(Vector3 goal, float enough, IReadOnlyList<float> better)
{
    /// <summary>How long looking for a way may take altogether, in milliseconds.</summary>
    public const long SearchMs = 8_000;

    // The game's collision can't be read for a frame now and then (DalamudQA, 2026-12-29).
    private const long UnseenMs = 3_000;
    private const long UnseenWalkingMs = 600;

    // How often the way ahead is looked at while walking.
    private const long AgainMs = 200;

    // How often it sets off: once more when something turned up in its way.
    private const int MostWays = 2;

    // No way through a yard is longer than this, in yalms.
    private const float Longest = 90;

    // How many yalms more it may take to get closer than is enough.
    private const float Closer = 10;

    // This near to the end of its way it's there. vnavmesh ends a walk a quarter of a yalm before it.
    private const float There = 0.35f;

    private WaySearch? search;
    private FollowedWay? following;
    private Vector3 end;
    private int closer;
    private List<Vector3>? found;
    private int ways;
    private long? lookingFrom;
    private long seenAt;
    private long lookedAt;

    /// <summary>What the character does next.</summary>
    public enum Do
    {
        /// <summary>It stands still while a way is looked for.</summary>
        Wait,

        /// <summary>It sets off along <see cref="Way"/>.</summary>
        SetOff,

        /// <summary>It goes on walking.</summary>
        GoOn,

        /// <summary>It stops, because something turned up ahead. Another way is looked for.</summary>
        Stop,

        /// <summary>It's there.</summary>
        Arrived,

        /// <summary>It stays where it is: <see cref="Why"/>.</summary>
        GiveUp,
    }

    /// <summary>Gets the corners of the way it takes.</summary>
    public IReadOnlyList<Vector3> Way { get; private set; } = [];

    /// <summary>Gets a value indicating whether it's walking.</summary>
    public bool Walking => following is not null;

    /// <summary>Gets why it gave up, or stopped last.</summary>
    public string Why { get; private set; } = string.Empty;

    /// <summary>Goes on. Called every frame until it's there or gives up.</summary>
    /// <param name="me">Where the character is.</param>
    /// <param name="now">The time in milliseconds.</param>
    /// <param name="solids">What is solid, or null while that can't be seen.</param>
    /// <param name="stuck">Whether the character isn't getting on, or stands still though it should walk.</param>
    /// <param name="goOn">Whether there's time for another look in this frame.</param>
    /// <returns>What the character does.</returns>
    public Do Tick(Vector3 me, long now, ISolids? solids, bool stuck, Func<bool> goOn)
    {
        if (lookingFrom is null)
        {
            (lookingFrom, seenAt) = (now, now);
        }

        return following is { } way ? Follow(way, me, now, solids, stuck) : Look(me, now, solids, goOn);
    }

    private Do Look(Vector3 me, long now, ISolids? solids, Func<bool> goOn)
    {
        if (solids is null)
        {
            return now - seenAt < UnseenMs ? Do.Wait : Stay("can't see what stands around it");
        }

        seenAt = now;
        search ??= found is null ? new WaySearch(solids, me, goal, Longest, enough) : new WaySearch(solids, found.Count > 0 ? found[^1] : me, goal, Closer, better[closer]);
        var (done, late) = (search.Tick(goOn), now - lookingFrom >= SearchMs);
        if (done is null && !late)
        {
            return Do.Wait;
        }

        if (found is null)
        {
            if (done != true)
            {
                return Stay(done is null || search.Unfinished ? "found no way in time" : "no way leads there");
            }

            (found, search) = ([.. search.Way!], null);
            if (better.Count > 0 && !late)
            {
                return Do.Wait;
            }
        }
        else if (done == true && Joins(solids, found.Count > 1 ? found[^2] : me, found.Count > 0 ? found[^1] : me, search.Way!))
        {
            found.AddRange(search.Way!);
        }
        else if (!late && ++closer < better.Count)
        {
            search = null;
            return Do.Wait;
        }

        (Way, found, search) = (found, null, null);
        if (Way.Count == 0)
        {
            return Do.Arrived;
        }

        (following, end, lookedAt) = (new FollowedWay(solids, me, Way), Way[^1], now);
        ways++;
        return Do.SetOff;
    }

    private Do Follow(FollowedWay way, Vector3 me, long now, ISolids? solids, bool stuck)
    {
        if (Flat(me - end) <= There)
        {
            following = null;
            return Do.Arrived;
        }

        if (stuck)
        {
            // Something it couldn't see. Another look would lead there again.
            return Stay("something it didn't see is in the way");
        }

        if (now - lookedAt < AgainMs)
        {
            return Do.GoOn;
        }

        lookedAt = now;
        if (solids is null)
        {
            return now - seenAt < UnseenWalkingMs ? Do.GoOn : Stay("can't see what stands around it any more");
        }

        seenAt = now;
        var sight = way.Look(me);
        if (sight == LookAhead.Sight.Clear)
        {
            return Do.GoOn;
        }

        var why = sight == LookAhead.Sight.Blocked ? "something new stands in the way" : "the ground ahead can't be seen";
        if (ways >= MostWays)
        {
            return Stay(why);
        }

        (following, lookingFrom, closer, Why) = (null, now, 0, why);
        return Do.Stop;
    }

    // The steps closer were looked for as if the character stood still where they begin, where it may lean on something. It
    // comes by there walking, and turns a quarter of a yalm before it, so every leg needs the body's full room.
    private static bool Joins(ISolids solids, Vector3 before, Vector3 from, IReadOnlyList<Vector3> on)
    {
        var turns = Flat(before - from) > 0.5f ? from + (Vector3.Normalize(before - from) * 0.25f) : from;
        var at = Footing.Settle(solids, from.Y, new(turns.X, turns.Z)) ?? from;
        foreach (var corner in on)
        {
            if (Footing.Line(solids, at, corner, Footing.Body) is null)
            {
                return false;
            }

            at = corner;
        }

        return true;
    }

    private Do Stay(string why)
    {
        (following, search, found, Why) = (null, null, null, why);
        return Do.GiveUp;
    }

    private static float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();
}
