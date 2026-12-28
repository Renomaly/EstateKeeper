namespace EstateKeeper.Core.Decorating;

/// <summary>Which worlds a shopping run may visit.</summary>
public enum TravelScope
{
    /// <summary>Only the home world.</summary>
    HomeWorld,

    /// <summary>The home world's data centre.</summary>
    DataCentre,

    /// <summary>Every data centre in the region.</summary>
    Region,
}

/// <summary>
/// The settings a shopping run is planned and authorised with (plan Phase 4). The player's defaults live once in
/// Settings › Shopping; a project keeps only what it changes, in <see cref="RunOverrides"/>, never a second copy.
/// </summary>
public sealed record ShoppingPreferences
{
    /// <summary>Gets the strategy (Renomaly's default: Balanced).</summary>
    public RouteStrategy Strategy { get; init; } = RouteStrategy.Balanced;

    /// <summary>Gets the travel scope.</summary>
    public TravelScope Scope { get; init; } = TravelScope.Region;

    /// <summary>Gets what an extra world must save for Balanced.</summary>
    public long WorldThreshold { get; init; } = 20_000;

    /// <summary>Gets what a data centre transfer must save for Balanced.</summary>
    public long TransferThreshold { get; init; } = 100_000;

    /// <summary>Gets the price tolerance in percent.</summary>
    public int TolerancePercent { get; init; } = 10;

    /// <summary>Gets the gil the run always leaves.</summary>
    public long KeepGil { get; init; } = 100_000;

    /// <summary>Gets the extra pieces a purchase may bring.</summary>
    public int MaxExcess { get; init; }

    /// <summary>Gets a value indicating whether the run goes home at the end.</summary>
    public bool ReturnHome { get; init; } = true;

    /// <summary>Gets a value indicating whether pieces in retainers and storerooms count as owned.</summary>
    public bool CountRetrieval { get; init; } = true;

    /// <summary>Gets a value indicating whether pieces placed in another house count as owned.</summary>
    public bool CountPlacedElsewhere { get; init; }

    /// <summary>Gets the worlds never visited.</summary>
    public IReadOnlyList<string> ExcludedWorlds { get; init; } = [];

    /// <summary>Gets how old a world's market prices may be, in hours, before the planner ignores them.</summary>
    public double MaxPriceAgeHours { get; init; } = 24;

    /// <summary>Gets what another world may charge when a planned listing is gone.</summary>
    public FallbackRule Fallback { get; init; } = FallbackRule.Limited;

    /// <summary>Gets how far above the price first planned a fallback world may go, in percent, under <see cref="FallbackRule.Limited"/>.</summary>
    public int FallbackPercent { get; init; } = 25;

    /// <summary>
    /// Gets what a fallback must save before the run adds a world or a data centre transfer for it, as the strategy
    /// has it: anything for Maximum Savings, the two thresholds for Balanced, never for Fastest.
    /// </summary>
    public (long World, long Transfer) DetourMustSave => Strategy switch
    {
        RouteStrategy.MaximumSavings => (0, 0),
        RouteStrategy.Fastest => (long.MaxValue, long.MaxValue),
        _ => (Math.Max(0, WorldThreshold), Math.Max(0, TransferThreshold)),
    };

    /// <summary>Gets the most one piece first planned at <paramref name="planned"/> may cost on a fallback world, before tax; null for no ceiling.</summary>
    public long? FallbackCeilingFor(long planned) => FallbackCeiling.Of(planned, TolerancePercent, Fallback, FallbackPercent);

    /// <summary>Applies a project's changes on top of these defaults.</summary>
    /// <param name="overrides">The project's changes, or null.</param>
    /// <returns>The settings the project's runs use.</returns>
    public ShoppingPreferences With(RunOverrides? overrides)
    {
        if (overrides is null)
        {
            return this;
        }

        return this with
        {
            Strategy = overrides.Strategy ?? Strategy,
            Scope = overrides.Scope ?? Scope,
            WorldThreshold = Math.Max(0, overrides.WorldThreshold ?? WorldThreshold),
            TransferThreshold = Math.Max(0, overrides.TransferThreshold ?? TransferThreshold),
            TolerancePercent = Math.Clamp(overrides.TolerancePercent ?? TolerancePercent, 0, 500),
            KeepGil = Math.Max(0, overrides.KeepGil ?? KeepGil),
            MaxExcess = Math.Max(0, overrides.MaxExcess ?? MaxExcess),
            ReturnHome = overrides.ReturnHome ?? ReturnHome,
            CountRetrieval = overrides.CountRetrieval ?? CountRetrieval,
            CountPlacedElsewhere = overrides.CountPlacedElsewhere ?? CountPlacedElsewhere,
            MaxPriceAgeHours = Math.Max(1, overrides.MaxPriceAgeHours ?? MaxPriceAgeHours),
            Fallback = overrides.Fallback ?? Fallback,
            FallbackPercent = Math.Clamp(overrides.FallbackPercent ?? FallbackPercent, 0, 500),
            ExcludedWorlds = ExcludedWorlds.Concat(overrides.ExcludedWorlds).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
        };
    }
}

