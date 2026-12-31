#if !QA_BUILD
using System.Numerics;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Travel;
using EstateKeeper.Shopping;

namespace EstateKeeper;

/// <summary>
/// The trip behind To retrieve's "Travel to a bell" (approved with the Homes mock-ups, 2026-12-23): to a summoning bell the
/// character can walk to from here, else to the one by Limsa Lominsa's aetheryte. Retainers only come on the home world, so a
/// visitor goes home first. Ringing the bell is left to the player. Not in the QA build, which never travels.
/// </summary>
/// <param name="game">The game.</param>
internal sealed class BellTrip(IShoppingGame game)
{
    private const string Tag = "[bell]";

    private const uint LimsaLowerDecks = 129;
    private const uint LimsaAetheryte = 8;

    // As near as the game lets a character ring a bell from.
    private const float InReach = 3.5f;

    private readonly StallWatch travel = new(maxRetries: 2);

    // The bells there's no walking to, until the zone changes.
    private readonly List<Vector3> noWay = [];

    private Step step;
    private long stepAt;
    private bool sent;
    private bool said;
    private string home = string.Empty;

    // The last moment the game was loading, casting or travelling, and the zone it was in then.
    private long settledFrom;
    private uint zone;

    // The walk: the bell, vnavmesh's path to it, how near the character has come, and how often it was set off.
    private Vector3? target;
    private Task<List<Vector3>>? path;
    private long pathAskedAt;
    private bool pathKnown;
    private int unanswered;
    private readonly WalkWatch watch = new();
    private long walkedAt;
    private int walks;
    private readonly WayRoundSearch round = new(game.FindPath, game.WalkAlong, MerchantApproach.Reaches);

    // Used instead of those where the character can look ahead.
    private readonly LookingWalk looking = new(game, Tag, game.WalkAlong);

    private enum Step
    {
        None,
        Home,
        Bell,
    }

    /// <summary>Gets a value indicating whether the trip is under way, so its button shows Stop.</summary>
    public bool Active => step != Step.None;

    /// <summary>Gets the teleport fee to Limsa Lominsa, or null when the game doesn't say.</summary>
    public uint? Fee => game.TeleportCost(LimsaAetheryte);

    /// <summary>Sets off.</summary>
    public void Start()
    {
        Stop();
        home = game.HomeWorld;
        settledFrom = 0;
        zone = game.Territory;
        said = false;
        noWay.Clear();
        var away = home.Length > 0 && !IsHome;
        Plugin.Log.Information($"{Tag} from territory {zone}{(away ? ", on another world" : string.Empty)}");
        Go(away ? Step.Home : Step.Bell);
    }

    /// <summary>Calls the trip off without a word.</summary>
    public void Stop()
    {
        if (step != Step.None)
        {
            step = Step.None;
            game.StopWalking();
        }
    }

    /// <summary>Moves the trip on. Called every frame; does nothing when none is under way.</summary>
    public void Tick()
    {
        if (step == Step.None)
        {
            return;
        }

        // A trip to another data centre logs the character out and in again.
        var now = game.Now;
        var busy = game.BetweenAreasOrCasting || game.TravelBusy || !game.IsLoggedIn || game.Position is null;
        if (busy)
        {
            settledFrom = now;
        }

        if (step == Step.Home)
        {
            GoHome(busy, now);
        }
        else if (!busy && game.Position is { } me)
        {
            GoToBell(me, now);
        }
        else if (now - stepAt > 180_000)
        {
            End(null);
        }
    }

    private bool IsHome => home.Equals(game.CurrentWorld, StringComparison.OrdinalIgnoreCase);

    private void Go(Step next)
    {
        step = next;
        stepAt = game.Now;
        sent = false;
        travel.Reset();
        ForgetWalk();
    }

