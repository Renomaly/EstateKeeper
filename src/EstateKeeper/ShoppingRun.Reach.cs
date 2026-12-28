using System.Numerics;
using System.Threading.Tasks;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Travel;

namespace EstateKeeper;

/// <summary>
/// Asking vnavmesh whether there is a way to walk somewhere before walking, so the run takes another shard or bell
/// instead of walking into the wall below a merchant (Renomaly, 2026-12-22: the Goblet's subdivision).
/// </summary>
internal sealed partial class ShoppingRun
{
    private const int MostShardHops = 4;

    // How close to a plot's gate counts as standing at it.
    private const float GateRange = YardExit.GateRange;

    // The last question asked of vnavmesh, and its answer once it came.
    private (Vector3 From, Vector3 Goal, long AskedAt, Task<List<Vector3>> Path)? reachAsked;

    // Shards this run found no way from, by merchant and territory; and bells it couldn't walk to.
    private readonly Dictionary<(uint Npc, uint Territory), HashSet<uint>> deadEndShards = [];
    private readonly List<Vector3> unreachableBells = [];
    private uint housingShardRow;
    private int shardHops;
    private bool mustHop;

    private enum WayThere
    {
        /// <summary>vnavmesh can't say (not installed, no mesh, or it failed): walk as before.</summary>
        Unknown,
        Waiting,
        Yes,
        No,
    }

    private void ForgetReach()
    {
        reachAsked = null;
        shardPaths = null;
        shardToWalkTo = null;
        blockedShards.Clear();
        ForgetWayOut();
        deadEndShards.Clear();
        unreachableBells.Clear();
    }

    /// <summary>Whether vnavmesh knows a way from where the player stands to a point. Ask again each tick while waiting.</summary>
    private WayThere CanReach(Vector3 me, Vector3 goal)
    {
        if (!game.CanWalk)
        {
            return WayThere.Unknown;
        }

        // As in WalkWithNavmesh: right after a zone change vnavmesh can still answer with the previous zone's mesh.
        if (game.Now - settledFrom < 4_000)
        {
            return WayThere.Waiting;
        }

        if (!game.NavReady)
        {
            return WayThere.Unknown;
        }

        if (reachAsked is not { } asked || Vector3.Distance(asked.From, me) > 2f || Vector3.Distance(asked.Goal, goal) > 1f)
        {
            if (game.FindPath(me, goal) is not { } path)
            {
                return WayThere.Unknown;
            }

            reachAsked = asked = (me, goal, game.Now, path);
        }

        if (!asked.Path.IsCompleted)
        {
            return game.Now - asked.AskedAt > 10_000 ? WayThere.Unknown : WayThere.Waiting;
        }

        if (!asked.Path.IsCompletedSuccessfully)
        {
            // Reading the exception marks it as seen.
            Plugin.Log.Debug(asked.Path.Exception, $"{Tag} vnavmesh couldn't look for a path");
            return WayThere.Unknown;
        }

        // A way right round the ward counts as none: another shard is quicker.
        return MerchantApproach.Reaches(asked.Path.Result, goal)
            && !(PaissaMapping.DistrictWithId((int)game.Territory) is not null
                && MerchantApproach.IsLongWayRound(MerchantApproach.Length(asked.Path.Result), Vector3.Distance(me, goal)))
            ? WayThere.Yes : WayThere.No;
    }

    // The shard to walk to before a hop, the paths asked for to choose it, and shards the walk got stuck on the way to.
    private Vector3? shardToWalkTo;
    private (long AskedAt, List<(Vector3 Place, Task<List<Vector3>> Path)> Paths)? shardPaths;
    private readonly List<Vector3> blockedShards = [];
    private bool noWayToAnyShard;

    // Getting onto the road from ground vnavmesh's mesh doesn't cover: first the plot's gate, then a trip by Lifestream.
    private bool gateTried;

    // Whether the way to the ward's own market board leads on from here, so it isn't asked again on the way.
    private bool boardInReach;
    private YardExit? gateWalk;
    private bool wardTripTried;
    private bool wardTripOn;
    private bool wardTripBusySeen;
    private bool mountTried;

    // Where Lifestream's last trip to a ward set the character down. Kept from one run to the next.
    private (uint Territory, Vector3 At)? wardTripEnd;
    private long mountAt;
    private long dismountAt;

