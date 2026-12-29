using EstateKeeper.Core.Decorating;

namespace EstateKeeper.Core.Money;

/// <summary>
/// What shopping on another data centre saves, for "Is it worth changing data centres?" (Renomaly, 2026-12-29). It compares the
/// cheapest offers only, so a long list saves less than this in the end.
/// </summary>
/// <param name="Here">What everything costs on the player's own data centre, for what's sold there.</param>
/// <param name="There">What it costs with one other data centre's better offers.</param>
/// <param name="Centre">That data centre, or null when none is cheaper.</param>
/// <param name="OnlyThere">How many of the items nobody sells on the player's own data centre, but somebody does elsewhere.</param>
/// <param name="Known">How many items have a price at all.</param>
public sealed record CentreTrip(long Here, long There, string? Centre, int OnlyThere, int Known)
{
    /// <summary>Gets what the trip saves.</summary>
    public long Saves => Here - There;

    /// <summary>Finds the other data centre that saves the most.</summary>
    /// <param name="wanted">The prices as seen from the player's world, and how many of each are wanted.</param>
    /// <param name="centreOf">Tells which data centre a world is on, or gives nothing.</param>
    public static CentreTrip Of(IEnumerable<(AggregatedPrice Price, int Count)> wanted, Func<uint, string?> centreOf)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        ArgumentNullException.ThrowIfNull(centreOf);
        long here = 0;
        var (only, known) = (0, 0);
        Dictionary<string, long> saved = new(StringComparer.OrdinalIgnoreCase);
        foreach (var (price, count) in wanted.Where(w => w.Count > 0))
        {
            var near = Best(price.MinDataCentre, price.MinDataCentreHq) ?? Best(price.MinWorld, price.MinWorldHq);
            var far = Best(price.MinRegion, price.MinRegionHq);
            known += near is null && far is null ? 0 : 1;
            if (near is null)
            {
                only += far is null ? 0 : 1;
                continue;
            }

            var costs = MarketRun.WithTax(near.Price);
            here += costs * count;
            if (far is { WorldId: { } world } && far.Price < near.Price && centreOf(world) is { Length: > 0 } centre)
            {
                saved[centre] = saved.GetValueOrDefault(centre) + ((costs - MarketRun.WithTax(far.Price)) * count);
            }
        }

        var best = saved.OrderByDescending(s => s.Value).ThenBy(s => s.Key, StringComparer.Ordinal).FirstOrDefault();
        return new(here, here - best.Value, best.Key, only, known);
    }

    private static AggregatedEntry? Best(AggregatedEntry? normal, AggregatedEntry? high) =>
        normal is not { Price: > 0 } ? high is { Price: > 0 } ? high : null : high is { Price: > 0 } && high.Price < normal.Price ? high : normal;
}
