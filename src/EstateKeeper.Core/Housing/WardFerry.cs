using System.Numerics;
using EstateKeeper.Core.Decorating;

namespace EstateKeeper.Core.Housing;

/// <summary>
/// Plot travel inside a housing district without going back to the city (Renomaly, 2026-12-20). Lifestream changes ward
/// only at a city aetheryte, so a trip from one ward to another in the same district teleported out and back. The ferry
/// skipper by the district's docks offers the same "Go to specified ward", and a trip inside one ward needs no ward
/// change at all. These are the routing rules; the plugin's WardHop does the walking and talking.
/// </summary>
public static class WardFerry
{
    /// <summary>A shard hop costs a loading screen; it is worth taking only when it saves at least this much walking.</summary>
    public const float ShardHopWorth = 40f;

    /// <summary>The farthest EstateKeeper walks to reach a shard before it lets Lifestream teleport instead.</summary>
    public const float MaxWalkToShard = 80f;

    /// <summary>
    /// The longest walk to another shard when there's no way to the nearest. It still beats a teleport, which costs gil and
    /// loads twice.
    /// </summary>
    public const float MaxWayToShard = 160f;

    /// <summary>How near a shard a walk has to begin to tell whether there's a way from it.</summary>
    public const float BesideShard = 25f;

    /// <summary>
    /// The farthest walk to a plot when its shard can't be used. The subdivision is a separate part of the map, about
    /// 1,000 yalms away, so a plot there is never walked to (PR 72 recheck).
    /// </summary>
    public const float MaxWalkToPlot = 300f;

    /// <summary>Walks longer than this call a mount first (Renomaly, 2026-12-21: mount up when a shard is some way off).</summary>
    public const float MountFrom = 35f;

    /// <summary>
    /// How far short of where a walk goes, and how far above or below it, vnavmesh's path may stop and still be worth
    /// walking: the character goes the last few yalms straight at it.
    /// </summary>
    public const float MaxShort = 10f;

    /// <summary>The height that goes with <see cref="MaxShort"/>.</summary>
    public const float MaxShortHeight = 6f;

    /// <summary>
    /// Gets whether vnavmesh's path leads to where a walk goes. Its mesh has gaps: from the Lavender Southeast shard it
    /// knows no way to plot 14, so it walked the character to the nearest place it could reach, below a bank and 53 yalms
    /// short (DalamudQA, 2026-12-23).
    /// </summary>
    /// <param name="path">The path, with the goal itself as its last point.</param>
    /// <param name="goal">Where the walk goes.</param>
    public static bool LeadsTo(IReadOnlyList<Vector3> path, Vector3 goal) =>
        MerchantApproach.End(path, goal) is { } end
        && Vector2.Distance(new Vector2(end.X, end.Z), new Vector2(goal.X, goal.Z)) <= MaxShort
        && MathF.Abs(end.Y - goal.Y) <= MaxShortHeight;

    /// <summary>
    /// Gets whether the character stands on the very plot a trip goes to, such as in its back garden. Lifestream has nothing
    /// to do then; for any other plot of the ward it teleports out and back in.
    /// </summary>
    /// <param name="ward">The trip's ward.</param>
    /// <param name="plot">The trip's plot.</param>
    /// <param name="currentWard">The ward the character is in.</param>
    /// <param name="currentPlot">The plot the character is on, 0 or less on none.</param>
    public static bool IsOnPlot(int ward, int plot, int currentWard, int currentPlot) =>
        plot > 0 && ward == currentWard && plot == currentPlot;

    /// <summary>Picks the shortest walk between shards and where a trip goes or starts, among those that get there.</summary>
    /// <param name="ways">The walks vnavmesh was asked for.</param>
    /// <param name="longest">The longest walk worth taking.</param>
    /// <returns>The walk and its length, or null when none gets there.</returns>
    public static (ShardWay Way, float Length)? ShortestWay(IEnumerable<ShardWay> ways, float longest = float.MaxValue)
    {
        var lead = ways.Where(w => LeadsTo(w.Path, w.To)).Select(w => (Way: w, Length: MerchantApproach.Length(w.Path))).Where(w => w.Length <= longest).ToList();
        return lead.Count == 0 ? null : lead.MinBy(w => w.Length);
    }

    /// <summary>
    /// Picks the shard to walk to a plot from: the one nearest its entrance, in the plot's own part of the ward.
    /// </summary>
    /// <param name="entrance">The plot's entrance.</param>
    /// <param name="shards">The district's shards.</param>
    /// <param name="deadEnds">Rows of the shards that turned out to have no way there.</param>
    /// <returns>The shard, or null when none is left.</returns>
    public static HousingShardSpot? ShardFor(Vector3 entrance, IEnumerable<HousingShardSpot> shards, IReadOnlySet<uint> deadEnds) =>
        MerchantApproach.Best(shards, [entrance], deadEnds) is { } best && best.Distance <= MaxWalkToPlot ? best.Shard : null;

