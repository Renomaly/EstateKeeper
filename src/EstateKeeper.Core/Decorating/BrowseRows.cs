using System.Globalization;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Core.Decorating;

/// <summary>A furnishing of the game, for browsing them all with or without a home (Renomaly, 2026-12-23).</summary>
/// <param name="ItemId">The item.</param>
/// <param name="Name">Its name.</param>
/// <param name="Icon">Its picture in the game.</param>
/// <param name="Kind">The kind it's listed under.</param>
/// <param name="OnMarket">Whether the market board sells it.</param>
/// <param name="Crafted">Whether it has a recipe.</param>
/// <param name="AtMerchant">What a merchant takes for it, or null when none sells it for gil.</param>
/// <param name="Trade">What it costs in another currency, such as "600 Poetics", or null.</param>
public sealed record BrowsePiece(uint ItemId, string Name, uint Icon, string Kind, bool OnMarket, bool Crafted, long? AtMerchant = null, string? Trade = null);

/// <summary>Which of the game's furnishings to show.</summary>
/// <param name="Search">Words that are in their names.</param>
/// <param name="Kind">The kind, or null for every one.</param>
/// <param name="Owned">Whether the player has to own some.</param>
/// <param name="Crafted">Whether pieces that can be crafted are asked for.</param>
/// <param name="Merchant">Whether pieces that merchants sell are asked for.</param>
/// <param name="ByName">Whether they go by name, and not the newest first.</param>
public readonly record struct BrowseFilter(string? Search = null, string? Kind = null, bool Owned = false, bool Crafted = false, bool Merchant = false, bool ByName = false)
{
    /// <summary>Gets how many of the ticks are set.</summary>
    public int Ticks => (Owned ? 1 : 0) + (Crafted ? 1 : 0) + (Merchant ? 1 : 0);
}

/// <summary>What a piece costs on the market board and to craft, as far as that was looked up.</summary>
/// <param name="Known">Whether the market board was asked.</param>
/// <param name="ToBuy">What one costs there with tax, or null when nobody sells it now.</param>
/// <param name="ToCraft">What the materials for one cost, or null without a recipe or a price for each of them.</param>
/// <param name="World">The world with the cheapest one, or null when that isn't known.</param>
/// <param name="SoldADay">How many are sold in a day in the player's region, or null when that isn't known.</param>
/// <param name="SoldFor">What one was sold for lately, on average, or null when that isn't known.</param>
public readonly record struct BrowsePrice(bool Known, long? ToBuy, long? ToCraft, string? World = null, double? SoldADay = null, long? SoldFor = null);

/// <summary>Finds and words the game's furnishings.</summary>
public static class BrowseRows
{
    /// <summary>Gets the furnishings to show, in order.</summary>
    /// <param name="all">Every furnishing.</param>
    /// <param name="filter">Which to show. Asking for crafted ones and for merchants' shows the ones of either.</param>
    /// <param name="last">Kinds that only show when they're asked for or searched for, such as dyes.</param>
    /// <param name="owned">Gets whether the player has some of an item.</param>
    /// <returns>The furnishings.</returns>
    public static List<BrowsePiece> Shown(IEnumerable<BrowsePiece> all, BrowseFilter filter, IReadOnlyCollection<string> last, Func<uint, bool> owned)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(last);
        ArgumentNullException.ThrowIfNull(owned);
        var shown = NameSearch.Find(all, p => p.Name, filter.Search).Where(p =>
            (filter.Kind is { } kind ? p.Kind == kind : !string.IsNullOrWhiteSpace(filter.Search) || !last.Contains(p.Kind))
            && ((!filter.Crafted && !filter.Merchant) || (filter.Crafted && p.Crafted) || (filter.Merchant && p.AtMerchant is not null))
            && (!filter.Owned || owned(p.ItemId)));

