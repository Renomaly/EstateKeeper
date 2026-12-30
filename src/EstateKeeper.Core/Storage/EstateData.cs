using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Watchlist;

namespace EstateKeeper.Core.Storage;

/// <summary>Everything EstateKeeper keeps about the player, saved as one JSON file on their computer.</summary>
public sealed class EstateData
{
    /// <summary>The schema version this build writes.</summary>
    public const int CurrentSchemaVersion = 3;

    /// <summary>Gets or sets the schema version of the stored file.</summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>Gets or sets the known characters.</summary>
    public List<TrackedCharacter> Characters { get; set; } = [];

    /// <summary>Gets or sets the recorded lottery entries.</summary>
    public List<LotteryEntry> Entries { get; set; } = [];

    /// <summary>Gets or sets the crossbreeding plans the player uses, the one that goes first in front; null without any.</summary>
    public List<Gardening.CrossUse>? Crossbreeding { get; set; }

    /// <summary>Gets or sets what the player's gardens gave, or null before the first harvest.</summary>
    public Gardening.HarvestLog? Harvests { get; set; }

    /// <summary>Gets or sets what the player set right in their gardens themselves, or null while there's nothing.</summary>
    public Gardening.OwnRecords? GardenRecords { get; set; }

    /// <summary>Gets or sets the rounds through gardens that are going on or broke off, one for each home; null until there is one.</summary>
    public List<Gardening.Round>? Rounds { get; set; }

    /// <summary>Gets or sets the shopping lists of the plans while a build without Gardening looks after the data, or null. See <see cref="Gardening.PlanLists"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Gardening.PlanLists? PlanListsAside { get; set; }

    /// <summary>Gets or sets the plots the player picked for their characters to enter for, in the lottery that's on or the next; null until there are any.</summary>
    public List<PlotChoice>? PlotChoices { get; set; }

    /// <summary>Gets or sets the player's estates.</summary>
    public List<Estate> Estates { get; set; } = [];

    /// <summary>
    /// Gets or sets the homes other people share with the player's characters, or null before EstateKeeper found one. In a
    /// list of their own, so that a version that doesn't know them never takes them for the player's.
    /// </summary>
    public List<Estate>? SharedHomes { get; set; }

    /// <summary>
    /// Gets or sets the chores, or null before they were kept apart from the homes (Renomaly, 2026-12-27: "the Chores list
    /// shouldn't be locked to a home").
    /// </summary>
    public List<Chore>? Chores { get; set; }

    /// <summary>Gets or sets the auto-demolition suspensions the player recorded.</summary>
    public List<DemolitionPause> DemolitionPauses { get; set; } = [];

    /// <summary>Gets or sets the last gil read for each character.</summary>
    public List<GilSnapshot> Gil { get; set; } = [];

    /// <summary>Gets or sets the housing budgets.</summary>
    public List<Budget> Budgets { get; set; } = [];

    /// <summary>Gets or sets the furnishing wishlist.</summary>
    public List<WishlistItem> Wishlist { get; set; } = [];

    /// <summary>Gets or sets the decorating projects that group wishlist items.</summary>
    public List<EstateKeeper.Core.Decorating.DecorProject> DecorProjects { get; set; } = [];

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="DecorProjects"/> is in the player's own order (newest first, then dragged).
    /// Older saves kept them oldest first (Renomaly, 2026-12-14).
    /// </summary>
    public bool DecorProjectsOrdered { get; set; }

    /// <summary>
    /// Gets or sets the run preferences and left-out items of the unsorted wishlist, which shops as its own list
    /// without being a project (Renomaly, 2026-12-14).
    /// </summary>
    public EstateKeeper.Core.Decorating.RunOverrides? UnsortedShopping { get; set; }

    /// <summary>Gets or sets the player's choices for the furnishings that are in no project, or null when there are none.</summary>
    public List<EstateKeeper.Core.Decorating.ItemOverride>? UnsortedChoices { get; set; }

    /// <summary>Gets or sets what the materials of craftable furnishings last cost, or null before that was looked up.</summary>
    public List<MaterialPrice>? MaterialPrices { get; set; }

    /// <summary>
    /// Gets or sets the purchases and spending limit of the shopping run in progress or last cut off (plan Phase 5),
    /// saved at every change so a purchase is never sent twice after a reload.
    /// </summary>
    public EstateKeeper.Core.Decorating.RunLedger? ActiveRun { get; set; }

    /// <summary>
    /// Gets or sets the runs of characters that aren't logged in, one each, while they are cut off or have a purchase in
    /// doubt; null when there are none. See <see cref="EstateKeeper.Core.Decorating.RunLedgers"/>.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<EstateKeeper.Core.Decorating.RunLedger>? OtherRuns { get; set; }

    /// <summary>
    /// Gets or sets the other lists each list's shopping run also shops for (plan Phase 7), in picked order, by the
    /// open list's id. Guid.Empty stands for the unsorted wishlist. Saved so a reload keeps them (Renomaly, 2026-12-15).
    /// </summary>
    public Dictionary<Guid, List<Guid>> ShoppingWith { get; set; } = [];

    /// <summary>Gets or sets the finished shopping runs, newest first: the last 20 per project (plan Phase 6).</summary>
    public List<EstateKeeper.Core.Decorating.ShoppingRunRecord> ShoppingHistory { get; set; } = [];

