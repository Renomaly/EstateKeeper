using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Collector;

/// <summary>One lottery's entry count over time, for the bid graph.</summary>
/// <param name="CycleStart">When the period's entries opened.</param>
/// <param name="Points">Counts by time since entries opened, oldest first, never decreasing.</param>
/// <param name="Final">The final count, when known (seen in the results period).</param>
/// <param name="ClaimedAfter">How long after entries opened the winner claimed the plot, when known.</param>
public sealed record EntryCurve(DateTimeOffset CycleStart, IReadOnlyList<(TimeSpan At, int Entries)> Points, int? Final, TimeSpan? ClaimedAfter);

/// <summary>A plot's entry curves: the current lottery and a few earlier ones, from the player's own counts and the shipped ones.</summary>
public static class PlotCurves
{
    /// <summary>How many earlier lotteries are drawn behind the current one.</summary>
    public const int Earlier = 3;

    /// <summary>Gets the current lottery's curve (or null when nothing is known yet) and up to <see cref="Earlier"/> earlier ones, newest first.</summary>
    public static (EntryCurve? Current, IReadOnlyList<EntryCurve> Past) For(
        string world,
        ResidentialDistrict district,
        int ward,
        int plot,
        IEnumerable<LotteryObservation> own,
        CountBundleData shipped,
        LotteryClock clock,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(shipped);
        ArgumentNullException.ThrowIfNull(clock);
        bool Here(string w, ResidentialDistrict d, int wa, int p) =>
            w.Equals(world, StringComparison.OrdinalIgnoreCase) && d == district && wa == ward && p == plot;
        var observations = own.Concat(shipped.Observations).Where(o => o.IsUsable && Here(o.World, o.District, o.Ward, o.Plot));
        var claims = shipped.Claims.Where(c => Here(c.World, c.District, c.Ward, c.Plot))
            .GroupBy(c => c.CycleStart.ToUniversalTime())
            .ToDictionary(g => g.Key, g => g.Min(c => c.ClaimedAt));
        var current = clock.CycleAt(now).EntryStartsAt.ToUniversalTime();
        var curves = observations
            .GroupBy(o => o.CycleStart.ToUniversalTime())
            .Select(g => Curve(g.Key, g, claims.TryGetValue(g.Key, out var claimed) ? claimed - g.Key : null))
            .ToList();
        return (curves.FirstOrDefault(c => c.CycleStart == current),
            curves.Where(c => c.CycleStart < current).OrderByDescending(c => c.CycleStart).Take(Earlier).ToList());
    }

    private static EntryCurve Curve(DateTimeOffset start, IEnumerable<LotteryObservation> observations, TimeSpan? claimedAfter)
    {
        var points = new List<(TimeSpan, int)>();
        int? final = null;
        var highest = -1;
        foreach (var o in observations.OrderBy(o => o.ObservedAt).ThenBy(o => o.Entries))
        {
            if (o.Entries < highest)
            {
                continue; // can't go down; a lower count is a bad scan
            }

            highest = o.Entries;
            if (o.Phase == ObservedPhase.Results)
            {
                final = o.Entries;
            }
            else
            {
                var at = o.ObservedAt - start;
                if (points.Count > 0 && points[^1].Item1 == at)
                {
                    points[^1] = (at, o.Entries);
                }
                else
                {
                    points.Add((at, o.Entries));
                }
            }
        }

        return new EntryCurve(start, points, final, claimedAfter);
    }
}
