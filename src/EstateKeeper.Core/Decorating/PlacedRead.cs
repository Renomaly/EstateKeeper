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
    /// Chooses what to believe about a yard. The table goes first: the game keeps the list after it's closed, for as long as
    /// the player stays in the ward, so by then it can miss what someone else changed (DalamudQA, 2026-12-27). The table has
    /// no such gap, but leaves some pieces out, such as the Moogle Letter Box and the Chocobo Stable, and nothing in the
    /// game's data says which. So a kind it has none of comes from the list, or stays as remembered until the list is opened.
    /// </summary>
    /// <param name="list">What the outdoor furnishing list holds, or null when the game hasn't loaded it.</param>
    /// <param name="table">What the plot's part of the table holds, or null when it can't be read.</param>
    /// <param name="standing">How many of the plot's pieces are drawn.</param>
    /// <param name="remembered">What is remembered in the yard, or null for nothing.</param>
    /// <returns>As for <see cref="Choose"/>.</returns>
    public static (FurnishingCount Count, bool Sure)? ChooseYard(FurnishingCount? list, FurnishingCount? table, int standing, FurnishingStock? remembered)
    {
        if (Choose(null, table, standing) is not { } told)
        {
            return Choose(list, null, 0);
        }

        var (items, dyed) = list is { Pieces: > 0 } ? (list.Items, list.Dyed) : (remembered?.Items ?? [], remembered?.Dyed ?? []);
        var untold = items.Where(kv => kv.Value > 0 && !told.Count.Items.ContainsKey(kv.Key)).ToDictionary();
        return (new FurnishingCount(
            told.Count.Items.Concat(untold).ToDictionary(),
            told.Count.Dyed.Concat(dyed.Where(kv => untold.ContainsKey((uint)(kv.Key >> 32)))).ToDictionary()), true);
    }
}
