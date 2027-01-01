using System.Numerics;

namespace EstateKeeper.Core.Travel;

/// <summary>
/// Walks vnavmesh's path along a street and looks ahead on it. vnavmesh doesn't know what players have placed, or a gate or a
/// post here and there, and its path leads right into them. So the character stands still until the first stretch is free or a
/// way round is found, and stops before it touches something new. Without a way round it doesn't go on.
/// </summary>
/// <param name="path">vnavmesh's path to where the walk goes.</param>
/// <param name="goal">Where the walk goes.</param>
/// <param name="range">How near is near enough.</param>
public sealed class StreetWalk(IReadOnlyList<Vector3> path, Vector3 goal, float range)
{
    // How far it looks along the path before it sets off.
    private const float FirstLook = 40f;

    // Half the body and a little to slide on. With a third of a yalm the character caught on a garden piece (DalamudQA,
    // 2026-12-31).
    private const float Enough = LookAhead.Radius;

    // vnavmesh's own corners can leave this little beside a wall. It's enough only where there's no better way.
    private const float Least = 0.25f;

    // How far around a place where that is enough, and around where the character sets off, since it may lean on something there.
    private const float Around = 1.2f;

    // How far it looks while it walks: what it covers in this time, and never less than on foot.
    private const float AheadSeconds = 0.6f;
    private const float LeastAhead = 3f;
    private const float MostAhead = 12f;

    // vnavmesh ends a walk this far before its last corner, so that one is a little nearer than need be.
    private const float Short = 0.3f;

    private const long AgainMs = 200;

    // The collision can't be read on some frames, and right after a load for longer.
    private const long UnseenMs = 600;
    private const long GiveUpUnseenMs = 5_000;
    private const long SearchMs = 10_000;

    // How far before and behind what's in the way a way round leaves and joins the path.
    private const int Before = 4;
    private const int Behind = 3;

    // How much farther along the path to look for a place to join it again.
    private const int MostBehind = 60;

    // How much longer than the straight line a way round may be, each time it looks. A small one is found quickly, and that
    // there is none too.
    private static readonly float[] Detours = [6, 6, 8, 12, 20, 30];

    // After so many of them it takes the little room there is. Each looks for a place to join the path a little farther along,
    // and with only two it squeezed past a garden piece and caught on it, though there was a way round (DalamudQA, 2026-12-31).
    private const int BeforeSqueezing = 4;
    private const int MostRounds = 12;
    // So often it stops at one place before it leaves it.
    private const int MostStops = 4;
    private const float OnePlace = 10f;

    // This near to the end of the walk another free place there is looked for.
    private const float AroundGoal = 30f;
    private const int MostBumps = 3;

    private readonly List<Vector3> bumps = [];
    private List<Vector3> way = [.. path];
    private readonly List<Vector3> squeezed = [];
    private FollowedWay? following;
    private Vector3 lookingFrom;
    private long lookingSince = -1;
    private long seenAt = -1;
    private long lookedAt;
    private (Vector3 At, long Now)? was;
    private float speed;
    private int rounds;
    private int stops;
    private Vector3? stopped;

    // The path cut into strides, how far it's been looked at, and what was met.
    private List<(Vector3 At, int Corner)>? strides;
    private readonly List<Vector3> grounds = [];
    private int at;
    private Vector3 feet;
    private int? met;
    private bool squeezes;
    private int free;
    private WaySearch? search;
    private int joins;
    private int searches;
    private bool toGoal;
    private int leaves;

    /// <summary>What to have the character do.</summary>
    public enum Do
    {
        /// <summary>Nothing new: it stands and looks, or it walks.</summary>
        Wait,

        /// <summary>Walk <see cref="Way"/>.</summary>
        Go,

        /// <summary>Stand still.</summary>
        Stop,

        /// <summary>Stand still for good: <see cref="Why"/> says what for.</summary>
        GiveUp,
    }

    /// <summary>Gets the corners still to come.</summary>
    public IReadOnlyList<Vector3> Way => way;

    /// <summary>Gets a value indicating whether the character is walking, and not standing still to look.</summary>
    public bool Walking => following is not null;

    /// <summary>Gets why it stopped or changed its way last, for the log.</summary>
    public string Why { get; private set; } = string.Empty;

