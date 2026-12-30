#if !QA_BUILD
using System.Numerics;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Travel;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace EstateKeeper;

/// <summary>
/// Plot travel inside the plot's own district (Renomaly, 2026-12-20). Lifestream changes ward only at a city aetheryte,
/// so every ward-to-ward trip teleported out of the district and back. Here EstateKeeper walks (or takes a shard) to the
/// ferry skipper in the Lavender Beds and Shirogane and picks the ward there, and inside one ward it walks or takes the
/// shard nearest the plot without leaving. The routing rules are <see cref="WardFerry"/>; anything it can't do is
/// handed back to Lifestream as before. Not in the QA build, which never travels or walks.
/// </summary>
internal static class WardHop
{
    private const string Tag = "[ward hop]";

    // The game's menu wording: "Go to specified ward. (Review Tabs)" (Lifestream's Lang.GoToWard).
    private const uint GoToWardText = 6349;

    // An ENpcResident row of the Lavender Beds ferry skipper; every row sharing its name is a ferry skipper.
    private const uint KnownSkipper = 1005655;

    // How often a trip looks for another shard: when there's no way to the plot from the one it took, or none to a shard.
    private const int MostOtherShards = 3;

    private static Shopping.GameShopping? game;
    private static Func<uint, IReadOnlyList<HousingShardSpot>> shardsOf = _ => [];
    private static HashSet<uint>? skipperIds;

    private static Step step;
    private static long stepAt;
    private static long settledFrom;
    private static long lastPoke;
    private static bool sent;
    private static bool busySeen;
    private static int stuck;
    private static readonly WalkWatch watch = new();
    private static bool mountTried;
    private static long mountAt;
    private static long closeMenusUntil;
    private static bool walkStarted;
    private static readonly WayRoundSearch round = new(NavmeshWalker.FindPath, NavmeshWalker.MoveAlong, WardFerry.LeadsTo);

    // Looks ahead on vnavmesh's path and goes round what vnavmesh doesn't know. MappingTheRealm does that by itself.
    private const double LookMs = 3;
    private static StreetWalk? street;

    // vnavmesh's path to where the walk goes, asked for before it sets off, and whether that has been settled.
    private static Task<List<Vector3>>? way;
    private static long wayAskedAt;
    private static bool wayKnown;

    // How often vnavmesh didn't answer for this walk.
    private const int MostUnanswered = 3;
    private static int unanswered;

    // Out of a plot's yard, once a trip.
    private static WayOutOfYard? yard;

    // Shards with no way to a plot. They stay known until the game closes, so the next trip takes the right one at once.
    private static readonly Dictionary<(uint Territory, int Plot), HashSet<uint>> deadEnds = [];
    private static readonly ShardSearch others = new();
    private static int otherShards;
    private static bool shardOutOfReach;
    private static bool blocked;

    // The shard the walk to the plot began beside, if any: there's no telling about the ways from the others.
    private static HousingShardSpot? begunAt;

    // Shards that can't be reached from where the trip is, and the search for one that can: the step it's for, and why.
    private static readonly HashSet<uint> outOfReach = [];
    private static readonly ShardSearch starts = new();
    private static int otherStarts;
    private static Step startFor;
    private static string startWhy = string.Empty;

    // The whole way to the plot on foot from here, asked for with it, and whether that was tried.
    private static Task<List<Vector3>>? onFoot;
    private static bool onFootTried;

    // Whether the trip has begun on foot, so the player has been told it goes without Lifestream.
    private static bool underWay;

    private static string world = string.Empty;
    private static ResidentialDistrict district;
    private static int ward;
    private static int plot;
    private static uint territory;
    private static uint hopRow;
    private static Vector2 hopAt;
    private static float afterHop;
    private static Vector3 walkTarget;
    private static bool targetFromMap;
    private static Vector3? entrance;

    private enum Step
    {
        None,
        WalkToShard,
        HopToDock,
        WalkToSkipper,
        TalkToSkipper,
        PickWard,
        Travelling,
        WalkToPlotShard,
        HopToPlotShard,
        WalkToPlot,
        FindOtherShard,
        FindStartShard,
    }

    /// <summary>Gets a value indicating whether a ward hop is under way (the plot's Travel button shows Stop).</summary>
    public static bool Active => step != Step.None;

    /// <summary>Gives the hop the game and each district's shards. Called once by the plugin.</summary>
    public static void Init(Shopping.GameShopping gameSeam, Func<uint, IReadOnlyList<HousingShardSpot>> shards)
    {
        game = gameSeam;
        yard = new WayOutOfYard(gameSeam, Tag);
        shardsOf = shards;
    }

