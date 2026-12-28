using System.Numerics;
using EstateKeeper.Core.Travel;
using EstateKeeper.Shopping;

namespace EstateKeeper;

/// <summary>
/// Gets the character out of a plot's yard, to its gate. The game does it at once and for free with Move to Front Gate, so
/// that comes first: on foot a fence, a stable or the house can be in the way, and running into them again and again looks
/// odd to everyone there (Renomaly, 2026-12-28). On foot, <see cref="YardExit"/> says where to go. Plot travel and shopping
/// runs use it, and anything else that walks from a yard can.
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

    private bool begun;
    private bool mayWalk;
    private Vector3 gate;
    private (Vector3 From, long At)? asked;
    private long? movedAt;
    private (long From, long? At)? dismounting;
    private YardExit? onFoot;

    /// <summary>Gets a value indicating whether the character is on its way out.</summary>
    public bool UnderWay => dismounting is not null || asked is not null || onFoot is not null;

    /// <summary>Gets a value indicating whether the character got to the gate.</summary>
    public bool AtGate { get; private set; }

    /// <summary>Forgets the way out: the next trip may need one again.</summary>
    public void Forget() => (begun, dismounting, asked, movedAt, onFoot, AtGate) = (false, null, null, null, null, false);

    /// <summary>Whether the character stands in a yard, away from its gate, and the way out hasn't been tried yet.</summary>
    /// <param name="me">Where the character is.</param>
    /// <returns>True when there's a way out to try.</returns>
    public bool Needed(Vector3 me) =>
        !begun && game.PlotGate is { } to && Vector3.Distance(me, to) is > YardExit.GateRange and < 80f;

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

        if (onFoot is not { } exit)
        {
            return false;
        }

        // While a path is being looked for it stands still, and that isn't something in the way.
        if (game.NavSearching)
        {
            exit.Wait(game.Now);
            return true;
        }

        if (exit.Move(me, game.Now) is { } next)
        {
            Plugin.Log.Information($"{tag} in a yard at {me}, {Vector3.Distance(me, gate):0.0} yalms from its gate: {(next == gate ? "straight to it" : $"by {next}")}");
            game.StopWalking();
            if (!game.WalkStraight(next))
            {
                onFoot = null;
                return false;
            }
        }

        if (!exit.Over)
        {
            return true;
        }

        Plugin.Log.Information($"{tag} {(exit.AtGate ? "at the plot's gate" : $"no way out on foot: stopped {Vector3.Distance(me, gate):0.0} yalms from the plot's gate")}");
        game.StopWalking();
        (onFoot, AtGate) = (null, exit.AtGate);
        return false;
    }

    private bool Ask(Vector3 me)
    {
        if (game.MoveToFrontGate())
        {
            Plugin.Log.Information($"{tag} in a yard, {Vector3.Distance(me, gate):0.0} yalms from its gate: Move to Front Gate");
            (asked, movedAt) = ((me, game.Now), null);
            return true;
        }

        return OnFoot();
    }

    private bool OnFoot()
    {
        asked = null;
        onFoot = mayWalk ? new YardExit(gate, game.PlotMiddle) : null;
        return UnderWay;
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
                return OnFoot();
            }

            return true;
        }

        if (game.Now - movedAt < SettleMs)
        {
            return true;
        }

        var left = Vector3.Distance(me, gate);
        Plugin.Log.Information($"{tag} the game moved the character to {me}, {left:0.0} yalms from the plot's gate{(game.PlotGate is null ? ", off the plot" : string.Empty)}");
        if (left > YardExit.GateRange && game.PlotGate is not null)
        {
            // Just inside the gate: the last steps are straight on.
            return OnFoot();
        }

        (asked, AtGate) = (null, true);
        return false;
    }
}
