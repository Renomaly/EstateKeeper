using System.Numerics;

namespace EstateKeeper.Core.Decorating;

/// <summary>A residential aethernet shard: its HousingAethernet row, name and place on the ground plane (x, z).</summary>
/// <param name="Row">The HousingAethernet row.</param>
/// <param name="Name">The shard's name.</param>
/// <param name="Position">Where it stands on the ground plane.</param>
public readonly record struct HousingShardSpot(uint Row, string Name, Vector2 Position);

/// <summary>
/// How the shopping run gets to a merchant in a housing district. The shard nearest as the crow flies can be on another
/// terrace with no way up that vnavmesh knows: the Goblet's subdivision merchant stands 8 yalms above the Goblet
/// Exchange Subdivision shard, and the run walked into the wall below them (Renomaly's log, 2026-12-22).
/// </summary>
public static class MerchantApproach
{
    /// <summary>
    /// How far from the goal a path may end and still count as getting there. Merchants stand behind counters, off the
    /// mesh: real paths to them end up to 4.6 yalms away.
    /// </summary>
    public const float MaxGap = 5f;

    /// <summary>How far above or below the goal a path may end and still be on the same floor.</summary>
    public const float MaxHeightGap = 3f;

    /// <summary>
    /// Whether a path gets to its goal. vnavmesh answers with a path to the nearest point it can reach and then adds
    /// the goal itself as the last point, so a path that stops short shows in the point before the last.
    /// </summary>
    /// <param name="path">The path's points, first to last.</param>
    /// <param name="goal">Where it should go.</param>
    /// <returns>True when the walkable part ends at the goal.</returns>
    public static bool Reaches(IReadOnlyList<Vector3> path, Vector3 goal)
    {
        if (path.Count == 0)
        {
            return false;
        }

        var end = path.Count > 1 && Vector3.Distance(path[^1], goal) < 0.01f ? path[^2] : path[^1];
        return Vector3.Distance(end, goal) <= MaxGap && MathF.Abs(end.Y - goal.Y) <= MaxHeightGap;
    }

    /// <summary>
    /// Picks the shard to take: the one closest to any place the merchant stands in the district (each merchant stands
    /// once in the main division and once in the subdivision), leaving out shards already found not to lead there.
    /// </summary>
    /// <param name="shards">The district's shards.</param>
    /// <param name="spots">Where the merchant stands.</param>
    /// <param name="deadEnds">Rows of shards with no way to the merchant.</param>
    /// <returns>The shard and how far it is from the merchant, or null when none is left.</returns>
    public static (HousingShardSpot Shard, float Distance)? Best(IEnumerable<HousingShardSpot> shards, IReadOnlyList<Vector3> spots, IReadOnlySet<uint> deadEnds)
    {
        (HousingShardSpot Shard, float Distance)? best = null;
        foreach (var shard in shards)
        {
            if (deadEnds.Contains(shard.Row))
            {
                continue;
            }

            foreach (var spot in spots)
            {
                var distance = Vector2.Distance(shard.Position, new Vector2(spot.X, spot.Z));
                if (best is null || distance < best.Value.Distance)
                {
                    best = (shard, distance);
                }
            }
        }

        return best;
    }
}