    /// <summary>Stops any hop and lets go of the game. Called when the plugin unloads.</summary>
    public static void Shutdown()
    {
        Stop(null);
        game?.Dispose();
        game = null;
        yard = null;
        shardsOf = _ => [];
    }

    /// <summary>
    /// Starts a trip to a plot if it can be done inside the district. Returns false when Lifestream should take the
    /// whole trip (another world or district, no skipper and another ward, nothing in reach, a plugin missing).
    /// </summary>
    public static unsafe bool TryStart(string toWorld, ResidentialDistrict toDistrict, int toWard, int toPlot)
    {
        if (game is null || !NavmeshWalker.IsAvailable || LifestreamTravel.IsBusy || game.Position is not { } me)
        {
            return false;
        }

        Stop(null);
        var housing = HousingManager.Instance();
        if (housing == null || !housing->IsOutside())
        {
            return false;
        }

        var here = PaissaMapping.DistrictWithId((int)game.Territory);
        var currentWard = housing->GetCurrentWard() + 1;
        var subdivision = housing->GetCurrentDivision() == 2;
        var skipper = FindSkipper(me);
        var shard = NearestShardObject(me);
        var dock = WardFerry.DockShard(toDistrict, subdivision);
        var nearestIsDock = shard is { } s && dock is { } d && NearestShard(game.Territory, s) is { } mapShard && mapShard.Row == d;
        var start = new FerryStart(
            string.Equals(game.CurrentWorld, toWorld.Trim(), StringComparison.OrdinalIgnoreCase),
            here,
            currentWard,
            toDistrict,
            toWard,
            skipper is { } k ? Vector3.Distance(me, k.Position) : null,
            shard is { } n ? Vector3.Distance(me, n) : null,
            nearestIsDock);
        var route = WardFerry.Plan(start);
        Plugin.Log.Information($"{Tag} {route}: ward {currentWard} (subdivision {subdivision}) to W{toWard} P{toPlot}, skipper {start.SkipperDistance?.ToString("0.0") ?? "not in sight"}, shard {start.NearestShardDistance?.ToString("0.0") ?? "not in sight"}{(nearestIsDock ? " (dock)" : string.Empty)}");
        if (route == FerryRoute.Lifestream)
        {
            return false;
        }

        closeMenusUntil = 0;
        world = toWorld;
        district = toDistrict;
        ward = toWard;
        plot = toPlot;
        territory = game.Territory;
        settledFrom = 0;
        underWay = false;
        yard?.Forget();
        (otherShards, shardOutOfReach) = (0, false);
        ForgetStarts();
        switch (route)
        {
            case FerryRoute.SameWard:
                return BeginPlotLeg(me);
            case FerryRoute.WalkToSkipper:
                Go(Step.WalkToSkipper);
                return true;
            default:
                hopRow = dock!.Value;
                (walkTarget, targetFromMap) = (shard!.Value, false);
                Go(Step.WalkToShard);
                return true;
        }
    }

    /// <summary>Stops the hop. With a reason, says in chat why it stopped.</summary>
    public static void Stop(string? why)
    {
        if (step == Step.None)
        {
            return;
        }

        Plugin.Log.Information($"{Tag} stopped at {step}{(why is null ? string.Empty : $": {why}")}");
        var talking = step is Step.TalkToSkipper or Step.PickWard;
        step = Step.None;
        game?.StopWalking();

        // Stopped at the skipper: leave no menu or ward list open (PR 72 QA).
        if (talking)
        {
            CloseMenus();
            closeMenusUntil = (game?.Now ?? 0) + 2_000;
        }

        if (why is not null)
        {
            Plugin.ChatGui.PrintError(why, "EstateKeeper");
        }
    }

