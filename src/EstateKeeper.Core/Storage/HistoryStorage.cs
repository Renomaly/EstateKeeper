using EstateKeeper.Core.History;

namespace EstateKeeper.Core.Storage;

/// <summary>What <see cref="HistoryStorage.Open"/> found.</summary>
/// <param name="History">The history to use.</param>
/// <param name="MovedFromMain">True when it was moved out of the main data file (schema 2 and earlier), which must now be saved.</param>
/// <param name="RecoveredFrom">The backup name when the history file couldn't be read and was set aside.</param>
public sealed record HistoryOpenResult(LotteryHistoryData History, bool MovedFromMain, string? RecoveredFrom);

/// <summary>
/// Storage schema 3 keeps the lottery history in its own compact file, separate from the player's main data file.
/// The history can hold hundreds of thousands of counts; keeping it apart means everyday saves (a checkbox, an entry)
/// stay instant, and the history itself is written in the background.
/// </summary>
public static class HistoryStorage
{
    /// <summary>The history file's name in the plugin's config folder.</summary>
    public const string FileName = "lottery-history.json";

    /// <summary>Creates the store for the history file.</summary>
    public static JsonFileStore<LotteryHistoryData> StoreIn(string directory) =>
        new(Path.Combine(directory, FileName), compact: true);

    /// <summary>
    /// Opens the history: from its own file, plus anything still inside the main data (an older schema, or a history
    /// written by an older build after a newer one ran). Nothing is dropped: records from both are kept, and the
    /// history's own clean-up removes exact duplicates. After this the main data holds no history.
    /// </summary>
    public static HistoryOpenResult Open(EstateData data, JsonFileStore<LotteryHistoryData> file)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(file);
        var loaded = file.Load();
        var history = loaded.Value;
        history.Observations ??= [];
        history.Outcomes ??= [];
        history.Predictions ??= [];
        history.Supply ??= [];

        var moved = false;
        if (data.LotteryHistory is { } old)
        {
            history.Observations.AddRange(old.Observations ?? []);
            history.Outcomes.AddRange(old.Outcomes ?? []);
            history.Predictions.AddRange(old.Predictions ?? []);
            history.Supply.AddRange(old.Supply ?? []);
            data.LotteryHistory = null;
            moved = true;
        }

        history.Format = LotteryHistoryData.CurrentFormat;
        return new HistoryOpenResult(history, moved, loaded.RecoveredFrom);
    }

    /// <summary>Writes every kept entry count as CSV (world, district, ward, plot, size, buyers, price, period, phase, time, entries, issue).</summary>
    public static void WriteObservations(LotteryHistoryData history, TextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteLine("world,data_centre,district,ward,plot,size,personal,free_company,price,cycle_start,phase,observed_at,entries,issue");
        foreach (var o in (history.Observations ?? []).OrderBy(o => o.ObservedAt))
        {
            writer.WriteLine(string.Join(",",
                Csv(o.World), Csv(o.DataCenter), o.District, o.Ward, o.Plot, o.Size?.ToString() ?? string.Empty, Flag(o.Personal), Flag(o.FreeCompany),
                o.Price?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty, Time(o.CycleStart), o.Phase, Time(o.ObservedAt),
                o.Entries.ToString(System.Globalization.CultureInfo.InvariantCulture), o.Issue));
        }
    }

    /// <summary>Writes every per-plot, per-period outcome as CSV.</summary>
    public static void WriteOutcomes(LotteryHistoryData history, TextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteLine("world,data_centre,district,ward,plot,size,personal,free_company,price,cycle_start,status,final_entries,at_least");
        foreach (var o in (history.Outcomes ?? []).OrderBy(o => o.CycleStart).ThenBy(o => o.World, StringComparer.OrdinalIgnoreCase))
        {
            writer.WriteLine(string.Join(",",
                Csv(o.World), Csv(o.DataCenter), o.District, o.Ward, o.Plot, o.Size?.ToString() ?? string.Empty, Flag(o.Personal), Flag(o.FreeCompany),
                o.Price?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty, Time(o.CycleStart), o.Status,
                o.ConfirmedEntries?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
                o.AtLeast?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty));
        }
    }

    private static string Csv(string? value) =>
        value is null ? string.Empty : value.Contains(',', StringComparison.Ordinal) || value.Contains('"', StringComparison.Ordinal) ? $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : value;

    private static string Flag(bool? value) => value switch { true => "1", false => "0", _ => string.Empty };

    private static string Time(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Counts what a history holds and how big its file is, for the data statistics in settings.</summary>
    public static HistoryStats Stats(LotteryHistoryData history, long? fileBytes)
    {
        ArgumentNullException.ThrowIfNull(history);
        var observations = history.Observations ?? [];
        var outcomes = history.Outcomes ?? [];
        var times = observations.Select(o => o.ObservedAt).ToList();
        return new HistoryStats(
            observations.Count,
            observations.Count(o => !o.IsUsable),
            outcomes.Count,
            outcomes.Count(o => o.Status == OutcomeStatus.Confirmed),
            (history.Predictions ?? []).Count,
            (history.Supply ?? []).Count,
            times.Count == 0 ? null : times.Min(),
            times.Count == 0 ? null : times.Max(),
            fileBytes);
    }
}

/// <summary>What the history holds.</summary>
/// <param name="Observations">Entry counts kept.</param>
/// <param name="Flagged">Counts flagged as unreliable (kept, but not learned from).</param>
/// <param name="Outcomes">Per-plot, per-period outcomes.</param>
/// <param name="Confirmed">Outcomes with a confirmed final count.</param>
/// <param name="Predictions">Projections recorded for checking later.</param>
/// <param name="Censuses">Housing supply snapshots.</param>
/// <param name="Oldest">The oldest count kept.</param>
/// <param name="Newest">The newest count kept.</param>
/// <param name="FileBytes">The history file's size, when known.</param>
public sealed record HistoryStats(int Observations, int Flagged, int Outcomes, int Confirmed, int Predictions, int Censuses, DateTimeOffset? Oldest, DateTimeOffset? Newest, long? FileBytes);
