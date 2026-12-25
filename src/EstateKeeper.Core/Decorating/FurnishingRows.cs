using System.Globalization;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Decorating;

/// <summary>What the list of missing furnishings is sorted by. The player's settings keep the number.</summary>
public enum FurnishingSort
{
    /// <summary>What the missing pieces cost.</summary>
    Total,

    /// <summary>The name.</summary>
    Name,

    /// <summary>Whether they're bought or crafted.</summary>
    Way,

    /// <summary>How many are missing.</summary>
    Amount,

    /// <summary>What one costs.</summary>
    Each,
}

/// <summary>A few words about a furnishing.</summary>
/// <param name="Words">The words.</param>
/// <param name="Good">Whether it's good news.</param>
/// <param name="Tip">What there is to know about it.</param>
/// <param name="Brief">Fewer words, for where those don't fit.</param>
public readonly record struct RowNote(string Words, bool Good = false, string? Tip = null, string? Brief = null);

/// <summary>Which of the missing furnishings a list shows. Everything is shown without any of these.</summary>
/// <param name="Search">Words that are in their names.</param>
/// <param name="Way">How they're got. Anything but buying and crafting stands for all the other ways.</param>
/// <param name="Kind">What kind they are.</param>
/// <param name="Floor">The floor the layout puts some of them on.</param>
/// <param name="Cheaper">Whether they're cheaper now than the price in the list.</param>
public readonly record struct FurnishingFilter(string? Search = null, GetBy? Way = null, string? Kind = null, HouseFloor? Floor = null, bool Cheaper = false)
{
    /// <summary>Gets whether it leaves anything out.</summary>
    public bool Any => !string.IsNullOrWhiteSpace(Search) || Way is not null || Kind is not null || Floor is not null || Cheaper;
}

/// <summary>A furnishing a project is missing (approved with the Homes mock-ups, 2026-12-23).</summary>
/// <param name="Item">What the player asked for.</param>
/// <param name="Line">What they have of it, and how to get the rest.</param>
/// <param name="Kind">What kind it is.</param>
/// <param name="Icon">Its picture.</param>
/// <param name="ToBuy">What one costs to buy, or null when it isn't sold for gil or no price is known.</param>
/// <param name="ToCraft">What the materials for one cost, or null without a recipe or a price for each of them.</param>
/// <param name="Sold">Whether it's sold for gil at all.</param>
/// <param name="HasRecipe">Whether the player could craft it.</param>
/// <param name="Cheaper">Whether it's cheaper now than the price in the list.</param>
/// <param name="LeftOut">Whether the player left it out of shopping.</param>
public sealed record FurnishingRow(WishlistItem Item, AcquisitionLine Line, string Kind, uint Icon, long? ToBuy, long? ToCraft, bool Sold, bool HasRecipe, bool Cheaper, bool LeftOut)
{
    /// <summary>Gets what the player has of it.</summary>
    public ItemAvailability Have => Line.Availability;

    /// <summary>Gets how many are missing.</summary>
    public int Amount => Have.At(ProjectStep.Acquire);

    /// <summary>Gets how the missing ones are got.</summary>
    public GetBy Way => Line.Way;

    /// <summary>Gets how many are got each way: some can be sold for gil while the rest takes another currency.</summary>
    public MissingPieces Split { get; } = Line.Split();

    /// <summary>Gets whether the player can choose between buying and crafting it.</summary>
    public bool CanChoose => HasRecipe && Sold;

    /// <summary>
    /// Gets what one costs, on average when they don't all cost the same, or null when that isn't known. A price the total
    /// doesn't count isn't shown: it stood beside "no price yet" (DalamudQA, 2026-12-25).
    /// </summary>
    public long? Each => Way switch
    {
        GetBy.Craft => ToCraft,
        GetBy.Buy => Line.Each ?? (Line.Unresolved is { Reason: UnresolvedReason.OnlyLargerStacks } ? ToBuy : null),
        _ => null,
    };

    /// <summary>Gets what the missing ones cost together, or null when no price is known.</summary>
    public long? Total => Way switch
    {
        GetBy.Craft => Line.CraftCost,
        GetBy.Buy when Line.Each is not null => Line.Cost,
        _ => null,
    };

