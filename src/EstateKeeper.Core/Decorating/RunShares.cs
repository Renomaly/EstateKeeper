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

    /// <summary>
    /// Says which lists each purchase of a trip is for: the first list picked is filled first, purchase by purchase.
    /// Pieces beyond what the lists wanted (a bigger stack) are for none.
    /// </summary>
    /// <param name="shares">What every list wants, lists in picked order.</param>
    /// <param name="purchases">The item and the pieces of each purchase, in the trip's order.</param>
    /// <returns>The lists with their pieces, for each purchase in the same order.</returns>
    public static IReadOnlyList<IReadOnlyList<(Guid? ProjectId, int Quantity)>> Along(IEnumerable<RunShare> shares, IEnumerable<(uint ItemId, int Quantity)> purchases)
    {
        ArgumentNullException.ThrowIfNull(shares);
        ArgumentNullException.ThrowIfNull(purchases);
        var waiting = shares.Where(s => s.Quantity > 0).GroupBy(s => s.ItemId).ToDictionary(g => g.Key, g => Sum(g.Select(s => (s.ProjectId, s.Quantity))));
        return [.. purchases.Select(p => waiting.TryGetValue(p.ItemId, out var wants) ? Take(wants, p.Quantity) : [])];
    }

    // Takes pieces from what the lists still want, the first list first.
    private static List<(Guid? ProjectId, int Quantity)> Take(List<(Guid? ProjectId, int Quantity)> wants, int quantity)
    {
        var taken = new List<(Guid? ProjectId, int Quantity)>();
        for (var i = 0; i < wants.Count && quantity > 0; i++)
        {
            var (project, wanted) = wants[i];
            var take = Math.Min(quantity, wanted);
            if (take > 0)
            {
                wants[i] = (project, wanted - take);
                taken.Add((project, take));
                quantity -= take;
            }
        }

        return taken;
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