    private void GoHome(bool busy, long now)
    {
        if (!busy && IsHome)
        {
            if (now - settledFrom >= 1_500)
            {
                Go(Step.Bell);
            }

            return;
        }

        if (now - stepAt > 360_000)
        {
            End($"The trip home to {home} took too long, so it stopped.");
            return;
        }

        if (Waits(busy, now, $"The trip home to {home} was interrupted, so it stopped."))
        {
            return;
        }

        Plugin.Log.Information($"{Tag} going home first");
        if (!game.ChangeWorldViaLimsa(home))
        {
            End($"Lifestream couldn't start the trip home to {home}. Check that it's up to date.");
            return;
        }

        SayOnce($"Your retainers are on your home world. Travelling to a summoning bell on {home}.");
    }

    private void GoToBell(Vector3 me, long now)
    {
        if (game.InCombat || game.InDuty)
        {
            End("You can't travel right now, so the trip to a summoning bell stopped.");
            return;
        }

        if (now - stepAt > 180_000)
        {
            End("The trip to a summoning bell took too long, so it stopped.");
            return;
        }

        if (game.Territory != zone)
        {
            zone = game.Territory;
            noWay.Clear();
            ForgetWalk();
        }

        if (Bell(me) is { } bell)
        {
            WalkTo(me, bell, now);
            return;
        }

        // What's around the character comes in a moment after a zone does.
        if (now - settledFrom < 3_000)
        {
            return;
        }

        if (zone == LimsaLowerDecks)
        {
            if (noWay.Count > 0 || now - settledFrom > 12_000)
            {
                End("There's no way to walk to a summoning bell from here. There's one by the market boards, near the aetheryte.");
            }

            return;
        }

        if (Waits(false, now, "The teleport to Limsa Lominsa was interrupted, so the trip stopped."))
        {
            return;
        }

        Plugin.Log.Information($"{Tag} teleport to Limsa Lominsa from territory {zone}, {noWay.Count} bells here with no way to them");
        if (!game.Teleport(LimsaAetheryte))
        {
            End("The teleport to Limsa Lominsa didn't start. Try again in a moment.");
            return;
        }

        SayOnce("Travelling to a summoning bell in Limsa Lominsa.");
    }

    /// <summary>
    /// Whether what was sent off is still to come: nothing casts, loads or travels for ten seconds when it was called off. Then
    /// it's sent again, twice at most, before the trip ends.
    /// </summary>
    private bool Waits(bool busy, long now, string gaveUp)
    {
        if (sent && !travel.Stalled(busy, now))
        {
            return true;
        }

        if (sent && !travel.Retry())
        {
            End(gaveUp);
            return true;
        }

        if (busy)
        {
            return true;
        }

        sent = true;
        travel.Sent();
        return false;
    }

    // The nearest bell in sight that can be walked to, so far as is known.
    private Vector3? Bell(Vector3 me) => game.TargetableObjects()
        .Where(o => ShoppingRun.IsSummoningBell(o) && !noWay.Any(b => Vector3.Distance(b, o.Position) < 1f))
        .Select(o => (Vector3?)o.Position)
        .MinBy(b => Vector3.Distance(me, b!.Value));

