namespace EstateKeeper.Core.Dashboard;

/// <summary>The sections of the Overview dashboard.</summary>
public enum DashboardSection
{
    /// <summary>Results, refunds, claims, demolition warnings and chores that need doing.</summary>
    Attention,

    /// <summary>This period's lottery entries with deposits, participants and odds.</summary>
    Entries,

    /// <summary>Houses the player owns and how long until each needs a visit.</summary>
    Estates,

    /// <summary>The best open lottery plots for the player's housing goals.</summary>
    Plots,

    /// <summary>Watched plots.</summary>
    Watchlist,

    /// <summary>Housing goals and how funded they are.</summary>
    Goals,

    /// <summary>Tracked characters.</summary>
    Characters,
}

/// <summary>What the dashboard knows about the player, to put what matters most to them first.</summary>
/// <param name="OwnsHouse">Whether any tracked character owns a house.</param>
/// <param name="HasHouseGoal">Whether the player has a goal for a house.</param>
/// <param name="HasEntries">Whether the player has lottery entries this period.</param>
public sealed record DashboardSituation(bool OwnsHouse, bool HasHouseGoal, bool HasEntries);

/// <summary>Orders the dashboard: suggested by the player's situation, or the player's own order, minus hidden sections.</summary>
public static class DashboardLayout
{
    /// <summary>Gets the sections that sit side by side in pairs rather than across the full width.</summary>
    public static IReadOnlySet<DashboardSection> HalfWidth { get; } = new HashSet<DashboardSection>
    {
        DashboardSection.Estates, DashboardSection.Plots, DashboardSection.Watchlist, DashboardSection.Goals,
    };

    /// <summary>
    /// Gets the order that suits the player: owners who aren't house hunting see their houses first;
    /// house hunters see entries, plots and odds first. What needs attention always comes first.
    /// </summary>
    public static IReadOnlyList<DashboardSection> Suggested(DashboardSituation situation)
    {
        ArgumentNullException.ThrowIfNull(situation);
        if (situation.OwnsHouse && !situation.HasHouseGoal && !situation.HasEntries)
        {
            return [DashboardSection.Attention, DashboardSection.Estates, DashboardSection.Goals, DashboardSection.Entries, DashboardSection.Watchlist, DashboardSection.Plots, DashboardSection.Characters];
        }

        if (situation.OwnsHouse)
        {
            return [DashboardSection.Attention, DashboardSection.Entries, DashboardSection.Estates, DashboardSection.Goals, DashboardSection.Plots, DashboardSection.Watchlist, DashboardSection.Characters];
        }

        return [DashboardSection.Attention, DashboardSection.Entries, DashboardSection.Plots, DashboardSection.Watchlist, DashboardSection.Goals, DashboardSection.Estates, DashboardSection.Characters];
    }

    /// <summary>
    /// Gets the sections to draw: the player's own order when they set one (with any sections added since then
    /// placed where the suggestion puts them), otherwise the suggested order; hidden sections left out.
    /// </summary>
    public static IReadOnlyList<DashboardSection> Resolve(DashboardSituation situation, IReadOnlyList<DashboardSection>? custom, IEnumerable<DashboardSection> hidden)
    {
        ArgumentNullException.ThrowIfNull(hidden);
        var hide = hidden.ToHashSet();
        return Full(situation, custom).Where(s => !hide.Contains(s)).ToList();
    }

    /// <summary>Gets every section in display order, hidden ones included.</summary>
    public static List<DashboardSection> Full(DashboardSituation situation, IReadOnlyList<DashboardSection>? custom)
    {
        var suggested = Suggested(situation);
        if (custom is null || custom.Count == 0)
        {
            return [.. suggested];
        }

        var order = custom.Where(Enum.IsDefined).Distinct().ToList();
        foreach (var section in suggested.Where(s => !order.Contains(s)).ToList())
        {
            // Put a new section after the one the suggestion puts just before it.
            var earlier = suggested.TakeWhile(s => s != section).Where(order.Contains).ToList();
            order.Insert(earlier.Count == 0 ? 0 : order.IndexOf(earlier[^1]) + 1, section);
        }

        return order;
    }

    /// <summary>Moves a section up (negative) or down (positive) in a full order. Returns the new order.</summary>
    public static List<DashboardSection> Move(IReadOnlyList<DashboardSection> order, DashboardSection section, int by)
    {
        ArgumentNullException.ThrowIfNull(order);
        var list = order.ToList();
        var from = list.IndexOf(section);
        if (from < 0)
        {
            return list;
        }

        var to = Math.Clamp(from + by, 0, list.Count - 1);
        list.RemoveAt(from);
        list.Insert(to, section);
        return list;
    }
}
