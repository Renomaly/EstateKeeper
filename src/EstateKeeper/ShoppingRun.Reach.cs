using System.Numerics;
using System.Threading.Tasks;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Live;

namespace EstateKeeper;

/// <summary>
/// Asking vnavmesh whether there is a way to walk somewhere before walking, so the run takes another shard or bell
/// instead of walking into the wall below a merchant (Renomaly, 2026-12-22: the Goblet's subdivision).
/// </summary>
internal sealed partial class ShoppingRun
{
    private const int MostShardHops = 4;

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

        return MerchantApproach.Reaches(asked.Path.Result, goal) ? WayThere.Yes : WayThere.No;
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
