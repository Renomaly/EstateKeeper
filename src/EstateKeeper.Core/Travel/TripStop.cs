namespace EstateKeeper.Core.Travel;

/// <summary>What the game is doing with the character, as far as stopping a trip goes.</summary>
/// <param name="CastLeft">How many milliseconds the cast still takes, or null when nothing is being cast.</param>
/// <param name="Leaving">Whether a loading screen or a visit to another world has started.</param>
/// <param name="Occupied">Whether the character is at a menu or in a conversation.</param>
public readonly record struct TripMoment(long? CastLeft, bool Leaving, bool Occupied);

/// <summary>What became of a trip after the player pressed Stop.</summary>
public enum TripEnd
{
    /// <summary>The character stays where they are.</summary>
    Stopped,

    /// <summary>The game was already moving the character, so they still arrive.</summary>
    TooLate,
}

/// <summary>What to do about a trip the player stopped, for one moment.</summary>
/// <param name="CancelCast">Whether to call off the cast.</param>
/// <param name="CloseMenus">Whether to close the menus the trip opened.</param>
/// <param name="End">What became of the trip, once, when it's certain. Null until then and after.</param>
public readonly record struct TripStopStep(bool CancelCast, bool CloseMenus, TripEnd? End);

/// <summary>
/// Follows a trip from the moment the player presses Stop until it's certain what became of it. Lifestream only forgets
/// what it was going to do next, so a teleport that was being cast still went through and was paid for, and the
/// aetheryte's menu stayed open, where it held up every later trip (PR 114 QA, 2026-12-23).
/// </summary>
/// <param name="since">When Stop was pressed, in milliseconds.</param>
public sealed class TripStop(long since)
{
    // A cast that starts later than this is the player's own.
    private const long CastStarts = 700;

    // How often to ask again while the cast goes on.
    private const long AskAgain = 500;

    // With less than this left the game may finish a teleport whatever happens, so its loading screen decides.
    private const long NearlyDone = 1_000;
    private const long LoadingStarts = 4_000;

    // A menu can open just after the stop, when the aetheryte had already been spoken to.
    private const long MenusOpen = 2_000;

    // The longest to wait for the character to be free.
    private const long Patience = 6_000;

    private long? askedAt;
    private long? castAt;
    private long castLeft;
    private bool ended;

    /// <summary>Gets a value indicating whether there is nothing left to do.</summary>
    public bool IsOver(long now) => ended && now - since >= MenusOpen;

    /// <summary>Gets what to do now. Call it every frame until <see cref="IsOver"/>.</summary>
    /// <param name="now">The time in milliseconds, on the same clock as the stop.</param>
    /// <param name="moment">What the game is doing.</param>
    public TripStopStep Next(long now, TripMoment moment)
    {
        var closeMenus = !moment.Leaving && now - since < MenusOpen;
        if (ended)
        {
            return new TripStopStep(false, closeMenus, null);
        }

        if (moment.Leaving)
        {
            return End(TripEnd.TooLate, closeMenus);
        }

        if (moment.CastLeft is { } left && (castAt is not null || now - since <= CastStarts))
        {
            castAt = now;
            castLeft = left;
            var ask = askedAt is not { } asked || now - asked >= AskAgain;
            if (ask)
            {
                askedAt = now;
            }

            return new TripStopStep(ask, closeMenus, null);
        }

        // The cast is over. When it had long to go it was called off, otherwise a loading screen may still come.
        var loading = castAt is { } last && castLeft <= NearlyDone && now - last < LoadingStarts;
        var settling = castAt is null && now - since < CastStarts;
        if (loading || settling || (moment.Occupied && now - since < Patience))
        {
            return new TripStopStep(false, closeMenus, null);
        }

        return End(TripEnd.Stopped, closeMenus);
    }

    private TripStopStep End(TripEnd end, bool closeMenus)
    {
        ended = true;
        return new TripStopStep(false, closeMenus, end);
    }
}
