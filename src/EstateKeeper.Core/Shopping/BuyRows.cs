using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Shopping;

/// <summary>Where a trip gets an item.</summary>
public enum BuyPlace
{
    /// <summary>The market board.</summary>
    Market,

    /// <summary>A merchant, for gil.</summary>
    Merchant,

    /// <summary>An exchange, for Poetics or scrips.</summary>
    Exchange,

    /// <summary>The market board sells it, but there's no price to plan with right now.</summary>
    NoPrice,

    /// <summary>The player gets it themselves: crafted, for another currency or by hand.</summary>
    ByHand,

    /// <summary>Nothing is left to buy.</summary>
    Done,
}

/// <summary>Which rows of the To buy list show.</summary>
public enum BuyFilter
{
    /// <summary>Every row.</summary>
    All,

    /// <summary>Bought on the market board.</summary>
    Market,

    /// <summary>Bought from a merchant.</summary>
    Merchants,

    /// <summary>Bought at an exchange.</summary>
    Exchanges,

    /// <summary>Not bought by this trip: without a price, or the player's to get.</summary>
    NotBought,

    /// <summary>Cheaper now than the price in the list.</summary>
    Cheaper,

    /// <summary>Nothing left to buy.</summary>
    Done,
}

/// <summary>What the To buy list is sorted by.</summary>
public enum BuySort
{
    /// <summary>What all pieces cost.</summary>
    Total,

    /// <summary>The item's name.</summary>
    Name,

    /// <summary>How many to buy.</summary>
    Amount,

    /// <summary>Where it's cheapest.</summary>
    Place,

    /// <summary>What one costs.</summary>
    Each,

    /// <summary>What one costs on the home world.</summary>
    AtHome,
}

/// <summary>Some pieces of an item, bought in one place.</summary>
/// <param name="Place">The market board or a merchant.</param>
/// <param name="Where">The world or the merchant.</param>
/// <param name="Quantity">How many pieces.</param>
/// <param name="Cost">What they cost, with tax.</param>
public sealed record BuyPart(BuyPlace Place, string Where, int Quantity, long Cost);

/// <summary>What some pieces of an item cost where the plan buys them, with tax.</summary>
/// <param name="Parts">Where they're bought, the cheapest place first.</param>
public sealed record BuyPrice(IReadOnlyList<BuyPart> Parts)
{
    /// <summary>Gets how many pieces it covers.</summary>
    public int Quantity => Parts.Sum(p => p.Quantity);

    /// <summary>Gets what they cost.</summary>
    public long Total => Parts.Sum(p => p.Cost);

    /// <summary>Gets what one costs, on average when they come from several places.</summary>
    public long Each => (long)Math.Round(Total / (double)Quantity);

    /// <summary>Adds up what a plan buys for gil.</summary>
    /// <param name="lines">Where the pieces come from.</param>
    /// <returns>The price, or null when none of them is bought for gil.</returns>
    public static BuyPrice? Of(IEnumerable<Fulfilment> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        List<BuyPart> parts =
        [
            .. lines.Where(l => l is { Kind: SourceKind.Market or SourceKind.Merchant, Quantity: > 0, Cost: not null })
                .GroupBy(l => (l.Kind, Where: l.Where.ToUpperInvariant()))
                .Select(g => new BuyPart(g.Key.Kind == SourceKind.Merchant ? BuyPlace.Merchant : BuyPlace.Market, g.First().Where, g.Sum(l => l.Quantity), g.Sum(l => l.Cost!.Value)))
                .OrderBy(p => p.Cost / (double)p.Quantity),
        ];
        return parts.Count == 0 ? null : new BuyPrice(parts);
    }
}

/// <summary>
/// One row of the To buy list: an item and how this trip gets it (Renomaly approved the Daylight mock-ups, 2026-12-23).
/// Several lists that need the same item share a row.
/// </summary>
public sealed record BuyRow
{
    /// <summary>Gets the item.</summary>
    public required uint ItemId { get; init; }

    /// <summary>Gets its name.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the lines that need it, each with its list.</summary>
    public required IReadOnlyList<(SourceItems Source, WishlistItem Item)> Lines { get; init; }

    /// <summary>Gets the number of its picture in the game, or 0.</summary>
    public uint Icon { get; init; }

    /// <summary>Gets what sort of item it is, such as "Tables".</summary>
    public string Kind { get; init; } = string.Empty;

    /// <summary>Gets the qualities asked for, in a few words; null for any.</summary>
    public string? Quality { get; init; }

