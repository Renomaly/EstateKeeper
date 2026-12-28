using System.Text.Json.Serialization;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.History;

/// <summary>What is known about how many entries a plot ended a period with.</summary>
public enum OutcomeStatus
{
    /// <summary>Nothing usable was seen.</summary>
    Unknown,

    /// <summary>Entries are still open.</summary>
    InProgress,

    /// <summary>Seen during entries, but not near the close: the final count is at least the last one seen.</summary>
    Partial,

    /// <summary>Seen in the last 12 hours before entries closed: close to, but not proof of, the final count.</summary>
    LastSeenBeforeClose,

    /// <summary>Seen during the results period, when the count can no longer change.</summary>
    Confirmed,
}

/// <summary>How a plot's lottery period ended, as far as EstateKeeper knows.</summary>
public sealed class CycleOutcome
{
    /// <summary>Gets a copy (every field is a value, so a shallow copy is a full one).</summary>
    public CycleOutcome Copy() => (CycleOutcome)MemberwiseClone();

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

    /// <summary>Gets or sets the size, when known.</summary>
    public PlotSize? Size { get; set; }

    /// <summary>Gets or sets whether individuals may buy it, when known.</summary>
    public bool? Personal { get; set; }

    /// <summary>Gets or sets whether free companies may buy it, when known.</summary>
    public bool? FreeCompany { get; set; }

    /// <summary>Gets or sets the price, when known.</summary>
    public long? Price { get; set; }

    /// <summary>Gets or sets when the period's entries opened (UTC).</summary>
    public DateTimeOffset CycleStart { get; set; }

    /// <summary>Gets or sets what is known.</summary>
    public OutcomeStatus Status { get; set; }

    /// <summary>Gets or sets the confirmed final count; only set when <see cref="Status"/> is Confirmed.</summary>
    public int? ConfirmedEntries { get; set; }

    /// <summary>Gets or sets the highest count seen during entries: the final count is at least this.</summary>
    public int? AtLeast { get; set; }

    /// <summary>Gets or sets when this record's count was last seen. When two records cover the same period, the more recent one is kept.</summary>
    public DateTimeOffset? SeenAt { get; set; }

    /// <summary>Gets or sets when the last entry-period count was seen.</summary>
    public DateTimeOffset? LastEntrySeenAt { get; set; }

    /// <summary>Gets or sets the model's last estimate of the final count, for comparing against the outcome. Never training data.</summary>
    public int? EstimatedEntries { get; set; }

    /// <summary>Gets the plot and period it belongs to.</summary>
    [JsonIgnore]
    public PlotCycleKey Key => new PlotCycleKey(World, District, Ward, Plot, CycleStart).Normalised;

    /// <summary>Asks whether <see cref="Key"/> is this one, without making a key for each record.</summary>
    internal bool IsFor(PlotCycleKey key) => key.Matches(World, District, Ward, Plot, CycleStart);
}

/// <summary>A projection EstateKeeper made, kept so it can be checked against the outcome later.</summary>
public sealed class PredictionRecord
{
    /// <summary>Gets or sets the world name.</summary>
    public string World { get; set; } = string.Empty;

    /// <summary>Gets or sets the district.</summary>
    public ResidentialDistrict District { get; set; }

    /// <summary>Gets or sets the ward, 1-based.</summary>
    public int Ward { get; set; }

    /// <summary>Gets or sets the plot, 1-based.</summary>
    public int Plot { get; set; }

    /// <summary>Gets or sets when the period's entries opened (UTC).</summary>
    public DateTimeOffset CycleStart { get; set; }

    /// <summary>Gets or sets when the projection was made.</summary>
    public DateTimeOffset MadeAt { get; set; }

    /// <summary>Gets or sets the model version that made it.</summary>
    public string ModelVersion { get; set; } = string.Empty;

    /// <summary>Gets or sets the stage of the entry period (0 to 4).</summary>
    public int Stage { get; set; }

    /// <summary>Gets or sets the count it started from.</summary>
    public int Entries { get; set; }

    /// <summary>Gets or sets when that count was seen.</summary>
    public DateTimeOffset ObservedAt { get; set; }

