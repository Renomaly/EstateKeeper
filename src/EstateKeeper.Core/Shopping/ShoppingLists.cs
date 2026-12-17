using System.Globalization;
using System.Text.RegularExpressions;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Shopping;

/// <summary>Which quality of an item a shopping line accepts (general automatic shopping, Renomaly 2026-12-17).</summary>
public enum ItemQuality
{
    /// <summary>Either quality, whichever is cheaper.</summary>
    Any,

    /// <summary>Normal quality only.</summary>
    NqOnly,

    /// <summary>High quality only.</summary>
    HqOnly,
}

/// <summary>Quality helpers.</summary>
public static class ItemQualities
{
    /// <summary>Gets whether a listing or a held piece of the given quality counts for this line.</summary>
    /// <param name="quality">What the line accepts.</param>
    /// <param name="hq">Whether the listing or piece is high quality.</param>
    /// <returns>True when it counts.</returns>
    public static bool Accepts(this ItemQuality quality, bool hq) => quality switch
    {
        ItemQuality.NqOnly => !hq,
        ItemQuality.HqOnly => hq,
        _ => true,
    };

    /// <summary>Gets the quality a line can really ask for: HQ only is meaningless for an item that has no HQ.</summary>
    /// <param name="quality">What the player picked.</param>
    /// <param name="canBeHq">Whether the item exists in high quality.</param>
    /// <returns>The quality to use.</returns>
    public static ItemQuality For(ItemQuality quality, bool canBeHq) => canBeHq ? quality : ItemQuality.Any;

    /// <summary>Counts held pieces that count for the line.</summary>
    /// <param name="quality">What the line accepts.</param>
    /// <param name="nq">Normal-quality pieces held.</param>
    /// <param name="hq">High-quality pieces held.</param>
    /// <returns>Pieces that count.</returns>
    public static int Have(this ItemQuality quality, int nq, int hq) => quality switch
    {
        ItemQuality.NqOnly => Math.Max(0, nq),
        ItemQuality.HqOnly => Math.Max(0, hq),
        _ => Math.Max(0, nq) + Math.Max(0, hq),
    };
}

/// <summary>A line pasted into "Paste a list".</summary>
/// <param name="Quantity">How many.</param>
/// <param name="Name">The item name as written.</param>
/// <param name="Hq">Whether the line asked for high quality.</param>
public sealed record PastedLine(int Quantity, string Name, bool Hq);

/// <summary>Shopping list helpers.</summary>
public static partial class ShoppingLists
{
    /// <summary>Most pieces one line may ask for.</summary>
    public const int MaxQuantity = 99_999;

    /// <summary>
    /// Reads pasted lines such as "3x Hi-Cordial", "Hi-Cordial x3", "3 Hi-Cordial" or "Hi-Cordial" (one). A trailing
    /// "(HQ)" or "HQ" marks high quality. Blank lines are skipped.
    /// </summary>
    /// <param name="text">The pasted text.</param>
    /// <returns>The lines read.</returns>
    public static IReadOnlyList<PastedLine> Parse(string? text)
    {
        var lines = new List<PastedLine>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return lines;
        }

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimStart('-', '*', '•').Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var hq = false;
            var hqMatch = HqSuffix().Match(line);
            if (hqMatch.Success)
            {
                hq = true;
                line = line[..hqMatch.Index].TrimEnd();
            }

            var quantity = 1;
            if (Leading().Match(line) is { Success: true } lead)
            {
                quantity = Number(lead.Groups[1].Value);
                line = lead.Groups[2].Value;
            }
            else if (Trailing().Match(line) is { Success: true } trail)
            {
                quantity = Number(trail.Groups[2].Value);
                line = trail.Groups[1].Value;
            }

            line = line.Trim();
            if (line.Length > 0 && quantity > 0)
            {
                lines.Add(new PastedLine(Math.Min(quantity, MaxQuantity), line, hq));
            }
        }

        return lines;
    }

    /// <summary>
    /// Adds an item to a shopping list, or raises the line already asking for it. A list keeps one line per item; an
    /// existing line keeps its quality.
    /// </summary>
    /// <param name="wishlist">Every wishlist item.</param>
    /// <param name="listId">The shopping list.</param>
    /// <param name="itemId">The item.</param>
    /// <param name="name">Its name.</param>
    /// <param name="quantity">How many to add.</param>
    /// <param name="quality">Which quality, for a new line.</param>
    /// <returns>The line added or raised.</returns>
    public static WishlistItem Add(List<WishlistItem> wishlist, Guid listId, uint itemId, string name, int quantity, ItemQuality quality)
    {
        ArgumentNullException.ThrowIfNull(wishlist);
        var amount = Math.Clamp(quantity, 1, MaxQuantity);
        if (wishlist.FirstOrDefault(i => i.ProjectId == listId && i.ItemId == itemId) is { } line)
        {
            line.Quantity = Math.Min(MaxQuantity, line.Quantity + amount);
            return line;
        }

        line = new WishlistItem { ItemId = itemId, Name = name, Quantity = amount, Quality = quality, ProjectId = listId };
        wishlist.Add(line);
        return line;
    }

    /// <summary>Gets the quality to buy when several lines of one item share a run: HQ wins over Any; NQ and HQ together mean Any.</summary>
    /// <param name="qualities">The lines' qualities.</param>
    /// <returns>The quality to buy.</returns>
    public static ItemQuality Combine(IEnumerable<ItemQuality> qualities)
    {
        ArgumentNullException.ThrowIfNull(qualities);
        var set = qualities.Where(q => q != ItemQuality.Any).Distinct().ToList();
        return set.Count == 1 ? set[0] : ItemQuality.Any;
    }

    private static int Number(string digits) =>
        int.TryParse(digits.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;

    [GeneratedRegex(@"^(\d[\d,]*)(?:\s*[xX×]\s*|\s+)(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex Leading();

    [GeneratedRegex(@"^(.+?)\s*[xX×]\s*(\d[\d,]*)$", RegexOptions.CultureInvariant)]
    private static partial Regex Trailing();

    [GeneratedRegex(@"\s*(\(HQ\)|\bHQ)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex HqSuffix();
}
