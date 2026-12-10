using System.Globalization;
using EstateKeeper.Core.Live;

namespace EstateKeeper.Core.Collector;

/// <summary>
/// One lottery entry count heard from PaissaDB, as the collector writes it: one CSV line per count, with PaissaDB's own
/// time for the scan. Ward and plot stay 0-indexed exactly as PaissaDB sends them; converting is left to whoever reads
/// the files, so the raw record never carries a conversion mistake.
/// </summary>
/// <param name="ReceivedAt">When the collector received the event.</param>
/// <param name="ScannedAt">When PaissaDB says the count was scanned (its <c>last_updated_time</c>).</param>
/// <param name="WorldId">PaissaDB's world id (the game's world id).</param>
/// <param name="World">The world's name, or "#id" when the name isn't known.</param>
/// <param name="DistrictId">PaissaDB's district id (339 Mist, 340 Lavender Beds, 341 Goblet, 641 Shirogane, 979 Empyreum).</param>
/// <param name="Ward">The 0-indexed ward.</param>
/// <param name="Plot">The 0-indexed plot.</param>
/// <param name="Size">0 small, 1 medium, 2 large.</param>
/// <param name="PurchaseSystem">Bit flags: 1 lottery, 2 free company, 4 individual.</param>
/// <param name="Price">The price in gil.</param>
/// <param name="Phase">The lottery phase: 1 entry, 2 results, 3 unavailable.</param>
/// <param name="PhaseUntil">When the phase ends (UNIX seconds), if known.</param>
/// <param name="Entries">The entry count.</param>
public sealed record CountRecord(
    DateTimeOffset ReceivedAt,
    DateTimeOffset ScannedAt,
    int WorldId,
    string World,
    int DistrictId,
    int Ward,
    int Plot,
    int Size,
    int PurchaseSystem,
    long Price,
    int Phase,
    long? PhaseUntil,
    int Entries)
{
    /// <summary>The CSV header line.</summary>
    public const string Header = "received_at,scanned_at,world_id,world,district_id,ward,plot,size,purchase_system,price,lotto_phase,lotto_phase_until,lotto_entries";

    /// <summary>
    /// Makes a record from a websocket plot event, or returns null when it isn't a lottery count (first come, first
    /// served plots, or an event without an entry count or phase).
    /// </summary>
    public static CountRecord? From(PaissaPlot plot, string world, DateTimeOffset receivedAt)
    {
        ArgumentNullException.ThrowIfNull(plot);
        if ((plot.PurchaseSystem & 1) == 0 || plot.LottoEntries is not { } entries || plot.LottoPhase is not { } phase)
        {
            return null;
        }

        var scanned = plot.LastUpdatedTime > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Round(plot.LastUpdatedTime * 1000))
            : receivedAt;
        return new(receivedAt, scanned, plot.WorldId, world, plot.DistrictId, plot.WardNumber, plot.PlotNumber, plot.Size, plot.PurchaseSystem, plot.Price, phase, plot.LottoPhaseUntil, entries);
    }

    /// <summary>Gets the name of the daily file this record belongs in, by the UTC day it was received: "counts-2026-12-11.csv".</summary>
    public string FileName => FileNameFor(ReceivedAt);

    /// <summary>Gets the daily file name for a moment, by its UTC day.</summary>
    public static string FileNameFor(DateTimeOffset at) => $"counts-{at.UtcDateTime:yyyy-MM-dd}.csv";

    /// <summary>Gets the record as one CSV line (no line break), in the order of <see cref="Header"/>.</summary>
    public string ToCsv()
    {
        static string Time(DateTimeOffset t) => t.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var name = World.Contains(',', StringComparison.Ordinal) || World.Contains('"', StringComparison.Ordinal)
            ? "\"" + World.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : World;
        return string.Join(
            ',',
            Time(ReceivedAt),
            Time(ScannedAt),
            WorldId.ToString(CultureInfo.InvariantCulture),
            name,
            DistrictId.ToString(CultureInfo.InvariantCulture),
            Ward.ToString(CultureInfo.InvariantCulture),
            Plot.ToString(CultureInfo.InvariantCulture),
            Size.ToString(CultureInfo.InvariantCulture),
            PurchaseSystem.ToString(CultureInfo.InvariantCulture),
            Price.ToString(CultureInfo.InvariantCulture),
            Phase.ToString(CultureInfo.InvariantCulture),
            PhaseUntil?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            Entries.ToString(CultureInfo.InvariantCulture));
    }
}

/// <summary>How a collector connection ended, which decides how long to wait before connecting again.</summary>
public enum ConnectionEnd
{
    /// <summary>PaissaDB closed the connection cleanly, as it does for anonymous connections after 24 hours.</summary>
    Closed,

    /// <summary>PaissaDB is restarting (close code 1012).</summary>
    Restarting,

    /// <summary>No ping for over 120 seconds: the connection had died.</summary>
    Silent,

    /// <summary>A network or protocol error.</summary>
    Failed,

    /// <summary>PaissaDB answered 429 Too Many Requests.</summary>
    RateLimited,
}

/// <summary>
/// When the collector connects again. PaissaDB's maintainer allows reconnecting (including after the daily close) as
/// long as rate limits are respected: a 429 waits its Retry-After (5 minutes if none), failures back off exponentially
/// up to 5 minutes, and every wait gets a little random spread.
/// </summary>
public static class ReconnectPolicy
{
    /// <summary>The longest wait between failed attempts.</summary>
    public static readonly TimeSpan MaxBackOff = TimeSpan.FromMinutes(5);

    /// <summary>The wait after a 429 that names no Retry-After.</summary>
    public static readonly TimeSpan DefaultRateLimitWait = TimeSpan.FromMinutes(5);

    /// <summary>A connection that lasted this long counts as healthy, so the failure count starts again.</summary>
    public static readonly TimeSpan HealthyAfter = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Gets the wait before the next attempt. <paramref name="failures"/> is the number of failed attempts in a row,
    /// counting this one; <paramref name="jitter"/> is a random number from 0 to 1.
    /// </summary>
    public static TimeSpan Delay(ConnectionEnd end, int failures, TimeSpan? retryAfter, double jitter)
    {
        var spread = TimeSpan.FromSeconds(Math.Clamp(jitter, 0, 1) * 5);
        switch (end)
        {
            case ConnectionEnd.RateLimited:
                var wait = retryAfter is { } r && r > TimeSpan.Zero ? r : DefaultRateLimitWait;
                return (wait < TimeSpan.FromMinutes(1) ? TimeSpan.FromMinutes(1) : wait) + spread;
            case ConnectionEnd.Closed or ConnectionEnd.Restarting when failures <= 1:
                return TimeSpan.FromSeconds(5) + spread;
            default:
                var seconds = Math.Min(MaxBackOff.TotalSeconds, Math.Pow(2, Math.Clamp(failures, 1, 16)));
                return TimeSpan.FromSeconds(seconds) + spread;
        }
    }
}