    /// <summary>Gets or sets the low end of the range.</summary>
    public int Low { get; set; }

    /// <summary>Gets or sets the likely final count.</summary>
    public int Likely { get; set; }

    /// <summary>Gets or sets the high end of the range.</summary>
    public int High { get; set; }

    /// <summary>Gets or sets what it was based on.</summary>
    public string Basis { get; set; } = string.Empty;

    /// <summary>Gets or sets the hours left before entries closed when the projection was made.</summary>
    public double? HoursLeft { get; set; }

    /// <summary>Gets or sets the evaluation checkpoint (hours before the close) the projection belongs to; one is kept per checkpoint.</summary>
    public int? Checkpoint { get; set; }

    /// <summary>Gets or sets how old the count was when the projection was made, in hours.</summary>
    public double? CountAgeHours { get; set; }

    /// <summary>Gets or sets the plot size.</summary>
    public PlotSize? Size { get; set; }

    /// <summary>Gets or sets whether private buyers could enter.</summary>
    public bool? Personal { get; set; }

    /// <summary>Gets or sets whether free companies could enter.</summary>
    public bool? FreeCompany { get; set; }

    /// <summary>Gets or sets the plot's historical popularity band at the time.</summary>
    public string? Popularity { get; set; }

    /// <summary>Gets or sets how many confirmed past lotteries the plot itself had.</summary>
    public int? PlotLotteries { get; set; }

    /// <summary>Gets or sets the demand model's confidence (0 to 1), or null when there was no history.</summary>
    public double? HistoryConfidence { get; set; }

    /// <summary>Gets or sets how many past periods' worth of growth evidence was behind the projection.</summary>
    public double? GrowthEvidence { get; set; }

    /// <summary>Gets a copy filed under another period start (see <see cref="LotteryHistory.MovePeriod"/>).</summary>
    internal PredictionRecord InPeriod(DateTimeOffset cycleStart)
    {
        var copy = (PredictionRecord)MemberwiseClone();
        copy.CycleStart = cycleStart;
        return copy;
    }

    /// <summary>Gets the plot and period it belongs to.</summary>
    [JsonIgnore]
    public PlotCycleKey Key => new PlotCycleKey(World, District, Ward, Plot, CycleStart).Normalised;

    /// <summary>Asks whether <see cref="Key"/> is this one, without making a key for each record.</summary>
    internal bool IsFor(PlotCycleKey key) => key.Matches(World, District, Ward, Plot, CycleStart);
}

/// <summary>
/// Everything EstateKeeper keeps for learning about lotteries. Since storage schema 3 it is saved in its own file,
/// lottery-history.json, so the player's main data file stays small and quick to save.
/// </summary>
public sealed class LotteryHistoryData
{
    /// <summary>The history file format this build writes. Separate from the storage schema and the model version.</summary>
    public const int CurrentFormat = 1;

    /// <summary>Gets or sets the history file format.</summary>
    public int Format { get; set; } = CurrentFormat;

    /// <summary>
    /// Gets a copy that is safe to read on another thread while this one keeps changing: new lists, and copies of the
    /// outcomes (which are updated in place). Observations, predictions and censuses are never changed once added.
    /// </summary>
    public LotteryHistoryData Snapshot() => new()
    {
        Format = Format,
        Observations = [.. Observations ?? []],
        Outcomes = (Outcomes ?? []).Select(o => o.Copy()).ToList(),
        Predictions = [.. Predictions ?? []],
        Supply = [.. Supply ?? []],
    };

    /// <summary>Gets or sets every kept observation.</summary>
    public List<LotteryObservation> Observations { get; set; } = [];

    /// <summary>Gets or sets per-plot, per-period outcomes. Kept longer than observations because they are small.</summary>
    public List<CycleOutcome> Outcomes { get; set; } = [];

    /// <summary>Gets or sets projections made, for backtesting.</summary>
    public List<PredictionRecord> Predictions { get; set; } = [];

    /// <summary>Gets or sets which lottery plots were open on each fully downloaded world, per period (housing supply).</summary>
    public List<SupplyCensus> Supply { get; set; } = [];
}
