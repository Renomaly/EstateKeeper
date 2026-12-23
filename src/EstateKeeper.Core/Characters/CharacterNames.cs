namespace EstateKeeper.Core.Characters;

/// <summary>Short names for tracked characters, for rows and buttons without room for a full name.</summary>
public static class CharacterNames
{
    /// <summary>
    /// Gets the shortest name that tells a character from the player's others: the first name, the full name when
    /// another character shares it, or the full name and world when two characters have the same name.
    /// </summary>
    public static string Short(TrackedCharacter character, IReadOnlyCollection<TrackedCharacter> all)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(all);
        var others = all.Where(c => c.ContentId != character.ContentId).ToList();
        var first = FirstOf(character.Name);
        if (!others.Any(c => Same(FirstOf(c.Name), first)))
        {
            return first;
        }

        return others.Any(c => Same(c.Name, character.Name)) ? $"{character.Name} ({character.HomeWorldName})" : character.Name;
    }

    private static string FirstOf(string name)
    {
        var space = name.IndexOf(' ', StringComparison.Ordinal);
        return space > 0 ? name[..space] : name;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
