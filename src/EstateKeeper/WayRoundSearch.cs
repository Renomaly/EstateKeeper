using System.Numerics;
using EstateKeeper.Core.Travel;

namespace EstateKeeper;

/// <summary>
/// Looks for a way past what a walk got stuck on, and walks it. vnavmesh is asked for paths through points beside the
/// character, and <see cref="WayRound"/> picks one of them. Plot travel and shopping runs both do.
/// </summary>
/// <param name="find">Asks vnavmesh for the path between two points, or gives null when it can't be asked.</param>
/// <param name="walk">Has vnavmesh go from point to point. False when it can't.</param>
/// <param name="leads">Whether a path gets to where the walk goes.</param>
internal sealed class WayRoundSearch(Func<Vector3, Vector3, Task<List<Vector3>>?> find, Func<List<Vector3>, bool> walk, Func<IReadOnlyList<Vector3>, Vector3, bool> leads)
{
    // vnavmesh answers all of them within a few frames.
    private const long AnswerMs = 5_000;

    private readonly List<Vector3> blocked = [];
    private Task<List<Vector3>>? path;
    private List<(float Turn, Vector3 Through, Task<List<Vector3>> There, Task<List<Vector3>> Onward)>? ways;
    private List<Vector3>? walking;
    private Vector3 from;
    private Vector3 goal;
    private long askedAt;
    private float side;
    private float left;
    private int tries;

    /// <summary>Gets a value indicating whether it's waiting for vnavmesh's answers.</summary>
    public bool Looking => path is not null;

    /// <summary>Gets a value indicating whether the character is on a way round.</summary>
    public bool Walking => walking is not null;

    /// <summary>Gets a value indicating whether it has tried enough at one place.</summary>
    public bool GaveUp { get; private set; }

    /// <summary>Forgets everything: another walk begins.</summary>
    public void Forget()
    {
        blocked.Clear();
        (path, ways, walking) = (null, null, null);
        (side, left, tries, GaveUp) = (0, float.MaxValue, 0, false);
    }

    /// <summary>Notes that the character is on vnavmesh's own path again.</summary>
    public void Rejoin() => walking = null;

    /// <summary>Starts looking for a way from where the character got stuck. False when vnavmesh can't be asked.</summary>
    public bool Look(Vector3 me, Vector3 to, long now)
    {
        (from, goal, askedAt, ways) = (me, to, now, null);
        path = find(me, to);
        return Looking;
    }

    /// <summary>Goes on looking: null while it waits, true once the character walks round, false when there's no way.</summary>
    public bool? Tick(long now)
    {
        if (path is null)
        {
            return false;
        }

        if (now - askedAt > AnswerMs)
        {
            return End("vnavmesh didn't answer");
        }

        if (!path.IsCompleted)
        {
            return null;
        }

        if (Answer(path) is not { Count: > 0 } plain)
        {
            return End("vnavmesh knows no path");
        }

        if (ways is null)
        {
            // Off the ground it set out on, such as down a bank: no detour leads back up.
            if (!leads(plain, goal))
            {
                GaveUp = true;
                return End("vnavmesh knows no way there from here");
            }

            // Something else than before is in the way once the character has got on for a while.
            var length = WayRound.Length(plain);
            if (length < left - 8)
            {
                (tries, side) = (0, 0);
            }

            left = Math.Min(left, length);
            if (WayRound.Blocked(from, walking ?? plain) is { } spot)
            {
                blocked.Add(spot);
            }

            if (tries == WayRound.MostTries)
            {
                GaveUp = true;
                return End($"{tries} ways tried");
            }

            Ask(plain, now);
            return null;
        }

        if (ways.Exists(w => !w.There.IsCompleted || !w.Onward.IsCompleted))
        {
            return null;
        }

        var best = WayRound.Best(goal, plain, blocked, side, ways.Select(w => new WayThrough(w.Turn, w.Through, Answer(w.There), Answer(w.Onward))));
        if (best is not { } way)
        {
            // What's in the way is wider than that.
            tries = WayRound.Wider(tries);
            if (tries == WayRound.MostTries)
            {
                GaveUp = true;
                return End("no way round");
            }

            Ask(plain, now);
            return null;
        }

        tries++;
        side = way.Turn;
        walking = [.. way.There, .. way.Onward];
        Plugin.Log.Information($"[way round] try {tries}: {way.Turn:0} degrees off, through {way.Through}, {WayRound.Length(walking):0} yalms (vnavmesh's own path: {left:0} yalms, {string.Join(" ", plain.Take(5))})");
        (path, ways) = (null, null);
        return walk([.. walking]);
    }

    // Asks for the ways through the points about the character.
    private void Ask(List<Vector3> plain, long now)
    {
        askedAt = now;
        ways = [];
        foreach (var (turn, through) in WayRound.Points(from, plain, tries))
        {
            if (find(from, through) is { } there && find(through, goal) is { } onward)
            {
                ways.Add((turn, through, there, onward));
            }
        }
    }

    private bool End(string why)
    {
        Plugin.Log.Information($"[way round] {why}, at {from}");
        (path, ways) = (null, null);
        return false;
    }

    private static List<Vector3> Answer(Task<List<Vector3>> asked)
    {
        if (asked.IsCompletedSuccessfully)
        {
            return asked.Result;
        }

        // Reading the exception marks it as seen.
        Plugin.Log.Debug(asked.Exception, "vnavmesh couldn't look for a path");
        return [];
    }
}
