using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace EstateKeeper.Core.Asking;

/// <summary>
/// The words of a question, and what they mean here: "ripe", "done" and "ready" are all the same to a gardener. A word that's
/// nearly one of the known ones counts as it, so a typing mistake doesn't matter.
/// </summary>
internal sealed partial class AskWords
{
    // What a word means, and the words that mean it. A word can mean more than one thing.
    private const string Meanings = """
        ready: ready ripe done finish finished harvestable mature matured fully pickable
        harvest: harvest harvested harvesting harvests collect pick picked reap yield yielded
        when: when whens
        long: long longer soon quick quickly fast
        until: until till til before remaining countdown left
        how: how hows
        what: what whats wat wut which
        where: where wheres
        why: why
        who: who whos
        can: can could may possible able allowed
        should: should ought shall
        want: want wanna wish need require like
        need: need needs needed require requires required missing must
        have: have has got own owned possess
        water: water watered watering waters tend tended tending thirsty wilt wilting wilts wilted dry dying die dies dead purple withered
        grow: grow growing grown grows growth raise cultivate farm
        plant: plant planted planting plants sow sown
        cross: cross crosses crossed crossing crossbreed crossbreeding crossbred breed breeding intercross intercrossing hybrid pair partner beside combine mix
        growplan: growplan growplans plan plans planned
        seed: seed seeds
        soil: soil soils topsoil dirt shroud thanalan noscean potting
        fertiliser: fertiliser fertilizer fertilise fertilize fertilising fertilizing fertilised fertilized fishmeal manure
        patch: patch patches bed beds planter planters
        pot: pot pots flowerpot flowerpots
        flower: flower flowers
        garden: garden gardens gardening gardener yard crop crops veg vegetable vegetables plants greenhouse
        empty: empty unused spare bare vacant unplanted
        free: free available
        plot: plot plots placard placards land
        house: house houses mansion mansions cottage cottages housing
        home: home homes estate estates chambers
        apartment: apartment apartments flat room
        company: fc fcs company companies
        personal: personal private individual myself
        sale: sale sales buyable
        entry: entry entries bid bids bidder bidders bidding applicant applicants applied people competition competitors tickets ticket
        few: few fewest least quiet quietest lowest unpopular
        lottery: lottery lotteries lotto raffle draw cycle
        close: close closes closed closing end ends ending deadline over
        open: open opens opening start starts begin begins starting reopen
        result: result results outcome outcomes announced announcement drawn
        won: won win winning winner winners wins
        lost: lost lose loses losing
        chance: chance chances odds probability likely likelihood percent percentage odd
        enter: enter entered entering apply participate
        price: price prices cost costs worth value expensive charge
        sell: sell sells selling sold profit profitable profits money
        cheap: cheap cheapest cheaper lowest inexpensive affordable
        best: best top good better recommend recommended recommendation recommendations suggest suggestion suggestions ideal favourite favorite
        small: small smalls
        medium: medium mediums med
        large: large larges big biggest
        watch: watch watching watched track tracking follow star bookmark
        watchlist: watchlist watchlists
        remind: remind reminder reminders reminded notify notification notifications alert alerts ping warn popup popups
        tell: tell know
        add: add put
        list: list lists wishlist wishlists shoppinglist
        buy: buy buying purchase purchased order bought
        get: get obtain acquire make produce receive
        shop: shop shopping shops trip
        visit: visit visits visited demolish demolished demolition demo autodemo reclaimed repossessed inactive
        travel: travel teleport tp go take bring port
        show: show list find see display view search give look
        setting: setting settings option options configure config preferences
        change: change turn switch enable disable toggle mute unmute adjust customise customize hide move resize
        off: off on
        goal: goal goals saving savings save saved budget target
        gil: gil money funds
        now: now today tonight next currently atm immediately first urgent
        todo: todo task tasks chores chore attention missed urgent
        district: mist goblet gob shirogane shiro empyreum lavenderbeds ishgard
        week: week weekly tomorrow weekend
        fix: work works working mean means explain explained explanation understand
        help: help guide tutorial beginner newbie
        tour: tour
        refund: refund refunded refunds back deposit
        claim: claim claims claimed claiming collect
        often: often frequently times every twice again many
        furnish: furnish furnishing furnishings furniture decorate decorating decoration decorations project projects
        item: item items
        this: this it that them those these
        my: my mine our i im ive we
        hello: hello hi hey heya hiya howdy greetings yo
        thanks: thanks thank thankyou ty thx cheers awesome great nice cool perfect love cute adorable brilliant amazing wonderful
        bye: bye goodbye cya farewell later goodnight
        you: you your yourself u caretaker
        keep: keep constantly continuously nonstop always forever endless endlessly
        last: last lately recently ago already history past earlier previous
        progress: progress status doing far
        many: many number count total
        enough: enough afford
        estatekeeper: estatekeeper plugin window addressbook miniwindow button colour color colours colors sound sounds dalamud lifestream paissa paissadb paissahouse universalis artisan vnavmesh ward wards discord teamcraft retainer retainers marketboard visitor visitors placard layout makeplace
        """;

