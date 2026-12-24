namespace EstateKeeper.Core.Decorating;

/// <summary>
/// Keeps pieces for one project (approved with the Homes proposal, 2026-12-23). Projects share what the player owns until
/// one of them keeps its pieces; then the others wait for the player to say what to do about them.
/// </summary>
public static class Reservations
{
    /// <summary>Gets how many pieces of an item a project keeps.</summary>
    /// <param name="all">Every reservation.</param>
    /// <param name="project">The project; null for the furnishings that are in none.</param>
    /// <param name="itemId">The item.</param>
    /// <returns>The pieces.</returns>
    public static int Of(IEnumerable<DecorReservation> all, Guid? project, uint itemId)
    {
        ArgumentNullException.ThrowIfNull(all);
        return all.Where(r => r.ItemId == itemId && r.ProjectId == (project ?? Guid.Empty)).Sum(r => Math.Max(0, r.Count));
    }

    /// <summary>
    /// Keeps every piece of an item a project needs, those it already has and those that still have to come. Nothing
    /// needed keeps nothing.
    /// </summary>
    /// <param name="all">Every reservation, changed in place.</param>
    /// <param name="project">The project; null for the furnishings that are in none.</param>
    /// <param name="itemId">The item.</param>
    /// <param name="need">How many the project needs.</param>
    public static void Keep(List<DecorReservation> all, Guid? project, uint itemId, int need)
    {
        ArgumentNullException.ThrowIfNull(all);
        var id = project ?? Guid.Empty;
        var mine = all.Where(r => r.ItemId == itemId && r.ProjectId == id).ToList();
        foreach (var extra in need > 0 ? mine.Skip(1) : mine)
        {
            all.Remove(extra);
        }

        if (need <= 0)
        {
            return;
        }

        if (mine.Count == 0)
        {
            all.Add(new DecorReservation { ProjectId = id, ItemId = itemId, Count = need });
        }
        else
        {
            mine[0].Count = need;
        }
    }

    /// <summary>Follows a change in how many a project needs, when it keeps the item at all.</summary>
    /// <param name="all">Every reservation, changed in place.</param>
    /// <param name="project">The project; null for the furnishings that are in none.</param>
    /// <param name="itemId">The item.</param>
    /// <param name="need">How many the project needs now.</param>
    public static void Follow(List<DecorReservation> all, Guid? project, uint itemId, int need)
    {
        if (Of(all, project, itemId) > 0)
        {
            Keep(all, project, itemId, need);
        }
    }

    /// <summary>Says which projects keep the pieces that another one would use, the one that keeps the most first.</summary>
    /// <param name="all">Every reservation.</param>
    /// <param name="project">The project that would use them; null for the furnishings that are in none.</param>
    /// <param name="itemId">The item.</param>
    /// <param name="pieces">How many it would use.</param>
    /// <returns>Each project with its part of those pieces.</returns>
    public static IReadOnlyList<(Guid ProjectId, int Pieces)> Holders(IEnumerable<DecorReservation> all, Guid? project, uint itemId, int pieces)
    {
        ArgumentNullException.ThrowIfNull(all);
        var holders = new List<(Guid, int)>();
        foreach (var other in all.Where(r => r.ItemId == itemId && r.Count > 0 && r.ProjectId != (project ?? Guid.Empty))
            .GroupBy(r => r.ProjectId)
            .Select(g => (Id: g.Key, Count: g.Sum(r => r.Count)))
            .OrderByDescending(g => g.Count))
        {
            var part = Math.Min(pieces, other.Count);
            if (part <= 0)
            {
                break;
            }

            holders.Add((other.Id, part));
            pieces -= part;
        }

        return holders;
    }

    /// <summary>
    /// Moves pieces one project keeps to another: "Use them here" in Needs review. The project that gets them keeps every
    /// piece it needs, so both can't count the same ones, and the other one lists what it gave as missing again.
    /// </summary>
    /// <param name="all">Every reservation, changed in place.</param>
    /// <param name="itemId">The item.</param>
    /// <param name="from">The project that keeps them.</param>
    /// <param name="fromChoices">Its choices, changed in place.</param>
    /// <param name="to">The project that gets them; null for the furnishings that are in none.</param>
    /// <param name="toChoices">Its choices, changed in place.</param>
    /// <param name="pieces">How many to move.</param>
    /// <param name="need">How many the project that gets them needs in all.</param>
    public static void Move(List<DecorReservation> all, uint itemId, Guid from, List<ItemOverride> fromChoices, Guid? to, List<ItemOverride> toChoices, int pieces, int need)
    {
        ArgumentNullException.ThrowIfNull(all);
        Keep(all, from, itemId, Of(all, from, itemId) - pieces);
        Keep(all, to, itemId, Math.Max(need, pieces));
        ItemChoices.Change(fromChoices, itemId, c => c.GetsOwn = true);
        ItemChoices.Change(toChoices, itemId, c => c.GetsOwn = false);
    }
}
