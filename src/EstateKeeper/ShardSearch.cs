#if !QA_BUILD
using System.Numerics;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Housing;

namespace EstateKeeper;

/// <summary>
/// Looks for another shard when there's no way from the nearest one to a plot, or none to it from the character: the one
/// with the shortest walk that vnavmesh knows. The game says where shards out of sight stand only on the map, so each floor
/// there is asked about.
/// </summary>
internal sealed class ShardSearch
{
    private const long AnswerMs = 8_000;

    private List<(HousingShardSpot Shard, Vector3 To, Task<List<Vector3>> Path)> ways = [];
    private long askedAt;

    /// <summary>Asks vnavmesh for the ways from the shards to a plot. False when it can't say.</summary>
    /// <param name="shards">The shards.</param>
    /// <param name="to">The plot's entrance.</param>
    /// <param name="now">The time in milliseconds.</param>
    public bool LookFrom(IEnumerable<HousingShardSpot> shards, Vector3 to, long now) =>
        Ask(shards.SelectMany(s => NavmeshWalker.FloorsAt(s.Position).Select(floor => (s, floor, to))), now);

    /// <summary>Asks vnavmesh for the ways from the character to the shards. False when it can't say.</summary>
    /// <param name="shards">The shards.</param>
    /// <param name="me">Where the character is.</param>
    /// <param name="inSight">Where a shard stands when the character can see it, else null.</param>
    /// <param name="now">The time in milliseconds.</param>
    public bool LookTo(IEnumerable<HousingShardSpot> shards, Vector3 me, Func<HousingShardSpot, Vector3?> inSight, long now) =>
        Ask(shards.SelectMany(s => (inSight(s) is { } stone ? [stone] : NavmeshWalker.FloorsAt(s.Position)).Select(place => (s, me, place))), now);

    /// <summary>Gets a value indicating whether vnavmesh is still looking.</summary>
    public bool Looking(long now) => now - askedAt < AnswerMs && ways.Exists(w => !w.Path.IsCompleted);

    /// <summary>Gets the shortest walk of those that get there, and how long it is, or null when none does.</summary>
    /// <param name="longest">The longest walk worth taking.</param>
    public (ShardWay Way, float Length)? Best(float longest) =>
        WardFerry.ShortestWay(ways.Where(w => w.Path.IsCompletedSuccessfully).Select(w => new ShardWay(w.Shard, w.To, w.Path.Result)), longest);

    private bool Ask(IEnumerable<(HousingShardSpot Shard, Vector3 From, Vector3 To)> walks, long now)
    {
        (ways, askedAt) = ([], now);
        foreach (var (shard, from, to) in walks)
        {
            if (NavmeshWalker.FindPath(from, to) is { } path)
            {
                ways.Add((shard, to, path));
            }
        }

        return ways.Count > 0;
    }
}
#endif
