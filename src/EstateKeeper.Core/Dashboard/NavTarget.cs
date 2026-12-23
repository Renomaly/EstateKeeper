using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Dashboard;

/// <summary>The main window's pages. Which place each belongs to, and their order there, is in <see cref="Places"/>.</summary>
public enum MainTab
{
    /// <summary>What do I need to know or do today.</summary>
    Overview,

    /// <summary>Entries, claims and refunds.</summary>
    Lottery,

    /// <summary>Find and compare available houses.</summary>
    Plots,

    /// <summary>Properties the player already owns.</summary>
    Estates,

    /// <summary>Work towards housing goals.</summary>
    Planner,

    /// <summary>Decorating projects, owned furnishings and crafting materials.</summary>
    Decorate,

    /// <summary>Upcoming deadlines and events.</summary>
    Schedule,

    /// <summary>What's left to buy for projects and lists, the trip for it, and past trips.</summary>
    Shopping,

    /// <summary>Friends', Free Company and favourite houses to travel to.</summary>
    AddressBook,
}

/// <summary>The sections of a housing goal in the Planner tab, in display order.</summary>
public enum GoalSection
{
    /// <summary>The goal's preferences, path and goals sharing its gil.</summary>
    Summary,

    /// <summary>Gil needed and available.</summary>
    Finances,

    /// <summary>The goal's furnishing wishlist.</summary>
    Furnishings,

    /// <summary>Which plots to enter.</summary>
    Strategy,
}

/// <summary>
/// Where clicking something takes the player: a page, and optionally the one item on it to scroll to and highlight.
/// Keeps the interface task-oriented: an entry opens that entry, a goal opens its budget, a warning opens its estate.
/// </summary>
/// <param name="Tab">The page to open.</param>
/// <param name="Focus">The item to bring into view, as a key from <see cref="EntryKey"/>, <see cref="EstateKey"/>, <see cref="PlotKey"/> or <see cref="GoalKey"/>.</param>
/// <param name="GoalId">For the Planner, the goal to select.</param>
/// <param name="Section">For the Planner, the goal section to open.</param>
public sealed record NavTarget(MainTab Tab, string? Focus = null, Guid? GoalId = null, GoalSection Section = GoalSection.Finances)
{
    /// <summary>Gets a target that only opens a page.</summary>
    public static NavTarget Open(MainTab tab) => new(tab);

    /// <summary>Gets the target for a lottery entry, on the Lottery tab.</summary>
    public static NavTarget Entry(Guid entryId) => new(MainTab.Lottery, EntryKey(entryId));

    /// <summary>Gets the target for an owned estate, on the Your homes page.</summary>
    public static NavTarget Estate(Guid estateId) => new(MainTab.Estates, EstateKey(estateId));

    /// <summary>Gets the target for a plot, on the Plots tab, with its details open.</summary>
    public static NavTarget Plot(string world, ResidentialDistrict district, int ward, int plot) =>
        new(MainTab.Plots, PlotKey(world, district, ward, plot));

    /// <summary>Gets the target for a housing goal, on the Planner tab, at the given section (its finances by default).</summary>
    public static NavTarget Goal(Guid goalId, GoalSection section = GoalSection.Finances) =>
        new(MainTab.Planner, GoalKey(goalId), goalId, section);

    /// <summary>Gets where an Overview action (check a result, claim a plot, collect a refund) leads: that entry.</summary>
    public static NavTarget For(ActionItem action) => Entry(action.Entry.Id);

    /// <summary>Gets where an entry reminder leads: that entry.</summary>
    public static NavTarget For(EntryReminder reminder) => Entry(reminder.Entry.Id);

    /// <summary>
    /// Gets where a general lottery alert leads: a new entry period opens the Plots tab to find plots to enter;
    /// the others open the Lottery tab, where entries are recorded and results marked.
    /// </summary>
    public static NavTarget For(DeadlineAlert alert) =>
        Open(alert.Kind == DeadlineKind.EntryOpens ? MainTab.Plots : MainTab.Lottery);

    /// <summary>Gets the focus key for a lottery entry.</summary>
    public static string EntryKey(Guid entryId) => $"entry:{entryId:N}";

    /// <summary>Gets the focus key for an estate.</summary>
    public static string EstateKey(Guid estateId) => $"estate:{estateId:N}";

    /// <summary>Gets the focus key for a housing goal.</summary>
    public static string GoalKey(Guid goalId) => $"goal:{goalId:N}";

    /// <summary>Gets the focus key for a plot. It matches the key the Plots tab uses to remember open details.</summary>
    public static string PlotKey(string world, ResidentialDistrict district, int ward, int plot) => $"{world}|{district}|{ward}|{plot}";

    /// <summary>Gets whether a focus key names a plot.</summary>
    public bool FocusesPlot => Tab == MainTab.Plots && Focus is not null;

    /// <summary>Gets whether this target matches an item's focus key (case-insensitive, since world names vary in case).</summary>
    public bool Matches(string key) => Focus is not null && string.Equals(Focus, key, StringComparison.OrdinalIgnoreCase);
}