    /// <summary>Gets why there's no total, for a row that has none.</summary>
    public RowNote NoTotal => Way switch
    {
        GetBy.Craft => new("no price yet", Tip: "Some of its materials have no price yet, so the estimated total leaves it out."),
        GetBy.Buy when Line.Unresolved is { Reason: UnresolvedReason.OnlyLargerStacks } =>
            new("in larger stacks", Tip: "Every stack for sale holds more than you need, so the estimated total leaves it out."),
        GetBy.Buy => new("no price yet", Tip: "The estimated total leaves it out until it has one."),
        _ => new("no gil price", Tip: "It isn't sold for gil, so the estimated total leaves it out."),
    };

    /// <summary>Gets whether a list shows it.</summary>
    /// <param name="filter">What the list shows.</param>
    public bool Fits(FurnishingFilter filter) =>
        (filter.Way is null || Split.By(filter.Way) > 0)
        && (filter.Kind is null || Kind == filter.Kind)
        && (filter.Floor is not { } floor || Item.Floors?.Exists(f => f.Floor == floor && f.Count > 0) == true)
        && (!filter.Cheaper || Cheaper)
        && (filter.Search ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => Item.Name.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Says what there is to know about it in a few words, the most telling first: that it's cheaper today, what it would
    /// cost the other way, and who sells it.
    /// </summary>
    /// <param name="now">The time now.</param>
    /// <param name="zone">The player's time zone.</param>
    public IEnumerable<RowNote> Notes(DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (Way == GetBy.Buy && Cheaper && Item.PriceDrop is { } drop)
        {
            var today = TimeZoneInfo.ConvertTime(drop.SeenAt, zone).Date == TimeZoneInfo.ConvertTime(now, zone).Date ? " today" : string.Empty;
            var cheaper = drop.PercentOff > 0 ? $"{drop.PercentOff}% cheaper" : "at your price";
            yield return new RowNote(cheaper + today, Good: true, Brief: cheaper);
        }

        if (Have.InFlight > 0)
        {
            yield return new RowNote($"{Number(Have.InFlight)} being bought");
        }

        if (LeftOut)
        {
            yield return new RowNote("left out of shopping", Tip: "Tick it in Shopping to buy it on a trip again.");
        }

        if (Way == GetBy.Exchange)
        {
            yield return new RowNote(Line.Lines.First(l => l.Kind == SourceKind.SpecialCurrency).Where, Tip: "What one costs at an exchange.");
        }

        if (Way == GetBy.Craft && Sold && ToBuy is { } price && ToCraft is { } materials)
        {
            yield return materials > price ? new RowNote("dearer to craft", Tip: $"One costs {Coins(price)} to buy.") : new RowNote($"{Coins(price)} to buy");
        }

        if (Way != GetBy.Buy)
        {
            yield break;
        }

        if (Line.Unresolved is { Reason: UnresolvedReason.NotEnoughListings } gap)
        {
            yield return new RowNote($"only {Number(Math.Max(0, Have.Missing - gap.Quantity))} for sale", Tip: "The estimated total counts those.");
        }

        if (HasRecipe && ToCraft is { } made && Each is { } bought)
        {
            yield return made > bought ? new RowNote("dearer to craft", Tip: $"The materials for one cost {Coins(made)}.") : new RowNote($"{Coins(made)} to craft");
        }

        if (Line.Lines is { Count: > 0 } lines && lines.FirstOrDefault(l => l.Kind == SourceKind.Merchant) is { } merchant && !lines.Any(l => l.Kind == SourceKind.Market))
        {
            yield return new RowNote("sold by a merchant", Tip: merchant.Where);
        }
    }

    private static string Number(long amount) => amount.ToString("N0", CultureInfo.InvariantCulture);

    private static string Coins(long gil) => Number(gil) + Housing.Gil.Coin;
}

/// <summary>The missing furnishings of a project: which a list shows, in what order, and what they come to.</summary>
public static class FurnishingRows
{
    /// <summary>Gets the rows a list shows.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="filter">What it shows.</param>
    public static IEnumerable<FurnishingRow> Shown(this IEnumerable<FurnishingRow> rows, FurnishingFilter filter)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Where(r => r.Fits(filter));
    }

