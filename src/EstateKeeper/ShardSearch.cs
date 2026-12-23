#if !QA_BUILD
using System.Numerics;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Housing;

namespace EstateKeeper;

/// <summary>
/// Looks for the shard to walk to a plot from when there's no way there from the nearest one: the one with the shortest
/// walk that vnavmesh knows. The game says where shards stand only on the map, so each floor there is asked about.
/// </summary>
internal sealed class ShardSearch
{
    private const long AnswerMs = 8_000;

    private List<(HousingShardSpot Shard, Task<List<Vector3>> Path)> ways = [];
    private Vector3 goal;
    private long askedAt;

    /// <summary>Asks vnavmesh for the ways from the shards. False when it can't say.</summary>
    public bool Look(IEnumerable<HousingShardSpot> shards, Vector3 to, long now)
    {
        (ways, goal, askedAt) = ([], to, now);
        foreach (var shard in shards)
        {
            foreach (var floor in NavmeshWalker.FloorsAt(shard.Position))
            {
                if (NavmeshWalker.FindPath(floor, to) is { } path)
                {
                    ways.Add((shard, path));
                }
            }
        }

        return ways.Count > 0;
    }

    /// <summary>Gets a value indicating whether vnavmesh is still looking.</summary>
    public bool Looking(long now) => now - askedAt < AnswerMs && ways.Exists(w => !w.Path.IsCompleted);

    /// <summary>Gets the shard with the shortest walk and how long that is, or null when none leads there.</summary>
    public (HousingShardSpot Shard, float Length)? Best() =>
        WardFerry.ShortestWay(ways.Where(w => w.Path.IsCompletedSuccessfully).Select(w => (w.Shard, (IReadOnlyList<Vector3>)w.Path.Result)), goal);
}
#endif
