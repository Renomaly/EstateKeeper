namespace EstateKeeper.Core.Storage;

/// <summary>
/// Decides when the save banner comes and goes. It moves the page under it, so while the player is moving the mouse or
/// clicking on the page it waits, or a click meant for one thing lands on another (DalamudQA's in-game check of PR 158).
/// The notification has already told the player by then.
/// </summary>
public sealed class SaveBanner
{
    /// <summary>How long the mouse has to rest on the page before the page may move.</summary>
    public static readonly TimeSpan Rest = TimeSpan.FromSeconds(1.5);

    private DateTimeOffset lastUse = DateTimeOffset.MinValue;

    /// <summary>Gets a value indicating whether the banner has its place on the page.</summary>
    public bool Shown { get; private set; }

    /// <summary>Call once per drawn frame. Returns whether the banner has its place on the page now.</summary>
    /// <param name="failing">Whether saving is failing and the player has been told.</param>
    /// <param name="inUse">Whether the mouse moved or was pressed on the page in this frame.</param>
    /// <param name="now">The time now.</param>
    public bool Update(bool failing, bool inUse, DateTimeOffset now)
    {
        if (inUse)
        {
            lastUse = now;
        }

        if (failing != Shown && now - lastUse >= Rest)
        {
            Shown = failing;
        }

        return Shown;
    }

    /// <summary>Takes the banner away at once, because the player pressed its own button and saving worked.</summary>
    public void Close() => Shown = false;
}