    /// <summary>Gets how all of its missing pieces are got, also those this trip leaves out.</summary>
    public MissingPieces Split { get; init; }

    /// <summary>Gets the amount it shows: how many to buy, or how many are missing when none are bought.</summary>
    public int Amount { get; init; }

    /// <summary>Gets how many there are to buy on this trip, or on the next one it's ticked for.</summary>
    public int ToBuy { get; init; }

    /// <summary>Gets how many more a trip could buy, that the player leaves for another one.</summary>
    public int Later { get; init; }

    /// <summary>Gets how many this trip can buy: none while it's left out, or while every price is too old to go by.</summary>
    public int Buys { get; init; }

    /// <summary>Gets how many pieces there are to buy on this trip have no price.</summary>
    public int Unpriced { get; init; }

    /// <summary>Gets what all pieces there are to buy cost in gil, with tax, also those this trip leaves out.</summary>
    public long Whole { get; init; }

    /// <summary>Gets how many of those pieces have no price, so <see cref="Whole"/> leaves them out.</summary>
    public int WholeUnpriced { get; init; }

    /// <summary>Gets where it's bought.</summary>
    public BuyPlace Place { get; init; }

    /// <summary>Gets the world or place with the lowest price, or why there's none.</summary>
    public string Where { get; init; } = string.Empty;

    /// <summary>Gets every place it's bought for gil, the cheapest first.</summary>
    public IReadOnlyList<BuyPart> Parts { get; init; } = [];

    /// <summary>Gets more about where it's bought, for when the place is pointed at.</summary>
    public string? About { get; init; }

    /// <summary>Gets what one costs, with tax.</summary>
    public long? Each { get; init; }

    /// <summary>Gets what one costs on the home world, with tax; null when it's bought there, or not sold there.</summary>
    public long? AtHome { get; init; }

    /// <summary>Gets what all pieces cost, with tax.</summary>
    public long? Total { get; init; }

    /// <summary>Gets the currency the costs are in, or null for gil.</summary>
    public string? Currency { get; init; }

    /// <summary>Gets how much less all pieces cost than on the home world.</summary>
    public long Saved { get; init; }

    /// <summary>Gets how much cheaper it is than the price in the list, in words; null when it isn't.</summary>
    public string? Cheaper { get; init; }

    /// <summary>Gets where that is, what it costs there and when it was seen.</summary>
    public string? CheaperTip { get; init; }

    /// <summary>Gets a value indicating whether this trip leaves it out.</summary>
    public bool LeftOut { get; init; }

    /// <summary>Gets a value indicating whether a trip can buy it, now or once it has a price, so it can be left out of one.</summary>
    public bool Buyable => Place is BuyPlace.Market or BuyPlace.Merchant or BuyPlace.Exchange || (Place == BuyPlace.NoPrice && Split.Buy > 0);

    /// <summary>Gets a value indicating whether its cost counts in the trip's gil.</summary>
    public bool Counts => !LeftOut && Currency is null && Total is not null;
}

/// <summary>Sorts, filters and adds up the To buy list's rows.</summary>
public static class BuyRows
{
    /// <summary>Gets the way a column is sorted first: words from A, numbers from the largest.</summary>
    /// <param name="sort">The column.</param>
    /// <returns>Whether the largest comes first.</returns>
    public static bool StartsDown(BuySort sort) => sort is not (BuySort.Name or BuySort.Place);

