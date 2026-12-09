using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Storage;
using Xunit;

namespace EstateKeeper.Core.Tests;

public sealed class MigrationTests : IDisposable
{
    private static readonly LotteryClock Clock = new();
    private static readonly LotteryCycle Cycle = Clock.CycleAt(LotteryClock.DefaultAnchor.AddDays(90));
    private readonly string directory = Path.Combine(Path.GetTempPath(), "ek-migrate-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static EntrySnapshot Snapshot(int plot, double day, int entries, DateTimeOffset? cycleStart = null) => new()
    {
        World = "Homeworld",
        District = ResidentialDistrict.Mist,
        Ward = 2,
        Plot = plot,
        CycleStart = cycleStart ?? Cycle.EntryStartsAt,
        At = Cycle.EntryStartsAt.AddDays(day),
        Entries = entries,
        Size = PlotSize.Small,
    };

    [Fact]
    public void Version1EntryCountsMoveIntoTheNewHistory()
    {
        var data = new EstateData
        {
            SchemaVersion = 1,
            LotteryHistory = null,
            EntryHistory =
            [
                Snapshot(1, 1, 3),
                Snapshot(1, 1, 3),                                       // duplicate
                Snapshot(2, 2, 6),
                Snapshot(3, 4.9, 0),                                     // a real zero is kept
                Snapshot(4, 6, 9),                                       // in the results period: not an entry count
                Snapshot(5, 1, 2, cycleStart: Cycle.EntryStartsAt.AddDays(-9)), // filed under the wrong period
            ],
        };

        var report = DataMigrations.Migrate(data, Clock);

        Assert.Equal(1, report.FromVersion);
        Assert.Equal(EstateData.CurrentSchemaVersion, report.ToVersion);
        Assert.Equal(3, report.ObservationsMigrated);
        Assert.Equal(3, report.ObservationsDropped);
        Assert.Null(data.EntryHistory);
        Assert.Equal(3, data.LotteryHistory!.Observations.Count);
        Assert.All(data.LotteryHistory.Observations, o =>
        {
            Assert.Equal(ObservationSource.Migrated, o.Source);
            Assert.Equal(ObservedPhase.Entry, o.Phase);
            Assert.Equal(ObservationFreshness.Unknown, o.Freshness);
        });

        // Migrated data never becomes a confirmed final count.
        var history = new LotteryHistory(data.LotteryHistory);
        history.RefreshOutcomes(Clock, Cycle.EndsAt);
        Assert.DoesNotContain(history.Data.Outcomes, o => o.Status == OutcomeStatus.Confirmed);
    }

    [Fact]
    public void MigratingTwiceChangesNothing()
    {
        var data = new EstateData { SchemaVersion = 1, EntryHistory = [Snapshot(1, 1, 3)] };
        DataMigrations.Migrate(data, Clock);
        var second = DataMigrations.Migrate(data, Clock);

        Assert.False(second.Changed);
        Assert.Single(data.LotteryHistory!.Observations);
    }

    [Fact]
    public void FilesFromANewerVersionAreLeftAlone()
    {
        var data = new EstateData { SchemaVersion = EstateData.CurrentSchemaVersion + 1 };
        var report = DataMigrations.Migrate(data, Clock);

        Assert.True(report.IsNewerThanSupported);
        Assert.Equal(EstateData.CurrentSchemaVersion + 1, data.SchemaVersion);
    }

    [Fact]
    public void AVersion1FileOnDiskMigratesAndKeepsABackup()
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "estate-data.json");
        var at = Cycle.EntryStartsAt.AddDays(1).ToString("O");
        File.WriteAllText(path, $$"""
            {
              "schemaVersion": 1,
              "characters": [],
              "entryHistory": [
                { "world": "Homeworld", "district": 0, "ward": 2, "plot": 7, "cycleStart": "{{Cycle.EntryStartsAt:O}}", "at": "{{at}}", "entries": 4 }
              ]
            }
            """);

        var store = new JsonFileStore<EstateData>(path);
        var data = store.Load().Value;
        var backup = store.Backup("v1");
        DataMigrations.Migrate(data, Clock);
        store.Save(data);

        Assert.True(File.Exists(backup));
        Assert.Contains("entryHistory", File.ReadAllText(backup!), StringComparison.Ordinal);
        var reloaded = store.Load().Value;
        Assert.Equal(EstateData.CurrentSchemaVersion, reloaded.SchemaVersion);
        Assert.Null(reloaded.EntryHistory);
        Assert.Equal(4, Assert.Single(reloaded.LotteryHistory!.Observations).Entries);
        Assert.DoesNotContain("entryHistory", File.ReadAllText(path), StringComparison.Ordinal);
    }
}
