using System.Globalization;
using System.Text.RegularExpressions;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Asking;

/// <summary>
/// Understands what the player asks Caretaker, on this computer and without the internet. It looks for what the question
/// names (crops, homes, plots, amounts) and for what it wants to know about them. The tests hold what it has to understand.
/// </summary>
public sealed partial class QuestionReader
{
    // "Onions" are Thavnairian Onions to a gardener, unless the player grows the other ones.
    private static readonly int[] Famous = [50, 65, 57, 45, 49, 44, 94, 42, 11];

    // Words in crops' names that many of them have, so one of them alone doesn't name a crop.
    private static readonly HashSet<string> Vague = ["lanoscean", "oldworld", "midland", "lowland", "coerthan", "alamhigan", "garlean", "red", "yellow", "purple", "royal", "wild", "sun", "blood", "pearl", "black", "honey", "star", "tea", "leaves", "leaf", "root", "bud", "fruit", "water", "fire", "ice", "wind", "earth", "sweet", "lily", "of", "the", "valley", "rose", "bean", "greens", "king", "queen", "knight", "prince", "cloud", "mirror"];

    // Words only EstateKeeper needs, so they aren't taken for a typing mistake: "paste" became "past".
    private static readonly string[] OwnWords = ["paste", "poetics", "tomestone", "tomestones", "scrip", "scrips", "refresh", "rename", "resume", "skip", "exclude", "avoid", "retry", "bought"];

    private readonly AskNames names;
    private readonly HashSet<string> nameWords;
    private readonly HashSet<string> settingWords;
    private readonly IReadOnlyList<(AskCrop Crop, string[] Words)> crops;
    private readonly IReadOnlyList<(AskHome Home, string[][] Names)> homes;

    private readonly IReadOnlyList<(AskProject Project, string[] Words)> projects;

    /// <summary>Initializes a new instance of the <see cref="QuestionReader"/> class.</summary>
    /// <param name="names">What questions can be about.</param>
    public QuestionReader(AskNames names)
    {
        ArgumentNullException.ThrowIfNull(names);
        this.names = names;
        crops = [.. names.Crops.Select(c => (c, AskWords.Of(c.Name).Select(AskWords.Single).ToArray()))];
        homes = [.. names.Homes.Select(h => (h, h.Names.Select(n => AskWords.Of(n)).Where(n => n.Length > 0).ToArray()))];
        projects = [.. names.Projects.Select(p => (p, AskWords.Of(p.Name))).Where(p => p.Item2.Length > 0)];
        settingWords = [.. names.Settings.Where(w => w.Length > 3 && !AskWords.Knows(w))];
        nameWords = [.. crops.SelectMany(c => c.Words).Where(w => w.Length > 3), .. homes.SelectMany(h => h.Names).SelectMany(n => n).Where(w => w.Length > 3), .. projects.SelectMany(p => p.Words).Where(w => w.Length > 3 && !AskWords.Knows(w)), .. LongJobNames(names.Jobs), .. OwnWords];
    }

    /// <summary>
    /// Reads a few made-up questions, so that what every question needs is there before the player asks the first one: the
    /// first took about 170 ms, and any after it a few. It keeps nothing of them, and can run on any thread.
    /// </summary>
    public static void Practise()
    {
        var reader = new QuestionReader(new AskNames([], []));
        foreach (var question in (string[])["What should I do now?", "How do I import a layout?", "Show me plots with fewer than 3 entries", "Hello there"])
        {
            reader.Read(question);
        }
    }

    /// <summary>Gets what questions can be about.</summary>
    public AskNames Names => names;

    /// <summary>Reads a question.</summary>
    /// <param name="text">What the player wrote.</param>
    /// <param name="before">The question before this one, which "And the figs?" goes on from.</param>
    public Asked Read(string text, Asked? before = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        return AboutItem(text, before) ?? ReadWords(text, before);
    }

    private Asked ReadWords(string text, Asked? before)
    {
        var words = AskWords.Of(text, nameWords);
        var facts = Facts(words, text);
        var topic = TopicOf(words, ref facts);

        // A project's name alone asks how it's going.
        var question = facts with { Topic = topic is AskTopic.Unknown or AskTopic.Foreign && facts.Projects.Count > 0 ? AskTopic.Projects : topic };
        if (before is not null && Wonders(words, question))
        {
            return WhyOf(question, before);
        }

        question = This(question, before);
        return before is null ? question : SupposesFrom(words, question, before) ?? GoesOnFrom(words, question, before) ?? question;
    }

