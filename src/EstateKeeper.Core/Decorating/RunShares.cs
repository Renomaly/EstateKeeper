namespace EstateKeeper.Core.Decorating;

/// <summary>How many pieces of one item a list wants from a run.</summary>
/// <param name="ProjectId">The list; null for the unsorted wishlist.</param>
/// <param name="ItemId">The item.</param>
/// <param name="Quantity">The pieces it still needs.</param>
public sealed record RunShare(Guid? ProjectId, uint ItemId, int Quantity);

/// <summary>
/// Shares a run between the lists it shops for (plan Phase 7; Renomaly chose "Several projects in one run",
/// 2026-12-15). A run buys per item; these say which list each piece is for, and, when the run falls short, give the
/// pieces to the lists in the order they were picked.
/// </summary>
public static class RunShares
{
    /// <summary>Gets each list's pieces of an item, in the order the lists were picked, for the tags on a stop's row.</summary>
    /// <param name="shares">What every list wants, lists in picked order.</param>
    /// <param name="itemId">The item.</param>
    /// <returns>The lists that want it, with their pieces.</returns>
    public static IReadOnlyList<(Guid? ProjectId, int Quantity)> Of(IEnumerable<RunShare> shares, uint itemId)
    {
        var list = new List<(Guid? ProjectId, int Quantity)>();
        foreach (var share in shares.Where(s => s.ItemId == itemId && s.Quantity > 0))
        {
            var at = list.FindIndex(l => l.ProjectId == share.ProjectId);
            if (at < 0)
            {
                list.Add((share.ProjectId, share.Quantity));
            }
            else
            {
                list[at] = (share.ProjectId, list[at].Quantity + share.Quantity);
            }
        }

        return list;
    }

    /// <summary>Gets how many pieces each list set out to get.</summary>
    /// <param name="shares">What every list wants.</param>
    /// <returns>Pieces per list, in picked order.</returns>
    public static IReadOnlyList<(Guid? ProjectId, int Quantity)> Wanted(IEnumerable<RunShare> shares) =>
        Sum(shares.Where(s => s.Quantity > 0).Select(s => (s.ProjectId, s.Quantity)));

    /// <summary>
    /// Gives the pieces a run bought to the lists: per item, the first list picked is filled first. Pieces beyond what
    /// the lists wanted (a bigger stack) go to no list.
    /// </summary>
    /// <param name="shares">What every list wants, lists in picked order.</param>
    /// <param name="bought">The pieces bought per item.</param>
    /// <returns>Pieces received per list, in picked order; a list that got nothing is there with 0.</returns>
    public static IReadOnlyList<(Guid? ProjectId, int Quantity)> Allocate(IEnumerable<RunShare> shares, IReadOnlyDictionary<uint, int> bought)
    {
        var all = shares.Where(s => s.Quantity > 0).ToList();
        var left = bought.ToDictionary(b => b.Key, b => Math.Max(0, b.Value));
        var given = new List<(Guid? ProjectId, int Quantity)>();
        foreach (var share in all)
        {
            var have = left.GetValueOrDefault(share.ItemId);
            var take = Math.Min(have, share.Quantity);
            left[share.ItemId] = have - take;
            given.Add((share.ProjectId, take));
        }

        return Sum(given);
    }

    private static List<(Guid? ProjectId, int Quantity)> Sum(IEnumerable<(Guid? ProjectId, int Quantity)> rows)
    {
        var list = new List<(Guid? ProjectId, int Quantity)>();
        foreach (var (project, quantity) in rows)
        {
            var at = list.FindIndex(l => l.ProjectId == project);
            if (at < 0)
            {
                list.Add((project, quantity));
            }
            else
            {
                list[at] = (project, list[at].Quantity + quantity);
            }
        }

        return list;
    }
}
