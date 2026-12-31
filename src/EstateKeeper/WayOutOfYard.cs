using System.Diagnostics;
using System.Numerics;
using EstateKeeper.Core.Travel;
using EstateKeeper.Shopping;

namespace EstateKeeper;

/// <summary>
/// Gets the character out of a plot's yard, to its gate. The game does it at once and for free with Move to Front Gate, so
/// that comes first: on foot a fence, a stable or the house can be in the way, and running into them again and again looks
/// odd to everyone there (Renomaly, 2026-12-28). On foot it looks for a whole way past everything that stands there first.
/// Without one, or when it can't see, it doesn't take a step. Plot travel and shopping runs use it, and anything else that
/// walks from a yard can.
/// </summary>
/// <param name="game">The game.</param>
/// <param name="tag">What the log lines begin with.</param>
internal sealed class WayOutOfYard(IShoppingGame game, string tag)
{
    // How long the game may take to move the character, on a slow server too, and how long it then stands before it goes on.
    private const long MoveMs = 4_000;
    private const long SettleMs = 500;

    // How long getting off a mount may take: the game refuses to move a rider.
    private const long DismountMs = 3_000;

    // How long looking for a way may take in one frame, and altogether.
    private const double LookMs = 3;
    private const long SearchMs = 15_000;

    // The game's collision can't be read for a frame now and then (DalamudQA, 2026-12-29).
    private const long UnseenMs = 3_000;

    // How often the way ahead is looked at while walking.
    private const long AgainMs = 200;

    // How often it sets off on foot: once more when something turned up in its way.
    private const int MostWays = 2;

    /// <summary>How close to the gate counts as standing at it.</summary>
    public const float GateRange = 1.5f;

    private bool begun;
    private bool mayWalk;
    private Vector3 gate;
    private (Vector3 From, long At)? asked;
    private long? movedAt;
    private (long From, long? At)? dismounting;
    private readonly WalkWatch watch = new();
    private bool onFoot;
    private int ways;
    private long searchedFrom;
    private long seenAt;
    private long lookedAt;
    private WaySearch? search;
    private FollowedWay? following;
    private Vector3? stayedAt;

    /// <summary>Gets a value indicating whether the character is on its way out.</summary>
    public bool UnderWay => dismounting is not null || asked is not null || onFoot;

    /// <summary>Gets a value indicating whether the character got to the gate.</summary>
    public bool AtGate { get; private set; }

    /// <summary>Forgets the way out: the next trip may need one again.</summary>
    public void Forget()
    {
        (begun, dismounting, asked, movedAt, AtGate, stayedAt) = (false, null, null, null, false, null);
        EndOnFoot();
    }

    /// <summary>
    /// Whether the character still stands where no way out was found. vnavmesh doesn't know yards: a path from there begins
    /// on the street and leads through the fence.
    /// </summary>
    /// <param name="me">Where the character is.</param>
    /// <returns>True when it's shut in.</returns>
    public bool ShutIn(Vector3 me) => !game.KnowsYards && stayedAt is { } at && Vector3.Distance(me, at) < 2f && game.PlotGate is not null;

    /// <summary>Whether the character stands in a yard, away from its gate, and the way out hasn't been tried yet.</summary>
    /// <param name="me">Where the character is.</param>
    /// <returns>True when there's a way out to try.</returns>
    public bool Needed(Vector3 me) =>
        !begun && game.PlotGate is { } to && Vector3.Distance(me, to) is > GateRange and < 80f;

    /// <summary>
    /// Sets off when the character stands in a yard. Only once until it's forgotten: from the same place it would end the
    /// same way.
    /// </summary>
    /// <param name="me">Where the character is.</param>
    /// <param name="walk">Whether to try on foot when the game doesn't move the character.</param>
    /// <returns>True when it's on its way.</returns>
    public bool Begin(Vector3 me, bool walk = true)
    {
        if (UnderWay || !Needed(me) || game.PlotGate is not { } to)
        {
            begun = true;
            return UnderWay;
        }

        (begun, gate, mayWalk) = (true, to, walk);
        game.StopWalking();
        if (game.Mounted)
        {
            dismounting = (game.Now, null);
            return true;
        }

        return Ask(me);
    }

    /// <summary>Goes on. Called every frame while it's under way.</summary>
    /// <param name="me">Where the character is.</param>
    /// <returns>True while it's still under way.</returns>
    public bool Tick(Vector3 me)
    {
        if (dismounting is { } off)
        {
            if (game.Mounted && game.Now - off.From < DismountMs)
            {
                if (off.At is not { } last || game.Now - last > 1_500)
                {
                    game.Dismount();
                    dismounting = (off.From, game.Now);
                }

                return true;
            }

            // Its feet touch the ground a moment later.
            if (off.At is { } gotOff && game.Now - gotOff < 1_000)
            {
                return true;
            }

            dismounting = null;
            return Ask(me);
        }

        if (asked is { } move)
        {
            return Moved(me, move.From, move.At);
        }

        if (!onFoot)
        {
            return false;
        }

        return following is { } way ? Follow(me, way) : Look(me);
    }

