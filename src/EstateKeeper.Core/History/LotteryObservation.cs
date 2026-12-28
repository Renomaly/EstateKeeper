using System.Text.Json.Serialization;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.History;

/// <summary>Where an observation came from.</summary>
public enum ObservationSource
{
    /// <summary>Downloaded from PaissaDB.</summary>
    PaissaDB,

    /// <summary>Read from a placard in game.</summary>
    Placard,

    /// <summary>Carried over from the older entry-count log; its timestamp may be a download time.</summary>
    Migrated,
}

/// <summary>Which lottery phase the count was taken in.</summary>
public enum ObservedPhase
{
    /// <summary>Entries were open: the count could still grow.</summary>
    Entry,

    /// <summary>Results period: entries were closed, so the count is final.</summary>
    Results,
}

/// <summary>How old the count already was when EstateKeeper downloaded it.</summary>
public enum ObservationFreshness
{
    /// <summary>Seen in game less than an hour before download.</summary>
    Fresh,

    /// <summary>Seen in game less than a day before download.</summary>
    Recent,

    /// <summary>Seen in game more than a day before download.</summary>
    Stale,

    /// <summary>Unknown: carried over from the older log.</summary>
    Unknown,
}

/// <summary>A problem found with an otherwise readable observation. Flagged observations are kept but never learned from.</summary>
public enum ObservationIssue
{
    /// <summary>No problem.</summary>
    None,

    /// <summary>Lower than an earlier count in the same period, which can't happen; entries can't be withdrawn.</summary>
    Decrease,

    /// <summary>Same plot, period and time as another observation, but a different count.</summary>
    Conflict,
}

/// <summary>A plot in one lottery period: the unit every observation and outcome belongs to.</summary>
/// <param name="World">The world name.</param>
/// <param name="District">The district.</param>
/// <param name="Ward">The ward, 1-based.</param>
/// <param name="Plot">The plot, 1-based.</param>
/// <param name="CycleStart">When that period's entries opened, in UTC: the lottery cycle's identifier.</param>
public readonly record struct PlotCycleKey(string World, ResidentialDistrict District, int Ward, int Plot, DateTimeOffset CycleStart)
{
    /// <summary>Gets the key with the world name normalised for comparison.</summary>
    [JsonIgnore]
    public PlotCycleKey Normalised => this with { World = World.Trim().ToUpperInvariant(), CycleStart = CycleStart.ToUniversalTime() };

    /// <summary>
    /// Asks whether this normalised key is that of a plot and period. Making a key makes a new world name, so among thousands
    /// of records that's only done for the few with the same numbers.
    /// </summary>
    internal bool Matches(string world, ResidentialDistrict district, int ward, int plot, DateTimeOffset cycleStart) =>
        Plot == plot && Ward == ward && District == district && CycleStart == cycleStart
        && this == new PlotCycleKey(world, district, ward, plot, cycleStart).Normalised;

    /// <summary>Gets the key as text. The text a record writes by itself would include <see cref="Normalised"/>, a key again, without end.</summary>
    /// <returns>The plot and period.</returns>
    public override string ToString() => $"{World} {District} W{Ward} P{Plot} {CycleStart.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)}";
}

/// <summary>One entry count for one plot, as seen at one moment.</summary>
public sealed class LotteryObservation
{
    /// <summary>Gets or sets the world name.</summary>
    public string World { get; set; } = string.Empty;

    /// <summary>Gets or sets the data centre, when known.</summary>
    public string? DataCenter { get; set; }

    /// <summary>Gets or sets the district.</summary>
    public ResidentialDistrict District { get; set; }

    /// <summary>Gets or sets the ward, 1-based.</summary>
    public int Ward { get; set; }

    /// <summary>Gets or sets the plot, 1-based.</summary>
    public int Plot { get; set; }

    /// <summary>Gets or sets the plot size, when known.</summary>
    public PlotSize? Size { get; set; }

    /// <summary>Gets or sets whether individuals may buy it, when known.</summary>
    public bool? Personal { get; set; }

    /// <summary>Gets or sets whether free companies may buy it, when known.</summary>
    public bool? FreeCompany { get; set; }

    /// <summary>Gets or sets the price, when known.</summary>
    public long? Price { get; set; }

    /// <summary>Gets or sets when the period's entries opened (UTC): the lottery cycle identifier.</summary>
    public DateTimeOffset CycleStart { get; set; }

    /// <summary>Gets or sets the phase the count was taken in.</summary>
    public ObservedPhase Phase { get; set; }

    /// <summary>Gets or sets when the count was actually seen in game (PaissaDB's last update time, not the download time).</summary>
    public DateTimeOffset ObservedAt { get; set; }

    /// <summary>Gets or sets when EstateKeeper downloaded it, or null for migrated data.</summary>
    public DateTimeOffset? RecordedAt { get; set; }

    /// <summary>Gets or sets the entry count. Unknown counts are never stored.</summary>
    public int Entries { get; set; }

    /// <summary>Gets or sets the source.</summary>
    public ObservationSource Source { get; set; }

    /// <summary>Gets or sets how old the count was at download.</summary>
    public ObservationFreshness Freshness { get; set; }

    /// <summary>Gets or sets a problem found with it.</summary>
    public ObservationIssue Issue { get; set; }

    /// <summary>Gets a value indicating whether it may be learned from.</summary>
    [JsonIgnore]
    public bool IsUsable => Issue == ObservationIssue.None;

    /// <summary>Gets a copy filed under another period start (see <see cref="LotteryHistory.MovePeriod"/>).</summary>
    internal LotteryObservation InPeriod(DateTimeOffset cycleStart)
    {
        var copy = (LotteryObservation)MemberwiseClone();
        copy.CycleStart = cycleStart;
        return copy;
    }

    /// <summary>Gets the plot and period it belongs to.</summary>
    [JsonIgnore]
    public PlotCycleKey Key => new PlotCycleKey(World, District, Ward, Plot, CycleStart).Normalised;

    /// <summary>Asks whether <see cref="Key"/> is this one, without making a key for each record.</summary>
    internal bool IsFor(PlotCycleKey key) => key.Matches(World, District, Ward, Plot, CycleStart);
}
