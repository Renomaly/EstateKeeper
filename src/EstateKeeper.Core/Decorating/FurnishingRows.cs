using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Decorating;

/// <summary>Which furnishings of a project its list shows.</summary>
public enum FurnishingFilter
{
    /// <summary>Every furnishing.</summary>
    All,

    /// <summary>Some pieces are still to get.</summary>
    Missing,

    /// <summary>Some pieces are there and some aren't.</summary>
    PartlyOwned,

    /// <summary>Every piece is there.</summary>
    Complete,

    /// <summary>Some pieces are with a retainer or in a storeroom.</summary>
    ToRetrieve,

    /// <summary>Cheaper now than the price in the list.</summary>
    Cheaper,
}

/// <summary>What a project's list is sorted by. The player's settings keep the number.</summary>
public enum FurnishingSort
{
    /// <summary>How many pieces are still to get.</summary>
    Missing = 0,

    /// <summary>The name.</summary>
    Name = 1,

    /// <summary>How many pieces the project needs.</summary>
    Needed = 2,

    /// <summary>How many pieces are there.</summary>
    Owned = 3,

    /// <summary>What one costs.</summary>
    Each = 4,

    /// <summary>What the missing pieces cost.</summary>
    Cost = 5,
}

/// <summary>What the furnishings of a project's list stand under. The player's settings keep the number.</summary>
public enum FurnishingGrouping
{
    /// <summary>What kind they are.</summary>
    Kind = 0,

    /// <summary>What's missing, partly owned and complete.</summary>
    Status = 1,

    /// <summary>One list without groups.</summary>
    None = 2,
}

/// <summary>A furnishing in a project's list.</summary>
/// <param name="Item">What the player asked for.</param>
/// <param name="Line">What they have of it, and how to get the rest.</param>
/// <param name="Kind">What kind it is.</param>
/// <param name="Icon">Its picture.</param>
/// <param name="Each">What one costs, or on average when they don't all cost the same. Null when that isn't known.</param>
/// <param name="Cheaper">Whether it's cheaper now than the price in the list.</param>
public sealed record FurnishingRow(WishlistItem Item, AcquisitionLine Line, string Kind, uint Icon, long? Each, bool Cheaper)
{
    /// <summary>Gets what the player has of it.</summary>
    public ItemAvailability Have => Line.Availability;

    /// <summary>Gets whether it's missing, partly owned or complete.</summary>
    public ChecklistStatus Status => ProjectBreakdown.StatusOf(Have);

    /// <summary>Gets what the missing pieces cost in gil, or null when none of them has a price.</summary>
    public long? Cost => Have.Missing > 0 && Line.Lines.Any(l => l.Kind is SourceKind.Merchant or SourceKind.Market) ? Line.Cost : null;

    /// <summary>Gets whether nothing sells it and nobody can make it.</summary>
    public bool NotSold => Have is { Missing: > 0, Counted: 0 } && Line.Unresolved is { Reason: UnresolvedReason.NoSource };

    /// <summary>Gets whether a filter shows it.</summary>
    public bool Fits(FurnishingFilter filter) => filter switch
    {
        FurnishingFilter.Missing => Have.Missing > 0,
        FurnishingFilter.PartlyOwned => Status == ChecklistStatus.PartiallyOwned,
        FurnishingFilter.Complete => Status == ChecklistStatus.Complete,
        FurnishingFilter.ToRetrieve => Have.ToRetrieve > 0,
        FurnishingFilter.Cheaper => Cheaper,
        _ => true,
    };
}

/// <summary>Some of the rows under one name.</summary>
/// <param name="Name">What they have in common, or an empty name for a list without groups.</param>
/// <param name="Rows">The rows.</param>
public sealed record FurnishingSection(string Name, IReadOnlyList<FurnishingRow> Rows)
{
    /// <summary>Gets how many of their pieces are still to get.</summary>
    public int Missing => Rows.Sum(r => r.Have.Missing);
}

/// <summary>A project's list: which rows it shows, in what order, and what they stand under.</summary>
public static class FurnishingRows
{
    /// <summary>Gets the rows a filter and a search show.</summary>
    public static IEnumerable<FurnishingRow> Shown(this IEnumerable<FurnishingRow> rows, FurnishingFilter filter, string search)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(search);
        var words = search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return rows.Where(r => r.Fits(filter) && Array.TrueForAll(words, w => r.Item.Name.Contains(w, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Gets whether a list starts with the largest when it's first sorted by this.</summary>
    public static bool StartsDown(FurnishingSort sort) => sort != FurnishingSort.Name;

    /// <summary>Sorts the rows. Rows without the figure come last both ways, and equal ones go by name.</summary>
    public static List<FurnishingRow> Sorted(IEnumerable<FurnishingRow> rows, FurnishingSort sort, bool down)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var byName = rows.OrderBy(r => r.Item.Name, StringComparer.OrdinalIgnoreCase);
        if (sort == FurnishingSort.Name)
        {
            return down ? [.. byName.Reverse()] : [.. byName];
        }

        Func<FurnishingRow, long?> figure = sort switch
        {
            FurnishingSort.Needed => r => r.Item.Quantity,
            FurnishingSort.Owned => r => r.Have.Counted,
            FurnishingSort.Each => r => r.Each,
            FurnishingSort.Cost => r => r.Cost,
            _ => r => r.Have.Missing,
        };
        var known = byName.OrderBy(r => figure(r) is null);
        return down ? [.. known.ThenByDescending(figure)] : [.. known.ThenBy(figure)];
    }

    /// <summary>
    /// Puts sorted rows under what they have in common. The kinds with the most to get come first, and the statuses in the
    /// order a furnishing goes through them.
    /// </summary>
    /// <param name="rows">The rows, sorted.</param>
    /// <param name="by">What to group them by.</param>
    /// <param name="last">A kind that comes after all others.</param>
    public static List<FurnishingSection> Grouped(IReadOnlyList<FurnishingRow> rows, FurnishingGrouping by, string? last = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return by switch
        {
            FurnishingGrouping.Status => [.. rows.GroupBy(r => r.Status).OrderBy(g => g.Key).Select(g => new FurnishingSection(NameOf(g.Key), [.. g]))],
            FurnishingGrouping.Kind => [.. rows.GroupBy(r => r.Kind).Select(g => new FurnishingSection(g.Key, [.. g]))
                .OrderBy(s => s.Name == last)
                .ThenByDescending(s => s.Missing)
                .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)],
            _ => [new FurnishingSection(string.Empty, rows)],
        };
    }

    /// <summary>Gets a status in words.</summary>
    public static string NameOf(ChecklistStatus status) => status switch
    {
        ChecklistStatus.Complete => "Complete",
        ChecklistStatus.PartiallyOwned => "Partly owned",
        _ => "Missing",
    };
}
