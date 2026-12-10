using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Planning;

/// <summary>A move the player is weighing: an owned house to a new plot.</summary>
public sealed class RelocationPlan
{
    /// <summary>Gets or sets the plan's id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the estate being moved.</summary>
    public Guid EstateId { get; set; }

    /// <summary>Gets or sets the current plot's size.</summary>
    public PlotSize FromSize { get; set; } = PlotSize.Small;

    /// <summary>Gets or sets what the current plot cost.</summary>
    public long FromPrice { get; set; }

    /// <summary>Gets or sets where the target plot is, as the player describes it.</summary>
    public string TargetLabel { get; set; } = string.Empty;

    /// <summary>Gets or sets the target plot's size.</summary>
    public PlotSize TargetSize { get; set; } = PlotSize.Small;

    /// <summary>Gets or sets the target plot's price.</summary>
    public long TargetPrice { get; set; }

    /// <summary>Gets or sets how many furnishings are placed indoors.</summary>
    public int IndoorItems { get; set; }

    /// <summary>Gets or sets how many furnishings are placed outdoors.</summary>
    public int OutdoorItems { get; set; }
}

/// <summary>What a relocation costs and what it leaves behind.</summary>
/// <param name="Refund">Gil back from the current plot.</param>
/// <param name="NetCost">Target price minus the refund, never below zero (a bigger refund isn't paid out).</param>
/// <param name="IndoorOver">Indoor furnishings over the number that moves with the house.</param>
/// <param name="OutdoorOver">Outdoor furnishings over the number that moves with the house.</param>
/// <param name="SizeChanges">Whether the house changes size.</param>
public sealed record RelocationCost(long Refund, long NetCost, int IndoorOver, int OutdoorOver, bool SizeChanges);

/// <summary>
/// Relocation rules from the official Lodestone housing guide and the patch 4.1 relocation notice: about 15% of the old
/// plot's price comes off the new one (stated as 30% of its minimum value), any excess isn't paid out, and the move
/// can't finish while the house plus storeroom holds more than 400 indoor or 40 outdoor furnishings, whatever the size.
/// </summary>
public static class RelocationMath
{
    /// <summary>Share of the current plot's price refunded on relocation.</summary>
    public const double RefundShare = 0.15;

    /// <summary>Indoor furnishings that move with the house.</summary>
    public const int IndoorCarried = 400;

    /// <summary>Outdoor furnishings that move with the house.</summary>
    public const int OutdoorCarried = 40;

    /// <summary>Works out a plan's cost.</summary>
    public static RelocationCost Cost(RelocationPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var refund = (long)Math.Round(Math.Max(0, plan.FromPrice) * RefundShare);
        return new RelocationCost(
            refund,
            Math.Max(0, Math.Max(0, plan.TargetPrice) - refund),
            Math.Max(0, plan.IndoorItems - IndoorCarried),
            Math.Max(0, plan.OutdoorItems - OutdoorCarried),
            plan.FromSize != plan.TargetSize);
    }

    /// <summary>Gets the normal storeroom limit (indoor, outdoor) for a house size, which applies again after a move.</summary>
    public static (int Indoor, int Outdoor) StoreroomLimit(PlotSize size) => size switch
    {
        PlotSize.Small => (200, 20),
        PlotSize.Medium => (300, 30),
        _ => (400, 40),
    };

    /// <summary>Gets the top price for a size, a sensible default when the actual price isn't known.</summary>
    public static long DefaultPrice(PlotSize size) => HousingCosts.PlotTiers(size).FirstOrDefault();
}
