using System.Text.RegularExpressions;

namespace EstateKeeper.Core.Asking;

/// <summary>
/// The questions Renomaly listed for Caretaker on 2026-12-29: about gil, moving, seeds, furnishings, merchants, chores and
/// the plugin itself, and the two things it does at once, switching jobs and changing its size.
/// </summary>
public sealed partial class QuestionReader
{
    /// <summary>What <see cref="AskTopic.Resize"/> wants, in <see cref="Asked.Rest"/>.</summary>
    public const string Larger = "larger", Smaller = "smaller", Largest = "largest", Smallest = "smallest", UsualSize = "usual", HowToResize = "how";

    private const string Things = "furniture|furnishings?|housing items?|things|stuff|items?|everything|pieces?|decorations?|belongings";

    // What players call the jobs besides their names and three letters.
    private static readonly Dictionary<string, string> JobNicknames = new(StringComparer.Ordinal)
    {
        ["pally"] = "PLD", ["paly"] = "PLD", ["dk"] = "DRK", ["darkknight"] = "DRK", ["gunbreaker"] = "GNB", ["whitemage"] = "WHM", ["scholar"] = "SCH", ["astro"] = "AST", ["astrologist"] = "AST",
        ["mnk"] = "MNK", ["dragoon"] = "DRG", ["samurai"] = "SAM", ["blackmage"] = "BLM", ["redmage"] = "RDM", ["bluemage"] = "BLU", ["picto"] = "PCT", ["pictomancer"] = "PCT", ["machinist"] = "MCH", ["dnc"] = "DNC",
        ["cook"] = "CUL", ["chef"] = "CUL", ["culinarian"] = "CUL", ["carp"] = "CRP", ["smith"] = "BSM", ["armourer"] = "ARM", ["goldsmith"] = "GSM", ["leatherworker"] = "LTW", ["tailor"] = "WVR", ["alch"] = "ALC", ["fisherman"] = "FSH",
        ["beast master"] = "BST", ["beastmaster"] = "BST",
    };

    // Only long names are put right when a letter is wrong: a short one is too near to other words.
    private static IEnumerable<string> LongJobNames(IReadOnlyList<AskJob> jobs) =>
        jobs.SelectMany(j => AskWords.Of(j.Name)).Where(w => w.Length >= 7 && !AskWords.Knows(w));

    /// <summary>Tells whether the player wants to play another job. Three letters are enough: "smn".</summary>
    private bool Job(AskWords w, ref Asked q)
    {
        if (names.Jobs.Count == 0 || w.All.Count > 12)
        {
            return false;
        }

        foreach (var text in w.Typed == w.Text ? [w.Text] : new[] { w.Typed, w.Text })
        {
            var bare = JobEnd().Replace(JobStart().Replace(text, string.Empty), string.Empty);
            var named = JobVerb().Replace(bare, string.Empty);
            if (JobCalled(named.Trim()) is { } job)
            {
                q = q with { Job = job.Id };
                return true;
            }
        }

        return w.Says(@"^(please |can you |could you |will you |would you |i (want|would like|need) to |let me )*(switch|change|swap)( my| me)?( to)?( a| another| other| different)?( different| other)? (job|jobs|class|classes|gear ?sets?)( for me)?( please| now)*$")
            || w.Says(@"\b(what|which) (jobs?|class|classes|gear ?sets?) (do i have|have i|can i (switch|change|play|be)|can you (switch|change))\b|\bhow (do|can|to) (i |you )?(switch|change|swap)( my)? (jobs?|class|classes|gear ?sets?)\b|\b(can|could) you (switch|change|swap) (my )?(jobs?|class|classes|gear ?sets?)\b");
    }

    private AskJob? JobCalled(string name)
    {
        if (name.Length is < 2 or > 24)
        {
            return null;
        }

        var letters = JobNicknames.GetValueOrDefault(name) ?? name;
        return names.Jobs.FirstOrDefault(j => j.Short.Equals(letters, StringComparison.OrdinalIgnoreCase))
            ?? names.Jobs.FirstOrDefault(j => string.Join(' ', AskWords.Of(j.Name)) == name);
    }

