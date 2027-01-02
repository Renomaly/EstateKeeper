using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Live;

/// <summary>A change PaissaDB pushed over its websocket.</summary>
/// <param name="Sold">True when the plot was sold (or otherwise left the market) and was removed.</param>
/// <param name="Plot">The plot as it is now, or as it was when it was removed.</param>
public sealed record FeedChange(bool Sold, LivePlot Plot);

/// <summary>
/// Keeps loaded worlds up to date from PaissaDB's websocket, following the PaissaDB website's own client:
/// each world is loaded once, then plot_open, plot_update and plot_sold events are applied as they arrive.
/// </summary>
public static class PaissaFeed
{
    /// <summary>
    /// Reads a plot from a websocket message for any world, without changing loaded state. Used to learn final
    /// lottery counts from worlds the player doesn't watch. Returns null for pings, junk and unknown worlds or districts.
    /// </summary>
    public static (bool Sold, LivePlot Plot)? Read(string json, Func<int, string?> worldName)
    {
        ArgumentNullException.ThrowIfNull(worldName);
        (string Type, PaissaPlot? Plot) message;
        try
        {
            message = PaissaJson.ParseMessage(json);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }

        return message.Plot is { } data && message.Type is "plot_open" or "plot_update" or "plot_sold"
            && worldName(data.WorldId) is { } name
            && PaissaMapping.DistrictWithId(data.DistrictId) is { } district
            && PaissaMapping.ToPlot(name, district, data) is { } plot
                ? (message.Type == "plot_sold", plot)
                : null;
    }

    /// <summary>
    /// Applies one websocket message to <paramref name="worlds"/>. Messages for worlds that aren't loaded
    /// (not watched, or not loaded yet) are ignored, so no partial world is ever built from events alone.
    /// Returns what changed, or null.
    /// </summary>
    /// <param name="worlds">The loaded worlds.</param>
    /// <param name="json">The raw message.</param>
    /// <param name="worldName">Gets a watched world's name from its PaissaDB id, or null for other worlds.</param>
    /// <param name="now">When it arrived.</param>
    public static FeedChange? Apply(List<LiveWorld> worlds, string json, Func<int, string?> worldName, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(worlds);
        ArgumentNullException.ThrowIfNull(worldName);
        (string Type, PaissaPlot? Plot) message;
        try
        {
            message = PaissaJson.ParseMessage(json);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }

        if (message.Plot is not { } data || message.Type is not ("plot_open" or "plot_update" or "plot_sold")
            || worldName(data.WorldId) is not { } name
            || worlds.FirstOrDefault(w => w.World.Equals(name, StringComparison.OrdinalIgnoreCase)) is not { } world
            || PaissaMapping.DistrictWithId(data.DistrictId) is not { } district
            || PaissaMapping.ToPlot(world.World, district, data) is not { } plot)
        {
            return null;
        }

        var index = world.Plots.FindIndex(p => p.IsAt(world.World, plot.District, plot.Ward, plot.Plot));

        // A delayed update older than what is already known (such as a placard read in the game) never replaces it.
        if (message.Type != "plot_sold" && index >= 0 && plot.LastUpdated > History.ObservationCheck.EarliestPlausible
            && plot.LastUpdated < world.Plots[index].LastUpdated)
        {
            return null;
        }

        world.FetchedAt = now;
        world.Revision++;
        if (message.Type == "plot_sold")
        {
            if (index < 0)
            {
                return null;
            }

            var gone = world.Plots[index];
            world.Plots.RemoveAt(index);
            return new FeedChange(true, gone);
        }

        if (index >= 0)
        {
            world.Plots[index] = plot;
        }
        else
        {
            world.Plots.Add(plot);
        }

        return new FeedChange(false, plot);
    }

    /// <summary>
    /// Keeps what is already known to be newer when a world is loaded again: a count the player read at a placard, or a
    /// change PaissaDB pushed while the download was under way. Plots missing from the download are gone.
    /// </summary>
    public static void KeepNewer(LiveWorld loaded, LiveWorld? before)
    {
        ArgumentNullException.ThrowIfNull(loaded);
        foreach (var known in before?.Plots ?? [])
        {
            var index = loaded.Plots.FindIndex(p => p.IsAt(known.World, known.District, known.Ward, known.Plot));
            if (index >= 0 && known.LastUpdated > loaded.Plots[index].LastUpdated && known.FirstSeen == loaded.Plots[index].FirstSeen)
            {
                loaded.Plots[index] = known;
            }
        }
    }

    /// <summary>
    /// Applies the entry count a placard showed in the game to the loaded plot at that address, so viewing a placard
    /// updates EstateKeeper at once. PaissaDB only pushes an event when a count actually changes (and only after
    /// PaissaHouse's submission is processed), so without this a placard view often changed nothing. Nothing is sent
    /// anywhere: this changes only the local copy. Returns the updated plot, or null when the placard showed no count
    /// or the plot isn't in a loaded world.
    /// </summary>
    /// <remarks>
    /// A placard only shows "Current participants" while the plot is taking entries, so the plot is also marked as in
    /// the entry period. PaissaDB keeps a plot's last scanned phase until someone scans it again, so a plot that opened
    /// between lotteries can still say "unavailable" days into the next entry period; without this, its count was
    /// stored but never shown (Renomaly, 2026-12-19: Empyreum Ward 23 Plot 55). An entry phase left over from an earlier
    /// lottery is replaced the same way, so the plot reads as confirmed for this one.
    /// </remarks>
    /// <param name="entriesCloseAt">When the current entry period ends, by EstateKeeper's lottery schedule, if known.</param>
    public static LivePlot? ApplyPlacard(List<LiveWorld> worlds, string world, PlacardInfo placard, DateTimeOffset seenAt, DateTimeOffset? entriesCloseAt = null)
    {
        ArgumentNullException.ThrowIfNull(worlds);
        ArgumentNullException.ThrowIfNull(placard);
        if (placard.Participants is not { } count || string.IsNullOrEmpty(world)
            || worlds.FirstOrDefault(w => w.World.Equals(world, StringComparison.OrdinalIgnoreCase)) is not { } loaded
            || loaded.Plots.FirstOrDefault(p => p.IsAt(loaded.World, placard.District, placard.Ward, placard.Plot)) is not { IsLottery: true } plot)
        {
            return null;
        }

        // With this PC's clock behind PaissaDB's, a newer count would carry the older one's time and look like a conflict.
        if (plot.Entries is { } was && was != count && seenAt <= plot.LastUpdated)
        {
            seenAt = plot.LastUpdated.AddSeconds(1);
        }

        plot.Entries = count;
        if (plot.Phase != LottoPhase.Entry || plot.PhaseUntil is { } ended && ended <= seenAt)
        {
            plot.Phase = LottoPhase.Entry;
            plot.PhaseUntil = entriesCloseAt;
        }

        if (seenAt > plot.LastUpdated)
        {
            plot.LastUpdated = seenAt;
        }

        loaded.Revision++;
        return plot;
    }
}
