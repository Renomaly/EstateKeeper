using EstateKeeper.Core.History;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Storage;

/// <summary>What <see cref="DataMigrations.Migrate"/> did.</summary>
/// <param name="FromVersion">The version the file had.</param>
/// <param name="ToVersion">The version it has now.</param>
/// <param name="ObservationsMigrated">Old entry-count records carried into the new history.</param>
/// <param name="ObservationsDropped">Old records that could not be placed in a lottery period and were dropped.</param>
/// <param name="IsNewerThanSupported">True when the file was written by a newer EstateKeeper; it is left as it is.</param>
public sealed record MigrationReport(int FromVersion, int ToVersion, int ObservationsMigrated, int ObservationsDropped, bool IsNewerThanSupported)
{
    /// <summary>Gets a value indicating whether anything changed.</summary>
    public bool Changed => FromVersion != ToVersion || ObservationsMigrated > 0 || ObservationsDropped > 0;
}

/// <summary>Brings older saved data up to the current schema without losing anything usable.</summary>
public static class DataMigrations
{
    /// <summary>Migrates <paramref name="data"/> in place.</summary>
    public static MigrationReport Migrate(EstateData data, LotteryClock clock)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(clock);
        var from = data.SchemaVersion;
        if (from > EstateData.CurrentSchemaVersion)
        {
            return new MigrationReport(from, from, 0, 0, true);
        }

        data.LotteryHistory ??= new LotteryHistoryData();
        var (migrated, dropped) = MoveEntryHistory(data, clock);
        data.SchemaVersion = EstateData.CurrentSchemaVersion;
        return new MigrationReport(from, data.SchemaVersion, migrated, dropped, false);
    }

    // Version 1 kept a flat list of entry-period counts. Each becomes an entry-phase observation marked as migrated:
    // its time may be a download time, so it is never treated as confirmed, and counts that don't fall inside their
    // own period's entry window are dropped rather than guessed at.
    private static (int Migrated, int Dropped) MoveEntryHistory(EstateData data, LotteryClock clock)
    {
        if (data.EntryHistory is not { Count: > 0 } old)
        {
            data.EntryHistory = null;
            return (0, 0);
        }

        var history = new LotteryHistory(data.LotteryHistory!);
        var migrated = 0;
        var dropped = 0;
        foreach (var snapshot in old)
        {
            var at = snapshot.At.ToUniversalTime();
            var cycle = clock.CycleAt(at);
            if (snapshot.Entries < 0
                || string.IsNullOrWhiteSpace(snapshot.World)
                || cycle.EntryStartsAt != snapshot.CycleStart.ToUniversalTime()
                || cycle.PhaseAt(at) != LotteryPhase.Entry)
            {
                dropped++;
                continue;
            }

            var observation = new LotteryObservation
            {
                World = snapshot.World.Trim(),
                District = snapshot.District,
                Ward = snapshot.Ward,
                Plot = snapshot.Plot,
                Size = snapshot.Size,
                Personal = snapshot.Personal,
                FreeCompany = snapshot.FreeCompany,
                CycleStart = cycle.EntryStartsAt,
                Phase = ObservedPhase.Entry,
                ObservedAt = at,
                Entries = snapshot.Entries,
                Source = ObservationSource.Migrated,
                Freshness = ObservationFreshness.Unknown,
            };
            data.LotteryHistory!.Observations.Add(observation);
            migrated++;
        }

        var cleaned = history.Sanitize();
        dropped += cleaned.InvalidRemoved;
        migrated -= cleaned.InvalidRemoved + cleaned.DuplicatesRemoved;
        dropped += cleaned.DuplicatesRemoved;
        data.EntryHistory = null;
        return (migrated, dropped);
    }
}
