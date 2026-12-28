namespace EstateKeeper.Core.Decorating;

/// <summary>
/// Decides when a read of a home's furnishings (placed indoors, the yard, the storeroom) can replace what
/// EstateKeeper remembers. Just after the player enters a home, or logs in inside one, the game can report those
/// containers as loaded while the furniture is still arriving, and an early read would wipe what was remembered
/// (Renomaly 2026-12-21: placed pieces were forgotten after closing the game). So a home is only read once it has
/// settled, and an empty read never wipes a place that held something until it has stayed empty for a while.
/// <para>
/// The game also leaves those lists empty for the whole visit, though it says they're loaded, until the player opens the
/// furnishing list or the layout mode. Waiting doesn't help there, and walls applied to partitions are read apart from
/// the list, so they made such a read look like a house with nothing else in it (Renomaly 2026-12-25: a house of 311
/// pieces was remembered as its 14 walls, and a yard of 40 as empty). So nothing is taken off a place until the game's
/// list has shown a piece there during this visit. Pieces can't be picked up without opening it.
/// </para>
/// </summary>
public sealed class PlaceReadGate
{
    /// <summary>How long after entering a home its containers are left alone.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(10);

    /// <summary>How long a place that held something must read empty before it's believed empty.</summary>
    public static readonly TimeSpan EmptyFor = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long the first read of a visit must keep missing pieces before it's believed: the list may arrive in parts.
    /// </summary>
    public static readonly TimeSpan FewerFor = TimeSpan.FromSeconds(4);

    private readonly Dictionary<string, DateTimeOffset> emptySince = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> fewerSince = new(StringComparer.Ordinal);
    private readonly HashSet<string> shown = new(StringComparer.Ordinal);
    private readonly HashSet<string> believed = new(StringComparer.Ordinal);
    private readonly HashSet<string> filled = new(StringComparer.Ordinal);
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
        fewerSince.Clear();
        shown.Clear();
        believed.Clear();
        filled.Clear();
    }

    /// <summary>Gets whether the current home has been loaded long enough to read.</summary>
    /// <param name="now">The time.</param>
    /// <returns>True when it can be read.</returns>
    public bool Settled(DateTimeOffset now) => home is not null && now - enteredAt >= Settle;

    /// <summary>
    /// Gets whether the game's table of placed pieces has filled up, so that it can be counted. It hasn't while more pieces are
    /// drawn than it holds. Once it has, that says nothing for the rest of the visit: a piece that was taken away may stay
    /// among the drawn ones after it left the table. In game, the table was passed over after a removal (2026-12-28).
    /// </summary>
    /// <param name="key">The place's key.</param>
    /// <param name="pieces">How many pieces the table holds.</param>
    /// <param name="drawn">How many pieces are drawn.</param>
    /// <returns>True when the table can be counted.</returns>
    public bool Filled(string key, int pieces, int drawn)
    {
        if (pieces > 0 && pieces >= drawn)
        {
            filled.Add(key);
        }

        return pieces > 0 && filled.Contains(key);
    }

    /// <summary>Decides whether a read of one of the game's furnishing lists may replace the remembered place.</summary>
    /// <param name="stocks">All remembered places.</param>
    /// <param name="key">The place's key.</param>
    /// <param name="read">What was just read, with the pieces that were read apart from the list.</param>
    /// <param name="listed">Whether the game's list itself held any piece.</param>
    /// <param name="now">The time.</param>
    /// <returns>True when the read can be recorded.</returns>
    public bool AcceptList(IEnumerable<FurnishingStock> stocks, string key, IReadOnlyDictionary<uint, int> read, bool listed, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(stocks);
        ArgumentNullException.ThrowIfNull(read);
        if (!Settled(now))
        {
            return false;
        }

        if (listed)
        {
            shown.Add(key);
        }

        var held = Held(stocks, key);
        if (held is not null && !shown.Contains(key))
        {
            return false;
        }

        if (held is null || believed.Contains(key) || !held.Items.Any(kv => kv.Value > read.GetValueOrDefault(kv.Key)))
        {
            fewerSince.Remove(key);
        }
        else if (!fewerSince.TryGetValue(key, out var since))
        {
            fewerSince[key] = now;
            return false;
        }
        else if (now - since < FewerFor)
        {
            return false;
        }

        if (!Accept(stocks, key, read, now))
        {
            return false;
        }

        if (listed)
        {
            believed.Add(key);
        }

        return true;
    }

    /// <summary>Gets whether a remembered place is left as it was because the game hasn't listed its pieces this visit.</summary>
    /// <param name="stocks">All remembered places.</param>
    /// <param name="key">The place's key.</param>
    /// <returns>True while the player hasn't opened the furnishing list or the layout mode there.</returns>
    public bool WaitsForList(IEnumerable<FurnishingStock> stocks, string key) => !shown.Contains(key) && Held(stocks, key) is not null;

    /// <summary>
    /// Decides whether a read may replace the remembered place, when it comes from the house itself and not from a list
    /// that has to be opened first.
    /// </summary>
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
        if (!empty || Held(stocks, key) is null)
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

    private static FurnishingStock? Held(IEnumerable<FurnishingStock> stocks, string key) =>
        stocks.FirstOrDefault(s => s.Key == key) is { } stock && stock.Items.Any(kv => kv.Value > 0) ? stock : null;
}