    /// <summary>Moves the hop on. Called every frame; does nothing when no hop is under way.</summary>
    public static unsafe void Tick()
    {
        if (game is null)
        {
            return;
        }

        if (step == Step.None)
        {
            // Stopped just as the skipper was spoken to: the dialogue can open after the stop (PR 72 QA), so keep
            // closing it for a moment.
            if (closeMenusUntil != 0 && game.Now < closeMenusUntil)
            {
                CloseMenus();
            }

            return;
        }

        underWay = true;
        var now = game.Now;
        if (game.BetweenAreasOrCasting)
        {
            settledFrom = now;
            busySeen = true;
            return;
        }

        if (!game.IsLoggedIn || game.InCombat || game.InDuty || game.Territory != territory)
        {
            Stop(null);
            return;
        }

        if (game.Position is not { } me)
        {
            return;
        }

        var housing = HousingManager.Instance();
        switch (step)
        {
            case Step.WalkToShard:
                if (AtShard(me, now))
                {
                    Go(ShardBeside(me)?.Row == hopRow ? Step.WalkToSkipper : Step.HopToDock);
                }

                return;

            case Step.HopToDock:
                if (Hop(me, () => Go(Step.WalkToSkipper)))
                {
                    return;
                }

                HandBack("the shard to the ferry didn't work");
                return;

            case Step.WalkToSkipper:
            {
                if (TimedOut(60_000))
                {
                    return;
                }

                if (FindSkipper(me) is not { } skipper)
                {
                    if (now - stepAt > 6_000)
                    {
                        HandBack("the ferry skipper isn't in sight");
                    }

                    return;
                }

                if (Walk(me, skipper.Position, 2.5f, "the ferry skipper") is { } left && left <= 4f)
                {
                    game.StopWalking();
                    Go(Step.TalkToSkipper);
                }

                return;
            }

            case Step.TalkToSkipper:
            {
                if (now - stepAt > 20_000)
                {
                    CloseMenus();
                    HandBack("the ferry skipper didn't answer");
                    return;
                }

                foreach (var menu in new[] { "SelectString", "SelectIconString" })
                {
                    if (game.MenuEntries(menu) is { Count: > 0 } entries)
                    {
                        var wanted = Shopping.GameShopping.AddonText(GoToWardText);
                        var index = entries.FindIndex(e => e.Equals(wanted, StringComparison.OrdinalIgnoreCase));
                        Plugin.Log.Information($"{Tag} skipper menu: {string.Join(" | ", entries)}; ward entry {index}");
                        if (index < 0)
                        {
                            CloseMenus();
                            HandBack("the ferry skipper didn't offer to change wards");
                            return;
                        }

                        game.FireCallbackInt(menu, index);
                        Go(Step.PickWard);
                        return;
                    }
                }

                if (game.IsOpen("Talk"))
                {
                    if (now - lastPoke > 300)
                    {
                        lastPoke = now;
                        game.AdvanceTalk();
                    }

                    return;
                }

                if (game.Mounted)
                {
                    if (now - lastPoke > 1_500)
                    {
                        lastPoke = now;
                        game.Dismount();
                    }

                    return;
                }

                if (now - lastPoke > 1_500 && FindSkipper(me) is { } skipper)
                {
                    lastPoke = now;
                    Plugin.Log.Information($"{Tag} talking to the skipper: {game.Interact(skipper.Handle, false, true)}");
                }

                return;
            }

            case Step.PickWard:
                if (now - stepAt > 20_000)
                {
                    CloseMenus();
                    HandBack("the list of wards didn't open");
                    return;
                }

                if (game.TextValues("SelectYesno") is { Count: > 0 } prompt)
                {
                    Plugin.Log.Information($"{Tag} prompt: {prompt[0]}");
                    game.FireCallbackInt("SelectYesno", 0);
                    busySeen = false;
                    Go(Step.Travelling);
                    return;
                }

                if (!sent)
                {
                    sent = game.SelectHousingWard(ward);
                    lastPoke = now;
                }
                else if (now - lastPoke > 500)
                {
                    lastPoke = now;
                    game.PressHousingWardGo();
                }

                return;

            case Step.Travelling:
                if (housing != null && housing->GetCurrentWard() + 1 == ward && busySeen && now - settledFrom > 1_500)
                {
                    BeginPlotLeg(me);
                    return;
                }

                if (now - stepAt > 40_000)
                {
                    Stop($"The ferry didn't reach ward {ward}. Try Travel again.");
                }

                return;

            case Step.WalkToPlotShard:
                if (AtShard(me, now))
                {
                    Go(ShardBeside(me)?.Row == hopRow ? Step.WalkToPlot : Step.HopToPlotShard);
                }

                return;

            case Step.HopToPlotShard:
                if (!Hop(me, () => Go(Step.WalkToPlot)))
                {
                    // No hop: walk the whole way instead, if it's a walk at all.
                    WalkOrHandBack(me, "the shard didn't work, and the plot is too far to walk");
                }

                return;

            case Step.WalkToPlot:
                if (entrance is not { } door || TimedOut(120_000))
                {
                    return;
                }

                if (Walk(me, door, 2f, $"plot {plot}") is { } doorLeft && doorLeft <= 3f)
                {
                    Plugin.Log.Information($"{Tag} arrived at W{ward} P{plot}");
                    Stop(null);
                }

                return;

            case Step.FindOtherShard:
                if (!others.Looking(now))
                {
                    TakeOtherShard(me, others.Best(WardFerry.MaxWalkToPlot));
                }

                return;

            case Step.FindStartShard:
                if (!starts.Looking(now) && (onFoot is null || onFoot.IsCompleted || now - stepAt > 5_000))
                {
                    TakeStart(me);
                }

                return;
        }
    }

