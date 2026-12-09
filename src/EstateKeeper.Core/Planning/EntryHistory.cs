using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Planning;

/// <summary>How many entries a lottery plot had at one moment of an entry period.</summary>
public sealed class EntrySnapshot
{
    /// <summary>Gets or sets the world.</summary>
    public string World { get; set; } = string.Empty;

    /// <summary>Gets or sets the district.</summary>
    public ResidentialDistrict District { get; set; }

    /// <summary>Gets or sets the ward, 1 to 30.</summary>
    public int Ward { get; set; }

    /// <summary>Gets or sets the plot, 1 to 60.</summary>
    public int Plot { get; set; }

    /// <summary>Gets or sets the start of the entry period it belongs to.</summary>
    public DateTimeOffset CycleStart { get; set; }

    /// <summary>Gets or sets when the count was seen.</summary>
    public DateTimeOffset At { get; set; }

    /// <summary>Gets or sets the entry count.</summary>
    public int Entries { get; set; }

    /// <summary>Gets or sets the plot's size, or null in snapshots logged before sizes were kept.</summary>
    public PlotSize? Size { get; set; }

    /// <summary>Gets or sets whether individuals may buy the plot, or null if not logged.</summary>
    public bool? Personal { get; set; }

    /// <summary>Gets or sets whether free companies may buy the plot, or null if not logged.</summary>
    public bool? FreeCompany { get; set; }

    /// <summary>Gets a value indicating whether this is the given plot.</summary>
    public bool IsAt(string world, ResidentialDistrict district, int ward, int plot) =>
        string.Equals(World, world, StringComparison.OrdinalIgnoreCase) && District == district && Ward == ward && Plot == plot;
}

/// <summary>
/// Keeps entry counts seen during entry periods, so projections can learn how much counts still grow
/// before entries close. Only counts EstateKeeper already fetched are kept; nothing extra is requested.
/// </summary>
public sealed class EntryHistory
{
    /// <summary>How long snapshots are kept.</summary>
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(120);

    /// <summary>A repeat of the same count is only stored again after this long.</summary>
    public static readonly TimeSpan RepeatAfter = TimeSpan.FromHours(6);

    private readonly List<EntrySnapshot> snapshots;

    public EntryHistory(List<EntrySnapshot> snapshots)
    {
        this.snapshots = snapshots ?? throw new ArgumentNullException(nameof(snapshots));
    }

    /// <summary>Gets every snapshot, oldest first.</summary>
    public IReadOnlyList<EntrySnapshot> All => snapshots;

    /// <summary>
    /// Stores the entry counts of lottery plots in their entry phase. Returns how many snapshots were added.
    /// Old snapshots are dropped as a side effect.
    /// </summary>
    public int Record(IEnumerable<LivePlot> plots, LotteryClock clock, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(plots);
        ArgumentNullException.ThrowIfNull(clock);
        var state = clock.StateAt(now);
        snapshots.RemoveAll(s => now - s.At > KeepFor);
        if (state.Phase != LotteryPhase.Entry)
        {
            return 0;
        }

        var added = 0;
        foreach (var plot in plots)
        {
            if (!plot.IsLottery || plot.Entries is not { } entries || plot.Phase is not (LottoPhase.Entry or LottoPhase.Unknown))
            {
                continue;
            }

            // Counts are only as fresh as PaissaDB's own last sighting of the plot.
            var at = plot.LastUpdated > state.Cycle.EntryStartsAt && plot.LastUpdated <= now ? plot.LastUpdated : now;
            var last = snapshots.LastOrDefault(s => s.CycleStart == state.Cycle.EntryStartsAt && s.IsAt(plot.World, plot.District, plot.Ward, plot.Plot));
            if (last is not null && (last.At >= at || (last.Entries == entries && at - last.At < RepeatAfter)))
            {
                continue;
            }

            snapshots.Add(new EntrySnapshot
            {
                World = plot.World,
                District = plot.District,
                Ward = plot.Ward,
                Plot = plot.Plot,
                CycleStart = state.Cycle.EntryStartsAt,
                At = at,
                Entries = entries,
                Size = plot.Size,
                Personal = plot.AllowsPersonal,
                FreeCompany = plot.AllowsFreeCompany,
            });
            added++;
        }

        return added;
    }
}