    /// <summary>Tells what a question about EstateKeeper or about what the player has wants to know, or gives null.</summary>
    private AskTopic? Help(AskWords w, ref Asked q)
    {
        if (w.Says(@"\b(remind|notify|alert|warn|ping) me\b|\breminders?\b"))
        {
            return null;
        }

        var (crop, thing) = (q.Crops.Count > 0, w.Says(@"\b(this|that|it|these|those|them)\b"));
        if (Size(w, q) is { } size)
        {
            q = q with { Rest = size };
            return AskTopic.Resize;
        }

        // How something is done, and "import a layout" too: a file has to be picked for that.
        var steps = HelpGuide.Of(w.Text);
        if (crop && steps == HelpGuide.Limit)
        {
            steps = HelpGuide.PlanLimit;
        }

        if ((w.Says(@"\bhow (do|can|could|should|would|to|does|must)\b|\b(show|teach|tell|help|guide) me (how )?(to |with )?|\bwhere (do|can) i (import|paste|make|create|add|set|turn)\b|^(please |i want to |i would like to |let us |lets )*(import|paste|set ?up|(set|limit|cap)\b.*\b(limit|cap|spend|spending))\b|^(can|could) (i|you) (import|paste|set up|(set|limit|cap)\b.*\b(limit|cap|spend|spending))\b|^is there (a|any)\b.*\b(limit|cap)\b")
                || (steps is not null && HelpGuide.IsShopping(steps) && (w.Says(@"^(so |and |but |please )*((can|could|may) i|where (can|do) i)\b|^(please )?(stop|pause|cancel|continue|resume) ((the|my|this|a) )?(shopping )?(run|trip)( please| now)?$")
                    || (steps is not (HelpGuide.AddItem or HelpGuide.Quality or HelpGuide.PayWith) && w.Says(@"^(so |and |but |please )*(can|could) you\b")))))
            && steps is { } guide && !(crop && guide is HelpGuide.Plan))
        {
            q = q with { Guide = guide };
            return AskTopic.HowTo;
        }

        if (w.Says(@"\b(what|explain|meaning)\b.*\b(symbols?|icons?|signs?|badges?|emblems?|little pictures?)\b.*\b(mean|means|for|stand|is that|is this|are those|are these)?\b") && !w.Has("plot", "setting", "change"))
        {
            return AskTopic.Symbols;
        }

        if (Colour(w, q) is { } colour)
        {
            q = q with { Rest = colour };
            return AskTopic.Colours;
        }

        if (w.Says(@"\b(change|customi[sz]e|pick|choose|switch|alter|swap|edit|turn off|disable)\b.*\b(your|caretaker s|caretakers|his) (\w+ )?(appearance|looks?|outfits?|clothes|costumes?|skin|style|scarf|wardrobe)\b|\b(what|which|how many) (outfits|costumes|clothes) (do|can|have)\b.*\byou\b|\b(can|could) you (dress up|change clothes|wear something (else|different))\b"))
        {
            return AskTopic.Appearance;
        }

        if (w.Says(@"\bchores?\b") && !w.Says(@"\b(add|make|create|delete|remove|turn|stop)\b"))
        {
            return w.Says(@"\b(automatic|automatically|by (yourself|itself|themselves|themself)|track|tracks|tracked|tracking|tick|ticks|ticked|detect|recogni[sz]e|for me)\b") ? AskTopic.ChoresTracked : AskTopic.ChoresLeft;
        }

        return Money(w, q) ?? ((q.Purse && w.Says(@"\bhow (much|many|rich|wealthy)\b")) || (q.Sizes.Count > 0 && w.Says(@"\b(gil|money) (do|would|will|should) i need\b")) ? (AskTopic?)AskTopic.Goal : null) ?? Furnishings(w, thing, ref q) ?? Growing(w, crop, thing);
    }