    /// <summary>In the plot's ward: walk to it, or take the shard nearest it first when that saves a long walk.</summary>
    private static bool BeginPlotLeg(Vector3 me)
    {
        entrance = LifestreamTravel.PlotEntrance(territory, plot);
        if (entrance is not { } door)
        {
            HandBack("the way to this plot isn't known");
            return true;
        }

        var target = WardFerry.ShardFor(door, shardsOf(territory), DeadEnds());
        var flatDoor = new Vector2(door.X, door.Z);
        var flatMe = new Vector2(me.X, me.Z);
        if (target is { } plotShard
            && Vector2.Distance(plotShard.Position, flatDoor) is var fromShard
            && WardFerry.HopToPlotShard(Vector2.Distance(flatMe, flatDoor), fromShard, ShardBeside(me)?.Row == plotShard.Row)
            && NearestShardObject(me) is { } stone
            && Vector3.Distance(me, stone) <= WardFerry.MaxWalkToShard)
        {
            (hopRow, afterHop) = (plotShard.Row, fromShard);
            (walkTarget, targetFromMap) = (stone, false);
            Plugin.Log.Information($"{Tag} plot leg: shard {plotShard.Name} then walk");
            Go(Step.WalkToPlotShard);
            return true;
        }

        Plugin.Log.Information($"{Tag} plot leg: walk {Vector2.Distance(flatMe, flatDoor):0} yalms");
        WalkOrHandBack(me, "no shard is close, and the plot is too far to walk");
        return true;
    }

    /// <summary>
    /// Takes the shard in <see cref="hopRow"/> and calls <paramref name="arrived"/> once it's over. Returns false when
    /// Lifestream refused it.
    /// </summary>
    private static bool Hop(Vector3 me, Action arrived)
    {
        if (!sent)
        {
            sent = true;
            busySeen = false;
            hopAt = NearestShard(territory, me) is { } from ? from.Position : new Vector2(me.X, me.Z);
            Plugin.Log.Information($"{Tag} shard hop to {hopRow}");
            return LifestreamTravel.HousingShard(hopRow, onTheWay: true);
        }

        // Lifestream may take a few seconds to start the hop; it is over once a load was seen and the zone settled.
        if ((busySeen && game!.Now - settledFrom > 1_500 && !LifestreamTravel.IsBusy) || game!.Now - stepAt > 30_000)
        {
            ForgetStarts();
            arrived();
        }

        return true;
    }

    // Walks to the shard to hop from. True once the character stands there.
    private static bool AtShard(Vector3 me, long now)
    {
        if (TimedOut(60_000))
        {
            return false;
        }

        // The map says where a shard out of sight stands, to a few yalms. In sight, the walk goes to the shard itself.
        if (targetFromMap && now - lastPoke > 500)
        {
            lastPoke = now;
            if (StoneAt(new Vector2(walkTarget.X, walkTarget.Z), Stones()) is { } stone)
            {
                (walkTarget, targetFromMap) = (stone, false);
            }
        }

        if (Walk(me, walkTarget, 3f, "the aethernet shard") is not <= 4f)
        {
            return false;
        }

        game!.StopWalking();
        return true;
    }

