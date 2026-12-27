using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Core.Decorating;

/// <summary>A list whose purchases have a spending limit of their own, beside the run's. Saved with the run's ledger.</summary>
/// <param name="ListId">The list.</param>
/// <param name="Name">Its name.</param>
/// <param name="Left">The most the run may spend for it, tax included.</param>
public sealed record RunCap(Guid ListId, string Name, long Left);

/// <summary>What one purchase, or a part of it, was for.</summary>
/// <param name="ProjectId">The list; null for the unsorted wishlist.</param>
/// <param name="ItemId">The item.</param>
/// <param name="Pieces">How many pieces of it.</param>
/// <param name="Gil">What they cost.</param>
public sealed record RunPart(Guid? ProjectId, uint ItemId, int Pieces, long Gil);

/// <summary>Shares out what a run spends between its lists.</summary>
public static class RunCosts
{
    /// <summary>
    /// Gets which list pays for what. Each list gets its pieces in order, as the report has them, and pays for as many as it
    /// gets. The pieces a stack has too many go with the last list that needed the item.
    /// </summary>
    /// <param name="shares">What the lists want, in their order; empty for a run of one list.</param>
    /// <param name="only">The list of a run that has just one.</param>
    /// <param name="purchases">What was bought, in order: the item as the run keys it, how many pieces and what they cost.</param>
    /// <returns>The parts of each purchase.</returns>
    public static IReadOnlyList<IReadOnlyList<RunPart>> Of(IReadOnlyCollection<RunShare> shares, Guid? only, IReadOnlyList<(uint Key, int Pieces, long Gil)> purchases)
    {
        ArgumentNullException.ThrowIfNull(shares);
        ArgumentNullException.ThrowIfNull(purchases);
        if (shares.Count == 0)
        {
            return [.. purchases.Select(p => (IReadOnlyList<RunPart>)[new(only, MixedQuality.ItemOf(p.Key), p.Pieces, p.Gil)])];
        }

        var along = RunShares.Along(shares, purchases.Select(p => (p.Key, p.Pieces)));
        return [.. purchases.Select((p, n) => Parts(p, along[n]))];

        IReadOnlyList<RunPart> Parts((uint Key, int Pieces, long Gil) bought, IReadOnlyList<(Guid? ProjectId, int Quantity)> takes)
        {
            var item = MixedQuality.ItemOf(bought.Key);
            if (takes.Count == 0)
            {
                return [new(shares.LastOrDefault(s => s.ItemId == bought.Key)?.ProjectId ?? only, item, bought.Pieces, bought.Gil)];
            }

            List<RunPart> parts = [];
            var (needed, pieces, gil) = (takes.Sum(t => t.Quantity), bought.Pieces, bought.Gil);
            foreach (var (project, quantity) in takes.SkipLast(1))
            {
                var pays = bought.Gil * quantity / needed;
                parts.Add(new(project, item, quantity, pays));
                (pieces, gil) = (pieces - quantity, gil - pays);
            }

            parts.Add(new(takes[^1].ProjectId, item, pieces, gil));
            return parts;
        }
    }
}
