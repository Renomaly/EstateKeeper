using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Dashboard;

/// <summary>The main window's pages. Which place each belongs to, and their order there, is in <see cref="Places"/>.</summary>
public enum MainTab
{
    /// <summary>This cycle: who enters for which goal, and what is left to do.</summary>
    Overview,

    /// <summary>Past lotteries: earlier entries, their results and refunds.</summary>
    Lottery,

    /// <summary>Find and compare available houses.</summary>
    Plots,

    /// <summary>Your homes: the player's own, those shared with them, and projects without one.</summary>
    Estates,

    /// <summary>Plan: what the player is saving for, and how to use a cycle's entries.</summary>
    Planner,

    /// <summary>One home or project: its furnishings step by step, its upkeep and its notes.</summary>
    Decorate,

    /// <summary>All dates: this lottery's and the next ones'.</summary>
    Schedule,

    /// <summary>What's left to buy for projects and lists, the trip for it, and past trips.</summary>
    Shopping,

    /// <summary>Friends', Free Company and favourite houses to travel to.</summary>
    AddressBook,

    /// <summary>Every furnishing in the game, with or without a home for it.</summary>
    Browse,

    /// <summary>Every furnishing the player's characters own, and where it is.</summary>
    Owned,

    /// <summary>Today: every garden as it lies, the round through those that need the player, and the week.</summary>
    Gardens,

    /// <summary>Plans: what the player grows step by step, and which patch is kept for what.</summary>
    GardenPlans,

    /// <summary>Create growing plan: what the player wants, and the ways to get there.</summary>
    GrowNew,

    /// <summary>What crops need, sell for and give when they are crossed.</summary>
    Research,

    /// <summary>What the player's gardens could do better, how gardening works, and what every choice does.</summary>
    Guide,

    /// <summary>One home's garden.</summary>
    Garden,
}

/// <summary>
/// Where clicking something takes the player: a page, and optionally the one item on it to scroll to and highlight.
/// Keeps the interface task-oriented: an entry opens that entry, a goal opens its budget, a warning opens its estate.
/// </summary>
/// <param name="Tab">The page to open.</param>
/// <param name="Focus">The item to bring into view, as a key from <see cref="EntryKey"/>, <see cref="EstateKey"/>, <see cref="PlotKey"/> or <see cref="GoalKey"/>.</param>
/// <param name="GoalId">For the Plan page, the goal to open.</param>
/// <param name="HomeId">For a home's page or its garden, the home to open.</param>
public sealed record NavTarget(MainTab Tab, string? Focus = null, Guid? GoalId = null, Guid? HomeId = null)
{
    /// <summary>The focus key of the chores.</summary>
    public const string ChoresKey = "chores";

    /// <summary>Gets a target that only opens a page.</summary>
    public static NavTarget Open(MainTab tab) => new(tab);

    /// <summary>Gets the target for a lottery entry that is still open or has something left to do, on This cycle.</summary>
    public static NavTarget Entry(Guid entryId) => new(MainTab.Overview, EntryKey(entryId));

    /// <summary>Gets the target for a home that wants a look: its own page, with its last visit.</summary>
    public static NavTarget Estate(Guid estateId) => new(MainTab.Decorate, EstateKey(estateId), HomeId: estateId);

    /// <summary>Gets the target for a home's garden, on its page.</summary>
    public static NavTarget GardenOf(Guid estateId) => new(MainTab.Garden, HomeId: estateId);

    /// <summary>Gets the target for a chore that's due: the list of them on Homes, unfolded.</summary>
    public static NavTarget Chores { get; } = new(MainTab.Estates, ChoresKey);

    /// <summary>Gets the target for a plot, on the Plots page, with its details open.</summary>
    public static NavTarget Plot(string world, ResidentialDistrict district, int ward, int plot) =>
        new(MainTab.Plots, PlotKey(world, district, ward, plot));

    /// <summary>Gets the target for a housing goal, on the Plan page, with the goal open.</summary>
    public static NavTarget Goal(Guid goalId) => new(MainTab.Planner, GoalKey(goalId), goalId);

    /// <summary>Gets where something left to do (check a result, claim a plot, collect a refund) leads: that entry.</summary>
    public static NavTarget For(ActionItem action) => Entry(action.Entry.Id);

    /// <summary>Gets where an entry reminder leads: that entry.</summary>
    public static NavTarget For(EntryReminder reminder) => Entry(reminder.Entry.Id);

    /// <summary>
    /// Gets where a general lottery alert leads: a new entry period opens the Plots page to find plots to enter; the
    /// others open This cycle, with every character's entry and what is left to do.
    /// </summary>
    public static NavTarget For(DeadlineAlert alert) =>
        Open(alert.Kind == DeadlineKind.EntryOpens ? MainTab.Plots : MainTab.Overview);

    /// <summary>Gets the focus key for a lottery entry.</summary>
    public static string EntryKey(Guid entryId) => $"entry:{entryId:N}";

    /// <summary>Gets the focus key for an estate.</summary>
    public static string EstateKey(Guid estateId) => $"estate:{estateId:N}";

    /// <summary>Gets the focus key for a housing goal.</summary>
    public static string GoalKey(Guid goalId) => $"goal:{goalId:N}";

    /// <summary>Gets the focus key for a plot. It matches the key the Plots page uses to remember open details.</summary>
    public static string PlotKey(string world, ResidentialDistrict district, int ward, int plot) => $"{world}|{district}|{ward}|{plot}";

    /// <summary>Gets the plot this leads to, or null when it leads to something else.</summary>
    public (string World, ResidentialDistrict District, int Ward, int Plot)? PlotAt =>
        Tab == MainTab.Plots && Focus?.Split('|') is [var world, var district, var ward, var plot]
        && Enum.TryParse<ResidentialDistrict>(district, out var inDistrict) && int.TryParse(ward, out var inWard) && int.TryParse(plot, out var number)
            ? (world, inDistrict, inWard, number) : null;

    /// <summary>Gets whether this target matches an item's focus key (case-insensitive, since world names vary in case).</summary>
    public bool Matches(string key) => Focus is not null && string.Equals(Focus, key, StringComparison.OrdinalIgnoreCase);
}
