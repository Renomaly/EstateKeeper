using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Money;

/// <summary>Gil a character had when last seen, read from the game.</summary>
public sealed class GilSnapshot
{
    /// <summary>Gets or sets the character.</summary>
    public ulong CharacterId { get; set; }

    /// <summary>Gets or sets the gil the character carries.</summary>
    public long Gil { get; set; }

    /// <summary>Gets or sets when <see cref="Gil"/> was read.</summary>
    public DateTimeOffset GilAt { get; set; }

    /// <summary>Gets or sets the total gil held by the character's retainers, if they have been seen.</summary>
    public long? RetainerGil { get; set; }

    /// <summary>Gets or sets when <see cref="RetainerGil"/> was read.</summary>
    public DateTimeOffset? RetainerGilAt { get; set; }

    /// <summary>Gets the character's gil plus their retainers'.</summary>
    public long Total => Gil + (RetainerGil ?? 0);
}

/// <summary>Who a budget counts gil for.</summary>
public enum BudgetScope
{
    /// <summary>Every tracked character.</summary>
    Everyone,

    /// <summary>Characters with a given account label.</summary>
    Account,

    /// <summary>One character.</summary>
    Character,
}

/// <summary>A planned cost that is not a lottery deposit or a wishlist item, such as a permit.</summary>
public sealed class BudgetLine
{
    /// <summary>Gets or sets the line's id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets what it is for.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the cost in gil.</summary>
    public long Amount { get; set; }
}

/// <summary>Where a housing goal stands.</summary>
public enum GoalStatus
{
    /// <summary>Being worked towards.</summary>
    Active,

    /// <summary>Set aside for now: not suggested anywhere, and its gil isn't counted as competing.</summary>
    Paused,

    /// <summary>Done: the house was bought or the move made.</summary>
    Completed,

    /// <summary>No longer wanted, but kept for reference.</summary>
    Archived,
}

/// <summary>A housing savings goal.</summary>
public sealed class Budget
{
    /// <summary>Gets or sets the gil the goal had, once a day, for its pace estimate (see <see cref="GoalPace"/>).</summary>
    public List<GoalProgressPoint> Progress { get; set; } = [];

    /// <summary>Gets or sets the budget's id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets its name, such as "Medium house".</summary>
    public string Name { get; set; } = "Housing fund";

    /// <summary>Gets or sets the plot or purchase goal in gil.</summary>
    public long GoalGil { get; set; }

    /// <summary>Gets or sets the plot size the goal is for, or null for an apartment or a custom goal.</summary>
    public PlotSize? Size { get; set; }

    /// <summary>Gets or sets whose gil counts.</summary>
    public BudgetScope Scope { get; set; }

    /// <summary>Gets or sets the account label, for <see cref="BudgetScope.Account"/>.</summary>
    public string AccountTag { get; set; } = string.Empty;

    /// <summary>Gets or sets the character, for <see cref="BudgetScope.Character"/>.</summary>
    public ulong CharacterId { get; set; }