    private void WalkTo(Vector3 me, Vector3 bell, long now)
    {
        var left = Vector3.Distance(me, bell);
        if (left <= InReach || game.AtSummoningBell)
        {
            Plugin.Log.Information($"{Tag} there, {left:0.0} yalms from it");
            End(null);
            return;
        }

        if (!game.CanWalk)
        {
            End($"There's a summoning bell {left:0} yalms from you. {game.HowToWalk} and EstateKeeper walks you there.", problem: false);
            return;
        }

        if (target != bell)
        {
            ForgetWalk();
            target = bell;
        }

        // Right after a load vnavmesh can still answer with the last zone's mesh (shopping run, 2026-12-14).
        if (now - settledFrom < 4_000 || !game.NavReady)
        {
            watch.Wait(now);
            return;
        }

        if (!pathKnown)
        {
            watch.Wait(now);
            if (unanswered > 0 && path is null && now - pathAskedAt < 1_000)
            {
                return;
            }

            var found = HasWay(me, bell, now);

            // Without a path there's nothing to look along. No answer isn't the same as no way, so that isn't worth a teleport.
            if (found == true && game.LooksAhead && path is not { IsCompletedSuccessfully: true })
            {
                (path, pathAskedAt) = (null, now);
                if (++unanswered == 3)
                {
                    End("vnavmesh didn't answer when asked for the way to the summoning bell, so the trip stopped. Try again.");
                }

                return;
            }

            switch (found)
            {
                case null:
                    return;
                case false:
                    LeaveOut(bell, "no way there");
                    return;
                default:
                    pathKnown = true;
                    SayOnce("Walking to the summoning bell.");
                    break;
            }
        }

        if (game.LooksAhead)
        {
            if (!looking.Tick(me, bell, 2.5f, "the summoning bell", path is { IsCompletedSuccessfully: true } known ? known.Result : []))
            {
                LeaveOut(bell, $"doesn't go on, {left:0.0} yalms from it");
            }

            return;
        }

        if (round.Looking)
        {
            watch.Wait(now);
            var onWay = round.Tick(now);
            if (onWay == true)
            {
                watch.Sent(me, bell, wayRound: true);
            }
            else if (onWay == false && round.GaveUp)
            {
                LeaveOut(bell, $"no way round, {left:0.0} yalms from it");
            }

            return;
        }

        if (game.NavMoving ? !game.NavHeld && !watch.Stuck(me, left, now, game.NavSearching) : now - walkedAt < 1_000)
        {
            return;
        }

        // Stuck on something vnavmesh's mesh doesn't know: it goes round, as plot travel and shopping runs do.
        var pushing = game.NavMoving || watch.EndedEarly(me, bell, left, 2.5f);
        watch.Stopped();
        game.StopWalking();
        if (pushing && round.Look(me, bell, now))
        {
            Plugin.Log.Information($"{Tag} stuck at {me}, {left:0.0} yalms from the bell");
            return;
        }

        // Or vnavmesh ended the walk short of the bell or never began it.
        round.Rejoin();
        if (++walks > 3)
        {
            LeaveOut(bell, $"couldn't get there, {left:0.0} yalms from it");
            return;
        }

        walkedAt = now;
        watch.Wait(now);
        watch.Sent(me, bell);
        game.WalkTo(bell, 2.5f);
    }

    // Whether vnavmesh knows a way to the bell: null while it's looking, and true when it can't say.
    private bool? HasWay(Vector3 me, Vector3 bell, long now)
    {
        if (path is null)
        {
            (path, pathAskedAt) = (game.FindPath(me, bell), now);
        }

        if (path is not { IsCompleted: true })
        {
            return path is not null && now - pathAskedAt < 5_000 ? null : true;
        }

        if (!path.IsCompletedSuccessfully)
        {
            // Reading the exception marks it as seen.
            Plugin.Log.Debug(path.Exception, $"{Tag} vnavmesh couldn't look for a path");
            return true;
        }

        // A bell on another floor can be a long way round, and Limsa's is quicker then.
        return MerchantApproach.Reaches(path.Result, bell)
            && (zone == LimsaLowerDecks || !MerchantApproach.IsLongWayRound(MerchantApproach.Length(path.Result), Vector3.Distance(me, bell)));
    }

    private void LeaveOut(Vector3 bell, string why)
    {
        Plugin.Log.Information($"{Tag} not the bell at {bell}: {why}");
        noWay.Add(bell);
        ForgetWalk();
    }

    private void ForgetWalk()
    {
        (target, path, pathKnown) = (null, null, false);
        (walkedAt, walks, unanswered) = (0, 0, 0);
        watch.Begin(game.Now);
        round.Forget();
        looking.Forget();
    }

    private void End(string? why, bool problem = true)
    {
        Plugin.Log.Information($"{Tag} over at {step}{(why is null ? string.Empty : $": {why}")}");
        Stop();
        if (why is not null && problem)
        {
            game.PrintError(why, "EstateKeeper");
        }
        else if (why is not null)
        {
            game.Print(why, "EstateKeeper");
        }
    }

    // Where it's going, once a trip.
    private void SayOnce(string text)
    {
        if (!said)
        {
            said = true;
            game.Print(text, "EstateKeeper");
        }
    }
}
#endif
