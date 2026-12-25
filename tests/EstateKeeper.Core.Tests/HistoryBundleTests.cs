using System.IO.Compression;
using System.Text;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class HistoryBundleTests
{
    private static readonly LotteryClock Clock = new();
    private static readonly LotteryCycle Cycle = Clock.CycleAt(LotteryClock.DefaultAnchor.AddDays(90));

    private static DateTimeOffset Ago(int cycles) => Clock.CycleAt(Cycle.EntryStartsAt.AddDays(-9 * cycles)).EntryStartsAt;

    private static BundledLottery Row(int plot, int entries, int cyclesAgo = 1, string world = "Adamantoise") =>
        new(world, ResidentialDistrict.LavenderBeds, 9, plot, PlotSize.Large, true, true, 47_500_000, Ago(cyclesAgo), entries);

    [Fact]
    public void RoundTripsAndSkipsBadLines()
    {
        var rows = new[] { Row(33, 105), Row(33, 88, cyclesAgo: 2), Row(32, 0) with { Size = null, Personal = null, FreeCompany = null, Price = null }, Row(31, 7) with { SeenAt = Ago(1).AddDays(9) } };
        using var stream = new MemoryStream();
        HistoryBundle.Write(stream, rows);
        stream.Position = 0;
        var read = HistoryBundle.Read(stream);
        Assert.Equal(rows.OrderBy(r => r.Plot).ThenBy(r => r.CycleStart), read);

        // A file with nonsense in it keeps only the good lines.
        using var messy = new MemoryStream();
        using (var gz = new GZipStream(messy, CompressionMode.Compress, leaveOpen: true))
        {
            var text = "world,district,ward,plot,size,buyers,price,cycle_start,entries,seen_at\nAdamantoise,Mist,1,1,S,P,3000000,2026-11-27T14:59Z,4,\nAdamantoise,Nowhere,1,1,S,P,,2026-11-27T14:59Z,4,\nAdamantoise,Mist,99,1,S,P,,2026-11-27T14:59Z,4,\nAdamantoise,Mist,1,1,S,P,,yesterday,4,\n";
            gz.Write(Encoding.UTF8.GetBytes(text));
        }

        messy.Position = 0;
        Assert.Single(HistoryBundle.Read(messy));
    }

    [Fact]
    public void OnePeriodPerPlotAndTheMostRecentRecordWins()
    {
        CycleOutcome Own(int cyclesAgo, OutcomeStatus status, int entries, int seenDaysIn) => new()
        {
            World = "Adamantoise", District = ResidentialDistrict.LavenderBeds, Ward = 9, Plot = 33, CycleStart = Ago(cyclesAgo), Status = status,
            ConfirmedEntries = status == OutcomeStatus.Confirmed ? entries : null, AtLeast = entries, SeenAt = Ago(cyclesAgo).AddDays(seenDaysIn),
        };

        var own = new LotteryHistoryData
        {
            Outcomes =
            [
                Own(1, OutcomeStatus.Confirmed, 110, seenDaysIn: 7), // seen later than the shipped row: own wins
                Own(2, OutcomeStatus.Partial, 60, seenDaysIn: 3),    // shipped final count seen later: shipped wins
                Own(3, OutcomeStatus.Confirmed, 40, seenDaysIn: 6),  // shipped row has no time: a final count, tie goes to own
            ],
        };
        var shared = HistoryBundle.ToOutcomes(
        [
            Row(33, 105) with { SeenAt = Ago(1).AddDays(5) },
            Row(33, 88, cyclesAgo: 2) with { SeenAt = Ago(2).AddDays(6) },
            Row(33, 80, cyclesAgo: 2) with { SeenAt = Ago(2).AddDays(5) }, // older duplicate in the file
            Row(33, 41, cyclesAgo: 3),
            Row(33, 20, cyclesAgo: 4),
        ]);
        Assert.Equal(4, shared.Count);

        var periods = PlotHistory.For("adamantoise", ResidentialDistrict.LavenderBeds, 9, 33, own, shared, [], _ => false, Cycle.EndsAt).Here;
        Assert.Equal([(110, true), (88, true), (40, true), (20, true)], periods.Select(p => (p.Entries!.Value, p.Final)));
        Assert.Equal(periods.Count, periods.Select(p => p.CycleStart).Distinct().Count());
        Assert.Equal(4, HistoryBundle.Merge(own.Outcomes, shared).Count);
    }

    [Fact]
    public void NewInstallsLearnFromShippedHistory()
    {
        var shared = HistoryBundle.ToOutcomes(Enumerable.Range(1, 6).Select(c => Row(33, 100, cyclesAgo: c)));
        var plot = new PlotTraits("Adamantoise", ResidentialDistrict.LavenderBeds, 9, 33, PlotSize.Large, true, true, 47_500_000);

        var blank = new EntryProjection(new LotteryHistoryData(), Clock, Cycle.EndsAt);
        var trained = new EntryProjection(new LotteryHistoryData(), Clock, Cycle.EndsAt, shared: shared);

        Assert.Null(blank.HistoryOf(plot));
        Assert.InRange(trained.HistoryOf(plot)!.Typical, 90, 110);
        Assert.True(trained.Project(10, 0.1, plot)!.Likely > blank.Project(10, 0.1, plot)!.Likely * 2);
    }

    [Fact]
    public void KeepsOnlyTheLastThreeYears()
    {
        var now = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);
        var rows = new[]
        {
            new BundledLottery("Adamantoise", ResidentialDistrict.Mist, 1, 1, PlotSize.Small, true, false, 3_000_000, now.AddYears(-3).AddDays(1), 4),
            new BundledLottery("Adamantoise", ResidentialDistrict.Mist, 1, 1, PlotSize.Small, true, false, 3_000_000, now.AddYears(-3).AddDays(-1), 9),
        };
        var kept = HistoryBundle.Recent(rows, now).ToList();
        Assert.Single(kept);
        Assert.Equal(4, kept[0].Entries);
    }
}
