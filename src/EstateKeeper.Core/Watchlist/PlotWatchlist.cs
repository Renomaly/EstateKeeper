using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Watchlist;

/// <summary>The player's watched plots, backed by the saved list.</summary>
public sealed class PlotWatchlist
{
    private readonly List<WatchedPlot> plots;
    private readonly List<WatchedPlot> kept;

    /// <summary>Initializes a new instance of the <see cref="PlotWatchlist"/> class.</summary>
    /// <param name="plots">The watched plots.</param>
    /// <param name="kept">
    /// Notes, checklist marks, visits and photos of plots no longer watched, kept by address so they come back when the
    /// same plot is watched again (Renomaly, 2026-12-12).
    /// </param>
    public PlotWatchlist(List<WatchedPlot> plots, List<WatchedPlot>? kept = null)
    {
        this.plots = plots ?? throw new ArgumentNullException(nameof(plots));
        this.kept = kept ?? [];
    }

    /// <summary>Gets the kept notes of plots no longer watched.</summary>
    public IReadOnlyList<WatchedPlot> Kept => kept;

    /// <summary>Finds kept notes for an address that isn't watched, if any.</summary>
    public WatchedPlot? FindKept(string world, PlacardInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return kept.FirstOrDefault(p => p.IsAt(world, info.District, info.Ward, info.Plot));
    }

    /// <summary>Gets the watched plots, sorted by world, district, ward and plot.</summary>
    public IReadOnlyList<WatchedPlot> All => plots
        .OrderBy(p => p.World, StringComparer.OrdinalIgnoreCase)
        .ThenBy(p => p.District)
        .ThenBy(p => p.Ward)
        .ThenBy(p => p.Plot)
        .ToList();

    /// <summary>Finds the watched plot at a placard's address, if any.</summary>
    public WatchedPlot? Find(string world, PlacardInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return plots.FirstOrDefault(p => p.IsAt(world, info.District, info.Ward, info.Plot));
    }

    /// <summary>Gets a value indicating whether the placard's plot is watched.</summary>
    public bool Contains(string world, PlacardInfo info) => Find(world, info) is not null;

    /// <summary>
    /// Adds the placard's plot, or refreshes it if it is already watched. <paramref name="visited"/> is true when the
    /// player is standing at the placard in person.
    /// </summary>
    public WatchedPlot Add(string world, PlacardInfo info, DateTimeOffset now, bool visited = false)
    {
        var plot = Find(world, info);
        if (plot is null)
        {
            plot = new WatchedPlot
            {
                World = world,
                District = info.District,
                Ward = info.Ward,
                Plot = info.Plot,
                AddedAt = now,
            };
            Restore(plot);
            plots.Add(plot);
        }

        Refresh(plot, info, now);
        if (visited)
        {
            plot.VisitedAt = now;
        }

        return plot;
    }

    /// <summary>
    /// Updates a watched plot's price and buyer types when the player opens its placard in person, and records the visit.
    /// Returns whether it is watched.
    /// </summary>
    public bool Seen(string world, PlacardInfo info, DateTimeOffset now)
    {
        var plot = Find(world, info);
        if (plot is null)
        {
            return false;
        }

        Refresh(plot, info, now);
        plot.VisitedAt = now;
        return true;
    }

    /// <summary>
    /// Watches a plot by its address, for plots that aren't open right now. Its price and buyer types are unknown until
    /// it opens or its placard is seen.
    /// </summary>
    public WatchedPlot AddAddress(string world, ResidentialDistrict district, int ward, int plot, PlotSize size, DateTimeOffset now)
    {
        var existing = plots.FirstOrDefault(p => p.IsAt(world, district, ward, plot));
        if (existing is not null)
        {
            return existing;
        }

        var added = new WatchedPlot { World = world, District = district, Ward = ward, Plot = plot, Size = size, AddedAt = now };
        Restore(added);
        plots.Add(added);
        return added;
    }

    /// <summary>Stops watching a plot. Its note, checklist marks, visit and photos are kept for its address.</summary>
    public bool Remove(Guid id)
    {
        var plot = plots.FirstOrDefault(p => p.Id == id);
        if (plot is null)
        {
            return false;
        }

        plots.Remove(plot);
        if (plot.HasNotes)
        {
            kept.RemoveAll(k => k.IsAt(plot.World, plot.District, plot.Ward, plot.Plot));
            kept.Add(new WatchedPlot
            {
                World = plot.World,
                District = plot.District,
                Ward = plot.Ward,
                Plot = plot.Plot,
                Size = plot.Size,
                Note = plot.Note,
                VisitedAt = plot.VisitedAt,
                Yes = [.. plot.Yes],
                No = [.. plot.No],
                Photos = [.. plot.Photos],
            });
        }

        return true;
    }

    /// <summary>Forgets the kept notes and photos of a plot that isn't watched.</summary>
    public bool Forget(string world, ResidentialDistrict district, int ward, int plot) =>
        kept.RemoveAll(k => k.IsAt(world, district, ward, plot)) > 0;

    // Brings back what was kept for this address the last time it was watched.
    private void Restore(WatchedPlot plot)
    {
        var old = kept.FirstOrDefault(k => k.IsAt(plot.World, plot.District, plot.Ward, plot.Plot));
        if (old is null)
        {
            return;
        }

        plot.Note = old.Note;
        plot.VisitedAt = old.VisitedAt;
        plot.Yes = [.. old.Yes];
        plot.No = [.. old.No];
        plot.Photos = [.. old.Photos];
        kept.Remove(old);
    }

    private static void Refresh(WatchedPlot plot, PlacardInfo info, DateTimeOffset now)
    {
        plot.Size = info.Size;
        plot.LastPrice = info.Price;
        plot.AllowsFreeCompany = info.AllowsFreeCompany;
        plot.AllowsPersonal = info.AllowsPersonal;
        plot.LastSeenAt = now;
    }
}
