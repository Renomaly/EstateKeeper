using EstateKeeper.Core.Dashboard;

namespace EstateKeeper.Core.Asking;

/// <summary>Names of items as they're said with a number: "two Manor Fireplaces" or "three Oak Benches".</summary>
public static class ItemWords
{
    /// <summary>Gets a number of an item in words.</summary>
    /// <param name="count">How many.</param>
    /// <param name="name">Its name, such as "Manor Fireplace".</param>
    public static string Some(int count, string name) => $"{HeaderWords.Spelled(count)} {(count == 1 ? name : Many(name))}";

    /// <summary>Gets the name for several of an item. Of "Vase of Red Roses" there are "Vases of Red Roses".</summary>
    /// <param name="name">Its name.</param>
    public static string Many(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var of = name.IndexOf(" of ", StringComparison.Ordinal);
        var (thing, rest) = of > 0 ? (name[..of], name[of..]) : (name, string.Empty);
        var last = thing.Length == 0 ? '\0' : char.ToLowerInvariant(thing[^1]);
        return thing switch
        {
            _ when !char.IsLetter(last) || last == 's' => name,
            _ when Ends(thing, "shelf") => $"{thing[..^1]}ves{rest}",
            _ when Ends(thing, "x") || Ends(thing, "ch") || Ends(thing, "sh") => $"{thing}es{rest}",
            _ when last == 'y' && thing.Length > 1 && !"aeiou".Contains(char.ToLowerInvariant(thing[^2]), StringComparison.Ordinal) => $"{thing[..^1]}ies{rest}",
            _ => $"{thing}s{rest}",
        };
    }

    private static bool Ends(string word, string with) => word.EndsWith(with, StringComparison.OrdinalIgnoreCase);
}
