namespace EstateKeeper.Core.Shopping;

/// <summary>Finds items by what the player types, wherever they search for one.</summary>
public static class NameSearch
{
    // With fewer letters, too much would fit by chance.
    private const int LeastLetters = 4;

    /// <summary>
    /// Gets what has every word typed in its name. When nothing has, spaces and signs don't count: "Fishmeal" finds "Fish Meal"
    /// (DalamudQA on PR 165).
    /// </summary>
    /// <typeparam name="T">What is looked through.</typeparam>
    /// <param name="all">All of it. Nothing typed finds everything.</param>
    /// <param name="name">Gets the name.</param>
    /// <param name="search">What the player typed.</param>
    /// <returns>What was found, in the same order.</returns>
    public static IReadOnlyList<T> Find<T>(IEnumerable<T> all, Func<T, string> name, string? search)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(name);
        var words = (search ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
        {
            return [.. all];
        }

        var through = all as IReadOnlyCollection<T> ?? [.. all];
        List<T> found = [.. through.Where(i => Array.TrueForAll(words, w => name(i).Contains(w, StringComparison.OrdinalIgnoreCase)))];
        if (found.Count > 0)
        {
            return found;
        }

        var letters = string.Concat(words.SelectMany(w => w).Where(char.IsLetterOrDigit)).ToUpperInvariant();
        return letters.Length < LeastLetters ? [] : [.. through.Where(i => Spells(name(i), letters))];
    }

    // Whether a name has these letters one after the other, whatever stands between them. It makes no text of its own, because a
    // search goes through thousands of names.
    private static bool Spells(string name, string letters)
    {
        for (var start = 0; start < name.Length; start++)
        {
            var (at, fits) = (start, 0);
            while (at < name.Length && fits < letters.Length)
            {
                if (char.IsLetterOrDigit(name[at]))
                {
                    if (char.ToUpperInvariant(name[at]) != letters[fits])
                    {
                        break;
                    }

                    fits++;
                }
                else if (fits == 0)
                {
                    break;
                }

                at++;
            }

            if (fits == letters.Length)
            {
                return true;
            }
        }

        return false;
    }
}