/// <summary>What one project changes from the defaults. Null means "use my default".</summary>
public sealed class RunOverrides
{
    /// <summary>Gets or sets the strategy.</summary>
    public RouteStrategy? Strategy { get; set; }

    /// <summary>Gets or sets the travel scope.</summary>
    public TravelScope? Scope { get; set; }

    /// <summary>Gets or sets the world threshold.</summary>
    public long? WorldThreshold { get; set; }

    /// <summary>Gets or sets the transfer threshold.</summary>
    public long? TransferThreshold { get; set; }

    /// <summary>Gets or sets the price tolerance in percent.</summary>
    public int? TolerancePercent { get; set; }

    /// <summary>Gets or sets the gil to keep.</summary>
    public long? KeepGil { get; set; }

    /// <summary>Gets or sets the extra pieces allowed.</summary>
    public int? MaxExcess { get; set; }

    /// <summary>Gets or sets whether the run goes home at the end.</summary>
    public bool? ReturnHome { get; set; }

    /// <summary>Gets or sets whether pieces to retrieve count as owned.</summary>
    public bool? CountRetrieval { get; set; }

    /// <summary>Gets or sets whether pieces placed in another house count as owned.</summary>
    public bool? CountPlacedElsewhere { get; set; }

    /// <summary>Gets or sets how old market prices may be, in hours, for this project's plans.</summary>
    public double? MaxPriceAgeHours { get; set; }

    /// <summary>Gets or sets what another world may charge when a planned listing is gone.</summary>
    public FallbackRule? Fallback { get; set; }

    /// <summary>Gets or sets how far above the price first planned a fallback world may go, in percent.</summary>
    public int? FallbackPercent { get; set; }

    /// <summary>Gets or sets worlds skipped for this project's runs, on top of the default list.</summary>
    public List<string> ExcludedWorlds { get; set; } = [];

    /// <summary>Gets or sets items left out of this project's runs (unticked in the planner).</summary>
    public List<uint> SkippedItems { get; set; } = [];

    /// <summary>Gets or sets the items the list doesn't collect from retainers (unticked in the planner's Collect stop).</summary>
    public List<uint> NotCollected { get; set; } = [];

    /// <summary>
    /// Gets or sets the items the list buys although a retainer holds them ("Buy instead" on an unticked row of the
    /// planner's Collect stop; Renomaly approved estatekeeper/retainer-buy-instead-concept.png, 2026-12-15).
    /// </summary>
    public List<uint> BuyInstead { get; set; } = [];

    /// <summary>Gets a value indicating whether nothing is changed.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEmpty => Strategy is null && Scope is null && WorldThreshold is null && TransferThreshold is null && TolerancePercent is null
        && KeepGil is null && MaxExcess is null && ReturnHome is null && CountRetrieval is null && CountPlacedElsewhere is null && MaxPriceAgeHours is null
        && Fallback is null && FallbackPercent is null && ExcludedWorlds.Count == 0 && SkippedItems.Count == 0 && NotCollected.Count == 0 && BuyInstead.Count == 0;
}

/// <summary>
/// What the player confirmed in the review: the most a run may spend and what it must leave. The figure on screen is
/// the one the run enforces (plan Phase 4).
/// </summary>
/// <param name="Estimate">The run's estimated total, tax included.</param>
/// <param name="TolerancePercent">The price tolerance.</param>
/// <param name="KeepGil">Gil the run always leaves.</param>
public sealed record RunAuthorisation(long Estimate, int TolerancePercent, long KeepGil)
{
    /// <summary>
    /// Gets what an interrupted run left of its limit, when this run continues it (Renomaly approved
    /// estatekeeper/continue-run-concept.png, 2026-12-15): the two runs together never spend more than the first
    /// was allowed. Null for a run of its own.
    /// </summary>
    public long? Carried { get; init; }

    /// <summary>
    /// Gets a value indicating whether the player ticked, in the review, that a continued run may have a limit of
    /// its own because what was left no longer covers it (Renomaly, 2026-12-15). Never set by the plugin itself,
    /// and separate from accepting a price above an item's ceiling.
    /// </summary>
    public bool Raised { get; init; }

