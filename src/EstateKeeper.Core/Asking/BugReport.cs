using System.Text;

namespace EstateKeeper.Core.Asking;

/// <summary>
/// A bug report for Discord (Renomaly, 2026-12-27: "All of them!"). The player sees all of it before they copy it, and it
/// names no character, home or world.
/// </summary>
/// <param name="Words">What went wrong, in the player's own words.</param>
/// <param name="Facts">What EstateKeeper adds: each by its name.</param>
public sealed record BugReport(string Words, IReadOnlyList<(string Name, string Value)> Facts)
{
    /// <summary>Gets the report as it's copied, in Discord's own formatting.</summary>
    public string Text
    {
        get
        {
            var text = new StringBuilder();
            foreach (var line in Words.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                text.Append("> ").Append(line).Append('\n');
            }

            foreach (var (name, value) in Facts)
            {
                text.Append("**").Append(name).Append(":** ").Append(value).Append('\n');
            }

            return text.ToString().TrimEnd('\n');
        }
    }

    /// <summary>Gets what went wrong out of a message to Caretaker, or null when it only says that something did.</summary>
    /// <param name="message">The message, such as "The harvest button doesn't work" or "I found a bug".</param>
    public static string? WordsOf(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var words = message.Split([' ', ',', '.', '!', '?', ':', ';'], StringSplitOptions.RemoveEmptyEntries);
        return words.Count(w => !Empty.Contains(w)) >= 2 ? message.Trim() : null;
    }

    // Words that say that there's a bug, but not which.
    private static readonly HashSet<string> Empty = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "the", "i", "i've", "ive", "i'm", "we", "my", "me", "you", "this", "that", "there", "there's", "theres", "it", "it's", "its", "is", "are", "was", "has", "have", "had", "got", "just",
        "found", "find", "want", "to", "would", "like", "can", "could", "how", "do", "does", "doesn't", "doesnt", "did", "please", "where", "report", "reporting", "send", "file", "make", "write", "submit", "tell", "about", "with", "in", "of", "and", "so", "now", "think", "seems", "here", "for", "on",
        "bug", "bugs", "buggy", "glitch", "glitches", "problem", "problems", "issue", "issues", "error", "errors", "broken", "broke", "wrong", "crash", "crashed", "crashes", "work", "works", "working", "not", "isn't", "isnt", "something", "somethings", "something's", "anything", "everything", "some", "estatekeeper", "plugin", "discord", "caretaker", "help",
    };
}