    /// <summary>Counts the missing pieces that are got one way, or all of them.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="way">The way; anything but buying and crafting stands for all the other ways.</param>
    public static int Pieces(this IEnumerable<FurnishingRow> rows, GetBy? way = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Sum(r => r.Split.By(way));
    }

    /// <summary>Adds up what the missing pieces cost that are got one way, or all of them.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="way">The way.</param>
    public static long Gil(this IEnumerable<FurnishingRow> rows, GetBy? way = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Where(r => way is null || r.Way == way).Sum(r => r.Total ?? 0);
    }

    /// <summary>Counts the missing pieces that would cost gil, but have no price yet.</summary>
    /// <param name="rows">The rows.</param>
    public static int Unpriced(this IEnumerable<FurnishingRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Where(r => r.Way is GetBy.Buy or GetBy.Craft)
            .Sum(r => r.Total is null ? r.Amount : r.Line.Unresolved is { Reason: UnresolvedReason.NotEnoughListings } gap ? gap.Quantity : 0);
    }

    /// <summary>Gets the kinds there are, by name, with one that comes after all others.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="last">The kind that comes last.</param>
    public static IReadOnlyList<string> Kinds(IEnumerable<FurnishingRow> rows, string? last = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return [.. rows.Select(r => r.Kind).Distinct().OrderBy(k => k == last).ThenBy(k => k, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Gets the floors a layout puts them on, from the top of the house down, or none when the project didn't come from one.</summary>
    /// <param name="rows">The rows.</param>
    public static IReadOnlyList<HouseFloor> Floors(IEnumerable<FurnishingRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return [.. rows.SelectMany(r => r.Item.Floors ?? []).Where(f => f.Count > 0).Select(f => f.Floor).Distinct().OrderDescending()];
    }

    /// <summary>Gets a floor in words.</summary>
    /// <param name="floor">The floor.</param>
    public static string NameOf(HouseFloor floor) => floor switch
    {
        HouseFloor.Basement => "Basement",
        HouseFloor.Upper => "Upper floor",
        _ => "Ground floor",
    };

    /// <summary>Gets how the pieces are got in a word.</summary>
    /// <param name="way">The way.</param>
    public static string NameOf(GetBy way) => way switch
    {
        GetBy.Craft => "Craft",
        GetBy.Exchange => "Exchange",
        GetBy.ByHand => "By hand",
        GetBy.NotSold => "Not sold",
        _ => "Buy",
    };

    /// <summary>Gets whether a list starts with the largest when it's first sorted by this.</summary>
    /// <param name="sort">What it's sorted by.</param>
    public static bool StartsDown(FurnishingSort sort) => sort is not (FurnishingSort.Name or FurnishingSort.Way);

    /// <summary>Sorts the rows. Rows without the figure come last both ways, and equal ones go by name.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="sort">What to sort them by.</param>
    /// <param name="down">Whether the largest comes first.</param>
    public static List<FurnishingRow> Sorted(IEnumerable<FurnishingRow> rows, FurnishingSort sort, bool down)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var byName = rows.OrderBy(r => r.Item.Name, StringComparer.OrdinalIgnoreCase);
        if (sort == FurnishingSort.Name)
        {
            return down ? [.. byName.Reverse()] : [.. byName];
        }

        if (sort == FurnishingSort.Way)
        {
            // What costs most comes first in each.
            var byCost = byName.OrderByDescending(r => r.Total ?? -1);
            return down ? [.. byCost.OrderByDescending(r => r.Way)] : [.. byCost.OrderBy(r => r.Way)];
        }

        Func<FurnishingRow, long?> figure = sort switch
        {
            FurnishingSort.Amount => r => r.Amount,
            FurnishingSort.Each => r => r.Each,
            _ => r => r.Total,
        };
        var known = byName.OrderBy(r => figure(r) is null);
        return down ? [.. known.ThenByDescending(figure)] : [.. known.ThenBy(figure)];
    }
}
