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
/// <param name="Phase">The lottery phase: 1 entry, 2 results, 3 unavailable; null when a sold event carries none.</param>
/// <param name="PhaseUntil">When the phase ends (UNIX seconds), if known.</param>
/// <param name="Entries">The entry count; null when a sold event carries none.</param>
/// <param name="Event">What PaissaDB reported: "open", "update" or "sold" (the plot was claimed or bought).</param>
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
    int? Phase,
    long? PhaseUntil,
    int? Entries,
    string Event)
{
    /// <summary>The CSV header line.</summary>
    public const string Header = "received_at,scanned_at,world_id,world,district_id,ward,plot,size,purchase_system,price,lotto_phase,lotto_phase_until,lotto_entries,event";

    /// <summary>
    /// Makes a record from a websocket plot event (<c>plot_open</c>, <c>plot_update</c> or <c>plot_sold</c>), or returns
    /// null when it isn't about a lottery plot. Open and update events need an entry count and phase; a sold event is
    /// kept without them, because it marks when the lottery's winner claimed the plot.
    /// </summary>
    public static CountRecord? From(string type, PaissaPlot plot, string world, DateTimeOffset receivedAt)
    {
        ArgumentNullException.ThrowIfNull(plot);
        var kind = type switch
        {
            "plot_open" => "open",
            "plot_update" => "update",
            "plot_sold" => "sold",
            _ => null,
        };
        if (kind is null || (plot.PurchaseSystem & 1) == 0)
        {
            return null;
        }

        if (kind != "sold" && (plot.LottoEntries is null || plot.LottoPhase is null))
        {
            return null;
        }

        // A time out of range (no real scan) counts as received now, as a missing one does.
        var scanned = plot.LastUpdatedTime > 0 && PaissaMapping.FromUnix(plot.LastUpdatedTime) is not null
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Round(plot.LastUpdatedTime * 1000))
            : receivedAt;
        return new(receivedAt, scanned, plot.WorldId, world, plot.DistrictId, plot.WardNumber, plot.PlotNumber, plot.Size, plot.PurchaseSystem, plot.Price, plot.LottoPhase, plot.LottoPhaseUntil, plot.LottoEntries, kind);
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
            Phase?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            PhaseUntil?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            Entries?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            Event);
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

    /// <summary>The collector's own daily reconnect, timed so PaissaDB's 24-hour close never lands near a lottery close.</summary>
    Planned,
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

    /// <summary>The time of day (UTC) of the collector's own daily reconnect: an hour after the lottery's 14:59 UTC boundary.</summary>
    public static readonly TimeSpan DailyReconnectAt = TimeSpan.FromHours(16);

    /// <summary>The longest a connection is kept before the collector reconnects itself, safely under PaissaDB's 24 hours.</summary>
    public static readonly TimeSpan MaxConnectionLife = TimeSpan.FromHours(23.5);

    /// <summary>
    /// Gets when to reconnect a connection made at <paramref name="connectedAt"/>: the next 16:00 UTC, or sooner if
    /// that is more than 23.5 hours away. PaissaDB closes anonymous connections after exactly 24 hours, and a close in
    /// the last minutes of an entry period would lose the final counts, the most valuable ones. Reconnecting first,
    /// at a quiet time, means its close never comes. Any connection made after about 15:30 is renewed no earlier than 15:30
    /// the next day, still after the 14:59 boundary.
    /// </summary>
    public static DateTimeOffset PlannedReconnect(DateTimeOffset connectedAt)
    {
        var utc = connectedAt.ToUniversalTime();
        var next = new DateTimeOffset(utc.Date, TimeSpan.Zero) + DailyReconnectAt;
        if (next <= utc + TimeSpan.FromMinutes(1))
        {
            next = next.AddDays(1);
        }

        var latest = utc + MaxConnectionLife;
        return next > latest ? latest : next;
    }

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
            case ConnectionEnd.Planned:
                return TimeSpan.FromSeconds(2) + spread;
            case ConnectionEnd.Closed or ConnectionEnd.Restarting when failures <= 1:
                return TimeSpan.FromSeconds(5) + spread;
            default:
                var seconds = Math.Min(MaxBackOff.TotalSeconds, Math.Pow(2, Math.Clamp(failures, 1, 16)));
                return TimeSpan.FromSeconds(seconds) + spread;
        }
    }
}
