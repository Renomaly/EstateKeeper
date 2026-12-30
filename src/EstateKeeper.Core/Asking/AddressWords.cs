using System.Text.RegularExpressions;
using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Asking;

/// <summary>Finds whose house is meant in "Take me to Rin's house" (Renomaly, 2026-12-29).</summary>
public static partial class AddressWords
{
    /// <summary>Finds the houses in the Address Book that are named: by the whole name first, and then by a part of it.</summary>
    /// <param name="text">What the player wrote.</param>
    /// <param name="book">The Address Book.</param>
    public static IReadOnlyList<DirectoryHouse> Find(string text, IReadOnlyList<DirectoryHouse> book)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(book);
        var said = Words(text);
        var whole = book.Where(h => Words(h.Name) is { Length: > 0 } name && Enumerable.Range(0, Math.Max(0, said.Length - name.Length + 1)).Any(i => name.Select((n, at) => Same(said[i + at], n)).All(s => s))).ToList();
        if (whole.Count > 0)
        {
            var longest = whole.Max(h => Words(h.Name).Length);
            return [.. whole.Where(h => Words(h.Name).Length == longest)];
        }

        // "Rins house" is Rin's. Words that any house can have in its name don't tell whose it is.
        return [.. book.Where(h => Words(h.Name).Any(n => n.Length > 1 && !Common.Contains(n) && said.Any(s => Same(s, n))))];
    }

    /// <summary>Gets whose house is meant when it isn't in the Address Book, or null when it's nobody's in particular.</summary>
    /// <param name="text">What the player wrote.</param>
    public static string? Whose(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Owner().Match(text) is { Success: true } match && match.Groups["who"].Value is var who && !Common.Contains(who.ToLowerInvariant()) ? char.ToUpperInvariant(who[0]) + who[1..] : null;
    }

    private static readonly HashSet<string> Common = ["the", "a", "an", "my", "our", "your", "his", "her", "their", "of", "in", "at", "to", "and", "me", "house", "home", "houses", "homes", "place", "estate", "fc", "free", "company", "mansion", "cottage", "plot", "private", "friend", "friends", "bar", "club", "cafe", "shop", "medium", "small", "large", "that", "this", "next", "first", "best", "take", "go", "travel", "visit", "caretaker", "please", "apartment"];

    private static string[] Words(string text) => [.. Split().Split(text.ToLowerInvariant()).Where(w => w.Length > 0)];

    private static bool Same(string said, string name) => said == name || (name.Length > 1 && (said == name + "s" || said == name + "'s" || said == name + "’s"));

    [GeneratedRegex(@"[^\p{L}\p{N}'’]+|['’](?!s\b)", RegexOptions.CultureInvariant)]
    private static partial Regex Split();

    [GeneratedRegex(@"\b(?:to|visit|at) (?<who>\p{L}{2,}?)(?:['’]s|s['’]?)(?: \p{L}+)? (?:house|home|place|estate|mansion|cottage|plot)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Owner();
}
