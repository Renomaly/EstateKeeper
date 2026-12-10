using EstateKeeper.Core.Evaluation;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Core.Prediction;

/// <summary>How far a projection can be trusted.</summary>
public enum ConfidenceLevel
{
    /// <summary>No meaningful projection can be made.</summary>
    InsufficientData,

    /// <summary>A rough guess: the final count could easily land well outside the range.</summary>
    Low,

    /// <summary>A reasonable estimate with some real uncertainty.</summary>
    Moderate,

    /// <summary>Well supported: a tight range backed by measured results or a fresh count near the close.</summary>
    High,
}

/// <summary>Whether an entry count is recent enough to treat as current.</summary>
public enum CountFreshness
{
    /// <summary>No count this period.</summary>
    Unavailable,

    /// <summary>Recent enough to treat as current.</summary>
    Recent,

    /// <summary>Old enough that the real count is probably higher.</summary>
    Stale,
}

/// <summary>Everything confidence is judged from.</summary>
/// <param name="Projection">The projection, or null when none could be made.</param>
/// <param name="CountKnown">Whether this period's count is known.</param>
/// <param name="CountAgeHours">How old the count is.</param>
/// <param name="HoursLeft">Hours until entries close.</param>
/// <param name="ObservationsThisPeriod">Usable counts seen for this plot this period.</param>
/// <param name="FlaggedThisPeriod">Counts this period that were inconsistent (dropped, or conflicted).</param>
/// <param name="Measured">How projections at this stage did on finished lotteries, when measured.</param>
/// <param name="Now">Now.</param>
public sealed record ConfidenceFactors(
    ProjectedEntries? Projection,
    bool CountKnown,
    double CountAgeHours,
    double HoursLeft,
    int ObservationsThisPeriod,
    int FlaggedThisPeriod,
    PerformanceBucket? Measured,
    DateTimeOffset Now);

/// <summary>A confidence level and the plain-language reasons behind it (what held it back, or what supports it).</summary>
public sealed record PredictionConfidence(ConfidenceLevel Level, IReadOnlyList<string> Reasons)
{
    /// <summary>Relative range width (log of high/low) at or below which a range is tight.</summary>
    public const double TightWidth = 0.3;

    /// <summary>Relative range width above which a range is loose.</summary>
    public const double LooseWidth = 0.7;

    /// <summary>Gets how old a count can be, in hours, before it is stale: 6 hours early on, less near the close (a quarter of the time left, at least 1 hour).</summary>
    public static double StaleAfterHours(double hoursLeft) => Math.Min(6, Math.Max(1, 0.25 * Math.Max(0, hoursLeft)));

    /// <summary>Gets whether a count of a given age is recent or stale, with <paramref name="hoursLeft"/> until the close.</summary>
    public static CountFreshness FreshnessOf(double? ageHours, double hoursLeft) =>
        ageHours is not { } age ? CountFreshness.Unavailable : age > StaleAfterHours(hoursLeft) ? CountFreshness.Stale : CountFreshness.Recent;

    /// <summary>
    /// Judges confidence from several things together, never sample size alone: how much relevant history there is
    /// and how recent and consistent it is, how fresh the count is and how many counts were seen this period, the
    /// time left, how wide the range is, and how projections at this stage did on finished lotteries. High is only
    /// given with a tight range and either measured good results at this stage or a fresh count close to the close.
    /// </summary>
    public static PredictionConfidence Assess(ConfidenceFactors f)
    {
        ArgumentNullException.ThrowIfNull(f);
        var reasons = new List<string>();
        if (f.Projection is not { } p)
        {
            return new(ConfidenceLevel.InsufficientData, ["There are no past lotteries for plots like this yet, and it is too early to judge from the current count."]);
        }

        var history = p.History;
        var historyConfidence = history?.Confidence ?? 0;
        if (!f.CountKnown && historyConfidence < 0.3)
        {
            return new(ConfidenceLevel.InsufficientData, ["This period's entry count hasn't been seen, and there are too few past lotteries for plots like this to go on."]);
        }

        var width = Math.Log(p.High + 1.0) - Math.Log(p.Low + 1.0);
        var level = width <= TightWidth ? ConfidenceLevel.High : width <= LooseWidth ? ConfidenceLevel.Moderate : ConfidenceLevel.Low;
        if (level == ConfidenceLevel.Low)
        {
            reasons.Add("The likely range is wide.");
        }

        void Cap(ConfidenceLevel most, string reason)
        {
            if (level > most)
            {
                level = most;
            }

            reasons.Add(reason);
        }

        if (!f.CountKnown)
        {
            Cap(ConfidenceLevel.Low, "This period's entry count hasn't been seen, so this is from history alone.");
        }
        else if (FreshnessOf(f.CountAgeHours, f.HoursLeft) == CountFreshness.Stale)
        {
            Cap(f.CountAgeHours > 24 ? ConfidenceLevel.Low : ConfidenceLevel.Moderate, $"The latest count is {Hours(f.CountAgeHours)} old.");
        }

        if (historyConfidence < 0.3)
        {
            Cap(f.HoursLeft > 24 ? ConfidenceLevel.Low : ConfidenceLevel.Moderate, "Few past lotteries for plots like this, so it leans on the current count.");
        }
        else if (p.CurrentWeight < 0.5 && history is not null)
        {
            // History is doing most of the work, so its quality matters.
            if (history.Newest is { } newest && (f.Now - newest).TotalDays > 180)
            {
                Cap(ConfidenceLevel.Moderate, $"The most recent comparable lottery was {(int)((f.Now - newest).TotalDays / 30)} months ago.");
            }

            if (Math.Log(history.High + 1) - Math.Log(history.Low + 1) >= 1.0)
            {
                Cap(ConfidenceLevel.Moderate, "Past lotteries for plots like this ended very differently from each other.");
            }
        }

        if (f.CountKnown && f.ObservationsThisPeriod <= 1 && f.HoursLeft > 24)
        {
            Cap(ConfidenceLevel.Moderate, "Only one count has been seen this period.");
        }

        if (f.FlaggedThisPeriod > 0)
        {
            Cap(ConfidenceLevel.Moderate, "Some counts this period didn't add up (a count went down, or two disagreed).");
        }

        if (f.Measured is { Poor: true } && level > ConfidenceLevel.Low)
        {
            level--;
            reasons.Add("Projections at this stage of the lottery have often been well off in finished lotteries.");
        }

        if (level == ConfidenceLevel.High)
        {
            var pinned = f.CountKnown && f.HoursLeft <= 3 && f.CountAgeHours <= 0.5 && f.ObservationsThisPeriod >= 2 && p.CurrentWeight >= 0.8;
            if (f.Measured is { Good: true })
            {
                reasons.Add($"Projections at this stage were close in {f.Measured.Lotteries} finished lotteries.");
            }
            else if (pinned)
            {
                reasons.Add("Entries close soon and the count is fresh, so little can change.");
            }
            else
            {
                level = ConfidenceLevel.Moderate;
                reasons.Add("Not enough finished lotteries yet to confirm how close projections are at this stage.");
            }
        }

        if (reasons.Count == 0)
        {
            reasons.Add(level == ConfidenceLevel.Moderate
                ? "A reasonable estimate, but the final count could still land outside this range."
                : "A rough guess: the final count could easily land well outside this range.");
        }

        return new(level, reasons);
    }

    private static string Hours(double hours) => hours < 1 ? $"{Math.Max(1, (int)Math.Round(hours * 60))} minutes" : hours < 48 ? $"{(int)hours} hours" : $"{(int)(hours / 24)} days";
}
