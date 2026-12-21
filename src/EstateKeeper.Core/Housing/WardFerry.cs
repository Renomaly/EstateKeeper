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
    /// The farthest walk to a plot when its shard can't be used. The subdivision is a separate part of the map, about
    /// 1,000 yalms away, so a plot there is never walked to (PR 72 recheck).
    /// </summary>
    public const float MaxWalkToPlot = 300f;

    /// <summary>Walks longer than this call a mount first (Renomaly, 2026-12-21: mount up when a shard is some way off).</summary>
    public const float MountFrom = 35f;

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
