using EstateKeeper.Core.Collector;
using EstateKeeper.Core.Live;

namespace EstateKeeper.Core.Tests;

public class CollectorTests
{
    private static readonly DateTimeOffset Received = new(2026, 12, 11, 3, 4, 5, TimeSpan.Zero);

    private static PaissaPlot Lottery(int? entries = 14, int? phase = 1, int system = 7) => new()
    {
        WorldId = 73,
        DistrictId = 340,
        WardNumber = 8,
        PlotNumber = 32,
        Size = 2,
        Price = 47_500_000,
        LastUpdatedTime = 1_797_000_000.25,
        PurchaseSystem = system,
        LottoEntries = entries,
        LottoPhase = phase,
        LottoPhaseUntil = 1_797_100_000,
    };

    [Fact]
    public void LotteryCountsBecomeOneCsvLineWithRawPaissaValues()
    {
        var record = CountRecord.From("plot_update", Lottery(), "Adamantoise", Received);

        Assert.NotNull(record);
        Assert.Equal("counts-2026-12-11.csv", record.FileName);
        Assert.Equal(
            $"{Received.ToUnixTimeSeconds()},1797000000,73,Adamantoise,340,8,32,2,7,47500000,1,1797100000,14,update",
            record.ToCsv());
        Assert.Equal(CountRecord.Header.Split(',').Length, record.ToCsv().Split(',').Length);
    }

    [Fact]
    public void FirstComeFirstServedAndCountlessEventsAreSkipped()
    {
        Assert.Null(CountRecord.From("plot_update", Lottery(system: 6), "Adamantoise", Received));
        Assert.Null(CountRecord.From("plot_update", Lottery(entries: null), "Adamantoise", Received));
        Assert.Null(CountRecord.From("plot_update", Lottery(phase: null), "Adamantoise", Received));
    }

    [Fact]
    public void ClaimsAreRecordedEvenWithoutACount()
    {
        var sold = CountRecord.From("plot_sold", Lottery(entries: null, phase: null), "Adamantoise", Received);

        Assert.NotNull(sold);
        Assert.Equal("sold", sold.Event);
        Assert.EndsWith(",47500000,,1797100000,,sold", sold.ToCsv(), StringComparison.Ordinal);
        Assert.Null(CountRecord.From("plot_sold", Lottery(system: 6), "Adamantoise", Received));
        Assert.Null(CountRecord.From("ping", Lottery(), "Adamantoise", Received));
    }

    [Fact]
    public void MissingScanTimeFallsBackToWhenItWasReceived()
    {
        var plot = Lottery();
        plot.LastUpdatedTime = 0;
        Assert.Equal(Received, CountRecord.From("plot_update", plot, "#73", Received)!.ScannedAt);
    }

    [Fact]
    public void RateLimitsWaitForRetryAfterOrFiveMinutes()
    {
        Assert.Equal(TimeSpan.FromMinutes(10), ReconnectPolicy.Delay(ConnectionEnd.RateLimited, 1, TimeSpan.FromMinutes(10), 0));
        Assert.Equal(TimeSpan.FromMinutes(5), ReconnectPolicy.Delay(ConnectionEnd.RateLimited, 1, null, 0));
        Assert.Equal(TimeSpan.FromMinutes(1), ReconnectPolicy.Delay(ConnectionEnd.RateLimited, 1, TimeSpan.FromSeconds(3), 0));
    }

    [Fact]
    public void DailyCloseReconnectsSoonButRepeatedFailuresBackOff()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), ReconnectPolicy.Delay(ConnectionEnd.Closed, 1, null, 0));
        Assert.Equal(TimeSpan.FromSeconds(4), ReconnectPolicy.Delay(ConnectionEnd.Failed, 2, null, 0));
        Assert.Equal(TimeSpan.FromSeconds(16), ReconnectPolicy.Delay(ConnectionEnd.Closed, 4, null, 0));
        Assert.Equal(ReconnectPolicy.MaxBackOff, ReconnectPolicy.Delay(ConnectionEnd.Silent, 12, null, 0));
        Assert.True(ReconnectPolicy.Delay(ConnectionEnd.Failed, 3, null, 1) > ReconnectPolicy.Delay(ConnectionEnd.Failed, 3, null, 0));
    }
}
