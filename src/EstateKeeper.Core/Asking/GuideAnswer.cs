using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Core.Asking;

/// <summary>What Caretaker says from the Guide: the one line of a topic that answers the question, or what the topic is about.</summary>
/// <param name="Words">What it says, with the name in it between stars.</param>
/// <param name="Exact">Whether it's a line about just that, and not the topic's first words.</param>
public sealed record GuideAnswer(string Words, bool Exact)
{
    // A line that shares less than this with the question is about something else.
    private const double Near = 1.2;

    /// <summary>Finds what a topic says about a question.</summary>
    /// <param name="topic">The topic.</param>
    /// <param name="question">What the player wrote.</param>
    public static GuideAnswer Of(GuideTopic topic, string question)
    {
        ArgumentNullException.ThrowIfNull(topic);
        ArgumentNullException.ThrowIfNull(question);
        return Nearest.Of(question, Lines(topic), l => l.Name, l => l.About) is [var (best, score), ..] && score >= Near
            ? new(best.Says, true)
            : new(Speech.Plain(topic.Intro), false);
    }

    private static List<(string Name, string About, string Says)> Lines(GuideTopic topic)
    {
        List<(string, string, string)> lines = [];
        foreach (var block in topic.Blocks)
        {
            switch (block)
            {
                case GuidePoints points:
                    lines.AddRange(points.Rows.Select(r => (r.Title, r.Words, Speech.Plain(r.Words))));
                    break;
                case GuideSteps steps:
                    lines.AddRange(steps.Rows.Select(r => (r.Title, r.Words, Speech.Plain(r.Words))));
                    break;
                case GuideTable table:
                    lines.AddRange(table.Rows.Select(r => (r.Cells[0], $"{table.Head} {string.Join(' ', table.Columns)} {string.Join(' ', r.Cells.Skip(1))}", $"{Speech.Name(r.Cells[0])}: {string.Join(", ", r.Cells.Skip(1).Select((c, i) => Cell(table, i + 1, c)))}.")));
                    break;
            }
        }

        return lines;
    }

    // "6" under "Beds" is "6 beds".
    private static string Cell(GuideTable table, int column, string cell)
    {
        var head = column < table.Columns.Count ? table.Columns[column] : string.Empty;
        var words = Speech.Plain(cell).TrimEnd('.');
        return head is not ("Beds" or "Patches" or "Flowerpots") ? words
            : cell == "None" ? $"no {head.ToLowerInvariant()}"
            : cell == "1" ? $"1 {(head == "Patches" ? "patch" : head[..^1].ToLowerInvariant())}"
            : $"{cell} {head.ToLowerInvariant()}";
    }
}