    /// <summary>
    /// Keeps vnavmesh walking to a point and returns how far it still is, or null while waiting for the zone or mesh.
    /// </summary>
    private static float? Walk(Vector3 me, Vector3 target, float range, string what)
    {
        var now = game!.Now;

        // Right after a load vnavmesh can still hold the previous mesh (shopping run, 2026-12-14): wait 4 seconds.
        if (now - settledFrom < 4_000 || !game.NavReady)
        {
            watch.Wait(now);
            return null;
        }

        var left = Vector3.Distance(me, target);
        if (left <= range + 1f)
        {
            return left;
        }

        // vnavmesh's mesh has holes for yards. With MappingTheRealm, which knows them, the paths lead out if there's a way.
        if (yard!.UnderWay ? yard.Tick(me) : yard.Begin(me, walk: !NavmeshWalker.KnowsYards))
        {
            watch.Stopped();
            watch.Wait(now);
            return left;
        }

        if (yard.ShutIn(me))
        {
            NoWay(me, what);
            return null;
        }

        if (!wayKnown)
        {
            watch.Wait(now);
            if (unanswered > 0 && way is null && now - wayAskedAt < 1_000)
            {
                return left;
            }

            if (HasWay(me, target, what, now) is not { } found)
            {
                return left;
            }

            // Without a path there's nothing to look along. No answer isn't the same as no way, so that isn't worth the gil
            // Lifestream may spend.
            if (!game.KnowsYards && way is not { IsCompletedSuccessfully: true })
            {
                Plugin.Log.Information($"{Tag} vnavmesh gave no answer about the way to {what}");
                (way, wayAskedAt) = (null, now);
                if (++unanswered < MostUnanswered)
                {
                    return left;
                }

                Stop("vnavmesh didn't answer when asked for the way, so the trip stopped before it cost any gil. Press Travel to try again.");
                return null;
            }

            if (!found)
            {
                NoWay(me, what);
                return null;
            }

            wayKnown = true;
        }

        if (round.Looking)
        {
            watch.Wait(now);
            var onWay = round.Tick(now);
            if (onWay == true)
            {
                watch.Sent(me, target, wayRound: true);
            }
            else if (onWay == false && (round.GaveUp || ++stuck >= 2))
            {
                GiveUpWalking(me, what);
                return null;
            }

            return left;
        }

        // A longer walk rides: call a mount once, then give it a moment to arrive before walking off.
        if (WardFerry.ShouldMount(left, game.Mounted, mountTried) && !game.NavMoving)
        {
            mountTried = true;
            mountAt = now;
            Plugin.Log.Information($"{Tag} mount for {left:0} yalms to {what}: {game.MountUp()}");
            return left;
        }

        if (mountTried && !game.Mounted && now - mountAt < 2_500)
        {
            watch.Wait(now);
            return left;
        }

        if (!game.KnowsYards)
        {
            return WalkLooking(me, target, range, left, what, now);
        }

        // vnavmesh pushes on against what's in the way, or ends its path there (PR 72 QA: a fence corner beside a shard).
        // Its own path would lead there again.
        if (walkStarted && (game.NavHeld || watch.Stuck(me, left, now, game.NavSearching) || (!game.NavMoving && watch.EndedEarly(me, target, left, range))))
        {
            watch.Stopped();
            game.StopWalking();
            watch.Wait(now);
            Plugin.Log.Information($"{Tag} stuck at {me} on the way to {what}, {left:0.0} yalms from it ({step})");
            if (!round.Look(me, target, now))
            {
                GiveUpWalking(me, what);
                return null;
            }

            return left;
        }

        if (game.NavMoving)
        {
            return left;
        }

        walkStarted = true;
        round.Rejoin();
        watch.Sent(me, target);
        if (!game.WalkTo(target, range) && ++stuck >= 3)
        {
            GiveUpWalking(me, what);
            return null;
        }

        return left;
    }

    /// <summary>
    /// Walks vnavmesh's path and stops before the character touches something (Renomaly, 2026-12-28: "Ryo is running into too
    /// many obstacles"). Returns how far it still is, or null when it gave up.
    /// </summary>
    private static float? WalkLooking(Vector3 me, Vector3 target, float range, float left, string what, long now)
    {
        if (street is null)
        {
            if (way is not { IsCompletedSuccessfully: true } known)
            {
                Plugin.Log.Information($"{Tag} no path to {what} to look along");
                NoWay(me, what);
                return null;
            }

            street = new StreetWalk(known.Result, target, range);
        }

        if (!street.Walking)
        {
            watch.Wait(now);
        }

        var stuckHere = street.Walking && (game!.NavHeld || !game.NavMoving || watch.Stuck(me, left, now, game.NavSearching));
        var (rounds, standing) = (street.Rounds, !street.Walking);
        switch (street.Tick(me, now, game!.Solids, stuckHere, GameSolids.ThisFrame(LookMs)))
        {
            case StreetWalk.Do.Go:
                if (!game.WalkAlong([.. street.Way]))
                {
                    game.StopWalking();
                    GiveUpWalking(me, what);
                    return null;
                }

                watch.Begin(now);
                Plugin.Log.Information($"{Tag} sets off to {what}, {left:0.0} yalms, by {string.Join(" ", street.Way.Select(w => $"{w.X:0.0},{w.Z:0.0}"))}");
                break;
            case StreetWalk.Do.Stop:
                game.StopWalking();
                Plugin.Log.Information($"{Tag} stops at {me}, {left:0.0} yalms from {what}: {street.Why}");
                break;
            case StreetWalk.Do.GiveUp:
                game.StopWalking();
                Plugin.Log.Information($"{Tag} doesn't go on at {me}, {left:0.0} yalms from {what}: {street.Why}");
                GiveUpWalking(me, what);
                return null;
            default:
                if (standing && street.Rounds > rounds)
                {
                    Plugin.Log.Information($"{Tag} goes {street.Why}");
                }

                break;
        }

        return left;
    }