    /// <summary>Gets how many ways round it has found.</summary>
    public int Rounds => rounds;

    /// <summary>Gets how many tight places it goes through, for want of a better way.</summary>
    public int Squeezes { get; private set; }

    /// <summary>Goes on. Called every frame.</summary>
    /// <param name="me">Where the character is.</param>
    /// <param name="now">The time in milliseconds.</param>
    /// <param name="seen">What is solid, or null when that can't be seen right now.</param>
    /// <param name="stuck">Whether the character doesn't get on though it should.</param>
    /// <param name="goOn">Whether there's time for another look.</param>
    /// <returns>What to do.</returns>
    public Do Tick(Vector3 me, long now, ISolids? seen, bool stuck, Func<bool> goOn)
    {
        ArgumentNullException.ThrowIfNull(goOn);
        if (seen is not null || seenAt < 0)
        {
            seenAt = now;
        }

        var solids = seen is null || bumps.Count == 0 ? seen : new BumpedInto(seen, bumps);
        return following is { } on ? Follow(on, me, now, solids, stuck) : Look(me, now, solids, goOn);
    }

    private static float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();

    private Do Follow(FollowedWay on, Vector3 me, long now, ISolids? solids, bool stuck)
    {
        if (stuck)
        {
            on.Look(me, 0);
            if (bumps.Count == MostBumps)
            {
                return GiveUp("it keeps getting stuck");
            }

            var ahead = on.Left[0] - me;
            bumps.Add(Flat(ahead) > 0.1f ? me + (new Vector3(ahead.X, 0, ahead.Z) / Flat(ahead) * 0.9f) : me);
            return Halt(on, me, "it got stuck");
        }

        if (now - lookedAt < AgainMs)
        {
            return Do.Wait;
        }

        if (was is { } before && now > before.Now)
        {
            speed = Flat(me - before.At) / (now - before.Now) * 1000;
        }

        (was, lookedAt) = ((me, now), now);
        if (solids is null)
        {
            return now - seenAt < UnseenMs ? Do.Wait : Halt(on, me, "it can't see what stands around it");
        }

        return on.Look(me, Math.Clamp((speed * AheadSeconds) + 1, LeastAhead, MostAhead), Room) switch
        {
            LookAhead.Sight.Blocked => Halt(on, me, "something is in the way"),
            LookAhead.Sight.Unknown => Halt(on, me, "the ground ahead can't be seen"),
            _ => Do.Wait,
        };
    }

    private Do Halt(FollowedWay on, Vector3 me, string why)
    {
        stops = stopped is { } last && Vector3.Distance(me, last) < OnePlace ? stops + 1 : 1;
        (way, following, Why, stopped) = ([.. on.Left], null, why, me);
        Again();
        lookingSince = -1;
        return stops > MostStops ? GiveUp(why) : Do.Stop;
    }

    private Do GiveUp(string why)
    {
        Why = why;
        return Do.GiveUp;
    }

    private void Again() => (strides, met, search) = (null, null, null);

