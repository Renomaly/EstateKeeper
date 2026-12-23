using System.Globalization;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;

namespace EstateKeeper.Core.Planning;

/// <summary>New plots matching one saved search, to show as one alert.</summary>
/// <param name="Search">The saved preset's name.</param>
/// <param name="Filter">The saved preset's filter, for "Show them".</param>
/// <param name="Plots">The new plots, in the search's own order.</param>
public sealed record SavedSearchAlert(string Search, PlotFilter Filter, IReadOnlyList<LivePlot> Plots);

/// <summary>
/// Saved search alerts (Renomaly approved building them 2026-12-17; mock-up estatekeeper/saved-search-alerts-concept.png).
/// A saved preset with its bell on alerts when a plot that matches it comes up for sale after the bell was turned on,
/// judged by when PaissaDB first saw the plot. The Browse cycle switch is ignored, so plots taking entries now and plots
/// that open next cycle both count; plots being drawn (results phase) don't. Each plot alerts once (across all
/// searches: a plot matching two searches gives one alert, under the first), several new plots for one search are
/// grouped, and one check returns at most <see cref="MaxPerCheck"/> alerts; the rest wait for the next check.
/// </summary>
public static class SavedSearchAlerts
{
    /// <summary>Most alerts (searches) one check returns.</summary>
    public const int MaxPerCheck = 3;

    /// <summary>
    /// Checks the open plots on the player's worlds against the saved presets. <paramref name="sent"/> holds the plots
    /// already alerted (by address and first-seen time); it is updated in place and pruned to plots still listed on the
    /// worlds in <paramref name="plots"/>, so a plot that sells and comes back later alerts again.
    /// </summary>
    public static IReadOnlyList<SavedSearchAlert> Check(IEnumerable<PlotPreset> saved, IReadOnlyCollection<LivePlot> plots, List<string> sent)
    {
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(plots);
        ArgumentNullException.ThrowIfNull(sent);

        var listed = plots.Select(Key).ToHashSet(StringComparer.Ordinal);
        var worlds = plots.Select(p => p.World).ToHashSet(StringComparer.OrdinalIgnoreCase);
        sent.RemoveAll(k => !listed.Contains(k) && worlds.Contains(WorldOf(k)));
        var done = sent.ToHashSet(StringComparer.Ordinal);

        var alerts = new List<SavedSearchAlert>();
        foreach (var preset in saved)
        {
            if (!preset.Alert || preset.AlertSince is not { } since)
            {
                continue;
            }

            var filter = preset.Filter.Clone();
            filter.Cycle = PlotCycle.All;
            var found = filter.Order(plots.Where(p =>
                    p.FirstSeen > since
                    && !(p.IsLottery && p.Phase == LottoPhase.Results)
                    && !done.Contains(Key(p))
                    && filter.Matches(p)))
                .ToList();
            if (found.Count == 0)
            {
                continue;
            }

            foreach (var plot in found)
            {
                done.Add(Key(plot));
            }

            if (alerts.Count >= MaxPerCheck)
            {
                // Left for the next check: forget them here so they aren't marked as sent.
                foreach (var plot in found)
                {
                    done.Remove(Key(plot));
                }

                continue;
            }

            sent.AddRange(found.Select(Key));
            alerts.Add(new SavedSearchAlert(preset.Name, preset.Filter.Clone(), found));
        }

        return alerts;
    }

    /// <summary>"Mist, W5 P44" (with the world when <paramref name="withWorld"/>).</summary>
    public static string Short(LivePlot plot, bool withWorld = false)
    {
        ArgumentNullException.ThrowIfNull(plot);
        var text = HousingInfo.ShortAddress(plot.District, plot.Ward, plot.Plot);
        return withWorld ? $"{text} ({plot.World})" : text;
    }

    /// <summary>"Mist W5 P44, Goblet W20 P8 and Empyreum W3 P30", or "… and 2 more" past three. No commas inside an address, as they part the plots.</summary>
    public static string List(IReadOnlyList<LivePlot> plots, bool withWorld = false)
    {
        ArgumentNullException.ThrowIfNull(plots);
        var names = plots.Take(3).Select(p => $"{HousingInfo.ShortName(p.District)} W{p.Ward} P{p.Plot}{(withWorld ? $" ({p.World})" : string.Empty)}").ToList();
        if (plots.Count > 3)
        {
            return $"{string.Join(", ", names)} and {plots.Count - 3} more";
        }

        return names.Count <= 1 ? names.FirstOrDefault() ?? string.Empty : $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}";
    }

    private static string Key(LivePlot p) => string.Create(
        CultureInfo.InvariantCulture,
        $"{p.World.ToUpperInvariant()}|{(int)p.District}|{p.Ward}|{p.Plot}|{p.FirstSeen.ToUnixTimeSeconds()}");

    private static string WorldOf(string key) => key.Split('|')[0];
}
