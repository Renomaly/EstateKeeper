namespace EstateKeeper.Core.Decorating;

/// <summary>A design the game can apply to a placed furnishing, from its VaseFlower sheet.</summary>
/// <param name="RowId">The sheet row. Rows are grouped in thousands, one group per kind of holder.</param>
/// <param name="Key">The key the placed piece keeps.</param>
/// <param name="ItemId">The item that was used up to apply it.</param>
public sealed record DecorationRow(uint RowId, ushort Key, uint ItemId);

/// <summary>
/// Works out which items are applied to placed furnishings: interior walls on blank partitions, paintings in frames and
/// fish prints on canvases. Applying one takes it out of the player's bags, so without this the piece looked lost and a
/// project planned to buy it again (Renomaly's Masonwork Interior Walls, 2026-12-22).
/// </summary>
public sealed class AppliedDecorations
{
    // HousingFurniture.UsageType of everything that holds a design. UsageParameter then says which: 1 vase, 2 picture
    // frame or easel, 3 blank partition, 4 to 7 angler's canvases by size. Holder n uses sheet rows from (n - 1) * 1000.
    private const byte HolderUsage = 12;
    private const uint FirstHolder = 2;
    private const uint LastHolder = 7;

    private readonly Dictionary<(uint Holder, ushort Key), uint> items = [];
    private readonly HashSet<uint> itemIds;

    /// <summary>Initializes a new instance of the <see cref="AppliedDecorations"/> class.</summary>
    /// <param name="rows">The game's designs. Where two items share a design, the first counts.</param>
    public AppliedDecorations(IEnumerable<DecorationRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        foreach (var row in rows.OrderBy(r => r.RowId))
        {
            var holder = (row.RowId / 1000) + 1;
            if (row.ItemId != 0 && row.Key != 0 && holder is >= FirstHolder and <= LastHolder)
            {
                items.TryAdd((holder, row.Key), row.ItemId);
            }
        }

        itemIds = items.Values.ToHashSet();
    }

    /// <summary>
    /// Gets which holder a furnishing is, or null when it holds no design this counts. Vases are left out: their
    /// flowers aren't part of a layout's shopping.
    /// </summary>
    /// <param name="usageType">The furnishing's usage type.</param>
    /// <param name="usageParameter">The furnishing's usage parameter.</param>
    /// <returns>The holder, or null.</returns>
    public static uint? HolderOf(byte usageType, uint usageParameter) =>
        usageType == HolderUsage && usageParameter is >= FirstHolder and <= LastHolder ? usageParameter : null;

    /// <summary>Gets the item applied to a holder, or null when it's blank or unknown.</summary>
    /// <param name="holder">The holder, from <see cref="HolderOf"/>.</param>
    /// <param name="key">The key the placed piece keeps, 0 when blank.</param>
    /// <returns>The item id, or null.</returns>
    public uint? ItemFor(uint holder, ushort key) => key != 0 && items.TryGetValue((holder, key), out var item) ? item : null;

    /// <summary>
    /// Adds the applied items to what was read as placed in a home. While some holders can't be read yet (the home is
    /// still loading or being left), an item keeps at least the count remembered before, so it isn't forgotten and
    /// bought again.
    /// </summary>
    /// <param name="placed">What was read as placed, changed in place.</param>
    /// <param name="applied">Applied items, with how many.</param>
    /// <param name="complete">Whether every placed holder was read.</param>
    /// <param name="remembered">What the home held when last read, or null.</param>
    public void AddTo(Dictionary<uint, int> placed, IReadOnlyDictionary<uint, int> applied, bool complete, IReadOnlyDictionary<uint, int>? remembered)
    {
        ArgumentNullException.ThrowIfNull(placed);
        ArgumentNullException.ThrowIfNull(applied);
        var counts = applied.ToDictionary(kv => kv.Key, kv => kv.Value);
        if (!complete && remembered is not null)
        {
            foreach (var (id, n) in remembered.Where(kv => itemIds.Contains(kv.Key)))
            {
                counts[id] = Math.Max(counts.GetValueOrDefault(id), n);
            }
        }

        foreach (var (id, n) in counts.Where(kv => kv.Value > 0))
        {
            placed[id] = placed.GetValueOrDefault(id) + n;
        }
    }
}
