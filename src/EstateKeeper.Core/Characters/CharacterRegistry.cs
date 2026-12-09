namespace EstateKeeper.Core.Characters;

/// <summary>Keeps the list of characters known to EstateKeeper, keyed by content id.</summary>
public sealed class CharacterRegistry
{
    private readonly List<TrackedCharacter> characters;

    /// <summary>Initializes a new instance of the <see cref="CharacterRegistry"/> class.</summary>
    /// <param name="characters">The stored list, which the registry edits in place.</param>
    public CharacterRegistry(List<TrackedCharacter> characters)
    {
        this.characters = characters ?? throw new ArgumentNullException(nameof(characters));
    }

    /// <summary>Gets the characters, ordered by account tag, then world, then name.</summary>
    public IReadOnlyList<TrackedCharacter> All =>
        characters
            .OrderBy(c => c.AccountTag ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.HomeWorldName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Finds a character by content id.</summary>
    public TrackedCharacter? Find(ulong contentId) => characters.Find(c => c.ContentId == contentId);

    /// <summary>
    /// Records that a character is logged in, adding it or refreshing its name and world
    /// (both can change through a name change or world transfer).
    /// </summary>
    /// <returns>True when the character was not known before.</returns>
    public bool Observe(ulong contentId, string name, uint homeWorldId, string homeWorldName, DateTimeOffset now)
    {
        if (contentId == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(contentId), "A logged-in character always has a content id.");
        }

        var existing = Find(contentId);
        var isNew = existing is null;
        if (existing is null)
        {
            existing = new TrackedCharacter { ContentId = contentId, FirstSeen = now };
            characters.Add(existing);
        }

        existing.Name = name;
        existing.HomeWorldId = homeWorldId;
        existing.HomeWorldName = homeWorldName;
        existing.LastSeen = now;
        return isNew;
    }

    /// <summary>Sets or clears a character's account tag.</summary>
    /// <returns>False when the character is unknown.</returns>
    public bool SetAccountTag(ulong contentId, string? accountTag)
    {
        var character = Find(contentId);
        if (character is null)
        {
            return false;
        }

        character.AccountTag = string.IsNullOrWhiteSpace(accountTag) ? null : accountTag.Trim();
        return true;
    }

    /// <summary>Forgets a character.</summary>
    /// <returns>False when the character is unknown.</returns>
    public bool Remove(ulong contentId) => characters.RemoveAll(c => c.ContentId == contentId) > 0;

    /// <summary>Lists characters whose home world is <paramref name="worldName"/>.</summary>
    public IReadOnlyList<TrackedCharacter> OnWorld(string worldName) =>
        All.Where(c => string.Equals(c.HomeWorldName, worldName, StringComparison.OrdinalIgnoreCase)).ToList();
}