    /// <summary>
    /// Whether vnavmesh knows a way to where a walk goes: null while it's looking, and true when it can't say.
    /// </summary>
    private static bool? HasWay(Vector3 me, Vector3 target, string what, long now)
    {
        if (way is null)
        {
            (way, wayAskedAt) = (game!.FindPath(me, target), now);
        }

        if (way is null || !way.IsCompleted)
        {
            return way is not null && now - wayAskedAt < 5_000 ? null : true;
        }

        if (!way.IsCompletedSuccessfully)
        {
            // Reading the exception marks it as seen.
            Plugin.Log.Debug(way.Exception, $"{Tag} vnavmesh couldn't look for a path");
            return true;
        }

        var path = way.Result;
        if (WardFerry.LeadsTo(path, target))
        {
            Plugin.Log.Information($"{Tag} way to {what}: {MerchantApproach.Length(path):0} yalms");
            return true;
        }

        Plugin.Log.Information($"{Tag} no way to {what} from {me}: {(MerchantApproach.End(path, target) is { } end ? $"the path stops at {end}, {Vector3.Distance(end, target):0.0} yalms from it" : $"{NavmeshWalker.Provider ?? "nothing"} gives no path")}");
        return false;
    }

    /// <summary>
    /// Nothing leads there from here. For a shard or the plot another shard may do; everything else Lifestream takes, whose
    /// own paths to the plots don't come from vnavmesh.
    /// </summary>
    private static void NoWay(Vector3 me, string what)
    {
        switch (step)
        {
            case Step.WalkToShard or Step.WalkToPlotShard:
                TryAnotherStart(me, "there's no way to walk to an aethernet shard");
                return;
            case Step.WalkToPlot when TryAnotherShard(me, stuckHere: false):
                return;
            default:
                HandBack($"there's no way to walk to {what} from here");
                return;
        }
    }

    /// <summary>
    /// Looks for another shard to walk to the plot from, as the shopping run does for a merchant, and goes back to one
    /// nearby to take it. False when there's none to try.
    /// </summary>
    private static bool TryAnotherShard(Vector3 me, bool stuckHere)
    {
        if (entrance is not { } door || shardOutOfReach || otherShards >= MostOtherShards)
        {
            return false;
        }

        var tried = DeadEnds();
        if (begunAt is { } here)
        {
            Plugin.Log.Information($"{Tag} not from {here.Name}");
            tried.Add(here.Row);
        }

        if (WardFerry.ShardFor(door, shardsOf(territory), tried) is not { } next)
        {
            tried.Clear();
            return false;
        }

        otherShards++;
        (blocked, onFootTried) = (stuckHere, true);
        Go(Step.FindOtherShard);
        var left = shardsOf(territory).Where(s => WardFerry.ShardFor(door, [s], tried) is not null);
        if (!others.LookFrom(left, door, stepAt))
        {
            // vnavmesh can't say, so it's the nearest to the plot.
            TakeOtherShard(me, (new ShardWay(next, door, []), Vector2.Distance(next.Position, new Vector2(door.X, door.Z))));
        }

        return true;
    }

    private static void TakeOtherShard(Vector3 me, (ShardWay Way, float Length)? found)
    {
        if (found is { } other)
        {
            Plugin.Log.Information($"{Tag} trying {other.Way.Shard.Name} instead, {other.Length:0} yalms from plot {plot}");
            (hopRow, afterHop) = (other.Way.Shard.Row, other.Length);
            if (NearestShardObject(me) is { } stone && Vector3.Distance(me, stone) <= WardFerry.MaxWalkToShard)
            {
                (walkTarget, targetFromMap) = (stone, false);
                Go(Step.WalkToPlotShard);
            }
            else
            {
                LookForStart(me, Step.WalkToPlotShard, "no shard is close");
            }

            return;
        }

        // The next trip looks again.
        Plugin.Log.Information($"{Tag} no shard has a way to plot {plot}");
        DeadEnds().Clear();
        if (blocked)
        {
            StopShort(me);
        }
        else
        {
            HandBack($"there's no way to walk to plot {plot} from any shard");
        }
    }

    /// <summary>
    /// There's no getting to the shard the walk was going to, so it looks for another: outside plot 14 of the Lavender Beds
    /// nothing leads to Lavender Southeast, the nearest, but there is a way to Lavender East (DalamudQA, 2026-12-23).
    /// </summary>
    private static void TryAnotherStart(Vector3 me, string why)
    {
        if (NearestShard(territory, walkTarget) is { } there)
        {
            Plugin.Log.Information($"{Tag} not to {there.Name}");
            outOfReach.Add(there.Row);
        }

        LookForStart(me, step, why);
    }