    // Words that say nothing about the subject. They are known, so nothing is mistaken for a typing mistake.
    private const string Plain = """
        a an the of in on at to for from with without and or but not no nor so if then than as by into onto up down out about around over under more less most
        am is are was were be been being do does did doing will would might there here other another else some any anything something nothing everything every all both
        each one ones me us he she they his her their its please pls just only really very too also still yet even much maybe whether per via vs between during after since
        fewer below above least max maximum min minimum exactly right okay ok yes yeah nope sure hmm well actually currently kind type sort thing things stuff way ways
        time times day days hour hours hrs minute minutes min mins month months year years date dates oclock noon midday midnight afternoon tonight fifteen twenty thirty forty fifty ninety couple
        january february march april june july august september october november december sept daily morning evening night monday tuesday wednesday thursday friday saturday sunday
        million millions mil mill thousand k m gil number new news old same different current first second third two three four five six seven eight nine ten eleven twelve
        world worlds server servers data centre center region character characters alt alts account name names person player players people friend friends member members
        happen happens happened going goes come comes came put use uses used using try let lets see seen say says said think ask question answer quick quickly
        long wide tall high low full half part piece pieces set gets getting gotten give gives given gave take takes taken took makes made making needs left
        weather dinner lunch food sleep dungeon raid duty boss class job glamour mount minion quest recipe level story game play song music movie joke politics
        wall walls floor floors roof lamp table chair window rug door bench tree lantern wood stone glade oak mahogany rustic manor oriental round square
        stop loft grade must mint shop post cost lost light right night sight dinner stand band land hand mind kind find bind window cat dog fat thinner winter dragon later matter better letter father mother brother sister water weather wetter whether
        """;

