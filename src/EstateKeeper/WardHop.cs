#if !QA_BUILD
using System.Numerics;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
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

    private static Shopping.GameShopping? game;
    private static Func<uint, Vector3, (uint Row, string Name, Vector2 Position)?>? nearestShard;
    private static HashSet<uint>? skipperIds;

    private static Step step;
    private static long stepAt;
    private static long settledFrom;
    private static long lastPoke;
    private static bool sent;
    private static bool busySeen;
    private static int stuck;
    private static float walkBest;
    private static long walkBestAt;
    private static Vector3 walkedFrom;
    private static bool mountTried;
    private static long mountAt;
    private static long closeMenusUntil;
    private static bool walkStarted;
    private static readonly WayRoundSearch round = new();

    // Whether the trip has begun on foot, so the player has been told it goes without Lifestream.
    private static bool underWay;

    private static string world = string.Empty;
    private static ResidentialDistrict district;
    private static int ward;
    private static int plot;
    private static uint territory;
    private static uint hopRow;
    private static Vector2 hopAt;
    private static Vector3 walkTarget;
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
    }

    /// <summary>Gets a value indicating whether a ward hop is under way (the plot's Travel button shows Stop).</summary>
    public static bool Active => step != Step.None;

    /// <summary>Gives the hop the game and the shard lookup. Called once by the plugin.</summary>
    public static void Init(Shopping.GameShopping gameSeam, Func<uint, Vector3, (uint Row, string Name, Vector2 Position)?> shardLookup)
    {
        game = gameSeam;
        nearestShard = shardLookup;
    }

    /// <summary>Stops any hop and lets go of the game. Called when the plugin unloads.</summary>
    public static void Shutdown()
    {
        Stop(null);
        game?.Dispose();
        game = null;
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
        var nearestIsDock = shard is { } s && dock is { } d && nearestShard?.Invoke(game.Territory, s) is { } mapShard && mapShard.Row == d;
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
        switch (route)
        {
            case FerryRoute.SameWard:
                return BeginPlotLeg(me);
            case FerryRoute.WalkToSkipper:
                Go(Step.WalkToSkipper);
                return true;
            default:
                hopRow = dock!.Value;
                walkTarget = shard!.Value;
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
                if (TimedOut(60_000) || Walk(me, walkTarget, 3f, "the aethernet shard") is not { } shardLeft)
                {
                    return;
                }

                if (shardLeft <= 4f)
                {
                    game.StopWalking();
                    Go(Step.HopToDock);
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
                if (TimedOut(60_000) || Walk(me, walkTarget, 3f, "the aethernet shard") is not { } plotShardLeft)
                {
                    return;
                }

                if (plotShardLeft <= 4f)
                {
                    game.StopWalking();
                    Go(Step.HopToPlotShard);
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

        var target = nearestShard?.Invoke(territory, door);
        var flatDoor = new Vector2(door.X, door.Z);
        var flatMe = new Vector2(me.X, me.Z);
        var standingAt = nearestShard?.Invoke(territory, me) is { } mine && target is { } t && mine.Row == t.Row && Vector2.Distance(mine.Position, flatMe) < 25f;
        if (target is { } plotShard
            && WardFerry.HopToPlotShard(Vector2.Distance(flatMe, flatDoor), Vector2.Distance(plotShard.Position, flatDoor), standingAt)
            && NearestShardObject(me) is { } stone
            && Vector3.Distance(me, stone) <= WardFerry.MaxWalkToShard)
        {
            hopRow = plotShard.Row;
            walkTarget = stone;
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
            hopAt = nearestShard?.Invoke(territory, me) is { } from ? from.Position : new Vector2(me.X, me.Z);
            Plugin.Log.Information($"{Tag} shard hop to {hopRow}");
            return LifestreamTravel.HousingShard(hopRow, onTheWay: true);
        }

        // Lifestream may take a few seconds to start the hop; it is over once a load was seen and the zone settled.
        if ((busySeen && game!.Now - settledFrom > 1_500 && !LifestreamTravel.IsBusy) || game!.Now - stepAt > 30_000)
        {
            arrived();
        }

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
            walkBestAt = now;
            return null;
        }

        var left = Vector3.Distance(me, target);
        if (left <= range + 1f)
        {
            return left;
        }

        // The way there can lead away from it first, round a terrace: covering ground counts as getting on too. Pushing
        // at a fence doesn't.
        if (left < walkBest - 1f || Vector3.Distance(me, walkedFrom) > 5f)
        {
            walkBest = Math.Min(walkBest, left);
            walkBestAt = now;
            walkedFrom = me;
        }

        if (round.Looking)
        {
            walkBestAt = now;
            if (round.Tick(now) == false && (round.GaveUp || ++stuck >= 2))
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
            walkBestAt = now;
            return left;
        }

        // vnavmesh pushes on against what's in the way, or ends its path at once and is asked again every half second
        // without the player moving (PR 72 QA: a fence corner beside a shard). Its own path would lead there again.
        if (walkStarted && now - walkBestAt > 3_000)
        {
            game.StopWalking();
            walkBestAt = now;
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
        if (!game.WalkTo(target, range) && ++stuck >= 3)
        {
            GiveUpWalking(me, what);
            return null;
        }

        return left;
    }

    /// <summary>
    /// A walk that can't get through: before the ward changes Lifestream takes the trip as it used to; on the way to the
    /// plot's shard the rest is walked; only the last stretch to the plot stops (PR 72 QA: stuck at two shards).
    /// </summary>
    private static void GiveUpWalking(Vector3 me, string what)
    {
        Plugin.Log.Information($"{Tag} gave up at {me} on the way to {what} ({step})");
        switch (step)
        {
            case Step.WalkToShard:
            case Step.WalkToSkipper:
                HandBack($"something is in the way to {what}");
                return;
            case Step.WalkToPlotShard:
                WalkOrHandBack(me, "something is in the way to the aethernet shard, and the plot is too far to walk");
                return;
            default:
                Stop($"Something is in the way to {what}{(entrance is { } door ? $", {Vector3.Distance(me, door):0} yalms from it" : string.Empty)}. Walk past it, then press Travel again.");
                return;
        }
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
    private static void HandBack(string why)
    {
        var address = TravelAddress.For(world, district, ward, plot);
        Plugin.Log.Information($"{Tag} handing back to Lifestream: {why}");
        if (underWay)
        {
            Plugin.ChatGui.Print($"Lifestream takes over: {why}. If it teleports, that costs gil.", "EstateKeeper");
        }

        step = Step.None;
        game?.StopWalking();
        try
        {
            LifestreamTravel.Send(address);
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
        walkBest = float.MaxValue;
        walkBestAt = stepAt;
        round.Forget();
        lastPoke = 0;
        mountTried = false;
        walkStarted = false;
    }

    private static Shopping.WorldObject? FindSkipper(Vector3 me)
    {
        skipperIds ??= SkipperIds();
        return game!.TargetableObjects()
            .Where(o => skipperIds.Contains(o.BaseId))
            .OrderBy(o => Vector3.DistanceSquared(me, o.Position))
            .FirstOrDefault();
    }

    private static Vector3? NearestShardObject(Vector3 me)
    {
        var shards = game!.ShardObjectIds();
        Vector3? best = null;
        var bestDistance = float.MaxValue;
        foreach (var obj in game.TargetableObjects())
        {
            if (obj.Kind != Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Aetheryte && !shards.Contains(obj.BaseId))
            {
                continue;
            }

            var distance = Vector3.DistanceSquared(me, obj.Position);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = obj.Position;
            }
        }

        return best;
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