    /// <summary>Gets or sets a value indicating whether retainer gil counts.</summary>
    public bool IncludeRetainers { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the furnishing wishlist's remaining cost is part of the plan.</summary>
    public bool IncludeWishlist { get; set; } = true;

    /// <summary>Gets or sets other planned costs.</summary>
    public List<BudgetLine> Lines { get; set; } = [];

    /// <summary>Gets or sets who the house is for: a personal house or a Free Company house. Ignored for apartments.</summary>
    public BuyerType Buyer { get; set; }

    /// <summary>Gets or sets the districts the player would like, or empty for any.</summary>
    public List<ResidentialDistrict> Districts { get; set; } = [];

    /// <summary>Gets or sets the world to buy on, or empty for the characters' home worlds.</summary>
    public string World { get; set; } = string.Empty;

    /// <summary>Gets or sets a house the player already owns that this goal would replace (a move or an upgrade), if any.</summary>
    public Guid? ReplacesEstateId { get; set; }

    /// <summary>Gets or sets a value indicating whether this is the player's primary goal; others are secondary.</summary>
    public bool Primary { get; set; }

    /// <summary>Gets or sets where the goal stands.</summary>
    public GoalStatus Status { get; set; }

    /// <summary>Gets or sets when the status last changed, if ever.</summary>
    public DateTimeOffset? StatusChangedAt { get; set; }

    /// <summary>Gets or sets the goal this one leads to, such as a small FC house now and a large one later.</summary>
    public Guid? NextGoalId { get; set; }

    /// <summary>
    /// Gets or sets who the player said does or doesn't enter for this goal, by content id; null until they said anything.
    /// The others are worked out (see <see cref="Hunt.HuntBoard.EntersByDefault"/>).
    /// </summary>
    public Dictionary<ulong, bool>? Entering { get; set; }

    /// <summary>Gets or sets how many Free Company members enter for it besides the player's own characters.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int OtherMembers { get; set; }

    /// <summary>Gets a value indicating whether the goal is being worked towards.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsActive => Status == GoalStatus.Active;

    /// <summary>Gets a value indicating whether this goal is for a house plot rather than an apartment or something else.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsHouse => Size is not null;
}

/// <summary>How much a wishlist item matters.</summary>
public enum WishPriority
{
    /// <summary>Must have.</summary>
    High,

    /// <summary>Nice to have.</summary>
    Medium,

    /// <summary>Someday.</summary>
    Low,
}

/// <summary>A furnishing the player wants.</summary>
public sealed class WishlistItem
{
    /// <summary>Gets or sets the entry's id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the game item id.</summary>
    public uint ItemId { get; set; }

    /// <summary>Gets or sets the item's name, kept so the list reads even without game data.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether it goes outdoors (yard) rather than indoors.</summary>
    public bool Outdoor { get; set; }

    /// <summary>Gets or sets how many are wanted.</summary>
    public int Quantity { get; set; } = 1;

    /// <summary>Gets or sets how many the player already has.</summary>
    public int Acquired { get; set; }

    /// <summary>Gets or sets the priority.</summary>
    public WishPriority Priority { get; set; } = WishPriority.Medium;

    /// <summary>
    /// Gets or sets which quality counts, for a line on a shopping list (general shopping, Renomaly 2026-12-17).
    /// Decorate lines leave it at Any.
    /// </summary>
    public EstateKeeper.Core.Shopping.ItemQuality Quality { get; set; }

    /// <summary>Gets or sets the estimated price for one, in gil.</summary>
    public long EstimatedPrice { get; set; }

    /// <summary>Gets or sets when the price came from the market board, or null if typed in.</summary>
    public DateTimeOffset? PriceFetchedAt { get; set; }

    /// <summary>Gets or sets when a player last uploaded the market data the price came from, or null when unknown.</summary>
    public DateTimeOffset? PriceUploadedAt { get; set; }

    /// <summary>Gets or sets the world <see cref="EstimatedPrice"/> came from, or null if typed in.</summary>
    public string? PriceWorld { get; set; }

    /// <summary>
    /// Gets or sets the data centre whose cheapest listing <see cref="EstimatedPrice"/> is, when the price came from
    /// "Cheapest on data centre"; null when it came from one world or was typed in.
    /// </summary>
    public string? PriceDataCentre { get; set; }

    /// <summary>Gets or sets the world prices were last looked up on, even when nothing was listed there.</summary>
    public string? CheckedWorld { get; set; }

    /// <summary>Gets or sets the cheapest listings on other worlds in the same region, cheapest first.</summary>
    public List<WorldPrice> Elsewhere { get; set; } = [];

    /// <summary>Gets or sets the estate it is for, or null for "my next house".</summary>
    public Guid? EstateId { get; set; }

    /// <summary>Gets or sets the housing goal this item is budgeted under.</summary>
    public Guid? GoalId { get; set; }

    /// <summary>Gets or sets the decorating project it belongs to, or null for the unsorted wishlist.</summary>
    public Guid? ProjectId { get; set; }

