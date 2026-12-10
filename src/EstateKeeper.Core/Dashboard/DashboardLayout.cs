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

    /// <summary>The single best open plot for the player, with one reason why.</summary>
    Opportunity,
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
        DashboardSection.Estates, DashboardSection.Plots, DashboardSection.Watchlist,
    };

    /// <summary>
    /// Gets the order that suits the player. The Overview answers three questions first: is there anything to do
    /// (Attention), am I making progress (Goals) and is anything worth a look (Opportunity). Owners who aren't house
    /// hunting see their houses before goals; house hunters see goals and the best opportunity first.
    /// </summary>
    public static IReadOnlyList<DashboardSection> Suggested(DashboardSituation situation)
    {
        ArgumentNullException.ThrowIfNull(situation);
        if (IsSettledOwner(situation))
        {
            return [DashboardSection.Attention, DashboardSection.Estates, DashboardSection.Goals, DashboardSection.Opportunity, DashboardSection.Entries, DashboardSection.Watchlist, DashboardSection.Plots, DashboardSection.Characters];
        }

        if (situation.OwnsHouse)
        {
            return [DashboardSection.Attention, DashboardSection.Goals, DashboardSection.Opportunity, DashboardSection.Estates, DashboardSection.Entries, DashboardSection.Plots, DashboardSection.Watchlist, DashboardSection.Characters];
        }

        return [DashboardSection.Attention, DashboardSection.Goals, DashboardSection.Opportunity, DashboardSection.Entries, DashboardSection.Plots, DashboardSection.Watchlist, DashboardSection.Estates, DashboardSection.Characters];
    }

    /// <summary>
    /// Gets whether a section shows before the player chooses: only what answers the three questions, so the Overview
    /// is useful in ten seconds. Owners also see their estates; owners who aren't house hunting don't get an opportunity.
    /// Everything else stays available in Customize.
    /// </summary>
    public static bool ShownByDefault(DashboardSituation situation, DashboardSection section)
    {
        ArgumentNullException.ThrowIfNull(situation);
        return section switch
        {
            DashboardSection.Attention or DashboardSection.Goals => true,
            DashboardSection.Opportunity => !IsSettledOwner(situation),
            DashboardSection.Estates => situation.OwnsHouse,
            _ => false,
        };
    }

    /// <summary>Gets whether a section shows: the player's own choice when they made one, otherwise the default.</summary>
    public static bool IsShown(DashboardSituation situation, DashboardSection section, IReadOnlyDictionary<DashboardSection, bool>? choices) =>
        choices is not null && choices.TryGetValue(section, out var shown) ? shown : ShownByDefault(situation, section);

    /// <summary>
    /// Gets the sections to draw: the player's own order when they set one (with any sections added since then
    /// placed where the suggestion puts them), otherwise the suggested order; sections that aren't shown left out.
    /// </summary>
    public static IReadOnlyList<DashboardSection> Resolve(DashboardSituation situation, IReadOnlyList<DashboardSection>? custom, IReadOnlyDictionary<DashboardSection, bool>? choices) =>
        Full(situation, custom).Where(s => IsShown(situation, s, choices)).ToList();

    /// <summary>Turns the old list of hidden sections into choices: each was hidden on purpose.</summary>
    public static Dictionary<DashboardSection, bool> ChoicesFromHidden(IEnumerable<DashboardSection>? hidden) =>
        (hidden ?? []).Where(Enum.IsDefined).Distinct().ToDictionary(s => s, _ => false);

    private static bool IsSettledOwner(DashboardSituation situation) =>
        situation.OwnsHouse && !situation.HasHouseGoal && !situation.HasEntries;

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
