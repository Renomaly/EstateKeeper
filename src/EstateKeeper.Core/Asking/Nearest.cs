namespace EstateKeeper.Core.Asking;

/// <summary>Finds what comes nearest to a question among some texts, by the words they share and by what those mean.</summary>
public static class Nearest
{
    // Words that ask. They only matter when a title asks the same: "Where to buy one".
    private static readonly HashSet<string> Asking =
    [
        "when", "long", "until", "how", "what", "where", "why", "who", "can", "should", "want", "need", "have", "tell", "show", "my", "this", "now", "you", "help", "hello", "thanks", "bye", "fix", "best", "get", "free", "many", "often",
    ];

    // Words that say nothing about the subject anywhere.
    private static readonly HashSet<string> Nothing =
    [
        .. "a an the of in on at to for from with without and or but not no so if than then as by into onto am is are was were be been do does did will would might there here some any one it its my me i you your we our can could may please just only really very too also still about more most thing work make made happen difference between and".Split(' '),
    ];

    /// <summary>Ranks texts by how near they are to a question. Those with nothing in common are left out.</summary>
    /// <typeparam name="T">What the texts belong to.</typeparam>
    /// <param name="question">The question.</param>
    /// <param name="all">What to choose from.</param>
    /// <param name="name">Gets the words that count in full, such as a title.</param>
    /// <param name="about">Gets the words that count less, such as an explanation.</param>
    public static IReadOnlyList<(T Item, double Score)> Of<T>(string question, IReadOnlyList<T> all, Func<T, string> name, Func<T, string>? about = null)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(name);
        var asked = Words(question).Where(w => !Nothing.Contains(w)).ToList();
        if (asked.Count == 0)
        {
            return [];
        }

        var texts = all.Select(i => (Item: i, Name: Words(name(i)), About: about is null ? [] : Words(about(i)))).ToList();

        // A word that's nearly everywhere says little about which one is meant.
        double Rare(Func<HashSet<string>, bool> fits) => Math.Log(1 + (all.Count / (1.0 + texts.Count(t => fits(t.Name) || fits(t.About)))));
        var rare = asked.ToDictionary(w => w, w => (Same: Rare(t => t.Contains(w)) * (Asks(w) ? 0.4 : 1), Alike: Asks(w) ? 0 : Rare(t => t.Any(o => Near(o, w))) * 0.5));
        double Score(string word, HashSet<string> its) => Math.Max(its.Contains(word) ? rare[word].Same : 0, rare[word].Alike > 0 && its.Any(o => Near(o, word)) ? rare[word].Alike : 0);
        return
        [
            .. from text in texts
               let named = asked.Where(w => Score(w, text.Name) > 0).ToList()

               // Of two titles with the same word, the one with little else in it is meant: "Sound" rather than "Play a sound".
               let whole = named.Count == 0 ? 0 : Math.Min(1, named.Count / (double)Math.Max(1, text.Name.Count(w => !Nothing.Contains(w))))
               let score = asked.Sum(w => Math.Max(Score(w, text.Name), Asks(w) ? 0 : Score(w, text.About) * 0.5)) * (1 + (0.1 * whole))
               where score > 0
               orderby score descending
               select (text.Item, score),
        ];
    }

    /// <summary>Gets how much alike two questions are, from 0 to 1 for the same words in any order.</summary>
    /// <param name="question">The one question.</param>
    /// <param name="other">The other one.</param>
    public static double Alike(string question, string other)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(other);
        HashSet<string> one = [.. Words(question).Where(w => !Nothing.Contains(w))], two = [.. Words(other).Where(w => !Nothing.Contains(w))];
        if (one.Count == 0 || two.Count == 0)
        {
            return 0;
        }

        var (found, meant) = (Share(one, two), Share(two, one));
        return found + meant <= 0 ? 0 : 2 * found * meant / (found + meant);

        // How much of some words is in the others. Words that only ask weigh little.
        static double Share(HashSet<string> words, HashSet<string> others)
        {
            double Weight(string word) => Asks(word) ? 0.35 : 1;
            return words.Sum(w => Weight(w) * (others.Contains(w) ? 1 : (Asks(w) ? others.Any(o => SameMeaning(o, w)) : others.Any(o => Near(o, w))) ? 0.85 : 0)) / words.Sum(Weight);
        }
    }

    /// <summary>Gets how many of the same words two questions have, from 0 to 1, whatever the words mean.</summary>
    /// <param name="question">The one question.</param>
    /// <param name="other">The other one.</param>
    public static double Literal(string question, string other)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(other);
        var (one, two) = (Words(question), Words(other));
        return one.Count + two.Count == 0 ? 0 : 2.0 * one.Count(two.Contains) / (one.Count + two.Count);
    }

    private static HashSet<string> Words(string text) => [.. AskWords.Of(text).Select(AskWords.Single)];

    private static bool SameMeaning(string one, string other) => AskWords.MeaningsOf(one).Any(m => AskWords.Means(other, m));

    private static bool Asks(string word) => AskWords.MeaningsOf(word) is { Count: > 0 } means && means.All(Asking.Contains);

    // "Buy" and "purchase", and "fertilise" and "fertiliser".
    private static bool Near(string one, string other)
    {
        foreach (var meaning in AskWords.MeaningsOf(one))
        {
            if (!Asking.Contains(meaning) && AskWords.Means(other, meaning))
            {
                return true;
            }
        }

        return one.Length >= 6 && other.Length >= 6 && string.CompareOrdinal(one, 0, other, 0, 6) == 0;
    }
}
