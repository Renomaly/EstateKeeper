namespace EstateKeeper.Core.Decorating;

/// <summary>A whole exterior sold as one item, such as Small Forge's Walls, from the game's HousingUnitedExterior sheet.</summary>
/// <param name="RowId">The sheet row, which the item points to.</param>
/// <param name="Roof">The roof it puts on the house. No other set shares both its roof and walls.</param>
/// <param name="Walls">The walls it puts on the house.</param>
public sealed record ExteriorSet(uint RowId, uint Roof, uint Walls);

/// <summary>
/// Works out which fixture items are installed in a home: room walls, floors and ceiling lights inside, and the roof,
/// walls, windows and so on outside. Installing one uses the item up, so without this it looked lost and a project
/// planned to buy it again (Renomaly's screenshot, 2026-12-22).
/// </summary>
public sealed class InstalledFixtures
{
    // HousingInterior rows start here. A room may keep the row or only its number past this.
    private const uint InteriorBase = 65536;

    private readonly Dictionary<uint, uint> items = [];
    private readonly Dictionary<(uint Roof, uint Walls), uint> sets = [];

    /// <summary>Initializes a new instance of the <see cref="InstalledFixtures"/> class.</summary>
    /// <param name="fixtures">Every fixture item, with the fixture row it points to. Only fixtures: other kinds of item reuse the same numbers.</param>
    /// <param name="exteriorSets">The game's whole exteriors.</param>
    public InstalledFixtures(IEnumerable<(uint ItemId, uint Row)> fixtures, IEnumerable<ExteriorSet> exteriorSets)
    {
        ArgumentNullException.ThrowIfNull(fixtures);
        ArgumentNullException.ThrowIfNull(exteriorSets);
        foreach (var (itemId, row) in fixtures)
        {
            if (itemId != 0 && row != 0)
            {
                items.TryAdd(row, itemId);
            }
        }

        foreach (var set in exteriorSets)
        {
            if (set.Roof != 0 && set.Walls != 0 && items.TryGetValue(set.RowId, out var item))
            {
                sets.TryAdd((set.Roof, set.Walls), item);
            }
        }
    }

    /// <summary>Counts the items installed in a home's rooms. Fixtures a home comes with that aren't items are left out.</summary>
    /// <param name="keys">The walls, floor and light of each floor, 0 or less where there is none.</param>
    /// <returns>Item id to count, or null when nothing is loaded yet.</returns>
    public Dictionary<uint, int>? Inside(IEnumerable<int> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        Dictionary<uint, int>? found = null;
        foreach (var key in keys.Where(k => k > 0))
        {
            found ??= [];
            var row = (uint)key < InteriorBase ? (uint)key + InteriorBase : (uint)key;
            Count(found, row);
        }

        return found;
    }

    /// <summary>Counts the items installed on a house's outside.</summary>
    /// <param name="parts">The house's parts in the game's order: roof, walls, windows, door and the optional ones.</param>
    /// <returns>Item id to count, or null when the house isn't loaded yet.</returns>
    public Dictionary<uint, int>? Outside(IReadOnlyList<int> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (parts.Count < 2 || parts[0] <= 0 || parts[1] <= 0)
        {
            return null;
        }

        var found = new Dictionary<uint, int>();
        if (sets.TryGetValue(((uint)parts[0], (uint)parts[1]), out var set))
        {
            found[set] = 1;
        }

        foreach (var part in parts.Where(p => p > 0))
        {
            Count(found, (uint)part);
        }

        return found;
    }

    private void Count(Dictionary<uint, int> found, uint row)
    {
        if (items.TryGetValue(row, out var item))
        {
            found[item] = found.GetValueOrDefault(item) + 1;
        }
    }
}
