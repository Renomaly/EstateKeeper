namespace EstateKeeper.Core.Decorating;

/// <summary>Why only the player can say whether some pieces are theirs to use.</summary>
public enum ReviewReason
{
    /// <summary>Another project keeps them.</summary>
    Reserved,

    /// <summary>They were with a retainer that nobody has opened lately.</summary>
    NotSeenLately,

    /// <summary>A shopping run stopped before it knew whether it had bought them.</summary>
    Unconfirmed,
}

/// <summary>A question about some pieces of a furnishing.</summary>
/// <param name="Reason">What it's about.</param>
/// <param name="ItemId">The furnishing.</param>
/// <param name="Name">Its name.</param>
/// <param name="Pieces">How many pieces the project would use.</param>
public sealed record ReviewRow(ReviewReason Reason, uint ItemId, string Name, int Pieces)
{
    /// <summary>Gets the project that keeps them; an empty id is the furnishings that are in none.</summary>
    public Guid Holder { get; init; }

    /// <summary>Gets how many pieces of the furnishing other projects keep in all, when more than one does.</summary>
    public int Kept { get; init; }

    /// <summary>Gets where they are, or were last seen.</summary>
    public IReadOnlyList<OwnedPlace> Places { get; init; } = [];

    /// <summary>Says where the pieces are, such as "With retainer Tobin, last opened 19 days ago".</summary>
    /// <param name="now">Now.</param>
    /// <param name="brief">Whether to use fewer words.</param>
    /// <returns>The words.</returns>
    public string Where(DateTimeOffset now, bool brief = false)
    {
        if (Reason == ReviewReason.Unconfirmed)
        {
            return brief ? "A shopping run stopped before this" : "A shopping run stopped before it was confirmed";
        }

        // One after the other, "In your bags, with retainer Mira and in Amberdome's storeroom".
        var places = Places.Select(p => p.Words(inFull: !brief)).Distinct().Select((p, i) => i == 0 ? p : char.ToLowerInvariant(p[0]) + p[1..]).ToList();
        var words = places.Count < 2 ? string.Concat(places) : $"{string.Join(", ", places[..^1])} and {places[^1]}";
        return Reason == ReviewReason.NotSeenLately && Places.Count > 0
            ? $"{words}, last opened {(int)(now - Places.Min(p => p.Location.Stock.SeenAt)).TotalDays} days ago"
            : words;
    }
}

/// <summary>The questions about what one project keeps, or about what can't be counted for sure.</summary>
/// <param name="Holder">The project that keeps the pieces, or null for the ones that can't be counted for sure.</param>
/// <param name="Rows">The questions.</param>
public sealed record ReviewGroup(Guid? Holder, IReadOnlyList<ReviewRow> Rows)
{
    /// <summary>Gets how many pieces they're about.</summary>
    public int Pieces => Rows.Sum(r => r.Pieces);
}

/// <summary>
/// Needs review: the pieces a project would use if the player says so (approved with the Homes mock-ups, 2026-12-23). They're
/// neither counted nor bought until then.
/// </summary>
public static class ReviewRows
{
    /// <summary>Gets what there is to ask about a project's furnishings.</summary>
    /// <param name="lines">Its furnishings, each with what the player has of it.</param>
    /// <param name="reservations">Every reservation.</param>
    /// <param name="project">The project; null for the furnishings that are in none.</param>
    /// <returns>What each other project keeps, the one with the most pieces first, then what can't be counted for sure.</returns>
    public static IReadOnlyList<ReviewGroup> Of(IEnumerable<(uint ItemId, string Name, ItemAvailability Have)> lines, IReadOnlyCollection<DecorReservation> reservations, Guid? project)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(reservations);
        List<ReviewRow> kept = [], unsure = [], unconfirmed = [];
        foreach (var item in lines.Where(l => l.Have.ToReview > 0).GroupBy(l => l.ItemId))
        {
            var name = item.First().Name;
            if (item.Sum(l => l.Have.Reserved) is > 0 and var reserved)
            {
                var holders = Reservations.Holders(reservations, project, item.Key, reserved);
                var at = Kept(item.Select(l => l.Have).First(h => h.Reserved > 0));
                kept.AddRange(holders.Select(h => new ReviewRow(ReviewReason.Reserved, item.Key, name, h.Pieces) { Holder = h.ProjectId, Kept = reserved, Places = at }));
            }

            unsure.AddRange(NotSeen(item.First().Have, item.Sum(l => l.Have.Unsure))
                .Select(p => new ReviewRow(ReviewReason.NotSeenLately, item.Key, name, p.Pieces) { Places = [p.Place] }));
            if (item.Sum(l => l.Have.InDoubt) is > 0 and var inDoubt)
            {
                unconfirmed.Add(new ReviewRow(ReviewReason.Unconfirmed, item.Key, name, inDoubt));
            }
        }