    private Asked Facts(AskWords words, string text)
    {
        var plain = words.Text;
        Asked facts = new(AskTopic.Unknown, text.Trim());

        // A plot's address, so its numbers mean nothing else.
        if (Address().Match(plain) is { Success: true } address)
        {
            facts = facts with { Ward = Number(address, "w"), PlotNumber = Number(address, "p") };
            plain = plain.Replace(address.Value, " plot ", StringComparison.Ordinal);
        }

        // What it may cost.
        if (Figures().Match(plain) is { Success: true } figures)
        {
            facts = facts with { MaxPrice = long.Parse(figures.Value.Replace(",", string.Empty, StringComparison.Ordinal).Replace(".", string.Empty, StringComparison.Ordinal), CultureInfo.InvariantCulture) };
            plain = plain.Replace(figures.Value, " ", StringComparison.Ordinal);
        }
        else if (Money().Match(plain) is { Success: true } money)
        {
            var gil = double.Parse(money.Groups["n"].Value.Replace(',', '.'), CultureInfo.InvariantCulture)
                * (money.Groups["m"].Value is ['m', ..] ? 1_000_000 : money.Groups["m"].Value.Length > 0 ? 1_000 : 1);
            facts = facts with { MaxPrice = (long)Math.Min(Math.Round(gil), 999_999_999) };
            plain = plain.Replace(money.Value, " ", StringComparison.Ordinal);
        }

        // How many entries it may have.
        if (Entries().Match(plain) is { Success: true } entries)
        {
            var most = entries.Groups["most"].Success || entries.Groups["or"].Success;
            var none = entries.Groups["none"].Success;
            facts = facts with { FewerThan = none ? 1 : (int.TryParse(entries.Groups["n"].Value, CultureInfo.InvariantCulture, out var few) ? Math.Min(few, 9_999) : 9_999) + (most || !entries.Groups["less"].Success ? 1 : 0) };
            plain = plain.Replace(entries.Value, " entries ", StringComparison.Ordinal);
        }

        if (Count().Match(plain) is { Success: true } count && int.TryParse(count.Groups["n"].Value, CultureInfo.InvariantCulture, out var number) && number > 0)
        {
            facts = facts with { Count = number };
        }

        var named = ProjectsIn(words);
        return facts with
        {
            Crops = CropsIn(words, [.. projects.Where(p => named.Contains(p.Project.Id)).SelectMany(p => p.Words).Select(AskWords.Single)]),
            Homes = HomesIn(words),
            Projects = named,
            Districts = [.. DistrictsIn(words)],
            Sizes = [.. new[] { (PlotSize.Small, "small"), (PlotSize.Medium, "medium"), (PlotSize.Large, "large") }.Where(s => words.Has(s.Item2)).Select(s => s.Item1)],
            Company = words.Has("company") ? true : words.Has("personal") ? false : null,
            Next = words.Says(@"\bnext (one|lottery|cycle|round|time|entry|period|draw|month|week)\b|\bupcoming\b|\bcoming up\b"),
            Purse = words.Says(@"\b(gil|money)\b.*\b(do|have|has) (i|we|my \w+)\b( (have|got|own|left|saved))?( (in total|altogether|in all|all together|everywhere|(on|across|over|between|with|spread over) (all|all of|every one of|every|each of)? ?(my |of my )?(\w+ )?(characters?|alts?|retainers?)( together| combined)?))*$|\bhow (rich|wealthy) am i\b|\bmy (gil|money|savings)\b"),
            ByDistrict = words.Says(@"\b(which|what|where) (is |has )?(the )?(district|area|neighbou?rhood)s?\b"),
            HowMany = words.Says(@"\bhow many\b|\bnumber of\b|\bcount\b"),
            Best = words.Has("best") || words.Says(@"\b(highest|biggest|greatest|most likely|easiest)\b|\b(which|what|where)\b.*\b(should|shall) i\b.*\b(bid|enter|go for|pick|choose)\b"),
            Cheapest = words.Says(@"\b(cheap|cheapest|lowest price|least expensive|inexpensive|affordable)\b"),
            Seeds = words.Has("seed"),
            Worth = words.Has("sell") || words.Says(@"\bworth\b|\bvalue\b"),
            Keeps = words.Has("keep"),
            This = words.Says(@"\b(this|that|these|those|it|them)\b"),
        };
    }

    private static int? Number(Match match, string group) =>
        match.Groups.Keys.Where(k => k.StartsWith(group, StringComparison.Ordinal)).Select(k => match.Groups[k]).FirstOrDefault(g => g.Success) is { } found ? int.Parse(found.Value, CultureInfo.InvariantCulture) : null;

