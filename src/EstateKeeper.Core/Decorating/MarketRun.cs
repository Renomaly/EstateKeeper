using System.Globalization;
using System.Text;

namespace EstateKeeper.Core.Decorating;

/// <summary>A furnishing to buy on a world's market board.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="Name">The item's name.</param>
/// <param name="Quantity">How many to buy.</param>
/// <param name="Price">The cheapest price seen for one, in gil.</param>
/// <param name="World">The world with that price.</param>
public sealed record MarketNeed(uint ItemId, string Name, int Quantity, long Price, string World)
{
    /// <summary>Gets the price the piece was first planned at, when this line is a fallback world's; 0 on a planned line.</summary>
    public long Planned { get; init; }

    /// <summary>
    /// Gets which quality's listings the run may buy. Decorate lines stay NQ only, as runs always bought them; general
    /// shopping lists set the player's choice (Renomaly, 2026-12-17).
    /// </summary>
    public EstateKeeper.Core.Shopping.ItemQuality Quality { get; init; } = EstateKeeper.Core.Shopping.ItemQuality.NqOnly;

    /// <summary>Gets the most one may cost on this line, before tax, when a fallback rule sets one; 0 for none.</summary>
    public long Ceiling { get; init; }

    /// <summary>
    /// Gets the key the run plans, falls back and shares out this line under: the item id, or the item's HQ key
    /// (MixedQuality) for the HQ need of an item a run buys in both qualities, so each keeps its own need
    /// (restructure phase 3). Defaults to the item id.
    /// </summary>
    public uint Key
    {
        get => key != 0 ? key : ItemId;
        init => key = value;
    }

    /// <summary>Gets a value indicating whether this is the HQ need of an item bought in both qualities.</summary>
    public bool SplitHq => EstateKeeper.Core.Shopping.MixedQuality.IsHq(Key);

    private readonly uint key;

    /// <summary>Gets the price first planned: this line's own, unless it is a fallback.</summary>
    public long FirstPlanned => Planned > 0 ? Planned : Price;

    /// <summary>Gets the most the run pays for one on this line, before tax: the tolerance over this line's price, within the fallback ceiling.</summary>
    public long CapFor(int tolerancePercent)
    {
        var cap = MarketRun.Cap(Price, tolerancePercent);
        return Ceiling > 0 ? Math.Min(cap, Ceiling) : cap;
    }

    /// <summary>Gets what the line costs at the price seen, before tax.</summary>
    public long Total => Price * Quantity;

    /// <summary>Gets what the line costs with the 5% market tax, as the player pays it (Renomaly, 2026-12-14).</summary>
    public long TotalWithTax => Total + EstateKeeper.Core.Money.MarketListing.TaxOn(Total);
}

/// <summary>One world to visit and what to buy on its market board.</summary>
/// <param name="World">The world.</param>
/// <param name="DataCentre">The world's data centre.</param>
/// <param name="Items">What to buy there.</param>
public sealed record MarketStop(string World, string DataCentre, IReadOnlyList<MarketNeed> Items)
{
    /// <summary>Gets the stop's total at the prices seen, before tax.</summary>
    public long Total => Items.Sum(i => i.Total);

    /// <summary>Gets the stop's total with the market tax.</summary>
    public long TotalWithTax => Items.Sum(i => i.TotalWithTax);
}

/// <summary>What happened to one item on a shopping run, for the report at the end.</summary>
/// <param name="Name">The item's name.</param>
/// <param name="Wanted">How many the run set out to buy.</param>
/// <param name="Bought">How many it bought.</param>
/// <param name="Spent">Gil spent on it.</param>
/// <param name="Where">Merchant or world.</param>
/// <param name="Problem">Why it bought fewer than wanted, or null.</param>
public sealed record ShoppingResult(string Name, int Wanted, int Bought, long Spent, string Where, string? Problem)
{
    /// <summary>Gets the currency an exchange line was paid in ("Poetics"), or null for gil; Spent is then in that currency.</summary>
    public string? Currency { get; init; }
}