    /// <summary>
    /// Chooses the aetheryte or shard in sight with the shortest walk to it (<see cref="shardToWalkTo"/>, null for none).
    /// Returns false while vnavmesh is still working out the paths.
    /// </summary>
    private bool PickShardToWalkTo(Vector3 me)
    {
        noWayToAnyShard = false;
        var places = AetheryteObjects()
            .Where(p => !blockedShards.Any(b => Vector3.Distance(b, p) < 1f))
            .OrderBy(p => Vector3.Distance(me, p))
            .ToList();
        var nearest = places.Count > 0 ? places[0] : (Vector3?)null;
        if (nearest is null || Vector3.Distance(me, nearest.Value) <= 4f || !game.CanWalk)
        {
            shardPaths = null;
            shardToWalkTo = nearest;
            Plugin.Log.Information($"{Tag} nearest aetheryte or shard: {(nearest is { } n ? $"{Vector3.Distance(me, n):0.0} yalms" : "none in sight")}");
            return true;
        }

        if (shardPaths is null)
        {
            if (game.Now - settledFrom < 4_000 || (!game.NavReady && Elapsed < 30_000))
            {
                return false;
            }

            List<(Vector3, Task<List<Vector3>>)> paths = [];
            foreach (var place in places.Take(4))
            {
                if (game.FindPath(me, place) is { } path)
                {
                    paths.Add((place, path));
                }
            }

            shardPaths = (game.Now, paths);
        }

        var asked = shardPaths.Value;
        if (asked.Paths.Any(p => !p.Path.IsCompleted) && game.Now - asked.AskedAt < 10_000)
        {
            return false;
        }

        shardPaths = null;
        var known = asked.Paths.Where(p => p.Path.IsCompletedSuccessfully).ToList();
        if (MerchantApproach.ShortestWalk(known.Select(p => (p.Place, (IReadOnlyList<Vector3>)p.Path.Result))) is { } best)
        {
            shardToWalkTo = best.Place;
            Plugin.Log.Information($"{Tag} shard to walk to: {best.Length:0.0} yalms on foot, {Vector3.Distance(me, best.Place):0.0} straight (nearest in a straight line: {Vector3.Distance(me, nearest.Value):0.0})");
            return true;
        }

        if (known.Count > 0)
        {
            noWayToAnyShard = true;
            shardToWalkTo = null;
            Plugin.Log.Information($"{Tag} no way to walk to a shard from {me}; nearest is {Vector3.Distance(me, nearest.Value):0.0} yalms away; paths: {string.Join(", ", known.Select(p => $"{p.Path.Result.Count} points {(MerchantApproach.End(p.Path.Result, p.Place) is { } end ? $"to {Vector3.Distance(end, p.Place):0.0} yalms from {p.Place}" : $"to {p.Place}")}"))}");
            return true;
        }

        // vnavmesh gave no answer: walk to one close by as before, else straight to the merchant.
        shardToWalkTo = Vector3.Distance(me, nearest.Value) <= 60f ? nearest : null;
        Plugin.Log.Information($"{Tag} vnavmesh didn't answer about the shards; nearest is {Vector3.Distance(me, nearest.Value):0.0} yalms away");
        return true;
    }

    private void ForgetWayOut()
    {
        (gateTried, boardInReach) = (false, false);
        gateWalk = null;
        wardTripTried = false;
        wardTripOn = false;
        wardTripBusySeen = false;
        noWayToAnyShard = false;
    }

    /// <summary>
    /// Gets the character onto ground vnavmesh knows when it can't walk to any shard from here. Its mesh leaves out the
    /// yards of plots, so every path from a yard ends at once: the run stood in the yard asking again and again
    /// (Renomaly's log, 2026-12-22). Goes straight to the plot's gate, then looks for a shard
    /// again. When that doesn't help (at some plots of the Goblet's subdivision the road by the gate is cut off on the
    /// mesh too), Lifestream takes the trip once, as when the run starts in another place. After that the run stops.
    /// </summary>
    private void FindWayOut(Vector3 me, ItemSources.Vendor vendor)
    {
        if (Refused(AutomatedAction.Walk) || Refused(AutomatedAction.Travel))
        {
            return;
        }

        if (WalkToGate(me))
        {
            return;
        }

        // The same trip would end right here again, for another teleport fee (DalamudQA on PR 150, 2026-12-27: Retry).
        if (wardTripEnd is { } last && last.Territory == game.Territory && Vector3.Distance(last.At, me) < 10f)
        {
            if (!wardTripTried)
            {
                Plugin.Log.Information($"{Tag} no trip by Lifestream: the last one ended here");
            }

            wardTripTried = true;
        }

        if (!wardTripTried && PaissaMapping.DistrictWithId((int)vendor.Territory) is { } district)
        {
            wardTripTried = true;
            var world = game.CurrentWorld;
            if (world.Length > 0 && StartWardTrip(world, district, vendor.Territory))
            {
                Plugin.Log.Information($"{Tag} no way out on foot: Lifestream to {district} ward 1, {world}");
                Status = $"Going to {vendor.Place}";
                wardTripOn = true;
                wardTripBusySeen = false;
                stepStarted = game.Now;
                return;
            }
        }

        Stop($"couldn't find a way to walk to {vendor.Name} from here. Go to an aethernet shard, then start the run again.");
    }

