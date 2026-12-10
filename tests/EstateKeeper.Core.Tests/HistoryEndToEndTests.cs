using EstateKeeper.Core.History;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Storage;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>From a raw PaissaDB response, through saving and a restart, to the same response downloaded again.</summary>
public sealed class HistoryEndToEndTests : IDisposable
{
    private static readonly LotteryClock Clock = new();
    private static readonly LotteryCycle Cycle = Clock.CycleAt(LotteryClock.DefaultAnchor.AddDays(90));
    private readonly string directory = Path.Combine(Path.GetTempPath(), "ek-e2e-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // Plot 1: 4 entries. Plot 2: a real zero. Plot 3: lotto_entries null. Plot 4: lotto_entries missing entirely.
    private static string Response(DateTimeOffset seen)
    {
        var t = seen.ToUnixTimeSeconds();
        var until = Cycle.ResultsStartAt.ToUnixTimeSeconds();
        string Plot(int number, string entries) =>
            $$"""{ "ward_number": 2, "plot_number": {{number}}, "size": 0, "price": 3750000, "last_updated_time": {{t}}, "first_seen_time": {{t - 3600}}, "purchase_system": 5, "lotto_phase": 1, "lotto_phase_until": {{until}}{{entries}} }""";
        return $$"""
            { "id": 73, "name": "Adamantoise", "districts": [ { "id": 339, "name": "Mist", "open_plots": [
              {{Plot(0, ", \"lotto_entries\": 4")}},
              {{Plot(1, ", \"lotto_entries\": 0")}},
              {{Plot(2, ", \"lotto_entries\": null")}},
              {{Plot(3, "")}}
            ] } ] }
            """;
    }

    private static RecordReport Download(LotteryHistoryData data, DateTimeOffset seen, DateTimeOffset at)
    {
        var live = PaissaMapping.ToLive(PaissaJson.ParseWorld(Response(seen)), at);
        return new LotteryHistory(data).Record(live.Plots, Clock, at, _ => "Aether");
    }

    [Fact]
    public void SurvivesRestartsWithoutDuplicatesOrFakeZeros()
    {
        var seen = Cycle.EntryStartsAt.AddDays(1);

        // First session: one download, saved to the history file.
        var store = HistoryStorage.StoreIn(directory);
        var data = store.Load().Value;
        var first = Download(data, seen, seen.AddMinutes(20));
        Assert.Equal(2, first.Added);
        Assert.Equal(2, first.Rejected[RejectReason.UnknownCount]);
        store.Save(data);

        // Restart: load from disk and download the same response twice more.
        for (var restart = 0; restart < 3; restart++)
        {
            data = HistoryStorage.StoreIn(directory).Load().Value;
            Assert.Equal(LotteryHistoryData.CurrentFormat, data.Format);
            Assert.Equal(2, data.Observations.Count);

            var again = Download(data, seen, seen.AddMinutes(30 + restart));
            Assert.Equal(0, again.Added);
            Assert.Equal(2, again.Duplicates);
            HistoryStorage.StoreIn(directory).Save(data);
        }

        var final = HistoryStorage.StoreIn(directory).Load().Value;
        Assert.Equal(2, final.Observations.Count);
        Assert.Equal(2, final.Outcomes.Count);

        // The real zero is kept as zero; the unknown counts are not stored at all.
        Assert.Equal([1, 2], final.Observations.Select(o => o.Plot).Order());
        Assert.Equal(0, final.Observations.Single(o => o.Plot == 2).Entries);
        Assert.DoesNotContain(final.Observations, o => o.Plot is 3 or 4);
        Assert.All(final.Observations, o =>
        {
            Assert.Equal(seen, o.ObservedAt);
            Assert.Equal("Aether", o.DataCenter);
            Assert.Equal(Cycle.EntryStartsAt, o.CycleStart);
        });

        // A new sighting later is still recorded after all those restarts.
        data = HistoryStorage.StoreIn(directory).Load().Value;
        Assert.Equal(2, Download(data, seen.AddHours(8), seen.AddHours(8.1)).Added);
        Assert.Equal(4, data.Observations.Count);
    }

    [Fact]
    public void TheSavedFileNeverHoldsUnknownCounts()
    {
        var seen = Cycle.EntryStartsAt.AddDays(1);
        var data = new LotteryHistoryData();
        Download(data, seen, seen.AddMinutes(5));
        var store = HistoryStorage.StoreIn(directory);
        store.Save(data);

        // The history file is compact (no indentation): it can hold hundreds of thousands of counts.
        var json = File.ReadAllText(store.Path);
        Assert.DoesNotContain("\"entries\":null", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", json, StringComparison.Ordinal);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(json, "\"entries\":\\d").Count);
    }
}