    // Stands still until the first stretch is free, or a way round is known.
    private Do Look(Vector3 me, long now, ISolids? solids, Func<bool> goOn)
    {
        if (lookingSince < 0)
        {
            (lookingSince, seenAt) = (now, now);
        }

        if (solids is null)
        {
            return now - seenAt < GiveUpUnseenMs ? Do.Wait : GiveUp("it can't see what stands around it");
        }

        // It slides a little after it's stopped.
        if (strides is null || Vector3.Distance(me, lookingFrom) > 0.2f)
        {
            Again();
            Cut(me);
        }

        if (now - lookingSince > SearchMs)
        {
            return GiveUp("it found no way round in time");
        }

        while (goOn())
        {
            if (search is not null)
            {
                if (search.Tick(goOn) is not { } found)
                {
                    return Do.Wait;
                }

                if (found)
                {
                    if (++rounds > MostRounds)
                    {
                        return GiveUp("too much is in the way");
                    }

                    var corner = strides![joins].Corner;
                    way = [.. WayTo(leaves), .. search.Way!, .. toGoal ? [] : way.Skip(corner)];
                    Why = $"round something at {strides[met!.Value].At.X:0.0},{strides[met.Value].At.Z:0.0}";
                    Again();
                    Cut(me);
                }
                else if (squeezes && (toGoal || searches + 1 >= BeforeSqueezing))
                {
                    // Nothing better, but there's some room, as beside a wall it brushes.
                    Squeezes++;
                    squeezed.AddRange(strides!.Skip(met!.Value).Take(at - met.Value + 1).Select(s => s.At));
                    Again();
                    Cut(me);
                }
                else if (!toGoal && ++searches < Detours.Length && at < strides!.Count - 1)
                {
                    // Where it would join the path again can be shut in too, so it looks farther along.
                    (search, free) = (null, 0);
                    at++;
                }
                else if (!toGoal && Flat(strides![^1].At - grounds[^1]) < AroundGoal)
                {
                    // What stands there may be right where the walk ends. Any free place near enough does.
                    SearchGoal(solids);
                }
                else
                {
                    return GiveUp("there's no way round what is in the way");
                }

                continue;
            }

            if (at >= strides!.Count || (met is null && at * Footing.Stride > FirstLook))
            {
                if (met is not null)
                {
                    SearchGoal(solids);
                    continue;
                }

                return Set(me, now, solids);
            }

            var feetNow = feet;
            if (Footing.Settle(solids, feet.Y, Ground(strides[at].At)) is not { } next)
            {
                // A place without ground is gone round like anything else. Behind it the path says about how high the ground is.
                (met, squeezes, free) = (met ?? at, false, 0);
                feet = solids.Ground(strides[at].At with { Y = strides[at].At.Y + 2 }, 4) ?? strides[at].At;
                at++;
                continue;
            }

            var room = LookAhead.Room(solids, feetNow, next);
            feet = next;
            if (met is null)
            {
                grounds.Add(next);
            }

            if (room < Room(next))
            {
                (met, squeezes, free) = (met ?? at, (met is null || squeezes) && room >= Least, 0);
            }
            else if (met is not null && ++free >= Behind && !Footing.Inside(solids, next))
            {
                Search(solids);
                continue;
            }

            if (met is { } first && at - first > MostBehind)
            {
                return GiveUp("there's no end to what is in the way");
            }

            at++;
        }

        return Do.Wait;
    }

    // The room to each side that is enough at a place.
    private float Room(Vector3 place) =>
        (following is null && Flat(place - lookingFrom) < Around) || squeezed.Exists(s => Flat(place - s) < Around) ? Least : Enough;

    private void SearchGoal(ISolids solids)
    {
        (toGoal, leaves, joins) = (true, Math.Max(0, met!.Value - (Before * 2)), strides!.Count - 1);
        search = new WaySearch(solids, grounds[leaves], goal, Flat(goal - grounds[leaves]) + Detours[^1], Math.Max(range - Short, 0.6f));
    }

    private void Search(ISolids solids)
    {
        leaves = Math.Max(0, met!.Value - (Before * (searches + 1)));
        joins = Math.Min(at, strides!.Count - 1);
        var (from, to) = (grounds[leaves], feet);
        search = new WaySearch(solids, from, to, Flat(to - from) + Detours[searches]);
    }

    // The corners up to a stride, and the stride itself.
    private IEnumerable<Vector3> WayTo(int stride) =>
        stride == 0 ? [] : [.. way.Take(strides![stride].Corner), grounds[stride]];

    private Do Set(Vector3 me, long now, ISolids solids)
    {
        following = new FollowedWay(solids, me, way);
        (lookedAt, was, speed) = (now, null, 0);
        return Do.Go;
    }

    private void Cut(Vector3 me)
    {
        // Within range of where it goes the walk is over, so what stands there isn't in the way.
        lookingFrom = me;
        strides = [(me, 0)];
        var from = me;
        for (var corner = 0; corner < way.Count; corner++)
        {
            foreach (var stride in LookAhead.Strides(from, [way[corner]]).Skip(1))
            {
                strides.Add((stride, corner));
                if (Vector3.Distance(stride, goal) <= Math.Max(range - Short, Short))
                {
                    way = [.. way.Take(corner), stride];
                    break;
                }
            }

            from = way[corner];
        }

        grounds.Clear();
        grounds.Add(me);

        (at, feet, met, free, search, searches, toGoal) = (1, me, null, 0, null, 0, false);
    }

    private static Vector2 Ground(Vector3 place) => new(place.X, place.Z);
}