    // Begins the way out to the plot's gate, once: straight to it, else round what's in the way, as plot travel does (a run
    // from the back garden tried one straight line and paid for a teleport: DalamudQA, 2026-12-28). False when it was tried before or the character isn't in a yard.
    private bool WalkToGate(Vector3 me)
    {
        if (gateTried)
        {
            return false;
        }

        gateTried = true;
        if (game.PlotGate is not { } gate || Vector3.Distance(me, gate) is not (> GateRange and < 80f))
        {
            return false;
        }

        Status = "Leaving the yard";
        gateWalk = new YardExit(gate, game.PlotMiddle);
        stepStarted = game.Now;
        return WayOutUnderWay(me);
    }

    /// <summary>
    /// Gets the character out of a yard before it walks to the ward's own market board, as on the way to a merchant: a run
    /// started in the back garden pushed at the fence and stopped (DalamudQA's real run, 2026-12-28). When it can't get
    /// out, it teleports to the market board in Limsa Lominsa. True while on the way out.
    /// </summary>
    private bool LeavingYardForBoard(Vector3 me, Vector3 board)
    {
        if (gateWalk is { } leaving)
        {
            WayOutUnderWay(me);
            if (gateWalk is null)
            {
                boardInReach = leaving.AtGate;
                Status = "Walking to the market board";
            }

            return true;
        }

        if (boardInReach || !game.CanWalk || !game.NavReady || PaissaMapping.DistrictWithId((int)game.Territory) is null
            || game.PlotGate is not { } gate || Vector3.Distance(me, gate) <= GateRange)
        {
            return false;
        }

        // Waits for the teleport to Limsa, once that was sent.
        if (Busy || limsaSentAt != 0)
        {
            return Busy || TeleportToLimsa();
        }

        switch (CanReach(me, board))
        {
            case WayThere.Waiting:
                return true;
            case WayThere.No:
                break;
            default:
                boardInReach = true;
                return false;
        }

        if (WalkToGate(me))
        {
            return true;
        }

        if (!TeleportToLimsa())
        {
            return false;
        }

        Plugin.Log.Information($"{Tag} no way out of the yard to the market board: to the one in Limsa Lominsa");
        game.Print("There's no way from this yard to the market board here, so the run goes to the one in Limsa Lominsa.", "EstateKeeper");
        Status = "Going to Limsa Lominsa for the market board";
        stepStarted = game.Now;
        return true;
    }

