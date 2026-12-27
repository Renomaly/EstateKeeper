namespace EstateKeeper.Core.Decorating;

/// <summary>What was counted in one place.</summary>
/// <param name="Items">How many of each furnishing, by item id.</param>
/// <param name="Dyed">The dyed ones among them, by <see cref="FurnishingInventory.DyedKey"/>.</param>
public sealed record FurnishingCount(Dictionary<uint, int> Items, Dictionary<ulong, int> Dyed)
{
    /// <summary>Gets how many pieces were counted.</summary>
    public int Pieces => Items.Values.Sum();
}

/// <summary>
/// Chooses what to believe about the pieces placed inside a home. The game's furnishing list is empty until the player opens
/// it, but the game also keeps a table of every piece it puts in the rooms. In a company house the two agreed on all 297
/// pieces and their dyes, with the list open and without it (DalamudQA, 2026-12-27), so a home can be counted by walking in.
/// A yard has such a table too, see <see cref="YardSlots"/>.
/// </summary>
public static class PlacedRead
{
    /// <summary>Chooses between the list and the table.</summary>
    /// <param name="list">What the furnishing list holds, or null when the game hasn't loaded it.</param>
    /// <param name="table">What the table of pieces in the rooms holds, or null when it can't be read.</param>
    /// <param name="standing">How many pieces are drawn in the rooms.</param>
    /// <returns>
    /// What to count, and whether it says for sure what's there, so that pieces it leaves out may be forgotten. Null when
    /// there's nothing to go by.
    /// </returns>
    public static (FurnishingCount Count, bool Sure)? Choose(FurnishingCount? list, FurnishingCount? table, int standing)
    {
        if (list is { Pieces: > 0 })
        {
            return (list, true);
        }

        // Fewer rows than pieces in the rooms: the table is still filling, or isn't this home's.
        if (table is { Pieces: > 0 } && table.Pieces >= standing)
        {
            return (table, true);
        }

        return list is null ? null : (list, false);
    }

    /// <summary>
    /// Adds the kinds that a yard's table has none of, as they were remembered. The game leaves some pieces out of it, such
    /// as the Moogle Letter Box and the Chocobo Stable (DalamudQA, 2026-12-27), and nothing in the game's data says which.
    /// So a kind that's missing altogether is only forgotten once the furnishing list says so.
    /// </summary>
    /// <param name="table">What the yard's table holds.</param>
    /// <param name="remembered">What is remembered there, or null for nothing.</param>
    /// <returns>What to count.</returns>
    public static FurnishingCount WithUntold(FurnishingCount table, FurnishingStock? remembered)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (remembered is null)
        {
            return table;
        }

        var untold = remembered.Items.Where(kv => kv.Value > 0 && !table.Items.ContainsKey(kv.Key)).ToDictionary();
        return new FurnishingCount(
            table.Items.Concat(untold).ToDictionary(),
            table.Dyed.Concat((remembered.Dyed ?? []).Where(kv => untold.ContainsKey((uint)(kv.Key >> 32)))).ToDictionary());
    }
}