    private static string? Size(AskWords w, Asked q)
    {
        if (w.Says(@"\b(window|text|font|letters|button|icons?|plots?|house|home|patch|garden|bed|miniwindow|page|cards?|rows?|bubble|yard|entries|sound|picture|room|field|goal|budget|chance|number)\b") || q.Districts.Count > 0)
        {
            return null;
        }

        var you = w.Says(@"\b(you|your|yourself|caretaker|him|his)\b");
        if (w.Says(@"\bhow\b.*\b(resize|rescale|scale|(make|get|turn) (you|him|caretaker)\b.*\b(bigger|smaller|larger|tiny|small|big|large|shorter|taller)|change (your|his|caretaker s|caretakers) size)\b|\b(can|could|may) (i|you be|you)( also| even)? (resize|rescale|scale|be resized|change your size|resized)\b"))
        {
            return HowToResize;
        }

        if (w.Says(@"^(please )?(resize|rescale|scale)( you| yourself| caretaker| him)?( please)?$"))
        {
            return HowToResize;
        }

        // A few words without a subject can only be about the one they're said to.
        var few = w.All.Count <= 4 && w.Says(@"^(a |please |bit |little |much |even |way |be |get |go |grow |make it |now |still )*(bigger|larger|smaller|taller|shorter|tinier|grow|shrink|normal size|usual size|original size|default size|regular size)\b");
        if (!you && !few)
        {
            return null;
        }

        if (Percent().Match(q.Text) is { Success: true } percent && w.Says(@"\b(size|make|be|resize|scale|get|go|grow|shrink)\b"))
        {
            return percent.Groups[1].Value;
        }

        if (w.Says(@"\b(normal|usual|original|default|regular|standard|old|first) size\b|\breset (your|his|the) size\b|\bback to (normal|your (normal |usual |old )?size)\b"))
        {
            return UsualSize;
        }

        if (w.Says(@"\b(as|so) (big|large|tall|huge) as (you can|possible|it gets)|\b(be|make|get|turn)\b.*\b(biggest|largest|huge|giant|gigantic|enormous|maximum)\b|\bfull size\b"))
        {
            return Largest;
        }

        if (w.Says(@"\b(as|so) (small|little|tiny) as (you can|possible|it gets)|\b(be|make|get|turn)\b.*\b(smallest|tiniest|minimum)\b"))
        {
            return Smallest;
        }

        // "You're too big" wants it smaller.
        if (w.Says(@"\b(too|a bit|a little|way too|rather|quite|so) (\w+ )?(big|large|tall|huge)\b"))
        {
            return Smaller;
        }

        if (w.Says(@"\b(too|a bit|a little|way too|rather|quite) (\w+ )?(small|tiny|little)\b"))
        {
            return Larger;
        }

        return w.Says(@"\b(bigger|larger|taller|grow|huge)\b") && !w.Says(@"\b(grow up|you grow)\b") ? Larger
            : w.Says(@"\b(smaller|shorter|tinier|tiny|shrink)\b") ? Smaller
            : w.Says(@"\b(make|be|get|turn)\b.*\b(big|large)\b") ? Larger
            : w.Says(@"\b(make|be|get|turn)\b.*\b(small|little|mini)\b") ? Smaller
            : null;
    }

    private static string? Colour(AskWords w, Asked q)
    {
        if (w.Has("dye") || w.Says(@"\b(dyes?|dyed|paint|walls?|curtains?|setting|theme|favou?rite)\b"))
        {
            return null;
        }

        if (w.Says(@"\bwhat\b.*\bcolou?rs?\b.*\b(mean|means|stand|for|about)\b|\bexplain (the |these |your |all )?colou?rs\b|\bcolou?rs? (mean|means|meaning)\b"))
        {
            return string.Empty;
        }

        // What's wrong with a purple crop is about the crop. The Gysahl Greens aren't meant by "green".
        if (w.Says(@"\b(plants?|crops?|flowers?|growing)\b") || ColourAsked().Match(w.Text) is not { Success: true } match)
        {
            return null;
        }

        var colour = match.Groups["c"].Success ? match.Groups["c"].Value : match.Groups["d"].Value;
        return q.Crops.Count > 0 && colour is not ("orange" or "green" or "red") ? null : colour;
    }

