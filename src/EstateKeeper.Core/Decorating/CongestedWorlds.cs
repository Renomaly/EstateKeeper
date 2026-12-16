namespace EstateKeeper.Core.Decorating;

/// <summary>
/// Remembers worlds that refused a visit for congestion (Renomaly, 2026-12-16: Retry remaining kept planning the
/// world that had just turned the run away). A world stays out of plans for <see cref="Hold"/>, then is tried again.
/// </summary>
public sealed class CongestedWorlds
{
    /// <summary>How long a world that refused a visit is left out of plans.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromHours(1);

    private readonly Dictionary<string, DateTimeOffset> seen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Notes that a world refused a visit.</summary>
    /// <param name="world">The world.</param>
    /// <param name="now">The current time.</param>
    public void Note(string world, DateTimeOffset now)
    {
        if (!string.IsNullOrWhiteSpace(world))
        {
            seen[world] = now;
        }
    }

    /// <summary>Forgets a world, or every world when none is named, so plans may use it again.</summary>
    /// <param name="world">The world, or null for all.</param>
    public void Forget(string? world = null)
    {
        if (world is null)
        {
            seen.Clear();
        }
        else
        {
            seen.Remove(world);
        }
    }

    /// <summary>Gets the worlds still left out of plans, with when each refused, oldest first.</summary>
    /// <param name="now">The current time.</param>
    public IReadOnlyList<(string World, DateTimeOffset At)> Current(DateTimeOffset now)
    {
        foreach (var world in seen.Where(s => now - s.Value >= Hold).Select(s => s.Key).ToList())
        {
            seen.Remove(world);
        }

        return [.. seen.OrderBy(s => s.Value).Select(s => (s.Key, s.Value))];
    }

    /// <summary>Gets whether a world is still left out of plans.</summary>
    /// <param name="world">The world.</param>
    /// <param name="now">The current time.</param>
    public bool Holds(string world, DateTimeOffset now) => seen.TryGetValue(world, out var at) && now - at < Hold;
}
