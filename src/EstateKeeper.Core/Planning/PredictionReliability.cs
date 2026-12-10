using System.Globalization;
using EstateKeeper.Core.Evaluation;
using EstateKeeper.Core.Prediction;

namespace EstateKeeper.Core.Planning;

/// <summary>How a reliability value should read: favourable, a reason for caution, or neutral.</summary>
public enum ReliabilityTone
{
    /// <summary>Neutral or not available.</summary>
    Neutral,

    /// <summary>Favourable.</summary>
    Good,

    /// <summary>Limited, wide, stale or low: treat the prediction with care.</summary>
    Caution,
}

/// <summary>One row of the prediction reliability section, such as "Historical data: Limited".</summary>
/// <param name="Label">The row's label.</param>
/// <param name="Value">The value.</param>
/// <param name="Tone">How it reads.</param>
/// <param name="Tip">What it means, for a tooltip.</param>
public sealed record ReliabilityRow(string Label, string Value, ReliabilityTone Tone, string Tip);

/// <summary>
/// The plain-language reliability of a plot's prediction: how fresh the count is, how much history backs it, how
/// wide the forecast range is and how accurate EstateKeeper has measured itself to be. Accuracy figures only appear
/// once enough finished lotteries have been checked; until then it says "Not yet measured" and never estimates them.
/// </summary>
public static class PredictionReliability
{
    /// <summary>History confidence below this reads as Limited.</summary>
    public const double LimitedHistory = 0.3;

    /// <summary>History confidence at or above this reads as Good.</summary>
    public const double GoodHistory = 0.6;

    /// <summary>A range no wider than this share of the likely count (plus one) reads as Narrow.</summary>
    public const double NarrowRange = 0.35;

    /// <summary>A range wider than this share of the likely count (plus one) reads as Wide.</summary>
    public const double WideRange = 0.8;

    /// <summary>The footnote shown under the rows.</summary>
    public const string Footnote = "EstateKeeper will evaluate its predictions as more lotteries finish. Forecast reliability may improve as additional data becomes available.";

    /// <summary>Gets the reliability rows for <paramref name="outlook"/>, using measured accuracy from <paramref name="performance"/> when it's reliable.</summary>
    public static IReadOnlyList<ReliabilityRow> For(PlotOutlook outlook, PredictionPerformance? performance)
    {
        ArgumentNullException.ThrowIfNull(outlook);
        var rows = new List<ReliabilityRow>
        {
            Freshness(outlook),
            History(outlook.OthersAtClose),
            Range(outlook.OthersAtClose),
        };

        var bucket = outlook.OthersAtClose is { } p ? performance?.For(p.HoursLeft) : performance?.Overall;
        if (bucket is { Reliable: true, Coverage: { } coverage, MeanLogError: { } error })
        {
            rows.Add(new("Model accuracy", Math.Round(coverage * 100).ToString(CultureInfo.InvariantCulture) + "% within range", coverage >= 0.35 ? ReliabilityTone.Good : ReliabilityTone.Caution,
                "Of finished lotteries checked at this stage of the lottery, how often the final count landed inside the predicted range. About half should."));
            rows.Add(new("Average prediction error", "about " + Math.Round((Math.Exp(error) - 1) * 100).ToString(CultureInfo.InvariantCulture) + "%", ReliabilityTone.Neutral,
                "How far the predicted final count typically was from the real one."));
            rows.Add(new("Lotteries evaluated", bucket.Lotteries.ToString(CultureInfo.InvariantCulture), ReliabilityTone.Neutral,
                "Finished lotteries EstateKeeper has checked its predictions against at this stage of the lottery."));
        }
        else
        {
            var checkedSoFar = performance?.Lotteries ?? 0;
            rows.Add(new("Model accuracy", "Not yet measured", ReliabilityTone.Neutral, checkedSoFar == 0
                ? "No finished lotteries to check against yet. EstateKeeper checks itself after each lottery."
                : string.Create(CultureInfo.InvariantCulture, $"{checkedSoFar} finished {(checkedSoFar == 1 ? "lottery" : "lotteries")} checked so far: not enough to say yet.")));
        }

        return rows;
    }

    private static ReliabilityRow Freshness(PlotOutlook o)
    {
        const string tip = "How long ago this plot's entry count was last reported. Counts only change when someone using PaissaHouse looks at the placard.";
        if (o.CountAge is not { } age || o.Freshness == CountFreshness.Unavailable)
        {
            return new("Data freshness", "No count yet", ReliabilityTone.Caution, tip);
        }

        var text = age < TimeSpan.FromMinutes(1) ? "Just updated" : OddsFormat.Ago(age).Replace(" ago", " old", StringComparison.Ordinal);
        return new("Data freshness", text, o.Freshness == CountFreshness.Stale ? ReliabilityTone.Caution : ReliabilityTone.Good, tip);
    }

    private static ReliabilityRow History(ProjectedEntries? p)
    {
        const string tip = "How much past lottery history there is for plots like this. More history means a better-grounded forecast.";
        var confidence = p?.History?.Confidence ?? 0;
        return confidence >= GoodHistory ? new("Historical data", "Good", ReliabilityTone.Good, tip)
            : confidence >= LimitedHistory ? new("Historical data", "Moderate", ReliabilityTone.Neutral, tip)
            : new("Historical data", "Limited", ReliabilityTone.Caution, tip);
    }

    private static ReliabilityRow Range(ProjectedEntries? p)
    {
        const string tip = "How wide the expected range of final entries is. A wide range means the final count is less certain.";
        if (p is null)
        {
            return new("Forecast range", "Not available", ReliabilityTone.Neutral, tip);
        }

        var width = (p.High - p.Low) / (p.Likely + 1.0);
        return width <= NarrowRange ? new("Forecast range", "Narrow", ReliabilityTone.Good, tip)
            : width <= WideRange ? new("Forecast range", "Moderate", ReliabilityTone.Neutral, tip)
            : new("Forecast range", "Wide", ReliabilityTone.Caution, tip);
    }
}
