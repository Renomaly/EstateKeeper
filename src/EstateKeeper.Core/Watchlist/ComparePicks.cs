namespace EstateKeeper.Core.Watchlist;

/// <summary>Which of the watched plots stand side by side on Compare.</summary>
public static class ComparePicks
{
    /// <summary>How many there's room for.</summary>
    public const int Slots = 3;

    /// <summary>
    /// Gets the plots Compare opens with: the ones the player picked that are still watched. One plot alone compares with
    /// nothing, so when fewer than two are left the first plots of the watchlist join them.
    /// </summary>
    /// <param name="picked">The ids picked last time, or null when the player never picked any.</param>
    /// <param name="watched">The ids of the watched plots, in their order.</param>
    /// <param name="first">The plot the player asked to compare, which is always among them.</param>
    public static IReadOnlyList<Guid> Open(IReadOnlyList<Guid>? picked, IReadOnlyList<Guid> watched, Guid? first = null)
    {
        ArgumentNullException.ThrowIfNull(watched);
        List<Guid> picks = [.. (picked ?? []).Where(watched.Contains).Distinct().Take(Slots)];
        if (first is { } asked && !picks.Contains(asked))
        {
            picks = [asked, .. picks.Take(Slots - 1)];
        }

        return picks.Count >= 2 ? picks : [.. picks.Concat(watched).Distinct().Take(Slots)];
    }
}
