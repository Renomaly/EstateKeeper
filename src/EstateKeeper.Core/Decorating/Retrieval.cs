namespace EstateKeeper.Core.Decorating;

/// <summary>One project line that has pieces to fetch.</summary>
/// <param name="ProjectId">The project; null for the unsorted wishlist.</param>
/// <param name="ItemId">The item.</param>
/// <param name="Name">Its name.</param>
/// <param name="ToRetrieve">The pieces the project counts as owned but that need fetching first.</param>
/// <param name="StillNeeded">The pieces it still has to get on top of them.</param>
/// <param name="Places">Where the item is, from its availability.</param>
public sealed record RetrievalLine(Guid? ProjectId, uint ItemId, string Name, int ToRetrieve, int StillNeeded, IReadOnlyList<OwnedPlace> Places);

/// <summary>Pieces of one item to fetch from one place for one project.</summary>
/// <param name="ProjectId">The project; null for the unsorted wishlist.</param>
/// <param name="ItemId">The item.</param>
/// <param name="Name">Its name.</param>
/// <param name="Pieces">How many to fetch from there.</param>
/// <param name="StillNeeded">The pieces the project still has to get on top of these.</param>
public sealed record RetrievalPiece(Guid? ProjectId, uint ItemId, string Name, int Pieces, int StillNeeded)
{
    /// <summary>
    /// Gets the other projects that count on the same pieces. Projects share what the player owns unless some is kept for
    /// one of them, so there can be fewer pieces than they count together.
    /// </summary>
    public IReadOnlyList<Guid?> Also { get; init; } = [];
}

/// <summary>One retainer or storeroom and what to fetch from it.</summary>
/// <param name="Stock">The place, as last seen.</param>
/// <param name="Pieces">What to fetch, the most first.</param>
public sealed record RetrievalPlace(FurnishingStock Stock, IReadOnlyList<RetrievalPiece> Pieces)
{
    /// <summary>Gets how many different items to fetch from here.</summary>
    public int Items => Pieces.Select(p => p.ItemId).Distinct().Count();

    /// <summary>Gets how many pieces to fetch from here.</summary>
    public int Total => Pieces.Sum(p => p.Pieces);
}

/// <summary>
/// Decorate's Retrieval view (Decorate and Shopping restructure, phase 4; Renomaly approved
/// estatekeeper/restructure/A-decorate-project-retrieval.png, 2026-12-18): the pieces a project already counts as
/// owned but that sit with a retainer or in a storeroom, by place. It uses the same availability the planner does, so
/// the counts match Furnishings' "to retrieve", and a piece is never sent to two projects or listed twice.
/// </summary>
public static class Retrieval
{
    /// <summary>Shares each line's pieces to fetch out over the places that hold them, the place holding the most first.</summary>
    /// <param name="lines">The lines, in the order their projects come; earlier lines take pieces first.</param>
    /// <returns>The places, the one with the most pieces first.</returns>
    public static IReadOnlyList<RetrievalPlace> ByPlace(IEnumerable<RetrievalLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var used = new Dictionary<(string Key, uint Item), int>();
        var stocks = new Dictionary<string, FurnishingStock>(StringComparer.Ordinal);
        var pieces = new Dictionary<string, List<RetrievalPiece>>(StringComparer.Ordinal);
        var sharing = new Dictionary<uint, List<Guid?>>();
        foreach (var line in lines)
        {
            var left = line.ToRetrieve;
            if (left <= 0)
            {
                continue;
            }

            var held = line.Places
                .Where(p => p is { Counts: true, Sure: true, State: not (OwnershipState.PlacedHere or OwnershipState.AvailableNow) } && p.Location.Count > 0)
                .OrderBy(p => p.State)
                .ThenByDescending(p => p.Location.Count)
                .ThenBy(p => p.Location.Stock.Key, StringComparer.Ordinal);
            foreach (var (location, _) in held)
            {
                if (left <= 0)
                {
                    break;
                }

                var stock = location.Stock;
                var key = (stock.Key, line.ItemId);
                var take = Math.Min(left, location.Count - used.GetValueOrDefault(key));
                if (take <= 0)
                {
                    continue;
                }

                used[key] = used.GetValueOrDefault(key) + take;
                left -= take;
                stocks.TryAdd(stock.Key, stock);
                if (!pieces.TryGetValue(stock.Key, out var list))
                {
                    pieces[stock.Key] = list = [];
                }

                var at = list.FindIndex(p => p.ItemId == line.ItemId && p.ProjectId == line.ProjectId);
                if (at >= 0)
                {
                    list[at] = list[at] with { Pieces = list[at].Pieces + take };
                }
                else
                {
                    list.Add(new RetrievalPiece(line.ProjectId, line.ItemId, line.Name, take, line.StillNeeded));
                }
            }

            // An earlier project has the rest of what this one counts.
            if (left > 0)
            {
                sharing.TryAdd(line.ItemId, []);
                sharing[line.ItemId].Add(line.ProjectId);
            }
        }

        return [.. pieces
            .Select(p => new RetrievalPlace(stocks[p.Key], [.. p.Value.Select(Shared).OrderByDescending(x => x.Pieces).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)]))
            .OrderByDescending(p => p.Total)
            .ThenBy(p => p.Stock.Label, StringComparer.OrdinalIgnoreCase)];

        RetrievalPiece Shared(RetrievalPiece piece) =>
            sharing.TryGetValue(piece.ItemId, out var others) ? piece with { Also = [.. others.Where(o => o != piece.ProjectId).Distinct()] } : piece;
    }

    /// <summary>The same pieces with one row per item: where each item's pieces are.</summary>
    /// <param name="places">The places from <see cref="ByPlace"/>.</param>
    /// <returns>Per item, its places and pieces, the item with the most pieces first.</returns>
    public static IReadOnlyList<(uint ItemId, string Name, int Total, IReadOnlyList<(FurnishingStock Stock, int Pieces)> Places)> ByItem(IReadOnlyList<RetrievalPlace> places)
    {
        ArgumentNullException.ThrowIfNull(places);
        return [.. places
            .SelectMany(p => p.Pieces.Select(x => (Place: p.Stock, Piece: x)))
            .GroupBy(x => x.Piece.ItemId)
            .Select(g => (
                g.Key,
                g.First().Piece.Name,
                g.Sum(x => x.Piece.Pieces),
                (IReadOnlyList<(FurnishingStock, int)>)[.. g.GroupBy(x => x.Place.Key).Select(s => (s.First().Place, s.Sum(x => x.Piece.Pieces))).OrderByDescending(s => s.Item2)]))
            .OrderByDescending(i => i.Item3)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Gets the pieces with other characters' retainers that the settings don't count, for the view's footnote.</summary>
    /// <param name="lines">The lines.</param>
    /// <returns>The pieces, each place counted once per item.</returns>
    public static int OtherCharacters(IEnumerable<RetrievalLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return lines
            .SelectMany(l => l.Places.Where(p => p.State == OwnershipState.OtherCharacter && p.Location.Stock.Place == StockPlace.Retainer).Select(p => (p.Location.Stock.Key, l.ItemId, p.Location.Count)))
            .Distinct()
            .Sum(x => x.Count);
    }
}
