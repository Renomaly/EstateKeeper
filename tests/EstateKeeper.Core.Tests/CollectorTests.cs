using EstateKeeper.Core.Collector;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;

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

    [Theory]
    [InlineData("2026-12-11T15:10:00Z", "2026-12-11T16:00:00Z")]
    [InlineData("2026-12-11T15:59:30Z", "2026-12-12T15:29:30Z")]
    [InlineData("2026-12-11T16:20:00Z", "2026-12-12T15:50:00Z")]
    [InlineData("2026-12-11T03:00:00Z", "2026-12-11T16:00:00Z")]
    [InlineData("2026-12-11T14:58:00Z", "2026-12-11T16:00:00Z")]
    public void DailyReconnectNeverLetsTheCloseLandNearTheLotteryBoundary(string connected, string expected)
    {
        var at = DateTimeOffset.Parse(connected, System.Globalization.CultureInfo.InvariantCulture);
        var planned = ReconnectPolicy.PlannedReconnect(at);
        Assert.Equal(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), planned);
        Assert.True(planned - at < TimeSpan.FromHours(24));

        // PaissaDB would close at +24 h; we always leave first, and never between 14:00 and 15:15 UTC.
        Assert.False(planned.UtcDateTime.TimeOfDay > TimeSpan.FromHours(14) && planned.UtcDateTime.TimeOfDay < TimeSpan.FromHours(15.25));
        Assert.Equal(TimeSpan.FromSeconds(2), ReconnectPolicy.Delay(ConnectionEnd.Planned, 1, null, 0));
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

    [Fact]
    public void A_scan_time_out_of_range_counts_as_received_now()
    {
        var plot = Lottery();
        plot.LastUpdatedTime = 1e300;

        Assert.Equal(Received, CountRecord.From("plot_update", plot, "Adamantoise", Received)!.ScannedAt);
    }
}

public class CountBundleTests
{
    private static readonly LotteryClock Clock = new();

    // An entry period: cycles start every 9 days from 21 Aug 2026 14:59 UTC.
    private static readonly DateTimeOffset Opens = new(2026, 12, 7, 14, 59, 0, TimeSpan.Zero);

    private static CountRecord Count(double hoursIn, int entries, int phase = 1, string kind = "update", int plot = 31)
    {
        var at = Opens.AddHours(hoursIn);
        var cycle = Clock.CycleAt(at);
        var until = (phase == 1 ? cycle.ResultsStartAt : cycle.EndsAt).ToUnixTimeSeconds();
        return new CountRecord(at.AddMinutes(1), at, 73, "Adamantoise", 340, 7, plot, 2, 7, 47_500_000, kind == "sold" ? null : phase, kind == "sold" ? null : until, kind == "sold" ? null : entries, kind);
    }

    [Fact]
    public void CollectorFilesOfBothVersionsAreRead()
    {
        var oldFile = "received_at,scanned_at,world_id,world,district_id,ward,plot,size,purchase_system,price,lotto_phase,lotto_phase_until,lotto_entries\n"
            + "1797000060,1797000000,73,Adamantoise,340,7,31,2,7,47500000,1,1797100000,14\n";
        var newFile = CountRecord.Header + "\n" + "1797000060,1797000000,73,Adamantoise,340,7,31,2,7,47500000,,,,sold\nnot,a,line\n";

        var old = CountBundle.ReadCollectorCsv(new StringReader(oldFile)).Single();
        var sold = CountBundle.ReadCollectorCsv(new StringReader(newFile)).Single();

        Assert.Equal(("update", 14), (old.Event, old.Entries!.Value));
        Assert.Equal("sold", sold.Event);
        Assert.Null(sold.Entries);
    }

    [Fact]
    public void CountsAreCheckedThinnedAndRoundTrip()
    {
        var now = Opens.AddDays(6);
        CountRecord[] records =
        [
            Count(1, 2), Count(1.5, 3), // same 3-hour slice: only the later one is kept
            Count(30, 9),
            Count(31, 7), // lower than an earlier count: dropped
            Count(100, 20),
            Count(121, 24, phase: 2), Count(125, 24, phase: 2), // results: one final
            Count(122, 0, kind: "sold"),
            Count(30, 9, phase: 2), // wrong phase for the schedule: rejected like the plugin does
        ];

        var data = CountBundle.Build(records, Clock, now);

        Assert.Equal([3, 9, 20, 24], data.Observations.Select(o => o.Entries));
        Assert.Equal(8, data.Observations[0].Ward);
        Assert.Equal(32, data.Observations[0].Plot);
        var claim = Assert.Single(data.Claims);
        Assert.Equal(Opens, claim.CycleStart);

        using var stream = new MemoryStream();
        CountBundle.Write(stream, data);
        stream.Position = 0;
        var read = CountBundle.Read(stream);
        Assert.Equal(data.Observations.Select(o => (o.Key, o.ObservedAt, o.Entries, o.Phase)), read.Observations.Select(o => (o.Key, o.ObservedAt, o.Entries, o.Phase)));
        Assert.Equal(claim.ClaimedAt, Assert.Single(read.Claims).ClaimedAt);

        var final = Assert.Single(CountBundle.Finals(read));
        Assert.Equal(24, final.Entries);
        Assert.Equal(Opens, final.CycleStart);
    }

    [Fact]
    public void OldCountsAreLeftOutAndOwnCountsWin()
    {
        var data = CountBundle.Build([Count(1, 2), Count(30, 9)], Clock, Opens.AddDays(200));
        Assert.Empty(data.Observations);

        var shipped = CountBundle.Build([Count(1, 2), Count(30, 9)], Clock, Opens.AddDays(1)).Observations;
        var own = new List<LotteryObservation> { shipped[0] };
        CountBundle.AddTo(own, shipped, Opens.AddDays(2));
        Assert.Equal(2, own.Count);
    }

    [Fact]
    public void CurvesSplitTheCurrentLotteryFromEarlierOnes()
    {
        var earlier = Opens.AddDays(-9);
        var records = new[] { Count(1, 2), Count(30, 9) }
            .Concat(new[] { Count(-216 + 10, 5), Count(-216 + 100, 30), Count(-216 + 125, 31, phase: 2), Count(-216 + 130, 0, kind: "sold") })
            .ToList();
        var data = CountBundle.Build(records, Clock, Opens.AddDays(2));

        var (current, past) = PlotCurves.For("adamantoise", EstateKeeper.Core.Housing.ResidentialDistrict.LavenderBeds, 8, 32, [], data, Clock, Opens.AddDays(2));

        Assert.NotNull(current);
        Assert.Equal([2, 9], current.Points.Select(p => p.Entries));
        var last = Assert.Single(past);
        Assert.Equal(earlier, last.CycleStart);
        Assert.Equal(31, last.Final);
        Assert.Equal(TimeSpan.FromHours(130) + TimeSpan.FromMinutes(1), last.ClaimedAfter);
    }
}