    // Asks vnavmesh for the ways to the shards from here, and to the plot itself, which may be nearer on foot.
    private static void LookForStart(Vector3 me, Step next, string why)
    {
        var flat = new Vector2(me.X, me.Z);
        var stones = Stones();
        var left = shardsOf(territory).Where(s => !outOfReach.Contains(s.Row) && Vector2.Distance(s.Position, flat) <= WardFerry.MaxWayToShard);
        if (++otherStarts > MostOtherShards || !starts.LookTo(left, me, s => StoneAt(s.Position, stones), game!.Now))
        {
            WithoutShard(me, next, why);
            return;
        }

        (startFor, startWhy) = (next, why);
        onFoot = next == Step.WalkToPlotShard && !onFootTried && entrance is { } door ? game.FindPath(me, door) : null;
        Go(Step.FindStartShard);
    }

    private static void TakeStart(Vector3 me)
    {
        var found = starts.Best(WardFerry.MaxWayToShard);
        if (onFoot is { IsCompletedSuccessfully: true } asked && entrance is { } door && WardFerry.LeadsTo(asked.Result, door)
            && MerchantApproach.Length(asked.Result) is <= WardFerry.MaxWalkToPlot and var whole
            && (found is not { } hop || !WardFerry.HopToPlotShard(whole, hop.Length + afterHop, atThatShard: false)))
        {
            Plugin.Log.Information($"{Tag} the whole way on foot, {whole:0} yalms");
            Go(Step.WalkToPlot);
            return;
        }

        if (found is not { } start)
        {
            Plugin.Log.Information($"{Tag} no way to any shard from {me}");
            WithoutShard(me, startFor, startWhy);
            return;
        }

        Plugin.Log.Information($"{Tag} walking to {start.Way.Shard.Name} instead, {start.Length:0} yalms");
        (walkTarget, targetFromMap) = (start.Way.To, true);
        Go(startFor);
    }

    // Before the ward changes Lifestream takes the trip as it used to; the plot's own ward may be walked.
    private static void WithoutShard(Vector3 me, Step wanted, string why)
    {
        if (wanted == Step.WalkToShard)
        {
            HandBack(why);
            return;
        }

        shardOutOfReach = true;
        WalkOrHandBack(me, $"{why}, and the plot is too far to walk");
    }

    // At the start of a trip and after each hop, nothing is known yet about the ways from here.
    private static void ForgetStarts()
    {
        outOfReach.Clear();
        (otherStarts, onFootTried) = (0, false);
    }

    private static HashSet<uint> DeadEnds()
    {
        if (!deadEnds.TryGetValue((territory, plot), out var rows))
        {
            deadEnds[(territory, plot)] = rows = [];
        }

        return rows;
    }

    private static HousingShardSpot? NearestShard(uint territory, Vector3 at)
    {
        var shards = shardsOf(territory);
        var flat = new Vector2(at.X, at.Z);
        return shards.Count == 0 ? null : shards.MinBy(s => Vector2.DistanceSquared(s.Position, flat));
    }

    private static HousingShardSpot? ShardBeside(Vector3 me) =>
        NearestShard(territory, me) is { } shard && Vector2.Distance(shard.Position, new Vector2(me.X, me.Z)) < WardFerry.BesideShard ? shard : null;

    /// <summary>
    /// A walk that can't get through: to a shard or to the plot it goes by another shard, and only then stops or lets
    /// Lifestream take the trip as it used to (PR 72 QA: stuck at two shards).
    /// </summary>
    private static void GiveUpWalking(Vector3 me, string what)
    {
        Plugin.Log.Information($"{Tag} gave up at {me} on the way to {what} ({step})");
        switch (step)
        {
            case Step.WalkToShard or Step.WalkToPlotShard:
                TryAnotherStart(me, "something is in the way to the aethernet shard");
                return;
            case Step.WalkToSkipper:
                HandBack($"something is in the way to {what}");
                return;
            case Step.WalkToPlot when TryAnotherShard(me, stuckHere: true):
                return;
            default:
                StopShort(me);
                return;
        }
    }

