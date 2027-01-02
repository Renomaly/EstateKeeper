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

    /// <summary>A shopping run is stopped, or waits.</summary>
    public const string Stop = "stop";

    /// <summary>An interrupted run goes on, or one that missed something.</summary>
    public const string Continue = "continue";

    /// <summary>Earlier runs.</summary>
    public const string Past = "past";

    /// <summary>Worlds that a trip leaves out.</summary>
    public const string Skip = "skip";

    /// <summary>A trip that doesn't leave the home world.</summary>
    public const string Stay = "stay";

    /// <summary>Several lists on one trip.</summary>
    public const string Several = "several";

    /// <summary>Only high quality.</summary>
    public const string Quality = "quality";

    /// <summary>Poetics, scrips and other currencies in place of gil.</summary>
    public const string PayWith = "paywith";

    /// <summary>An item goes on a list.</summary>
    public const string AddItem = "additem";

    /// <summary>An item comes off a list.</summary>
    public const string RemoveItem = "removeitem";

    /// <summary>An item is ticked off, which happens by itself.</summary>
    public const string Bought = "bought";

    /// <summary>A list gets another name, or is deleted.</summary>
    public const string EditList = "editlist";

    /// <summary>What a project crafts goes to Artisan.</summary>
    public const string Artisan = "artisan";

    /// <summary>A list is copied out of EstateKeeper.</summary>
    public const string CopyList = "copylist";

    /// <summary>Prices are looked up again.</summary>
    public const string Refresh = "refresh";

    /// <summary>A word when something gets cheaper.</summary>
    public const string Drops = "drops";

    /// <summary>What a run does when the bags are full.</summary>
    public const string Retainers = "retainers";

    /// <summary>How much gil a growing plan may spend.</summary>
    public const string PlanLimit = "planlimit";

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
            (PlanLimit, @"\b(gil|spending|spend|price|money|cost) (limit|cap)\b.*\b(growplan|garden|plan)\b|\b(growplan|garden|plan)\b.*\b(limits?|cap)\b"),
            (Stay, $@"{NotShopping}.*\b(only|just|stay|stick|limit|restrict)\b.*\b(homeworld|(home|my own|my|this|one|current) (world|server|data ?cent(re|er)|dc))\b|{NotShopping}.*\b(home|my own|my|this) (world|server|data ?cent(re|er)|dc) only\b"),
            (Skip, $@"{NotShopping}.*\b(skip|exclude|avoid|ignore|leave out|(not|stop|never|from)( you| it| caretaker| the run)? (go|going|travel|travelling|traveling|shop|shopping|buy|buying|visit|visiting))\b.*\b(worlds?|servers?)\b"),
            (Paste, @"\b(paste|import|bring)\b.*\b(shoppinglist|lists?|teamcraft)\b(?!.*\b(to|into) (teamcraft|artisan)\b)"),
            (Limit, $@"{NotShopping}.*\b(set|change|put|have|add|raise|lower|use|make|choose|pick|enter|there)\b.*\b((gil|spending|spend|price|money|shopping|run|trip) (limit|cap|maximum)|(limit|cap|maximum) (on|for|of|to)\b.*\b(gil|money|spending|shopping|run|trip|shoppinglist)|budget (for|on)\b.*\b(shopping|run|trip|shoppinglist))\b"),
            (Limit, $@"{NotShopping}.*\b(limit|cap|restrict)\b.*\b(spend|spends|spending|spent)\b"),
            (Limit, $@"{NotShopping}.*\b(stop|keep|prevent) (you|it|caretaker|estatekeeper|the run|a run)( from)? spending\b"),
            (Retainers, $@"{NotShopping}.*\b(bags?|inventory)\b.*\b(full|retainers?)\b|{NotShopping}.*\bretainers?\b.*\b(bags?|inventory|shoppingrun|run|trip|purchases|shopping)\b"),
            (Artisan, @"\bartisan\b"),
            (Several, $@"{NotShopping}.*\b(shop|buy|plan|combine|merge|tick)\b.*\b((several|multiple|many|both|all|more than one)\b.*|\d+ (\w+ )?)\b(shoppinglist|lists|projects)\b|{NotShopping}.*\b(combine|merge)\b.*\b(shoppinglist|lists|projects)\b"),
            (Quality, $@"{NotShopping}(?!.*\b(soils?|seeds?)\b).*\b(hq|nq|(high|normal) quality)\b"),
            (PayWith, $@"{NotShopping}.*\b(pay|buy|shop|use|spend)\b.*\b(poetics|mathematics|tomestones?|scrips?|seals?|gemstones?|currency|currencies)\b"),
            (AddItem, $@"{NotShopping}.*\b(add|put)\b.+\b(to|on|onto|in) (a |my |the |our )?(own )?(shoppinglist|lists?)\b"),
            (RemoveItem, $@"{NotShopping}.*\b(remove|delete|take|clear|get rid of)\b.+\b(from|off|on) (a |my |the |our )?(own )?(shoppinglist|lists?)\b"),
            (EditList, $@"{NotShopping}.*\b(rename|delete|remove|get rid of|change the name of) (a |an |my |the |our |old |this )*(shoppinglist|lists?)\b"),
            (Bought, $@"{NotShopping}(?!.*\b(chores?|entry|entries|bids?)\b).*(\b(mark|set|tick|check|cross)\b.*\b(bought|purchased|owned)\b|\b(tick|cross|check) (off )?.*\b(items?|shoppinglist|list)\b)"),
            (CopyList, $@"{NotShopping}.*\b(copy|export|share|send)\b.*\b(shoppinglist|lists?)\b"),
            (Refresh, @"\b(refresh|update|reload|renew)\b.*\bprices?\b"),
            (Drops, @"^(?!.*\b(turn|off|disable|mute)\b).*(\bprices? (drops?|alerts?|falls?)\b|\b(alert|alerts|notified|told)\b.*\b(cheaper|price)\b)"),
            (Continue, $@"{NotShopping}.*\b(continue|resume|restart|carry on|go on|pick up|retry|redo|finish)\b.*\b(run|trip|shopping)\b"),
            (Stop, $@"{NotShopping}.*\b(stop|pause|cancel|end|abort|quit|interrupt)\b.*\b(run|trip|shopping)\b"),
            (Past, $@"^(?!show me (?!how)){NotShopping}.*\b(past|previous|old|older|earlier) (shopping )?(runs?|trips?)\b|\b(shopping|run|trip) (history|reports?)\b|\bhistory of\b.*\b(shopping|runs|trips)\b"),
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

    private static readonly HashSet<string> OfShopping = [Stop, Continue, Past, Skip, Stay, Several, Quality, PayWith, AddItem, RemoveItem, Bought, EditList, Artisan, CopyList, Refresh, Drops, Retainers];

    /// <summary>Tells whether it's about shopping, where "Can I" and "Where do I" ask for the steps as well.</summary>
    /// <param name="guide">What <see cref="Of"/> found.</param>
    public static bool IsShopping(string guide) => OfShopping.Contains(guide);

    /// <summary>Finds what the player wants to know how to do, or gives null.</summary>
    /// <param name="text">The question in small letters, without punctuation.</param>
    public static string? Of(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Array.Find(All, a => a.Asks.IsMatch(text)).Name;
    }
}
