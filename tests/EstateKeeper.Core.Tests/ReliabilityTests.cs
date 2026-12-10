using EstateKeeper.Core.Evaluation;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class ReliabilityTests
{
    private static PlotOutlook Outlook(TimeSpan age, CountFreshness freshness, int low, int likely, int high, double? history) => new()
    {
        Count = new CountReport(3, DateTimeOffset.UnixEpoch, true),
        Freshness = freshness,
        CountAge = age,
        Yours = YourEntries.None,
        OthersNow = 3,
        OthersAtClose = new ProjectedEntries(low, likely, high, true)
        {
            History = history is { } c ? new DemandEstimate(likely, low, high, c, [], "history", null) : null,
            HoursLeft = 30,
        },
        Confidence = new PredictionConfidence(ConfidenceLevel.Low, []),
        Basis = "test",
    };

    [Fact]
    public void ThinStaleDataReadsAsCaution()
    {
        var rows = PredictionReliability.For(Outlook(TimeSpan.FromHours(23.5), CountFreshness.Stale, 1, 2, 4, null), null);
        Assert.Equal(("Data freshness", "Scanned 23 hours ago", ReliabilityTone.Caution), (rows[0].Label, rows[0].Value, rows[0].Tone));
        Assert.Equal(("Historical data", "Limited"), (rows[1].Label, rows[1].Value));
        Assert.Equal(("Forecast range", "Wide"), (rows[2].Label, rows[2].Value));
        Assert.Equal(("Model accuracy", "Not yet measured", ReliabilityTone.Neutral), (rows[3].Label, rows[3].Value, rows[3].Tone));
        Assert.Equal(4, rows.Count);
    }

    [Fact]
    public void GoodDataReadsAsGood()
    {
        var rows = PredictionReliability.For(Outlook(TimeSpan.FromMinutes(20), CountFreshness.Recent, 38, 40, 46, 0.8), null);
        Assert.Equal(ReliabilityTone.Good, rows[0].Tone);
        Assert.Equal("Good", rows[1].Value);
        Assert.Equal("Narrow", rows[2].Value);
    }

    [Fact]
    public void AccuracyIsOnlyShownWhenMeasured()
    {
        var thin = new PredictionPerformance("x", DateTimeOffset.UnixEpoch, 2, 10, [new PerformanceBucket("24-48h", 10, 2, 0.5, 0.2, 1, false)]);
        var outlook = Outlook(TimeSpan.FromHours(1), CountFreshness.Recent, 10, 12, 16, 0.5);
        Assert.Equal("Not yet measured", PredictionReliability.For(outlook, thin)[3].Value);

        var stage = PredictionPerformance.Stages[PredictionPerformance.StageOf(30)];
        var measured = new PredictionPerformance("x", DateTimeOffset.UnixEpoch, 12, 300, [new PerformanceBucket(stage, 300, 12, 0.52, Math.Log(1.18), 1, true)]);
        var rows = PredictionReliability.For(outlook, measured);
        Assert.Equal("52% within range", rows[3].Value);
        Assert.Equal("about 18%", rows[4].Value);
        Assert.Equal("12", rows[5].Value);
    }
}
