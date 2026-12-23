using System.Globalization;

namespace EstateKeeper.Core.Live;

/// <summary>
/// Follows the live connection to decide when the Overview says that live data is paused, and how it says it (mock-up
/// approved 2026-12-23). Once it says so, it keeps saying so until the connection is back.
/// </summary>
public sealed class LivePause
{
    /// <summary>How long a lost connection may take to come back by itself before it counts as paused.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromMinutes(1);

    /// <summary>How long to say nothing after EstateKeeper is opened, while it reconnects by itself.</summary>
    public static readonly TimeSpan OpeningQuiet = TimeSpan.FromSeconds(10);

    private DateTimeOffset? lostAt;
    private bool stopped;
    private DateTimeOffset quietUntil = DateTimeOffset.MinValue;

    /// <summary>The connection was lost, or couldn't be made. Further failures keep the first time.</summary>
    public void Lost(DateTimeOffset now) => lostAt ??= now;

    /// <summary>
    /// Reconnecting by itself has stopped, so live data is paused straight away. Trying again (the Reconnect button)
    /// doesn't undo that; only <see cref="Connected"/> does.
    /// </summary>
    public void Stopped() => stopped = true;

    /// <summary>EstateKeeper was just opened and is reconnecting by itself.</summary>
    public void Opened(DateTimeOffset now) => quietUntil = now + OpeningQuiet;

    /// <summary>The connection is up, or live data was turned off: nothing is paused.</summary>
    public void Connected()
    {
        lostAt = null;
        stopped = false;
        quietUntil = DateTimeOffset.MinValue;
    }

    /// <summary>Gets when live data stopped, or null while there is nothing to tell the player.</summary>
    public DateTimeOffset? Since(DateTimeOffset now) =>
        lostAt is { } at && now >= quietUntil && (stopped || now - at >= Grace) ? at : null;

    /// <summary>Gets the notice's text: "Live data paused since 2:14 PM", with the date when that wasn't today.</summary>
    /// <param name="since">When it stopped, in the player's time zone.</param>
    /// <param name="now">The time now, in the player's time zone.</param>
    public static string Text(DateTimeOffset since, DateTimeOffset now) =>
        "Live data paused since " + since.ToString(since.Date == now.Date ? "h:mm tt" : "d MMM, h:mm tt", CultureInfo.InvariantCulture);
}