    /// <summary>Gets or sets the furnishings last seen in each house, storeroom, character's bags and retainer.</summary>
    public List<EstateKeeper.Core.Decorating.FurnishingStock> Furnishings { get; set; } = [];

    /// <summary>
    /// Gets or sets the furnishings last seen in homes other people share with the player's characters, or null when there
    /// are none. They aren't the player's: only a project of that home counts them.
    /// </summary>
    public List<EstateKeeper.Core.Decorating.FurnishingStock>? SharedFurnishings { get; set; }

    /// <summary>Gets or sets pieces held back for one project; pieces are shared between projects when none is set.</summary>
    public List<EstateKeeper.Core.Decorating.DecorReservation> DecorReservations { get; set; } = [];

    /// <summary>Gets or sets the version 1 entry-count log. Read only to migrate it into <see cref="LotteryHistory"/>; never written.</summary>
    public List<EntrySnapshot>? EntryHistory { get; set; }

    /// <summary>
    /// Gets or sets the lottery history as schemas 2 and earlier stored it. From schema 3 it lives in its own file
    /// (see <see cref="HistoryStorage"/>): this is only read to move it there, and is then left empty (not written).
    /// </summary>
    public LotteryHistoryData? LotteryHistory { get; set; }

    /// <summary>Gets or sets the entry planner's plot filter.</summary>
    public PlotFilter PlanFilter { get; set; } = new() { Buyer = BuyerFilter.Personal };

    /// <summary>Gets or sets relocation plans.</summary>
    public List<RelocationPlan> Relocations { get; set; } = [];

    /// <summary>Gets or sets the watched plots.</summary>
    public List<WatchedPlot> Watchlist { get; set; } = [];

    /// <summary>Gets or sets the notes, checklist marks, visits and photos of plots no longer watched, kept by address.</summary>
    public List<WatchedPlot>? KeptPlotNotes { get; set; }

    /// <summary>Gets or sets the better-match suggestions already shown this lottery, by address pair.</summary>
    public List<string>? OpportunityPairsSent { get; set; }

    /// <summary>Gets or sets the player's own viewing checklist, or null before it's set up (then the default six).</summary>
    public List<ViewingCriterion>? ViewingChecklist { get; set; }

    /// <summary>Gets or sets the Directory: friends', Free Company and favourite houses to travel to.</summary>
    public List<EstateKeeper.Core.Estates.DirectoryHouse> Directory { get; set; } = [];

    /// <summary>Gets or sets the player's own estates (their Free Company house) removed from the Directory, so they stay out.</summary>
    public List<Guid> DirectoryHidden { get; set; } = [];

    /// <summary>Gets or sets the last open plots fetched from PaissaDB, per world. A cache that can be thrown away.</summary>
    public List<LiveWorld> LiveWorlds { get; set; } = [];

    /// <summary>Gets or sets the open plots filter.</summary>
    public PlotFilter PlotFilter { get; set; } = new() { Sort = EstateKeeper.Core.Planning.PlotSortDefault.Sort };

    /// <summary>Gets or sets a value indicating whether <see cref="EstateKeeper.Core.Planning.PlotSortDefault"/> has looked at the filter's sort.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool PlotSortSettled { get; set; }

    /// <summary>Gets or sets the Plots filter presets the player saved.</summary>
    public List<EstateKeeper.Core.Planning.PlotPreset> PlotPresets { get; set; } = [];

    /// <summary>Gets or sets the plots saved search alerts already named, by address and first-seen time.</summary>
    public List<string>? SavedSearchSent { get; set; }

    /// <summary>Gets or sets what the player asked Caretaker to remind them of, until they were told, or null for nothing.</summary>
    public List<Asking.AskedReminder>? AskedReminders { get; set; }

    /// <summary>Gets or sets when wishlist price drop alerts last checked prices, so a reload doesn't check again at once.</summary>
    public DateTimeOffset? LastPriceDropCheck { get; set; }

    /// <summary>Gets or sets the start of a known entry period, or null to use the built-in default.</summary>
    public DateTimeOffset? LotteryAnchor { get; set; }

    /// <summary>Gets or sets the player's entry assumptions per plot for odds (current period only).</summary>
    public List<OddsAssumption> OddsAssumptions { get; set; } = [];

    /// <summary>Gets or sets what each watched plot's opportunity alerts have already said this lottery period.</summary>
    public List<OpportunityAlertState> OpportunityAlerts { get; set; } = [];

    /// <summary>Gets or sets how projections did on finished lotteries, measured automatically. A cache that can be thrown away.</summary>
    public Evaluation.PredictionPerformance? Performance { get; set; }

    /// <summary>Gets or sets when deadline alerts were last checked.</summary>
    public DateTimeOffset? LastAlertCheck { get; set; }

    /// <summary>Gets or sets when the player was last in the game, for what changed while they were away.</summary>
    public EstateKeeper.Core.Dashboard.LastSeen? LastSeen { get; set; }

    /// <summary>Gets or sets when the last login summary was shown, so switching characters doesn't repeat it.</summary>
    public DateTimeOffset? LastLoginSummary { get; set; }

    /// <summary>Gets or sets what each watched plot looked like at the last login summary, to tell what changed since.</summary>
    public List<EstateKeeper.Core.Dashboard.WatchSnapshot>? LoginSummaryWatches { get; set; }
}