    /// <summary>Follows the way out that is under way. Returns true while it lasts.</summary>
    private bool WayOutUnderWay(Vector3 me)
    {
        if (gateWalk is { } exit)
        {
            if (exit.Move(me, game.Now) is { } next)
            {
                Plugin.Log.Information($"{Tag} in a yard, at {me}: {(next == exit.Gate ? "straight to its gate" : "to its gate")} by {next}");
                StopWalking();
                if (!game.WalkStraight(next))
                {
                    gateWalk = null;
                    LookForShardAgain();
                    return true;
                }
            }

            if (!exit.Over)
            {
                return true;
            }

            Plugin.Log.Information($"{Tag} {(exit.AtGate ? "at the plot's gate" : $"no way out: stuck {Vector3.Distance(me, exit.Gate):0.0} yalms from the plot's gate")}");
            StopWalking();
            gateWalk = null;
            LookForShardAgain();
            return true;
        }

        if (!wardTripOn)
        {
            return false;
        }

        // Lifestream can pause for a moment between the parts of a trip.
        if (wardTripBusySeen ? game.Now - settledFrom > 3_000 : Elapsed > 30_000)
        {
            Plugin.Log.Information($"{Tag} Lifestream trip {(wardTripBusySeen ? "over" : "didn't start")}, in territory {game.Territory}");
            wardTripOn = false;
            if (route is not null && game.Territory != route.Stops[stopIndex].Vendor.Vendor.Territory)
            {
                Stop($"the trip to {route.Stops[stopIndex].Vendor.Vendor.Place} didn't work.");
                return true;
            }

            if (wardTripBusySeen)
            {
                WardTripLanded(game.Territory);
            }

            LookForShardAgain();
        }

        return true;
    }

    private void WardTripLanded(uint territory)
    {
        if (PaissaMapping.DistrictWithId((int)territory) is not null && game.Position is { } me)
        {
            wardTripEnd = (territory, me);
        }
    }

    private void LookForShardAgain()
    {
        loggedAetheryte = false;
        noWayToAnyShard = false;
        blockedShards.Clear();
        mustHop = shardHops > 0;
        stepStarted = game.Now;
    }

    /// <summary>After getting stuck on the way to a shard: chooses another one. False when not walking to a shard.</summary>
    private bool TryAnotherShardToWalkTo()
    {
        if (step != Step.HousingShard || shardToWalkTo is not { } stone)
        {
            return false;
        }

        Plugin.Log.Information($"{Tag} stuck on the way to the shard at {stone}; choosing another");
        StopWalking();
        blockedShards.Add(stone);
        shardToWalkTo = null;
        loggedAetheryte = false;
        stepStarted = game.Now;
        walkBest = float.MaxValue;
        walkBestAt = game.Now;
        walkStuck = 0;
        return true;
    }

    /// <summary>
    /// Calls a mount once before a longer walk in a housing district, as plot travel does (Renomaly, 2026-12-21).
    /// Returns true while it's arriving.
    /// </summary>
    private bool MountingUp(float distance)
    {
        if (PaissaMapping.DistrictWithId((int)game.Territory) is null)
        {
            return false;
        }

        if (WardFerry.ShouldMount(distance, game.Mounted, mountTried))
        {
            mountTried = true;
            mountAt = game.Now;
            var called = game.MountUp();
            Plugin.Log.Information($"{Tag} mount for {distance:0} yalms: {called}");
            walkBestAt = game.Now;
            return called;
        }

        if (mountTried && !game.Mounted && game.Now - mountAt < 2_500)
        {
            walkBestAt = game.Now;
            return true;
        }

        return false;
    }

    /// <summary>Gets off the mount before talking or using a shard. Returns true until the player is on foot.</summary>
    private bool GettingOffMount()
    {
        if (!game.Mounted)
        {
            return false;
        }

        if (game.Now - dismountAt > 1_500)
        {
            dismountAt = game.Now;
            game.Dismount();
        }

        return true;
    }

    private HashSet<uint> DeadEnds(ItemSources.Vendor vendor)
    {
        var key = (vendor.NpcId, vendor.Territory);
        if (!deadEndShards.TryGetValue(key, out var rows))
        {
            deadEndShards[key] = rows = [];
        }

        return rows;
    }

    private (HousingShardSpot Shard, float Distance)? BestShard(ItemSources.Vendor vendor)
    {
        var spots = host.MerchantSpots(vendor);
        return MerchantApproach.Best(
            host.HousingShards(vendor.Territory),
            spots.Count > 0 ? spots : [new Vector3(vendor.X, vendor.Y, vendor.Z)],
            DeadEnds(vendor));
    }

    /// <summary>
    /// After getting stuck on the way to a merchant in a housing district: goes back to take another shard. False when
    /// there's none left to try, so the run stops as before.
    /// </summary>
    private bool TryAnotherShard()
    {
        if (step != Step.Walk || route is null || !game.CanChangeWorld || shardHops >= MostShardHops)
        {
            return false;
        }

        var vendor = route.Stops[stopIndex].Vendor.Vendor;
        if (game.Territory != vendor.Territory || PaissaMapping.DistrictWithId((int)vendor.Territory) is null)
        {
            return false;
        }

        if (housingShardRow != 0)
        {
            DeadEnds(vendor).Add(housingShardRow);
        }

        if (BestShard(vendor) is null)
        {
            return false;
        }

        Plugin.Log.Information($"{Tag} stuck on the way to {vendor.Name}: trying another shard");
        StopWalking();
        shardHops++;
        mustHop = true;
        housingShardSent = false;
        loggedAetheryte = false;
        Go(Step.HousingShard, $"Taking the aethernet to {vendor.Name}");
        return true;
    }

    /// <summary>
    /// After getting stuck on the way to a summoning bell away from Limsa: leaves that bell out, so the run uses another
    /// one near here or the one in Limsa it knows how to reach.
    /// </summary>
    private bool TryAnotherBell()
    {
        if (step != Step.Deposit || dropPhase != DropPhase.Bell || game.Territory == LimsaLowerDecks || FindBell() is not { } bell)
        {
            return false;
        }

        Plugin.Log.Information($"{Tag} no way to walk to the summoning bell at {bell.Position}; looking for another");
        StopWalking();
        unreachableBells.Add(bell.Position);
        walkBest = float.MaxValue;
        walkBestAt = game.Now;
        walkStuck = 0;
        return true;
    }
}