    private static IEnumerable<ResidentialDistrict> DistrictsIn(AskWords words)
    {
        foreach (var word in words.All)
        {
            ResidentialDistrict? district = word switch
            {
                "mist" => ResidentialDistrict.Mist,
                "lavenderbeds" => ResidentialDistrict.LavenderBeds,
                "lavender" when words.Has("plot", "house", "sale", "lottery", "entry") => ResidentialDistrict.LavenderBeds,
                "goblet" or "gob" => ResidentialDistrict.Goblet,
                "shirogane" or "shiro" => ResidentialDistrict.Shirogane,
                "empyreum" or "emp" or "ishgard" => ResidentialDistrict.Empyreum,
                _ => null,
            };
            if (district is { } named)
            {
                yield return named;
            }
        }
    }

    /// <summary>
    /// The crops whose names are in it, those that fit best and those that the player grows in front. The words of a project's
    /// name only name a crop when that's all there: "Cherry yard" isn't about cherry blossoms.
    /// </summary>
    private int[] CropsIn(AskWords words, HashSet<string> taken)
    {
        var said = words.All.Select(AskWords.Single).ToHashSet(StringComparer.Ordinal);
        if (said.Contains("thav"))
        {
            said.Add("thavnairian");
        }

        List<(AskCrop Crop, int Fits, bool Whole)> found = [];
        foreach (var (crop, own) in crops)
        {
            var fits = own.Count(said.Contains);
            if (fits > 0 && own.Any(w => said.Contains(w) && !Vague.Contains(w) && (fits == own.Length || !taken.Contains(w))))
            {
                found.Add((crop, fits, fits == own.Length));
            }
        }

        if (found.Count == 0)
        {
            return [];
        }

        // "Lavender" in a question about plots is the district, and an orange light isn't an orange.
        if (words.All.Contains("lavenderbeds") || (words.Has("plot", "sale", "lottery") && found.TrueForAll(f => f.Crop.Name.Contains("Lavender", StringComparison.Ordinal)))
            || (said.Contains("orange") && !said.Contains("lanoscean") && words.Says(@"\b(colou?r|light|mean|means|tile|bed is|turn|turned|why)\b")))
        {
            return [];
        }

        var most = found.Max(f => f.Fits);
        return [.. found.Where(f => f.Fits == most).OrderByDescending(f => f.Crop.Grows).ThenBy(f => Array.IndexOf(Famous, f.Crop.Id) is >= 0 and var at ? at : 99).ThenByDescending(f => f.Whole).ThenBy(f => f.Crop.Id).Select(f => f.Crop.Id)];
    }

    // Projects by their whole names, the longest that fits. One that's called "Kitchen" is easy to tell, but one called "Home"
    // is only meant when it's called a project.
    private Guid[] ProjectsIn(AskWords words)
    {
        var (text, typed) = ($" {words.Text} ", $" {words.Typed} ");
        var says = words.Says(@"\b(projects?|lists?|shoppinglist)\b");
        List<(Guid Id, string Name)> found = [.. projects.Where(p => says || p.Words.Length > 1 || !AskWords.Knows(p.Words[0])).Select(p => (p.Project.Id, Name: $" {string.Join(' ', p.Words)} "))
            .Where(p => text.Contains(p.Name, StringComparison.Ordinal) || typed.Contains(p.Name, StringComparison.Ordinal))];
        return [.. found.Where(p => !found.Exists(o => o.Name.Length > p.Name.Length && o.Name.Contains(p.Name, StringComparison.Ordinal))).Select(p => p.Id)];
    }

    private Guid[] HomesIn(AskWords words)
    {
        var text = $" {words.Text} ";
        return [.. homes.Where(h => h.Names.Any(n => text.Contains($" {string.Join(' ', n)} ", StringComparison.Ordinal) || (n.Length > 1 && n[0].Length > 4 && !AskWords.Knows(n[0]) && text.Contains($" {n[0]} ", StringComparison.Ordinal)))).Select(h => h.Home.Id)];
    }