        var groups = kept.GroupBy(r => r.Holder)
            .Select(g => new ReviewGroup(g.Key, [.. MostFirst(g)]))
            .OrderByDescending(g => g.Pieces)
            .ToList();

        // One retainer after the other, so a visit to one answers what stands together.
        List<ReviewRow> open =
        [
            .. unsure.GroupBy(r => r.Places[0].Location.Stock.Key).OrderByDescending(g => g.Sum(r => r.Pieces)).ThenBy(g => g.Key, StringComparer.Ordinal).SelectMany(MostFirst),
            .. MostFirst(unconfirmed),
        ];
        return open.Count == 0 ? groups : [.. groups, new ReviewGroup(null, open)];
    }

    private static IOrderedEnumerable<ReviewRow> MostFirst(IEnumerable<ReviewRow> rows) =>
        rows.OrderByDescending(r => r.Pieces).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase);

    // Where the pieces are that another project keeps. The project counts the closest ones itself, so they're among the rest.
    private static List<OwnedPlace> Kept(ItemAvailability have)
    {
        var used = new Dictionary<OwnershipState, int>
        {
            [OwnershipState.PlacedHere] = have.Placed,
            [OwnershipState.AvailableNow] = have.At(ProjectStep.Ready) - have.Typed,
            [OwnershipState.NeedsRetrieval] = have.ToRetrieve,
        };
        var elsewhere = have.Elsewhere;
        var left = have.Reserved;
        List<OwnedPlace> places = [];
        foreach (var state in have.Places.Where(p => p is { Counts: true, Sure: true }).GroupBy(p => p.State).OrderBy(g => g.Key))
        {
            var pieces = state.Sum(p => p.Location.Count);
            if (state.Key is OwnershipState.PlacedElsewhere or OwnershipState.OtherCharacter)
            {
                used[state.Key] = Math.Min(pieces, elsewhere);
                elsewhere -= used[state.Key];
            }

            var free = pieces - used.GetValueOrDefault(state.Key);
            foreach (var place in state.OrderByDescending(p => p.Location.Count).ThenBy(p => p.Location.Stock.Key, StringComparer.Ordinal))
            {
                var part = Math.Min(Math.Min(free, left), place.Location.Count);
                if (part > 0)
                {
                    places.Add(place);
                    (free, left) = (free - part, left - part);
                }
            }
        }

        return places;
    }

    // Shares the pieces out over the places they were seen in, the place with the most first.
    private static IEnumerable<(OwnedPlace Place, int Pieces)> NotSeen(ItemAvailability have, int pieces)
    {
        foreach (var place in have.Places.Where(p => p is { Counts: true, Sure: false })
            .OrderBy(p => p.State).ThenByDescending(p => p.Location.Count).ThenBy(p => p.Location.Stock.Key, StringComparer.Ordinal))
        {
            var part = Math.Min(pieces, place.Location.Count);
            if (part > 0)
            {
                yield return (place, part);
                pieces -= part;
            }
        }
    }
}
