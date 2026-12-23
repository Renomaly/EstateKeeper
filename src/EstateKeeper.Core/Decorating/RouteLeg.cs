namespace EstateKeeper.Core.Decorating;

/// <summary>The worlds a route visits one after the other on the same data centre.</summary>
/// <param name="DataCentre">The data centre.</param>
/// <param name="Worlds">How many worlds it visits there.</param>
/// <param name="Transfer">Whether the player changes data centre to get there.</param>
public sealed record RouteLeg(string DataCentre, int Worlds, bool Transfer)
{
    /// <summary>Splits a route where it changes data centre.</summary>
    /// <param name="centres">Each world's data centre, in the order they're visited. An empty one counts as the one before.</param>
    /// <param name="start">The data centre the player starts on, or an empty string when that isn't known.</param>
    /// <returns>The route's parts, in order.</returns>
    public static IReadOnlyList<RouteLeg> Of(IEnumerable<string> centres, string start)
    {
        ArgumentNullException.ThrowIfNull(centres);
        ArgumentNullException.ThrowIfNull(start);
        var legs = new List<RouteLeg>();
        var here = start;
        foreach (var name in centres)
        {
            var centre = name.Length > 0 ? name : here;
            var moved = here.Length > 0 && !centre.Equals(here, StringComparison.OrdinalIgnoreCase);
            if (legs.Count == 0 || moved)
            {
                legs.Add(new RouteLeg(centre, 1, moved));
            }
            else
            {
                legs[^1] = legs[^1] with { Worlds = legs[^1].Worlds + 1 };
            }

            here = centre;
        }

        return legs;
    }
}