    private static readonly Dictionary<string, string[]> Known = Read();
    private static readonly HashSet<string> Common = [.. Plain.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)];

    // Several words that mean one thing, in front of everything else.
    private static readonly (Regex Of, string Is)[] Phrases =
    [
        .. new (string, string)[]
        {
            (@"\bwhat'?s\b", "what is"), (@"\bhow'?s\b", "how is"), (@"\bwhere'?s\b", "where is"), (@"\bwhen'?s\b", "when is"), (@"\bwho'?s\b", "who is"),
            (@"\bi'?m\b", "i am"), (@"\bi'?ve\b", "i have"), (@"\bi'?d\b", "i would"), (@"\bi'?ll\b", "i will"), (@"n'?t\b(?<=\b(?:do|does|did|ca|is|are|wo|was|have|has|should|could|would)n'?t)", " not"),
            (@"\bcan ?not\b", "can not"), (@"\bfish ?meal\b", "fishmeal"), (@"\bfree compan(y|ies)\b", "fc"), (@"\blavender ?beds?\b", "lavenderbeds"), (@"\blb\b", "lavenderbeds"),
            (@"\bmarket ?boards?\b|\bmb\b", "marketboard"), (@"\baddress ?book\b", "addressbook"), (@"\bwatch ?list\b", "watchlist"), (@"\bshopping ?lists?\b", "shoppinglist"),
            (@"(?<=\b\d{1,2}):(?=\d\d\b|\d\d ?[ap]\.?m\b)", "."), (@"\b([ap])\.m\b\.?|(?<=\d)([ap])\.m\b\.?", "$1$2m"), (@"\bo'? ?clock\b", "oclock"),
            (@"\bto[- ]do\b(?= (list|now|today|next|$))", "todo"), (@"\bgrow(ing)? plans?\b", "growplan"), (@"\bcross[- ]?(breed(ing)?|bred)\b", "crossbreed"), (@"\binter[- ]?cross\b", "intercross"),
            (@"\bpop[- ]?ups?\b", "popup"), (@"\bmini ?window\b", "miniwindow"), (@"\bnext to\b", "beside"), (@"\balong ?side\b", "beside"), (@"\bshow me (around|the ropes)\b", "tour"),
            (@"\blog ?in\b", "login"), (@"\bflower ?pots?\b", "flowerpot"), (@"\bout ?door\b", "outdoor"), (@"\bbid on\b", "enter"), (@"\bput in a bid\b", "enter"), (@"\bput (up )?for sale\b", "for sale"),
            (@"\bold ?world\b", "oldworld"), (@"\bla noscean\b", "lanoscean"), (@"\bala mhigan\b", "alamhigan"), (@"\bright now\b", "now"), (@"\bmake ?place\b", "makeplace"),
        }.Select(p => (new Regex(p.Item1, RegexOptions.CultureInvariant), p.Item2)),
    ];

    private static readonly string[] Spelled = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve"];

    private readonly HashSet<string> means = new(StringComparer.Ordinal);

    private AskWords(string text, string typed, IReadOnlyList<string> all)
    {
        Text = text;
        Typed = typed;
        All = all;
        foreach (var word in all)
        {
            foreach (var meaning in Known.GetValueOrDefault(word, []))
            {
                means.Add(meaning);
            }
        }
    }

    /// <summary>Gets the whole question, in small letters and with its typing mistakes corrected.</summary>
    public string Text { get; }

    /// <summary>Gets the same without the corrections, for names that only the game knows.</summary>
    public string Typed { get; }

    /// <summary>Gets its words.</summary>
    public IReadOnlyList<string> All { get; }

    /// <summary>Gets a value indicating whether any of its words has to do with what EstateKeeper knows.</summary>
    public bool Ours => means.Any(m => OurMeanings.Contains(m));

    private static readonly HashSet<string> OurMeanings =
    [
        "harvest", "water", "grow", "plant", "cross", "growplan", "seed", "soil", "fertiliser", "patch", "pot", "flower", "garden", "plot", "house", "home", "apartment", "company", "sale", "entry", "lottery",
        "result", "won", "district", "chance", "enter", "price", "sell", "watch", "watchlist", "remind", "list", "buy", "shop", "visit", "setting", "goal", "gil", "refund", "claim", "furnish", "item", "estatekeeper",
    ];

    /// <summary>Reads a question.</summary>
    /// <param name="text">What the player wrote.</param>
    /// <param name="names">Words that are names here: of crops and homes.</param>
    public static AskWords Of(string text, IReadOnlySet<string> names)
    {
        var plain = Simple(text);
        foreach (var (of, instead) in Phrases)
        {
            plain = of.Replace(plain, instead);
        }

        var typed = Loose().Replace(plain, " ").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string[] words = [.. typed.Select(w => Corrected(w, names))];
        return new AskWords(string.Join(' ', words), string.Join(' ', typed), words);
    }

    /// <summary>Whether a word with one of these meanings is in it.</summary>
    /// <param name="any">The meanings.</param>
    public bool Has(params ReadOnlySpan<string> any)
    {
        foreach (var meaning in any)
        {
            if (means.Contains(meaning))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether words with all of these meanings are in it.</summary>
    /// <param name="all">The meanings.</param>
    public bool HasAll(params ReadOnlySpan<string> all)
    {
        foreach (var meaning in all)
        {
            if (!means.Contains(meaning))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether it reads like this somewhere.</summary>
    /// <param name="pattern">The pattern, in small letters.</param>
    public bool Says(string pattern) => Regex.IsMatch(Text, pattern, RegexOptions.CultureInvariant);

    /// <summary>
    /// Takes words out of what the player wrote, and leaves the rest just as it was. The words are named by where they stand
    /// in <see cref="Text"/>, where a "9 a.m." is one word and "tomorow" has all its letters.
    /// </summary>
    /// <param name="written">What the player wrote.</param>
    /// <param name="out">The places in the text.</param>
    public string Without(string written, IReadOnlyList<(int From, int To)> @out)
    {
        ArgumentNullException.ThrowIfNull(written);
        ArgumentNullException.ThrowIfNull(@out);
        var typed = Typed.Split(' ');
        List<string> left = [.. written.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)];
        foreach (var (from, to) in @out)
        {
            // The same words as they were typed, and then as they were written, where they're split in another way.
            var (first, end) = (Text.AsSpan(0, from).Count(' '), Text.AsSpan(0, to).Count(' '));
            var said = Bare(string.Concat(typed.Skip(first).Take(end - first + 1)));
            var at = Enumerable.Range(0, left.Count).SelectMany(i => Enumerable.Range(1, Math.Min(end - first + 3, left.Count - i)).Select(n => (i, n)))
                .FirstOrDefault(r => Bare(string.Concat(left.Skip(r.i).Take(r.n))) == said && Bare(left[r.i]).Length > 0);
            if (at.n > 0)
            {
                left.RemoveRange(at.i, at.n);
            }
        }

        return string.Join(' ', left);

        static string Bare(string words) => string.Concat(Simple(words).Where(char.IsAsciiLetterOrDigit));
    }

    /// <summary>Whether a word means one of these.</summary>
    /// <param name="word">The word.</param>
    /// <param name="any">The meanings.</param>
    public static bool Means(string word, params ReadOnlySpan<string> any)
    {
        foreach (var meaning in Known.GetValueOrDefault(word, []))
        {
            if (any.Contains(meaning))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Gets everything a word can mean.</summary>
    /// <param name="word">The word.</param>
    public static IReadOnlyList<string> MeaningsOf(string word) => Known.GetValueOrDefault(word, []);

    /// <summary>Whether a word is a known one, so it isn't part of an item's name by itself.</summary>
    /// <param name="word">The word.</param>
    public static bool Knows(string word) => Known.ContainsKey(word) || Common.Contains(word);

    /// <summary>A name's words in small letters, without what doesn't matter when someone types it.</summary>
    /// <param name="name">The name.</param>
    public static string[] Of(string name)
    {
        var plain = Simple(name);
        foreach (var (of, instead) in Phrases)
        {
            plain = of.Replace(plain, instead);
        }

        return Loose().Replace(plain, " ").Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>A word without its plural: "onions" and "onion" are the same, and so are "berries" and "berry".</summary>
    /// <param name="word">The word.</param>
    public static string Single(string word) =>
        word.Length > 4 && word.EndsWith("ies", StringComparison.Ordinal) ? word[..^3] + "y"
        : word.Length > 4 && (word.EndsWith("oes", StringComparison.Ordinal) || word.EndsWith("shes", StringComparison.Ordinal) || word.EndsWith("ches", StringComparison.Ordinal)) ? word[..^2]
        : word.Length > 3 && word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal) ? word[..^1]
        : word;

    private static string Corrected(string word, IReadOnlySet<string> names)
    {
        if (Array.IndexOf(Spelled, word) is >= 2 and var number)
        {
            return number.ToString(CultureInfo.InvariantCulture);
        }

        if (word.Length < 4 || char.IsDigit(word[0]) || Knows(word) || names.Contains(Single(word)))
        {
            return word;
        }

        // The nearest known word that starts alike. One mistake in a short word, two in a long one. In a very short one only
        // a letter too many or too few or two that changed places: "loft" isn't "left".
        var most = word.Length >= 8 ? 2 : 1;
        var (best, found) = (most + 1, word);
        foreach (var known in names.Concat(Known.Keys))
        {
            if (Math.Abs(known.Length - word.Length) > most || known.Length < 4 || !(known[0] == word[0] || (known[0] == word[1] && known[1] == word[0])))
            {
                continue;
            }

            foreach (var form in (ReadOnlySpan<string>)[word, Single(word)])
            {
                var far = Distance(form, known, best);
                if (far < best && (form.Length >= 6 || form.Length != known.Length || form.Order().SequenceEqual(known.Order())))
                {
                    (best, found) = (far, known);
                }
            }
        }

        return found;
    }

    /// <summary>How many letters have to change, come, go or swap to turn one word into the other.</summary>
    private static int Distance(string one, string other, int limit)
    {
        if (Math.Abs(one.Length - other.Length) >= limit)
        {
            return limit;
        }

        var (before, last, now) = (new int[other.Length + 1], new int[other.Length + 1], new int[other.Length + 1]);
        for (var j = 0; j <= other.Length; j++)
        {
            last[j] = j;
        }

        for (var i = 1; i <= one.Length; i++)
        {
            now[0] = i;
            for (var j = 1; j <= other.Length; j++)
            {
                now[j] = Math.Min(Math.Min(now[j - 1], last[j]) + 1, last[j - 1] + (one[i - 1] == other[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && one[i - 1] == other[j - 2] && one[i - 2] == other[j - 1])
                {
                    now[j] = Math.Min(now[j], before[j - 2] + 1);
                }
            }

            (before, last, now) = (last, now, before);
        }

        return last[other.Length];
    }

    private static string Simple(string text)
    {
        StringBuilder plain = new(text.Length);
        foreach (var letter in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark)
            {
                plain.Append(letter is '’' or '‘' or '`' ? '\'' : char.ToLowerInvariant(letter));
            }
        }

        return plain.ToString();
    }

    private static Dictionary<string, string[]> Read()
    {
        Dictionary<string, List<string>> read = new(StringComparer.Ordinal);
        foreach (var line in Meanings.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var at = line.IndexOf(':', StringComparison.Ordinal);
            foreach (var word in line[(at + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!read.TryGetValue(word, out var means))
                {
                    read[word] = means = [];
                }

                means.Add(line[..at]);
            }
        }

        return read.ToDictionary(r => r.Key, r => r.Value.ToArray(), StringComparer.Ordinal);
    }

    // Everything but letters, figures and what's between figures.
    [GeneratedRegex(@"(?<!\d)[.,](?!\d)|(?<=\d)[.,](?!\d)|(?<!\d)[.,](?=\d)|'(?=s\b)|[^a-z0-9.,<\- ]|(?<![a-z0-9])-|-(?![a-z0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex Loose();
}
