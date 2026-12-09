namespace EstateKeeper.Core.Characters;

/// <summary>A character the player has logged in with while EstateKeeper was running.</summary>
public sealed class TrackedCharacter
{
    /// <summary>Gets or sets the game's unique id for the character.</summary>
    public ulong ContentId { get; set; }

    /// <summary>Gets or sets the character's name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the home world's row id in the World sheet.</summary>
    public uint HomeWorldId { get; set; }

    /// <summary>Gets or sets the home world's name.</summary>
    public string HomeWorldName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a label the player assigns to group characters by service account.
    /// The game does not expose which characters share an account, so this is entered by hand.
    /// </summary>
    public string? AccountTag { get; set; }

    /// <summary>Gets or sets when the character was first seen.</summary>
    public DateTimeOffset FirstSeen { get; set; }

    /// <summary>Gets or sets when the character was last seen logged in.</summary>
    public DateTimeOffset LastSeen { get; set; }
}