    /// <summary>Gets whether to call a mount before walking this far: once per walk, and not when already riding.</summary>
    public static bool ShouldMount(float distance, bool mounted, bool alreadyTried) =>
        !mounted && !alreadyTried && distance > MountFrom;

    /// <summary>Gets whether a district has a ferry skipper who changes ward (the Lavender Beds and Shirogane docks).</summary>
    public static bool HasSkipper(ResidentialDistrict district) =>
        district is ResidentialDistrict.LavenderBeds or ResidentialDistrict.Shirogane;

    /// <summary>
    /// Gets the HousingAethernet row of the shard beside the skipper's dock: Amethyst Shallows in the Lavender Beds,
    /// Akanegumo Bridge in Shirogane, or their subdivision copies. Null for districts without a skipper.
    /// </summary>
    public static uint? DockShard(ResidentialDistrict district, bool subdivision) => district switch
    {
        ResidentialDistrict.LavenderBeds => subdivision ? 1966111u : 1966103u,
        ResidentialDistrict.Shirogane => subdivision ? 1966139u : 1966129u,
        _ => null,
    };

    /// <summary>Gets whether a plot (1 to 60) is in the subdivision, which has its own copy of each shard.</summary>
    public static bool InSubdivision(int plot) => plot > 30;

    /// <summary>Decides how to start a plot trip from where the player stands.</summary>
    public static FerryRoute Plan(FerryStart start)
    {
        ArgumentNullException.ThrowIfNull(start);
        if (!start.SameWorld || start.CurrentDistrict != start.TargetDistrict || start.CurrentWard < 1)
        {
            return FerryRoute.Lifestream;
        }

        if (start.CurrentWard == start.TargetWard)
        {
            return FerryRoute.SameWard;
        }

        if (!HasSkipper(start.TargetDistrict))
        {
            return FerryRoute.Lifestream;
        }

        // The skipper is in sight: walk to it, unless a shard close by gets there quicker (Renomaly: "Use shard to
        // skipper if its closest").
        if (start.SkipperDistance is { } skipper && (start.NearestShardDistance is not { } shard || start.NearestShardIsDock || skipper <= shard + ShardHopWorth))
        {
            return FerryRoute.WalkToSkipper;
        }

        if (start.NearestShardDistance is { } near && near <= MaxWalkToShard)
        {
            // Standing by the dock's own shard: the skipper is a short walk away.
            return start.NearestShardIsDock ? FerryRoute.WalkToSkipper : FerryRoute.ShardToSkipper;
        }

        return FerryRoute.Lifestream;
    }

    /// <summary>
    /// Decides the last stretch inside the right ward: walk straight to the plot, or hop to the shard nearest it first.
    /// </summary>
    /// <param name="toPlot">How far the player is from the plot's entrance.</param>
    /// <param name="shardToPlot">How far the shard nearest the plot is from its entrance.</param>
    /// <param name="atThatShard">Whether the player already stands at that shard.</param>
    public static bool HopToPlotShard(float toPlot, float shardToPlot, bool atThatShard) =>
        !atThatShard && toPlot > shardToPlot + ShardHopWorth;
}

/// <summary>A walk from a shard to a plot, or from the character to a shard.</summary>
/// <param name="Shard">The shard.</param>
/// <param name="To">Where the walk should end.</param>
/// <param name="Path">vnavmesh's path.</param>
public readonly record struct ShardWay(HousingShardSpot Shard, Vector3 To, IReadOnlyList<Vector3> Path);

/// <summary>How a plot trip starts.</summary>
public enum FerryRoute
{
    /// <summary>Hand the whole trip to Lifestream (another world or district, a district with no skipper, nothing close).</summary>
    Lifestream,

    /// <summary>Already in the right ward: walk, or hop to the plot's shard, without changing ward.</summary>
    SameWard,

    /// <summary>Walk to the ferry skipper and change ward there.</summary>
    WalkToSkipper,

    /// <summary>Walk to the nearest shard, hop to the dock's shard, then talk to the skipper.</summary>
    ShardToSkipper,
}

/// <summary>Where a plot trip starts from.</summary>
/// <param name="SameWorld">Whether the player is on the plot's world.</param>
/// <param name="CurrentDistrict">The housing district the player is in, if any.</param>
/// <param name="CurrentWard">The ward the player is in (1 to 30), or 0 outside a ward.</param>
/// <param name="TargetDistrict">The plot's district.</param>
/// <param name="TargetWard">The plot's ward.</param>
/// <param name="SkipperDistance">How far the ferry skipper is, when in sight.</param>
/// <param name="NearestShardDistance">How far the nearest aethernet shard is, when in sight.</param>
/// <param name="NearestShardIsDock">Whether that nearest shard is the one beside the skipper's dock.</param>
public sealed record FerryStart(
    bool SameWorld,
    ResidentialDistrict? CurrentDistrict,
    int CurrentWard,
    ResidentialDistrict TargetDistrict,
    int TargetWard,
    float? SkipperDistance,
    float? NearestShardDistance,
    bool NearestShardIsDock);