    // Nothing on the screen says where the plot is, so the map does.
    private static void StopShort(Vector3 me)
    {
        var shown = PlotMap.Open(district, plot);
        Stop($"Something is in the way to plot {plot}{(entrance is { } door ? $", {Vector3.Distance(me, door):0} yalms from it" : string.Empty)}. {(shown ? "It's marked on your map, so you" : "You")} can walk the rest.");
    }

    /// <summary>
    /// The shard to the plot can't be used: walk the rest, unless the plot is too far to walk, as in the other division
    /// of the ward (PR 72 recheck: "mount for 1083 yalms to plot 48"); then Lifestream takes the trip.
    /// </summary>
    private static void WalkOrHandBack(Vector3 me, string why)
    {
        if (entrance is { } door && Vector2.Distance(new Vector2(me.X, me.Z), new Vector2(door.X, door.Z)) <= WardFerry.MaxWalkToPlot)
        {
            Go(Step.WalkToPlot);
            return;
        }

        HandBack(why);
    }

    private static bool TimedOut(long limit)
    {
        if (game!.Now - stepAt <= limit)
        {
            return false;
        }

        Plugin.Log.Information($"{Tag} {step} took too long");
        Stop("The trip took too long. Press Travel to try again.");
        return true;
    }

    /// <summary>
    /// Gives the trip to Lifestream, as without the hop. Once the trip has begun it says so in chat: until then it cost
    /// nothing, and Lifestream may teleport (DalamudQA, 2026-12-23: 70 gil without a word).
    /// </summary>
    private static unsafe void HandBack(string why)
    {
        // Lifestream ends the trip without a word when the character is on the plot (its Utils.GoTo; DalamudQA on PR 150,
        // 2026-12-28).
        var housing = HousingManager.Instance();
        if (housing != null && WardFerry.IsOnPlot(ward, plot, housing->GetCurrentWard() + 1, housing->GetCurrentPlot() + 1))
        {
            Plugin.Log.Information($"{Tag} not to Lifestream, already on the plot: {why}");
            Stop($"You're already on plot {plot}, but EstateKeeper couldn't find a way to its gate. Walk there, or try Move to Front Gate in the game's Housing menu.");
            return;
        }

        var place = new TravelPlace(world, district, ward, plot);
        Plugin.Log.Information($"{Tag} handing back to Lifestream: {why}");
        if (underWay)
        {
            Plugin.ChatGui.Print(
                LifestreamTravel.IsShared?.Invoke(place) == true
                    ? $"EstateKeeper teleports you instead: {why}. That costs gil."
                    : $"Lifestream takes over: {why}. If it teleports, that costs gil.",
                "EstateKeeper");
        }

        step = Step.None;
        game?.StopWalking();
        try
        {
            LifestreamTravel.Send(place);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Lifestream travel failed");
        }
    }

    private static void CloseMenus()
    {
        foreach (var name in new[] { "SelectYesno", "SelectString", "SelectIconString", "HousingSelectBlock", "Talk" })
        {
            game?.Close(name);
        }
    }

    private static void Go(Step next)
    {
        step = next;
        stepAt = game!.Now;
        sent = false;
        stuck = 0;
        watch.Begin(stepAt);
        round.Forget();
        (way, wayKnown, street, unanswered) = (null, false, null, 0);
        lastPoke = 0;
        mountTried = false;
        walkStarted = false;
        if (next == Step.WalkToPlot)
        {
            begunAt = game.Position is { } me ? ShardBeside(me) : null;
        }
    }

    private static Shopping.WorldObject? FindSkipper(Vector3 me)
    {
        skipperIds ??= SkipperIds();
        return game!.TargetableObjects()
            .Where(o => skipperIds.Contains(o.BaseId))
            .OrderBy(o => Vector3.DistanceSquared(me, o.Position))
            .FirstOrDefault();
    }

    // Where the shards in sight stand.
    private static List<Vector3> Stones()
    {
        var shards = game!.ShardObjectIds();
        return [.. game.TargetableObjects().Where(o => o.Kind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Aetheryte || shards.Contains(o.BaseId)).Select(o => o.Position)];
    }

    private static Vector3? NearestShardObject(Vector3 me) => Stones() is { Count: > 0 } stones ? stones.MinBy(s => Vector3.DistanceSquared(me, s)) : null;

    // The one that stands at a place on the map, which is a few yalms off in the subdivision.
    private static Vector3? StoneAt(Vector2 place, List<Vector3> stones)
    {
        float Off(Vector3 stone) => Vector2.Distance(new Vector2(stone.X, stone.Z), place);
        var there = stones.Where(s => Off(s) < 10f).ToList();
        return there.Count == 0 ? null : there.MinBy(Off);
    }

    private static HashSet<uint> SkipperIds()
    {
        var ids = new HashSet<uint>();
        try
        {
            var sheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.ENpcResident>();
            var name = sheet.GetRowOrDefault(KnownSkipper)?.Singular.ToString() ?? string.Empty;
            foreach (var row in sheet)
            {
                if (name.Length > 0 && string.Equals(row.Singular.ToString(), name, StringComparison.OrdinalIgnoreCase))
                {
                    ids.Add(row.RowId);
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, $"{Tag} skipper names");
        }

        ids.Add(KnownSkipper);
        return ids;
    }
}
#endif
