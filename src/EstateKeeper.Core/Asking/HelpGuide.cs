using System.Text.RegularExpressions;

namespace EstateKeeper.Core.Asking;

/// <summary>
/// The things Caretaker explains step by step, so nobody has to read a manual (Renomaly, 2026-12-29: "Caretaker should also
/// double as an interactive help system, eliminating the need for players to read lengthy documentation"). Here's how they're
/// asked for. What the steps are, the window says, as it opens a page for each.
/// </summary>
public static class HelpGuide
{
    /// <summary>A layout from Re:MakePlace becomes a project.</summary>
    public const string Layout = "layout";

    /// <summary>Automatic shopping is turned on, and does its first round.</summary>
    public const string Shopping = "shopping";

    /// <summary>A project is made, and filled.</summary>
    public const string Project = "project";

    /// <summary>A shopping list is made.</summary>
    public const string List = "list";

    /// <summary>A shopping list from elsewhere is pasted.</summary>
    public const string Paste = "paste";

    /// <summary>How much gil a shopping run may spend.</summary>
    public const string Limit = "limit";

    /// <summary>A friend's house goes into the Address Book.</summary>
    public const string Friend = "friend";

    /// <summary>A goal to save for.</summary>
    public const string Goal = "goal";

    /// <summary>A chore of the player's own.</summary>
    public const string Chore = "chore";

    /// <summary>A plot is watched.</summary>
    public const string Watch = "watch";

    /// <summary>The mini window.</summary>
    public const string Mini = "mini";

    /// <summary>A growing plan.</summary>
    public const string Plan = "plan";

    /// <summary>A home that EstateKeeper doesn't know yet.</summary>
    public const string Home = "home";

    /// <summary>An entry in the lottery is noted down.</summary>
    public const string Entry = "entry";

    // A plot's price, a goal and a growing plan have limits of their own.
    private const string NotShopping = @"^(?!.*\b(plots?|house|lottery|goal|growplan|garden|plan)\b)";

    // The first that fits. Each is asked for with "How do I" or "Show me how to" in front.
    private static readonly (string Name, Regex Asks)[] All =
    [
        .. new (string, string)[]
        {
            (Layout, @"\b(import|load|upload|add|open|use|get|bring|read)\b.*\b(layouts?|makeplace|housing designs?|designs?|json)\b"),
            (Paste, @"\b(paste|import|bring)\b.*\b(shoppinglist|lists?|teamcraft)\b(?!.*\b(to|into) (teamcraft|artisan)\b)"),
            (Limit, $@"{NotShopping}.*\b(set|change|put|have|add|raise|lower|use|make|choose|pick|enter|there)\b.*\b((gil|spending|spend|price|money|shopping|run|trip) (limit|cap|maximum)|(limit|cap|maximum) (on|for|of|to)\b.*\b(gil|money|spending|shopping|run|trip|shoppinglist)|budget (for|on)\b.*\b(shopping|run|trip|shoppinglist))\b"),
            (Limit, $@"{NotShopping}.*\b(limit|cap|restrict)\b.*\b(spend|spends|spending|spent)\b"),
            (Limit, $@"{NotShopping}.*\b(stop|keep|prevent) (you|it|caretaker|estatekeeper|the run|a run)( from)? spending\b"),
            (Shopping, @"\bautomatic(ally)? (shop|shopping|buy|buying)\b|\bauto ?(shop|shopping|buy)\b|\b(shop|shopping|buy|things) automatic(ally)?\b|\b(start|do|make|begin|set up|run) (a |the |my )?shopping (run|trip)\b"),
            (List, @"\b(make|create|start|add|set up|new) (a |an |another |my |the )?(new |own )?shopping ?list\b"),
            (Project, @"\b(make|create|start|add|set up|begin|plan|new) (a |an |another |my |the )?(new |own )?(project|room|interior|design)\b"),
            (Friend, @"\b(add|save|put|store|get|keep|remember)\b.*\b(friends?|friend s|venues?|addressbook|somebody|someone|address)\b"),
            (Goal, @"\b(make|create|set|add|start|set up|save for|save up for) (a |an |another |my |the |up )?(new )?((saving|savings) )?(goal|target)\b"),
            (Chore, @"\b(make|create|set|add|start|set up|use) (a |an |another |my |the |own )*(new |own |custom )?chores?\b"),
            (Watch, @"\b(watch|track|follow|bookmark|star|save|favou?rite) (a |an |another |my |the |that |this )?plots?\b|\badd (a |the |this )?plots? to (my |the )?watchlist\b"),
            (Mini, @"\b(open|use|show|get|see|have|find|switch to) (a |the |my )?(miniwindow|small window|mini)\b"),
            (Plan, @"\b(make|create|start|add|set up|begin|plan) (a |an |another |my |the )?(new |own )?(growplan|plan|crossbreeding|crops?)\b"),
            (Home, @"\b(add|register|set up|record|track|enter|save) (a |an |another |my |the |our )?(new |own |second |fc |company )?(house|home|estate|apartment|mansion|cottage)s?\b"),
            (Entry, @"\b(add|record|note|log|enter|save|track) (a |an |another |my |the )?(lottery )?(entry|entries|bids?)\b"),
        }.Select(p => (p.Item1, new Regex(p.Item2, RegexOptions.CultureInvariant))),
    ];

    /// <summary>Finds what the player wants to know how to do, or gives null.</summary>
    /// <param name="text">The question in small letters, without punctuation.</param>
    public static string? Of(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Array.Find(All, a => a.Asks.IsMatch(text)).Name;
    }
}