    /// <summary>Sorts rows. What has no figure in that column comes after the rest, and what is done comes last.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="sort">The column.</param>
    /// <param name="down">Whether the largest, or Z, comes first.</param>
    /// <returns>The rows in their order.</returns>
    public static List<BuyRow> Sorted(IEnumerable<BuyRow> rows, BuySort sort, bool down)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var ordered = rows.OrderBy(r => r.Place == BuyPlace.Done);
        ordered = sort switch
        {
            BuySort.Name => ordered,
            BuySort.Place => Words(ordered.ThenBy(r => !(r.Place is BuyPlace.Market or BuyPlace.Merchant or BuyPlace.Exchange)), r => r.Where, down),
            BuySort.Amount => Figures(ordered, r => r.Place == BuyPlace.Done ? null : r.Amount, down),
            BuySort.Each => Figures(ordered, r => r.Currency is null ? r.Each : null, down),
            BuySort.AtHome => Figures(ordered, r => r.AtHome, down),
            _ => Figures(ordered, r => r.Currency is null ? r.Total : null, down),
        };
        return [.. Words(ordered, r => r.Name, down && sort == BuySort.Name)];
    }

    /// <summary>Gets whether a row belongs under a filter.</summary>
    /// <param name="row">The row.</param>
    /// <param name="filter">The filter.</param>
    /// <returns>True when it does.</returns>
    public static bool Fits(this BuyRow row, BuyFilter filter)
    {
        ArgumentNullException.ThrowIfNull(row);
        return filter switch
        {
            BuyFilter.Market => row.Place == BuyPlace.Market,
            BuyFilter.Merchants => row.Place == BuyPlace.Merchant,
            BuyFilter.Exchanges => row.Place == BuyPlace.Exchange,
            BuyFilter.NotBought => row.Place is BuyPlace.NoPrice or BuyPlace.ByHand,
            BuyFilter.Cheaper => row.Cheaper is not null,
            BuyFilter.Done => row.Place == BuyPlace.Done,
            _ => true,
        };
    }

    /// <summary>Gets the rows that fit everything the player set.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="filter">The filter.</param>
    /// <param name="kind">What sort of item, or null for all.</param>
    /// <param name="world">The world some of it is bought on, or null for any.</param>
    /// <param name="search">Words in its name.</param>
    /// <returns>The rows.</returns>
    public static IEnumerable<BuyRow> Shown(this IEnumerable<BuyRow> rows, BuyFilter filter, string? kind, string? world, string search)
    {
        ArgumentNullException.ThrowIfNull(search);
        var words = search.Trim();
        return rows.Where(r => r.Fits(filter)
            && (kind is null || r.Kind == kind)
            && (world is null || r.Parts.Any(p => p.Place == BuyPlace.Market && p.Where.Equals(world, StringComparison.OrdinalIgnoreCase)))
            && (words.Length == 0 || r.Name.Contains(words, StringComparison.CurrentCultureIgnoreCase)));
    }

    /// <summary>Gets the number beside a filter: the pieces its rows miss, or how many rows are done.</summary>
    /// <param name="rows">Every row.</param>
    /// <param name="filter">The filter.</param>
    /// <returns>The number.</returns>
    public static int Count(IEnumerable<BuyRow> rows, BuyFilter filter)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Where(r => r.Fits(filter)).Sum(r => filter == BuyFilter.Done ? 1 : r.Split.All);
    }

    /// <summary>Gets what the trip costs: the totals of the rows it buys for gil.</summary>
    /// <param name="rows">The rows.</param>
    /// <returns>The gil, with tax.</returns>
    public static long Total(IEnumerable<BuyRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Where(r => r.Counts).Sum(r => r.Total!.Value);
    }

    /// <summary>Gets how the rows' missing pieces are got, also those this trip leaves out.</summary>
    /// <param name="rows">The rows.</param>
    /// <returns>The pieces.</returns>
    public static MissingPieces Missing(IEnumerable<BuyRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Aggregate(default(MissingPieces), (sum, r) => sum + r.Split);
    }

    /// <summary>Gets how many pieces are ticked for this trip.</summary>
    /// <param name="rows">The rows.</param>
    /// <returns>The pieces.</returns>
    public static int Selected(IEnumerable<BuyRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Where(r => !r.LeftOut).Sum(r => r.ToBuy);
    }

    /// <summary>Gets what everything there is to buy costs, also what this trip leaves out.</summary>
    /// <param name="rows">The rows.</param>
    /// <returns>The gil, with tax.</returns>
    public static long Whole(IEnumerable<BuyRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Sum(r => r.Whole);
    }

    /// <summary>Gets how much less the trip costs than on the home world, for the rows with a price there.</summary>
    /// <param name="rows">The rows.</param>
    /// <returns>The gil.</returns>
    public static long Saved(IEnumerable<BuyRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Where(r => r.Counts).Sum(r => r.Saved);
    }

    private static IOrderedEnumerable<BuyRow> Figures(IOrderedEnumerable<BuyRow> rows, Func<BuyRow, long?> figure, bool down)
    {
        var known = rows.ThenBy(r => figure(r) is null);
        return down ? known.ThenByDescending(figure) : known.ThenBy(figure);
    }

    private static IOrderedEnumerable<BuyRow> Words(IOrderedEnumerable<BuyRow> rows, Func<BuyRow, string> words, bool down) =>
        down ? rows.ThenByDescending(words, StringComparer.CurrentCultureIgnoreCase) : rows.ThenBy(words, StringComparer.CurrentCultureIgnoreCase);
}
