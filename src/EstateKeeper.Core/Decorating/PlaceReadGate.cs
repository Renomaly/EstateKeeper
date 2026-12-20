namespace EstateKeeper.Core.Decorating;

/// <summary>
/// Decides when a read of a home's furnishings (placed indoors, the yard, the storeroom) can replace what
/// EstateKeeper remembers. Just after the player enters a home, or logs in inside one, the game can report those
/// containers as loaded while the furniture is still arriving, and an early read would wipe what was remembered
/// (Renomaly 2026-12-21: placed pieces were forgotten after closing the game). So a home is only read once it has
/// settled, and an empty read never wipes a place that held something until it has stayed empty for a while.
/// </summary>
public sealed class PlaceReadGate
{
    /// <summary>How long after entering a home its containers are left alone.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(10);

    /// <summary>How long a place that held something must read empty before it's believed empty.</summary>
    public static readonly TimeSpan EmptyFor = TimeSpan.FromSeconds(30);

    private readonly Dictionary<string, DateTimeOffset> emptySince = new(StringComparer.Ordinal);
    private object? home;
    private DateTimeOffset enteredAt;

    /// <summary>Notes where the player is. Call every check, with null when not inside one of their homes.</summary>
    /// <param name="current">Something identifying the home (its id), or null.</param>
    /// <param name="now">The time.</param>
    public void At(object? current, DateTimeOffset now)
    {
        if (Equals(current, home))
        {
            return;
        }

        home = current;
        enteredAt = now;
        emptySince.Clear();
    }

    /// <summary>Gets whether the current home has been loaded long enough to read.</summary>
    /// <param name="now">The time.</param>
    /// <returns>True when it can be read.</returns>
    public bool Settled(DateTimeOffset now) => home is not null && now - enteredAt >= Settle;

    /// <summary>Decides whether a read may replace the remembered place.</summary>
    /// <param name="stocks">All remembered places.</param>
    /// <param name="key">The place's key.</param>
    /// <param name="read">What was just read.</param>
    /// <param name="now">The time.</param>
    /// <returns>True when the read can be recorded.</returns>
    public bool Accept(IEnumerable<FurnishingStock> stocks, string key, IReadOnlyDictionary<uint, int> read, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(stocks);
        ArgumentNullException.ThrowIfNull(read);
        if (!Settled(now))
        {
            return false;
        }

        var empty = !read.Any(kv => kv.Key != 0 && kv.Value > 0);
        var held = stocks.FirstOrDefault(s => s.Key == key) is { } stock && stock.Items.Any(kv => kv.Value > 0);
        if (!empty || !held)
        {
            emptySince.Remove(key);
            return true;
        }

        if (!emptySince.TryGetValue(key, out var since))
        {
            emptySince[key] = now;
            return false;
        }

        return now - since >= EmptyFor;
    }
}