    private static AskTopic? Money(AskWords w, Asked q)
    {
        if (w.Says(@"\b(gil|money|much|deposits?)\b") && w.Says(@"\b(lottery|lotteries|lotto|placards?|bids?|entries|deposits?)\b") && w.Says(@"\b(tied|locked|stuck|sitting|invested|held|bound|on deposit|deposited|in deposits?|in (the |all )?(lottery|lotteries|placards?|bids?|entries)|at (the )?placards?)\b")
            && !w.Says(@"\b(need|cost|costs|price|enough|back|lose)\b"))
        {
            return AskTopic.GilInLottery;
        }

        if (w.Says(@"\brelocat\w*\b|\b(moving|move) (house|home|costs?|to|would|will|out|my house|our house|my home)\b|\b(cost|costs|price|expensive|pay|paying)\b.*\b(moving|move)\b|^(cost|price) of moving\b")
            && w.Says(@"\b(costs?|price|how much|expensive|pay|cheap)\b") && !w.Says(@"\b(patch|garden|furniture|furnishings?|items?|things|window|crops?|button)\b"))
        {
            return AskTopic.MovingCost;
        }

        return w.Says(@"\b(other|another|different|change|changing|switch|switching|visit|visiting|leave|leaving|travel\w*|across|hop|hopping)\b.*\b(data ?(cent(re|er)s?)|dcs?|region)\b") && w.Says(@"\b(worth|cheaper|cheapest|save|saves|should|pays?|better|good|idea|bother|less)\b") && q.Crops.Count == 0 ? AskTopic.DataCentres : null;
    }

    private AskTopic? Furnishings(AskWords w, bool thing, ref Asked q)
    {
        if (!w.Says(@"\bwhy\b") && LastRunAsked().IsMatch(w.Text))
        {
            return AskTopic.LastRun;
        }

        // Which retainer has it, and what the retainers have.
        if (RetainerHas().Match(w.Typed) is { Success: true } has)
        {
            q = q with { Rest = Named(q.Text, has.Groups["x"].Value) };
            return AskTopic.WithRetainers;
        }

        if (OwnThings().IsMatch(w.Typed))
        {
            q = q with { Rest = string.Empty };
            return AskTopic.Owned;
        }

        if (WherePut().Match(w.Typed) is { Success: true } put && put.Groups["x"].Value is { Length: > 2 } mine && !NamesCrop(mine) && !AskWords.Means(mine, "house", "home", "garden", "plot", "gil", "this", "setting"))
        {
            q = q with { Rest = Named(q.Text, mine) };
            return AskTopic.Owned;
        }

        foreach (var (ask, topic) in ((Regex, AskTopic)[])[(MerchantSells(), AskTopic.FromMerchant), (CheapestPlace(), AskTopic.Price)])
        {
            // The seeds and soils of a garden have answers of their own.
            if (ask.Match(w.Typed) is { Success: true } match && !NamesCrop(match.Groups["x"].Value) && !AskWords.Means(match.Groups["x"].Value, "house", "home", "plot", "seed", "soil", "patch", "pot", "fertiliser"))
            {
                q = q with { Rest = Named(q.Text, match.Groups["x"].Value), This = q.This || thing };
                return topic;
            }
        }

        return null;
    }

    // "Leave" isn't about tea leaves, so only the thing itself is looked at.
    private bool NamesCrop(string thing) => CropsIn(AskWords.Of(thing, nameWords), []).Length > 0;

    private static AskTopic? Growing(AskWords w, bool crop, bool thing)
    {
        if (!w.Has("cross", "growplan") && w.Says(@"\b(what|which)\b.*\b(can|could|should) i (grow|plant|make|do)\b.*\b(seeds?|what)\b.*\b(have|own|got|bags?|inventory)\b|\b(what|which) seeds ((do|have) i( already)? (have|own|got)|are in my)\b|\b(what|which) seeds have i\b|\b(do|have) i (have|got) (any )?seeds\b|\bwhat can i (grow|plant) (with|from) my seeds\b|^my seeds$")
            && !crop)
        {
            return AskTopic.SeedsHeld;
        }

        if (!crop && !thing)
        {
            return null;
        }

        if (w.Says(@"^(so |and |but )*(can|could|will|do|does|is it possible|may|would)\b.*\b(grow|plant|raise|farm)\b.*\b(apartment|apartments|flat|chambers?|private room|indoors?|inside|without a (house|garden|yard))\b"))
        {
            return AskTopic.InApartment;
        }

        return w.Says(@"\b(cheap|cheapest|cheaply|cheaper|least (gil|money|expensive))\b") && w.Says(@"\b(grow|plant|farm|raise|produce|get|obtain|come by)\b") && !w.Has("seed", "soil", "plot") && !w.Says(@"\bor\b") && (crop || w.Says(@"\b(grow|plant|farm|raise)\b")) ? AskTopic.CheapestGrow : null;
    }

