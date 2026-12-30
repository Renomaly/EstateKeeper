using System.Text.RegularExpressions;

namespace EstateKeeper.Core.Asking;

/// <summary>
/// What Caretaker says for a tooltip: the words that EstateKeeper uses all the time in full, so that somebody who sees them
/// for the first time knows what they mean, and anything else as the tooltip says it.
/// </summary>
public static partial class TipWords
{
    // Badges and signs on the pages, by a tooltip's first line.
    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Goal match"] = "*Goal match* means that this plot fits a goal you've set.",
        ["Low competition"] = "*Low competition* means that fewer players are likely to enter here than for other plots like it.",
        ["Personal and Free Company"] = "Both players and Free Companies can buy this plot.",
        ["Personal only"] = "Only players can buy this plot, not Free Companies.",
        ["Free Company only"] = "Only Free Companies can buy this plot.",
        ["Districts"] = "Here you choose which *districts* you'd like to see.",
        ["Size"] = "Here you choose which *sizes* you'd like to see.",
        ["How much picture to show"] = "Here you choose *how much picture* my pages show.",
        ["Mini window, for while you play"] = "This opens my *mini window*, a small one for while you play.",
        ["Send Caretaker back"] = "That's *me*! A click there sends me back into the window.",
        ["Settings"] = "These are my *settings*: reminders, how everything looks, and what happens by itself.",
    };

    // How the words of a button begin.
    private static readonly HashSet<string> Does = new(StringComparer.OrdinalIgnoreCase)
    {
        "Add", "Remove", "Open", "Close", "Send", "Search", "Travel", "Show", "Hide", "Copy", "Pick", "Minimise", "Leave", "Skip", "Sort", "Edit", "Delete", "Refresh", "Reset",
        "Choose", "Mark", "Move", "Save", "Undo", "Stop", "Start", "Buy", "Create", "Change", "Turn", "Put", "Take", "Go", "Rename", "Clear", "Import", "Export", "Update", "Read", "Set", "Use", "Keep", "Pause",
    };

    /// <summary>Gets what Caretaker says for a tooltip, with the names in it between stars.</summary>
    /// <param name="tip">The tooltip's words.</param>
    public static string Of(string tip)
    {
        ArgumentNullException.ThrowIfNull(tip);
        List<string> lines = [.. Speech.Plain(tip).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
        if (lines.Count == 0)
        {
            return string.Empty;
        }

        // The chance on a plot, which is what players ask about most.
        var rough = lines.RemoveAll(l => l.StartsWith("A rough estimate", StringComparison.Ordinal)) > 0;
        if (rough || Likely().IsMatch(lines[0]))
        {
            var says = "This is *your chance* to win the plot.";
            foreach (var line in lines)
            {
                says += Likely().Match(line) is { Success: true } likely ? $" It's likely {likely.Groups["between"].Value}."
                    : line.EndsWith(" expected at close", StringComparison.Ordinal) ? $" I expect {line[..^" expected at close".Length]} by the time it closes."
                    : $" {Whole(line)}";
            }

            return rough ? $"{says} The wave before it means that I can only guess so far, as few entries have been counted." : says;
        }

        var (first, rest) = (lines[0], lines[1..]);
        if (Known.TryGetValue(first, out var known))
        {
            return rest.Count == 0 || known.Contains("means", StringComparison.Ordinal) && first == "Low competition" ? known : $"{known} {string.Join(' ', rest.Select(Whole))}";
        }

        if (rest.Count > 0)
        {
            return first.Length <= 40 && !Ends(first) ? $"*{first}*\n{string.Join('\n', rest.Select(Whole))}" : string.Join('\n', lines.Select(Whole));
        }

        return Ends(first) || first.Length > 60 ? Whole(first)
            : Does.Contains(first.Split(' ')[0]) ? $"A click here does this: *{first}*."
            : $"This is *{first}*.";
    }

    private static bool Ends(string line) => line[^1] is '.' or '!' or '?' or ':';

    private static string Whole(string line) => Ends(line) ? line : $"{line}.";

    [GeneratedRegex(@"^Likely (?<between>.*%)$")]
    private static partial Regex Likely();
}
