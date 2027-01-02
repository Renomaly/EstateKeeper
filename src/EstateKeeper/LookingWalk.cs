using System.Diagnostics;
using System.Numerics;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Travel;
using EstateKeeper.Shopping;

namespace EstateKeeper;

/// <summary>
/// Walks through a housing district with <see cref="StreetWalk"/>, which stops before the character touches something
/// (Renomaly, 2026-12-28: the second test character ran into too many obstacles). Plot travel, the trip to a bell and shopping
/// runs all walk with it. Only for where <see cref="IShoppingGame.LooksAhead"/> says so.
/// </summary>
/// <param name="game">The game.</param>
/// <param name="tag">What the log lines begin with.</param>
/// <param name="walk">Has the character go from point to point; false when that's refused.</param>
internal sealed class LookingWalk(IShoppingGame game, string tag, Func<List<Vector3>, bool> walk)
{
    // How long it may look each frame.
    private const double LookMs = 5;
    private const long AnswerMs = 5_000;

    private readonly WalkWatch watch = new();
    private StreetWalk? street;
    private Vector3 goal;
    private Task<List<Vector3>>? path;
    private long askedAt;

    /// <summary>Gets a value indicating whether a walk is under way, so the character is where it left it.</summary>
    public bool UnderWay => street is not null || path is not null;

    /// <summary>Forgets the walk: another one begins, or it was stopped.</summary>
    public void Forget() => (street, path) = (null, null);

    /// <summary>Goes on walking to a place. Called every frame until the character is there.</summary>
    /// <param name="me">Where the character is.</param>
    /// <param name="target">Where it goes.</param>
    /// <param name="range">How near is near enough.</param>
    /// <param name="what">What to call it in the log.</param>
    /// <param name="known">vnavmesh's path there, when it's known already.</param>
    /// <param name="mounting">Calls a mount once there is a path, and says whether it's still arriving.</param>
    /// <returns>False once it doesn't go on: the character stands still then.</returns>
    public bool Tick(Vector3 me, Vector3 target, float range, string what, List<Vector3>? known = null, Func<bool>? mounting = null)
    {
        var now = game.Now;
        if (UnderWay && Vector3.Distance(target, goal) > 1f)
        {
            game.StopWalking();
            Forget();
        }

        goal = UnderWay ? goal : target;
        if (street is null)
        {
            if ((known is null ? Path(me, now) : known) is not { } way)
            {
                return true;
            }

            if (way.Count == 0)
            {
                return End(me, what, "there's no path to look along");
            }

            // vnavmesh leads as near as it can and adds the goal: that last leg goes through anything.
            if (!WardFerry.LeadsTo(way, target))
            {
                return End(me, what, "the path doesn't get there");
            }

            if (mounting?.Invoke() == true)
            {
                return true;
            }

            (street, path) = (new StreetWalk(way, target, range), null);
        }

        var left = Vector3.Distance(me, target);
        var stuck = street.Walking && (game.NavHeld || !game.NavMoving || watch.Stuck(me, left, now, game.NavSearching));
        var from = Stopwatch.GetTimestamp();
        switch (street.Tick(me, now, game.Solids, stuck, () => Stopwatch.GetElapsedTime(from).TotalMilliseconds < LookMs))
        {
            case StreetWalk.Do.Go:
                if (!walk([.. street.Way]))
                {
                    return End(me, what, "the walk was refused");
                }

                watch.Begin(now);
                Plugin.Log.Information($"{tag} sets off to {what}, {left:0.0} yalms, {street.Rounds} ways round and {street.Squeezes} tight places so far, by {string.Join(" ", street.Way.Select(w => $"{w.X:0.0},{w.Z:0.0}"))}");
                break;
            case StreetWalk.Do.Stop:
                game.StopWalking();
                Plugin.Log.Information($"{tag} stops at {me}, {left:0.0} yalms from {what}: {street.Why}{(stuck ? Beside(me) : string.Empty)}");
                break;
            case StreetWalk.Do.GiveUp:
                return End(me, what, street.Why);
        }

        return true;
    }

    // What the character stands against, for the log.
    private static string Beside(Vector3 me)
    {
#if !QA_BUILD
        // Many garden pieces are lower than its middle, so it looks just above a step first.
        for (var turn = 0; turn < 16; turn++)
        {
            var middle = me with { Y = me.Y + (turn < 8 ? Footing.StepUp + 0.22f : LookAhead.Middle) };
            var (sin, cos) = MathF.SinCos(turn * MathF.PI / 4);
            if (GameSolids.WhatIs(middle, middle + new Vector3(sin, 0, cos), 0.2f) is { } thing)
            {
                return $", beside {thing}";
            }
        }
#endif
        return string.Empty;
    }

    // vnavmesh's path from here: null while it's looking, and empty when there is none.
    private List<Vector3>? Path(Vector3 me, long now)
    {
        if (path is null)
        {
            (path, askedAt) = (game.FindPath(me, goal), now);
        }

        if (path is null)
        {
            return [];
        }

        if (!path.IsCompleted)
        {
            return now - askedAt < AnswerMs ? null : [];
        }

        if (path.IsCompletedSuccessfully)
        {
            return path.Result;
        }

        // Reading the exception marks it as seen.
        Plugin.Log.Debug(path.Exception, $"{tag} vnavmesh couldn't look for a path");
        return [];
    }

    private bool End(Vector3 me, string what, string why)
    {
        Plugin.Log.Information($"{tag} doesn't go on at {me}, {Vector3.Distance(me, goal):0.0} yalms from {what}: {why}");
        game.StopWalking();
        Forget();
        return false;
    }
}