    private bool Ask(Vector3 me)
    {
        if (game.MoveToFrontGate())
        {
            Plugin.Log.Information($"{tag} in a yard, {Vector3.Distance(me, gate):0.0} yalms from its gate: Move to Front Gate");
            (asked, movedAt) = ((me, game.Now), null);
            return true;
        }

        return OnFoot(me);
    }

    private bool OnFoot(Vector3 me)
    {
        asked = null;
        if (!mayWalk)
        {
            return false;
        }

        (onFoot, ways, search, following) = (true, 0, null, null);
        (searchedFrom, seenAt) = (game.Now, game.Now);
        return Look(me);
    }

    private void EndOnFoot() => (onFoot, search, following) = (false, null, null);

    // Stands still until the whole way is known.
    private bool Look(Vector3 me)
    {
        if (game.Solids is not { } solids)
        {
            return game.Now - seenAt < UnseenMs || Stay(me, "can't see what stands around it");
        }

        seenAt = game.Now;
        search ??= new WaySearch(solids, me, gate);
        var from = Stopwatch.GetTimestamp();
        var found = search.Tick(() => Stopwatch.GetElapsedTime(from).TotalMilliseconds < LookMs);
        if (found is null && game.Now - searchedFrom < SearchMs)
        {
            return true;
        }

        var looked = $"after {search.Looked} places in {(game.Now - searchedFrom) / 1000f:0.0} s";
        if (found != true)
        {
            return Stay(me, $"{(found is null || search.Unfinished ? "found no way in time" : "there's no way out on foot")}, {looked}");
        }

        List<Vector3> way = [.. search.Way!];
        if (!game.WalkAlong([.. way]))
        {
            return Stay(me, "the walk was refused");
        }

        ways++;
        Plugin.Log.Information($"{tag} in a yard at {me}, {Vector3.Distance(me, gate):0.0} yalms from its gate: walks out {looked}, by {string.Join(" ", way.Select(w => $"{w.X:0.0},{w.Z:0.0}"))}");
        (search, following, lookedAt) = (null, new FollowedWay(solids, me, way), game.Now);
        watch.Begin(game.Now);
        return true;
    }

    private bool Follow(Vector3 me, FollowedWay way)
    {
        var left = Vector3.Distance(me, gate);
        if (left <= GateRange)
        {
            Plugin.Log.Information($"{tag} at the plot's gate");
            game.StopWalking();
            EndOnFoot();
            AtGate = true;
            return false;
        }

        if (watch.Stuck(me, left, game.Now, game.NavSearching) || game.NavHeld || !game.NavMoving)
        {
            // Something it couldn't see. Another look would lead there again.
            return Stay(me, "something it didn't see is in the way");
        }

        if (game.Now - lookedAt < AgainMs)
        {
            return true;
        }

        lookedAt = game.Now;
        if (game.Solids is null)
        {
            if (game.Now - seenAt < AgainMs * 3)
            {
                return true;
            }

            return Stay(me, "can't see what stands around it any more");
        }

        seenAt = game.Now;
        var sight = way.Look(me);
        if (sight == LookAhead.Sight.Clear)
        {
            return true;
        }

        var why = sight == LookAhead.Sight.Blocked ? "something new stands in the way" : "the ground ahead can't be seen";
        if (ways >= MostWays)
        {
            return Stay(me, why);
        }

        Plugin.Log.Information($"{tag} {why}, {left:0.0} yalms from the plot's gate: stops and looks for another way");
        game.StopWalking();
        (following, searchedFrom) = (null, game.Now);
        return true;
    }

    // Ends without a way out. The character stands still.
    private bool Stay(Vector3 me, string why)
    {
        Plugin.Log.Information($"{tag} in a yard at {me}, {Vector3.Distance(me, gate):0.0} yalms from its gate, it stays: {why}");
        game.StopWalking();
        EndOnFoot();
        stayedAt = me;
        return false;
    }

    private bool Moved(Vector3 me, Vector3 from, long at)
    {
        if (movedAt is null)
        {
            if (Vector3.Distance(me, from) > 1f)
            {
                movedAt = game.Now;
            }
            else if (game.Now - at > MoveMs)
            {
                Plugin.Log.Information($"{tag} Move to Front Gate didn't move the character");
                return OnFoot(me);
            }

            return true;
        }

        if (game.Now - movedAt < SettleMs)
        {
            return true;
        }

        var left = Vector3.Distance(me, gate);
        Plugin.Log.Information($"{tag} the game moved the character to {me}, {left:0.0} yalms from the plot's gate{(game.PlotGate is null ? ", off the plot" : string.Empty)}");
        if (left > GateRange && game.PlotGate is not null)
        {
            // Just inside the gate: the last steps are straight on.
            return OnFoot(me);
        }

        (asked, AtGate) = (null, true);
        return false;
    }
}