    /// <summary>Gets or sets which floors the project's layout puts it on, from the top down, or null when that isn't known.</summary>
    public List<EstateKeeper.Core.Decorating.FloorPieces>? Floors { get; set; }

    /// <summary>
    /// Gets or sets how many of it the project's layout file had when it was last read, so an update can tell what the player
    /// added. Null when the file had none, and in projects from before this was kept.
    /// </summary>
    public int? InLayout { get; set; }

    /// <summary>Gets or sets how many of the missing ones the next shopping trip buys, or null for all of them.</summary>
    public EstateKeeper.Core.Decorating.TripAmount? ThisTrip { get; set; }

    /// <summary>
    /// Gets or sets the price alert target, with tax as the player typed it: alert when the market is at or below it.
    /// Null uses the percentage rule in Settings (price drop alerts, Renomaly 2026-12-18).
    /// </summary>
    public long? PriceAlertTarget { get; set; }

    /// <summary>Gets or sets the latest price drop seen for this item, or null when there is none.</summary>
    public PriceDropState? PriceDrop { get; set; }

    /// <summary>Gets how many are still needed.</summary>
    public int Remaining => Math.Max(0, Quantity - Acquired);

    /// <summary>Gets the estimated cost of what is still needed. It's in the saved file, so it stays.</summary>
    public long RemainingCost => Remaining * Math.Max(0, EstimatedPrice);
}

/// <summary>Common housing costs, for quick budget goals and lines.</summary>
public static class HousingCosts
{
    /// <summary>Gets plot price ranges: the starting price, and the top of the range.</summary>
    public static (long Low, long High) PlotPrice(PlotSize size) => size switch
    {
        PlotSize.Small => (3_000_000, 3_750_000),
        PlotSize.Medium => (16_000_000, 20_000_000),
        PlotSize.Large => (40_000_000, 50_000_000),
        _ => (0, 0),
    };

    /// <summary>
    /// Gets the prices a plot of this size can be listed at, highest first. A plot starts at the top
    /// price and drops by 5% of it at a time, down to 80%: a small plot is 3,750,000, 3,562,500,
    /// 3,375,000, 3,187,500 or 3,000,000 gil.
    /// </summary>
    public static IReadOnlyList<long> PlotTiers(PlotSize size)
    {
        var (_, high) = PlotPrice(size);
        return high == 0 ? [] : Enumerable.Range(0, 5).Select(step => high - (high / 20 * step)).ToList();
    }

    /// <summary>Guesses the plot size from a goal inside one of the price ranges, or null.</summary>
    public static PlotSize? SizeForPrice(long gil) =>
        Enum.GetValues<PlotSize>().Cast<PlotSize?>().FirstOrDefault(s => PlotPrice(s!.Value) is var (low, high) && high > 0 && gil >= low && gil <= high);

    /// <summary>Gets the construction permit price for a house size.</summary>
    public static long Permit(PlotSize size) => size switch
    {
        PlotSize.Small => 450_000,
        PlotSize.Medium => 1_000_000,
        PlotSize.Large => 3_000_000,
        _ => 0,
    };

    /// <summary>An apartment's price.</summary>
    public const long Apartment = 500_000;
}

/// <summary>What a crafting material last cost, for estimates of what a piece costs to craft.</summary>
public sealed class MaterialPrice
{
    /// <summary>Gets or sets the material's item id.</summary>
    public uint ItemId { get; set; }

    /// <summary>Gets or sets the cheapest price for one in the region, in gil with tax.</summary>
    public long Price { get; set; }

    /// <summary>Gets or sets when it was looked up.</summary>
    public DateTimeOffset At { get; set; }
}

/// <summary>The cheapest listing for an item on one world.</summary>
public sealed class WorldPrice
{
    /// <summary>Gets or sets the world's name.</summary>
    public string World { get; set; } = string.Empty;

    /// <summary>Gets or sets the price for one, in gil.</summary>
    public long Price { get; set; }
}