    // "This" is what was spoken of before.
    private static Asked This(Asked asked, Asked? before)
    {
        if (before is null)
        {
            return asked;
        }

        // "How much is it?" after a furnishing.
        var item = before is { Rest.Length: > 0, Topic: AskTopic.Price or AskTopic.Owned or AskTopic.AddToList or AskTopic.FromMerchant or AskTopic.WithRetainers };
        if (item && asked.Topic is (AskTopic.Unknown or AskTopic.Foreign or AskTopic.Chat or AskTopic.Price) && ItsPrice().IsMatch(asked.Text))
        {
            return new Asked(AskTopic.Price, asked.Text) { Rest = before.Rest, This = true };
        }

        if (asked is { Crops.Count: 0, Topic: AskTopic.InApartment or AskTopic.CheapestGrow } && (before.Crops.Count > 0 ? before.Crops : before.Meant) is { Count: > 0 } crops)
        {
            return asked with { Crops = crops };
        }

        return asked is { Rest.Length: 0, Topic: AskTopic.FromMerchant or AskTopic.Price or AskTopic.DataCentres } && (asked.This || asked.Topic == AskTopic.DataCentres) && item
            ? asked with { Rest = before.Rest, This = true } : asked;
    }

    // A name as the player wrote it, or nothing when it's only "this" or "my furniture".
    private static string Named(string text, string typed)
    {
        var name = Belongs().Replace(typed.Trim(), string.Empty);
        if (name.Length < 3 || NoName().IsMatch(name))
        {
            return string.Empty;
        }

        // The apostrophe of "Queen's" is a space in what was read.
        var written = Regex.Match(text, string.Join(@"[^\p{L}\p{N}]*", name.Split(' ').Select(Regex.Escape)), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return written.Success ? written.Value : name;
    }

    [GeneratedRegex(@"^(?:(?:hey|hi|ok|okay|please|caretaker|now|quick|quickly|and|so|just) )*(?:(?:can|could|would|will) you (?:please )?|(?:can|may|could) i (?:please )?|i (?:want|need|would like|have|would love) to |i wanna |let us |lets |let me |time to |back )?", RegexOptions.CultureInvariant)]
    private static partial Regex JobStart();

    [GeneratedRegex(@"^(?:(?:switch|change|swap|go|turn|put|get|equip|become|be|play|use|make|set|jump|swap)(?: me| my)?(?: (?:job|jobs|class|gear ?sets?|gear))?(?: back)?(?: over)?(?: (?:to|into|in|on|as|onto))?|to|as)(?: (?:my|a|an|the))? ", RegexOptions.CultureInvariant)]
    private static partial Regex JobVerb();

    [GeneratedRegex(@"(?: (?:job|class|gear|gear ?set|set|mode|now|please|pls|thanks|caretaker|again|for me))+$", RegexOptions.CultureInvariant)]
    private static partial Regex JobEnd();

    [GeneratedRegex(@"(?<!\d)(\d{2,3}) ?(?:%|percent)", RegexOptions.CultureInvariant)]
    private static partial Regex Percent();

    [GeneratedRegex(@"\b(?:why|what)\b.*\b(?:is|are|does|do|did|has|turned|s)\b.*\b(?<c>orange|green|blue|red|gold|golden|yellow|purple|lilac|violet|gr[ae]y)\b(?: (?:mean|means|for|here|now|plots?|numbers?|rows?|words?|dots?|lines?|text|colour|color))*$|\bmeaning of (?<d>orange|green|blue|red|gold|golden|yellow|purple|lilac|violet|gr[ae]y)\b", RegexOptions.CultureInvariant)]
    private static partial Regex ColourAsked();

    [GeneratedRegex(@"\b(?:last|latest|previous|recent) (?:shopping|shopping ?list)? ?(?:run|trip|round|shop|shopping)\b(?!s)|\bhow did (?:the |my |our )?(?:last )?(?:shopping|shopping run|shopping trip|run) go\b|\bwhat did (?:you|the run|i|we) (?:buy|get|bring)( me)? (?:last|on the last|in the last)\b", RegexOptions.CultureInvariant)]
    private static partial Regex LastRunAsked();

    [GeneratedRegex(@"\b(?:which|what|who|whose|one) (?:(?:one )?of (?:my )?)?retainers? (?:has|have|holds?|keeps?|carr(?:y|ies)|is holding|is keeping|got|has got|is carrying)(?: got)? (?<x>.+?)$|\bwhat (?:do|does|are|have) (?:my |the )?retainers? (?:have|got|hold|holding|keep|keeping|carry|carrying)(?<x>)\b|\b(?:furniture|furnishings|items) (?:with|on) (?:my )?retainers?(?<x>)$", RegexOptions.CultureInvariant)]
    private static partial Regex RetainerHas();

    [GeneratedRegex(@"^(?:please |so |and )*(?:what|which|how (?:much|many)) (?:of the )?(?:furniture|furnishings?|housing items?|decorations?) (?:do|have|did) i (?:own|have|got|already have|already own)(?: got)?$|^(?:show me |list |see )?(?:all )?(?:of )?my (?:furniture|furnishings)$|^(?:show me |list )?(?:everything|all) (?:that )?i own$", RegexOptions.CultureInvariant)]
    private static partial Regex OwnThings();

    [GeneratedRegex(@"\bwhere (?:did|do|have|had) i (?:last )?(?:put|leave|left|place|placed|store|stored|keep|kept|hide|hidden|lose|lost|stash|see|seen)(?: down| away)? (?<x>.+?)(?: down| away| again| last)?$", RegexOptions.CultureInvariant)]
    private static partial Regex WherePut();

    [GeneratedRegex(@"^(?:so |and |but )*(?:can|could|may) (?:i|you|we) (?:also |just |still )?(?:buy|get|purchase) (?<x>.+?) (?:from|at|off|with) (?:an? |the |any |some )?(?:npc|merchant|vendor)s?$|^(?:so |and |but )*(?:does|do|will) (?:an? |any |the |some )?(?:npc|merchant|vendor)s? (?:also |even )?(?:sell|have) (?<x>.+?)$|^(?:is|are) (?<x>.+?) (?:sold|available|for sale) (?:by|from|at|with) (?:an? |the |any |some )?(?:npc|merchant|vendor)s?$|^(?:(?:which|what|where is the|where are the) (?:npc|merchant|vendor)s? (?:sells?|that sells?|who sells?|for)|who sells) (?<x>.+?)$", RegexOptions.CultureInvariant)]
    private static partial Regex MerchantSells();

    [GeneratedRegex(@"\b(?:cheapest|best) (?:place|world|server|spot|market ?board|marketboard) (?:to (?:buy|get|find)|for|to purchase) (?<x>.+?)$|^where (?:can|do|should) i (?:buy|get|find) (?<x>.+?) (?:the )?cheap(?:est|er|ly)?$|^where is (?<x>.+?) (?:the )?cheapest$|^how much (?:is|are|does|do|would) (?<x>this|that|these|those)(?: one| ones| item| furnishing| piece)?(?: cost)?$|^where (?:can|do) i (?:buy|get) (?<x>this|that|these|those)(?: one| item)?$", RegexOptions.CultureInvariant)]
    private static partial Regex CheapestPlace();

    [GeneratedRegex(@"^\s*(?:and |so )?(?:how much (?:is|are|does|do) (?:it|they|one|them)(?: cost| worth)?|what (?:does|do) (?:it|they|one) cost|what(?:'s| is| are) (?:it|they|one) worth)[\s?.!]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ItsPrice();

    [GeneratedRegex(@"^(?:(?:my|the|a|an|some|any|of|all|that|those|our|one) )+", RegexOptions.CultureInvariant)]
    private static partial Regex Belongs();

    [GeneratedRegex(@$"^(?:{Things}|this|that|it|them|these|those|one|ones|this (?:item|one|piece|thing|furnishing))$", RegexOptions.CultureInvariant)]
    private static partial Regex NoName();
}