/// <summary>
/// Market board part of the shopping run (Renomaly approved the mock-up, 2026-12-13): buy each item on the world
/// where it was cheapest, never paying more than a cap above that price.
/// </summary>
public static class MarketRun
{
    /// <summary>Groups items by world: the current world first, then the rest of its data centre, then other data centres.</summary>
    /// <param name="needs">What to buy.</param>
    /// <param name="currentWorld">Where the player is now.</param>
    /// <param name="dataCentreOf">A world's data centre.</param>
    /// <returns>The stops in visiting order.</returns>
    public static IReadOnlyList<MarketStop> ByWorld(IEnumerable<MarketNeed> needs, string currentWorld, Func<string, string> dataCentreOf)
    {
        ArgumentNullException.ThrowIfNull(needs);
        ArgumentNullException.ThrowIfNull(dataCentreOf);
        var here = dataCentreOf(currentWorld);
        return needs
            .Where(n => n.Quantity > 0 && n.World.Length > 0)
            .GroupBy(n => n.World, StringComparer.OrdinalIgnoreCase)
            .Select(g => new MarketStop(g.Key, dataCentreOf(g.Key), g.OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToList()))
            .OrderBy(s => !s.World.Equals(currentWorld, StringComparison.OrdinalIgnoreCase))
            .ThenBy(s => !s.DataCentre.Equals(here, StringComparison.OrdinalIgnoreCase))
            .ThenBy(s => s.DataCentre, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.World, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Gets the most the run pays for one: the price seen plus <paramref name="percent"/>.</summary>
    /// <param name="price">The price seen.</param>
    /// <param name="percent">How far above it to go.</param>
    /// <returns>The cap in gil.</returns>
    public static long CapWithTax(long price, int percent) => WithTax(Cap(price, percent));

    /// <summary>Gets one unit's price with the 5% market tax, rounded down as the game does.</summary>
    public static long WithTax(long unit) => unit + EstateKeeper.Core.Money.MarketListing.TaxOn(unit);

    /// <summary>Gets the most the run pays for one, before tax.</summary>
    public static long Cap(long price, int percent) => price + (long)Math.Ceiling(price * Math.Max(0, percent) / 100.0);

    /// <summary>
    /// Picks the listing to buy next: the cheapest one at or under the cap that doesn't buy more than
    /// <paramref name="left"/>. Returns -1 when none fits. Prices are before tax, as Universalis reports them, so the
    /// cap and the listings compare like with like; the tax is added when the purchase is paid.
    /// </summary>
    /// <param name="listings">Each listing's quantity and price for one before tax.</param>
    /// <param name="left">How many are still needed.</param>
    /// <param name="cap">The most to pay for one.</param>
    /// <returns>The listing's index, or -1.</returns>
    public static int PickListing(IReadOnlyList<(int Quantity, long Unit)> listings, int left, long cap)
    {
        ArgumentNullException.ThrowIfNull(listings);
        var best = -1;
        for (var i = 0; i < listings.Count; i++)
        {
            var (quantity, unit) = listings[i];
            if (quantity <= 0 || quantity > left || unit > cap)
            {
                continue;
            }

            if (best < 0 || unit < listings[best].Unit)
            {
                best = i;
            }
        }

        return best;
    }

    /// <summary>Gets what a purchase costs including the market board tax the listing reports.</summary>
    /// <param name="unit">Price for one before tax.</param>
    /// <param name="quantity">How many.</param>
    /// <param name="totalTax">The listing's tax for the whole stack.</param>
    /// <returns>Gil paid.</returns>
    public static long PaidWithTax(long unit, int quantity, long totalTax) => (unit * Math.Max(0, quantity)) + Math.Max(0, totalTax);

    /// <summary>Writes a shopping list as text, grouped by where to buy.</summary>
    /// <param name="lines">Where, item, quantity and price each.</param>
    /// <returns>The text.</returns>
    public static string ToText(IEnumerable<(string Where, string Item, int Quantity, long Price)> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var text = new StringBuilder();
        long total = 0;
        foreach (var group in lines.GroupBy(l => l.Where))
        {
            var sum = group.Sum(l => l.Price * l.Quantity);
            total += sum;
            text.AppendLine(CultureInfo.InvariantCulture, $"{group.Key} ({sum:N0} gil)");
            foreach (var line in group)
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"  {line.Quantity}x {line.Item} at {line.Price:N0}");
            }

            text.AppendLine();
        }

        text.Append(CultureInfo.InvariantCulture, $"Total: {total:N0} gil");
        return text.ToString();
    }

    /// <summary>Writes a shopping list as CSV for a spreadsheet.</summary>
    /// <param name="lines">Where, item, quantity and price each.</param>
    /// <returns>The CSV text.</returns>
    public static string ToCsv(IEnumerable<(string Where, string Item, int Quantity, long Price)> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        static string Cell(string value) => value.IndexOfAny([',', '"', '\n']) >= 0 ? $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : value;
        var csv = new StringBuilder("Item,Quantity,Where,Price each,Total\n");
        foreach (var line in lines)
        {
            csv.Append(CultureInfo.InvariantCulture, $"{Cell(line.Item)},{line.Quantity},{Cell(line.Where)},{line.Price},{line.Price * line.Quantity}\n");
        }

        return csv.ToString();
    }
}
