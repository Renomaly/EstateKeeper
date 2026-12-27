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
    /// Gets where the walkable part of a path ends, or null for no path. vnavmesh answers with a path to the nearest point
    /// it can reach and then adds the goal itself as the last point, so a path that stops short shows in the point before
    /// the last.
    /// </summary>
    /// <param name="path">The path's points, first to last.</param>
    /// <param name="goal">Where it should go.</param>
    /// <returns>The place.</returns>
    public static Vector3? End(IReadOnlyList<Vector3> path, Vector3 goal) =>
        path.Count == 0 ? null
        : path.Count > 1 && Vector3.Distance(path[^1], goal) < 0.01f ? path[^2]
        : path[^1];

    /// <summary>
    /// Gives a path from MappingTheRealm the end vnavmesh's has. vnavmesh always adds the goal as the last point.
    /// MappingTheRealm adds it only when the walk ends beside the goal; a walk right up to it ends with the goal once, and
    /// the corner before it looked like where the walk stops (DalamudQA on PR 150, 2026-12-27).
    /// </summary>
    /// <param name="path">The path's points, first to last; none for no way.</param>
    /// <param name="goal">Where it should go.</param>
    /// <param name="onMesh">Whether the character can stand right at the goal, so the walk goes all the way.</param>
    /// <returns>The path, with the goal twice at its end when the walk goes all the way.</returns>
    public static List<Vector3> WithGoalAdded(List<Vector3> path, Vector3 goal, bool onMesh) =>
        onMesh && path.Count > 0 && Vector3.Distance(path[^1], goal) < 0.01f ? [.. path, goal] : path;

    /// <summary>Whether a path gets to its goal.</summary>
    /// <param name="path">The path's points, first to last.</param>
    /// <param name="goal">Where it should go.</param>
    /// <returns>True when the walkable part ends at the goal.</returns>
    public static bool Reaches(IReadOnlyList<Vector3> path, Vector3 goal) =>
        End(path, goal) is { } end && Vector3.Distance(end, goal) <= MaxGap && MathF.Abs(end.Y - goal.Y) <= MaxHeightGap;

    /// <summary>Gets how long the walkable part of a path is.</summary>
    /// <param name="path">The path's points, first to last.</param>
    /// <returns>The length in yalms.</returns>
    public static float Length(IReadOnlyList<Vector3> path)
    {
        var length = 0f;
        for (var i = 1; i < path.Count; i++)
        {
            length += Vector3.Distance(path[i - 1], path[i]);
        }

        return length;
    }

    /// <summary>
    /// Whether a way is so roundabout that a shard hop beats it: the Goblet's subdivision merchant is 125 yalms from
    /// a house there and about 550 on foot, right round the ward (Renomaly, 2026-12-22).
    /// </summary>
    /// <param name="length">How long the way is.</param>
    /// <param name="straight">How far the goal is in a straight line.</param>
    /// <returns>True when it goes a long way round.</returns>
    public static bool IsLongWayRound(float length, float straight) => length > (straight * 2f) + 60f;

    /// <summary>
    /// Picks the place that takes the shortest walk among those a path reaches, or null when none is reached.
    /// </summary>
    /// <param name="paths">Each place with the path to it.</param>
    /// <returns>The place and how long the walk is.</returns>
    public static (Vector3 Place, float Length)? ShortestWalk(IEnumerable<(Vector3 Place, IReadOnlyList<Vector3> Path)> paths)
    {
        (Vector3 Place, float Length)? best = null;
        foreach (var (place, path) in paths)
        {
            if (Reaches(path, place) && Length(path) is var length && (best is null || length < best.Value.Length))
            {
                best = (place, length);
            }
        }

        return best;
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