    /// <summary>A short question without a subject goes on from the one before: "And the figs?", "Only medium and large", "Where?".</summary>
    private Asked? GoesOnFrom(AskWords words, Asked question, Asked before)
    {
        var starts = words.Says(@"^(and|or|but|only|just|also|what about|how about|what of|with|without|under|below|in|for|then|same)\b");
        var bare = question.Topic is AskTopic.Unknown or AskTopic.Foreign || OnlyNames(words);
        if (words.All.Count > 9 || (!starts && !bare))
        {
            return null;
        }

        // Plots: every new wish comes on top of the ones before.
        var wishes = question.Districts.Count > 0 || question.Sizes.Count > 0 || question.MaxPrice is not null || question.FewerThan is not null || question.Company is not null || ((question.Best || question.Cheapest || question.Next) && question.Topic is not AskTopic.Foreign);
        if (before.Topic is AskTopic.Plots && wishes && question.Crops.Count == 0 && question.Homes.Count == 0 && (bare || question.Topic is AskTopic.Plots or AskTopic.LotteryDates or AskTopic.Price or AskTopic.Entries))
        {
            return before with
            {
                Text = question.Text,
                Districts = question.Districts.Count > 0 ? question.Districts : before.Districts,
                Sizes = question.Sizes.Count > 0 ? question.Sizes : before.Sizes,
                MaxPrice = question.MaxPrice ?? before.MaxPrice,
                FewerThan = question.FewerThan ?? before.FewerThan,
                Company = question.Company ?? before.Company,
                Best = question.Best || before.Best,
                Cheapest = question.Cheapest || before.Cheapest,
                Next = question.Next || before.Next,
                HowMany = false,
                GoesOn = true,
            };
        }

        // The same about another crop or another home.
        var named = question.Crops.Count > 0 || question.Homes.Count > 0;
        if (named && bare && before.Topic is not (AskTopic.Unknown or AskTopic.Foreign or AskTopic.Hello or AskTopic.Thanks or AskTopic.Chat or AskTopic.WhoAreYou or AskTopic.Plots or AskTopic.Setting))
        {
            return before with
            {
                Text = question.Text,
                Crops = question.Crops.Count > 0 ? question.Crops : before.Crops,
                Homes = question.Homes.Count > 0 ? question.Homes : question.Crops.Count > 0 ? [] : before.Homes,
                Count = question.Count ?? before.Count,
                GoesOn = true,
            };
        }

        // Another question about the same crop: "When are they ready?", "How often do they need water?" keep their own topic.
        return null;
    }

    /// <summary>Whether it only names a crop or a home, as in "And my figs?", and asks nothing about it.</summary>
    private bool OnlyNames(AskWords words) =>
        words.All.All(w => crops.Any(c => c.Words.Contains(AskWords.Single(w))) || homes.Any(h => h.Names.Any(n => n.Contains(w))) || w is "and" or "or" or "but" or "what" or "how" or "about" or "of" or "the" or "my" or "mine" or "a" or "an" or "some" or "in" or "at" or "for" or "with" or "only" or "just" or "also" or "then" or "same" or "seeds" or "seed" or "is" or "are" or "ones");

    // "W5 P30", "ward 5, plot 30", "plot 30 in ward 5".
    [GeneratedRegex(@"\b(?:w(?:ard)?\s*(?<w1>\d{1,2})\s*(?:-|,|and)?\s*(?:p(?:lot)?)\s*(?<p1>\d{1,2})|p(?:lot)?\s*(?<p2>\d{1,2})\s*(?:-|,)?\s*(?:in|of|at)?\s*w(?:ard)?\s*(?<w2>\d{1,2})|ward\s*(?<w3>\d{1,2})|plot\s*(?<p3>\d{1,2}))\b", RegexOptions.CultureInvariant)]
    private static partial Regex Address();

    // "4 million", "4.5m", "800k".
    [GeneratedRegex(@"(?<n>\d+(?:[.,]\d+)?)\s*(?<m>m|mil|mill|million|millions|k|thousand)\b(?:\s*gil)?|(?<n>\d+)\s*gil\b", RegexOptions.CultureInvariant)]
    private static partial Regex Money();

    // "4,000,000".
    [GeneratedRegex(@"\b\d{1,3}(?:[.,]\d{3}){1,3}\b|\b\d{5,9}\b", RegexOptions.CultureInvariant)]
    private static partial Regex Figures();

    // "Less than 3 bids", "at most 5 entries", "3 or fewer entries", "no bids".
    [GeneratedRegex(@"(?:(?<less>less|fewer|under|below|lower)\s*(?:than\s*)?|(?<most>at most|up to|max|maximum|no more than|not more than)\s*(?:of\s*)?|<\s*(?<less>)|with\s+(?:only\s+)?)?(?<n>\d+)\s*(?<or>or (?:less|fewer)\s*)?(?:other\s*)?(?:entry|entries|bids?|bidders?|bidding|people|applicants?|tickets?|competitors?|person|persons)\b|(?<none>no|zero|without(?: any)?|0)\s*(?:other\s*)?(?:entry|entries|bids?|bidders?|people|applicants?|tickets?|competition|competitors?)\b|(?:(?<less>less|fewer)\s*than)\s*(?<n>\d+)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Entries();

    [GeneratedRegex(@"(?<![\w.,])(?<n>\d{1,4})(?![\w.,]*\s*(?:days?|hours?|minutes?|weeks?|times)\b)(?![\w.,])", RegexOptions.CultureInvariant)]
    private static partial Regex Count();
}
