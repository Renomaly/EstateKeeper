using System.Globalization;

namespace EstateKeeper.Core.Live;

/// <summary>Decides when the Overview says that live data is paused, and how it says it (mock-up approved 2026-12-23).</summary>
public static class LivePause
{
    /// <summary>How long a lost connection may take to come back by itself before it counts as paused.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Gets when live data stopped, or null while there is nothing to tell the player: it is connected, only briefly
    /// away, or not wanted. Once reconnecting has stopped (<paramref name="gaveUp"/>) it is paused straight away, because
    /// nothing will bring it back by itself.
    /// </summary>
    /// <param name="wanted">Whether live data is on and at least one world is watched.</param>
    /// <param name="connected">Whether it is connected now.</param>
    /// <param name="disconnectedAt">When the connection was lost, or null if it wasn't.</param>
    /// <param name="gaveUp">Whether reconnecting by itself has stopped.</param>
    /// <param name="quietUntil">Until when to say nothing, because EstateKeeper was just opened and is reconnecting.</param>
    /// <param name="now">The time now.</param>
    public static DateTimeOffset? Since(bool wanted, bool connected, DateTimeOffset? disconnectedAt, bool gaveUp, DateTimeOffset quietUntil, DateTimeOffset now) =>
        wanted && !connected && now >= quietUntil && disconnectedAt is { } at && (gaveUp || now - at >= Grace) ? at : null;

    /// <summary>Gets the notice's text: "Live data paused since 2:14 PM", with the date when that wasn't today.</summary>
    /// <param name="since">When it stopped, in the player's time zone.</param>
    /// <param name="now">The time now, in the player's time zone.</param>
    public static string Text(DateTimeOffset since, DateTimeOffset now) =>
        "Live data paused since " + since.ToString(since.Date == now.Date ? "h:mm tt" : "d MMM, h:mm tt", CultureInfo.InvariantCulture);
}