    /// <summary>Gets the lists with a spending limit of their own, such as a growing plan's, and what each one's part of the run should cost.</summary>
    public IReadOnlyList<(RunCap Cap, long Part)> Capped { get; init; } = [];

    /// <summary>Gets the lists whose own limit doesn't cover their part of the run. It can't start before the player raises it.</summary>
    public IReadOnlyList<(RunCap Cap, long Part)> Short => [.. Capped.Where(c => c.Part > c.Cap.Left)];

    /// <summary>
    /// Gets the limit a run of its own would get: the estimate plus the tolerance, less what the lists with a limit of their
    /// own can't pay of that.
    /// </summary>
    public long Fresh => Math.Max(0, WithTolerance(Estimate) - Capped.Sum(c => Math.Max(0, WithTolerance(c.Part) - c.Cap.Left)));

    /// <summary>
    /// Gets the most the run may spend: the estimate plus the tolerance; for a continued run what the first one
    /// left, unless that is too little and the player raised it.
    /// </summary>
    public long Limit => Carried is { } left && !(Raised && Estimate > left) ? Math.Min(Math.Max(0, left), Capped.Count == 0 ? long.MaxValue : Fresh) : Fresh;

    /// <summary>Gets a value indicating whether the limit is one the player raised for a continued run.</summary>
    public bool IsRaised => Carried is { } left && Raised && Estimate > left;

    /// <summary>Gets a value indicating whether what the first run left doesn't cover this run's estimate and the player hasn't raised it.</summary>
    public bool CarriedTooLittle => Carried is { } left && Estimate > left && !Raised;

    /// <summary>Gets why the run can't start with this much gil, or null.</summary>
    public string? RefuseStart(long gil) => Estimate > 0 ? SpendGuard.RefuseStart(Estimate, gil, Math.Max(0, KeepGil)) : null;

    /// <summary>Gets why a purchase must not go ahead, or null.</summary>
    public string? Refuse(long price, long spent, long gil) => SpendGuard.Refuse(price, spent, Limit, gil, Math.Max(0, KeepGil));

    /// <summary>Gets the most a part of the run may cost: what it should cost, and the tolerance.</summary>
    /// <param name="gil">What it should cost.</param>
    /// <returns>The gil.</returns>
    public long WithTolerance(long gil) => SpendGuard.Limit(Math.Max(0, gil), Math.Max(0, TolerancePercent));
}

/// <summary>Whether the bags can hold what a run buys.</summary>
public static class InventoryCapacity
{
    /// <summary>Counts the bag slots a set of purchases needs.</summary>
    /// <param name="purchases">Per item: pieces to buy, the item's stack size, and room left in stacks already in the bags.</param>
    /// <returns>Slots needed.</returns>
    public static int SlotsNeeded(IEnumerable<(int Quantity, int StackSize, int RoomInStacks)> purchases)
    {
        ArgumentNullException.ThrowIfNull(purchases);
        var slots = 0;
        foreach (var (quantity, stackSize, room) in purchases)
        {
            var left = Math.Max(0, quantity) - Math.Max(0, room);
            if (left > 0)
            {
                var stack = Math.Max(1, stackSize);
                slots += (left + stack - 1) / stack;
            }
        }

        return slots;
    }

    /// <summary>The most of one crystal, shard or cluster the crystal bag holds.</summary>
    public const int CrystalBagLimit = 9_999;

    /// <summary>Gets whether an item goes to the crystal bag instead of a bag slot (shards, crystals and clusters, ids 2 to 19).</summary>
    public static bool IsCrystal(uint itemId) => itemId is >= 2 and <= 19;

    /// <summary>
    /// Gets whether a purchase fits the bags: into room left in stacks already held, else into free slots. Lets a run
    /// keep buying a stackable item when every slot is taken but its stack has room (general shopping, 2026-12-17).
    /// </summary>
    /// <param name="quantity">Pieces the purchase adds.</param>
    /// <param name="stackSize">The item's stack size.</param>
    /// <param name="roomInStacks">Room left in stacks of it already in the bags (or the crystal bag).</param>
    /// <param name="freeSlots">Empty bag slots.</param>
    /// <returns>True when it fits.</returns>
    public static bool Fits(int quantity, int stackSize, int roomInStacks, int freeSlots)
    {
        var left = Math.Max(0, quantity) - Math.Max(0, roomInStacks);
        return left <= 0 || SlotsNeeded([(left, stackSize, 0)]) <= Math.Max(0, freeSlots);
    }

    /// <summary>Gets the warning when the bags are too full, or null.</summary>
    public static string? Shortfall(int needed, int free) =>
        needed > free ? $"Needs {needed} free inventory slot{(needed == 1 ? string.Empty : "s")}, you have {free}." : null;
}