        // The game numbers its items as they're added, so the highest number is the newest.
        return [.. filter.ByName ? shown.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase) : shown.OrderByDescending(p => p.ItemId)];
    }

    /// <summary>Gets the kinds there are, in the order players know from the game.</summary>
    /// <param name="all">Every furnishing's kind.</param>
    /// <param name="order">The game's own order.</param>
    /// <param name="last">Kinds that come after all others.</param>
    /// <returns>The kinds. One the game doesn't list comes after those it does.</returns>
    public static List<string> Kinds(IEnumerable<string> all, IReadOnlyList<string> order, IReadOnlyList<string> last)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(last);
        var kinds = all.ToHashSet();
        List<string> first = [.. order.Where(kinds.Contains).Except(last).Distinct()];
        return [.. first, .. kinds.Except(first).Except(last).Order(StringComparer.OrdinalIgnoreCase), .. last.Where(kinds.Contains)];
    }

    /// <summary>Says what getting one costs, in the few words a small tile has room for: the cheapest way there is.</summary>
    /// <param name="piece">The furnishing.</param>
    /// <param name="price">What was looked up.</param>
    /// <param name="brief">Whether there's only room for "Buy".</param>
    /// <returns>Such as "Craft 9,800¤", "Merchant, 3,000¤" or "Can be crafted".</returns>
    public static string Words(BrowsePiece piece, BrowsePrice price, bool brief = false)
    {
        ArgumentNullException.ThrowIfNull(piece);
        if (Ways(piece, price) is [var (way, gil), ..])
        {
            return way switch
            {
                SourceKind.Craft => $"Craft {Figure(gil)}{Gil.Coin}",
                SourceKind.Merchant when !brief => $"Merchant, {Figure(gil)}{Gil.Coin}",
                _ => $"Buy {Figure(gil)}{Gil.Coin}",
            };
        }

        return piece switch
        {
            { Crafted: true } => "Can be crafted",
            { Trade: { Length: > 0 } trade } => char.ToUpperInvariant(trade[0]) + trade[1..],
            { OnMarket: true } => price.Known ? "None for sale" : "On the market board",
            _ => "Not sold",
        };
    }

    /// <summary>Says every way to get one that has a price, the cheapest first, or null when none has.</summary>
    /// <param name="piece">The furnishing.</param>
    /// <param name="price">What was looked up.</param>
    /// <param name="merchant">Who sells it for gil, or null when that isn't known.</param>
    /// <returns>Such as "9,800 gil to craft or 27,000 gil on Siren".</returns>
    public static string? AllWays(BrowsePiece piece, BrowsePrice price, string? merchant = null)
    {
        ArgumentNullException.ThrowIfNull(piece);
        List<string> ways = [.. Ways(piece, price).Select(w => $"{Gil.Full(w.Gil)} {(w.Way switch { SourceKind.Craft => "to craft", SourceKind.Merchant => $"from {merchant ?? "a merchant"}", _ => price.World is { } world ? $"on {world}" : "on the market board" })}")];
        return ways.Count == 0 ? null : ways.Count == 1 ? ways[0] : $"{string.Join(", ", ways.SkipLast(1))} or {ways[^1]}";
    }

    // Every way with a price, the cheapest first. A merchant never runs out, so theirs wins a tie.
    private static List<(SourceKind Way, long Gil)> Ways(BrowsePiece piece, BrowsePrice price)
    {
        List<(SourceKind Way, long Gil)> ways = [];
        Add(SourceKind.Merchant, piece.AtMerchant);
        Add(SourceKind.Market, price.ToBuy);
        Add(SourceKind.Craft, price.ToCraft);
        return [.. ways.OrderBy(w => w.Gil)];

        void Add(SourceKind way, long? gil)
        {
            if (gil is > 0 and var cost)
            {
                ways.Add((way, cost));
            }
        }
    }

    private static string Figure(long number) => number.ToString("N0", CultureInfo.InvariantCulture);
}
