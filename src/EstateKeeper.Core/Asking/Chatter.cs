using System.Text.RegularExpressions;

namespace EstateKeeper.Core.Asking;

/// <summary>How Caretaker says something that isn't about houses.</summary>
public enum ChatMood
{
    /// <summary>As always.</summary>
    Plain,

    /// <summary>With a twirl.</summary>
    Glad,

    /// <summary>With a dance.</summary>
    Dance,

    /// <summary>With a hand on its heart.</summary>
    Comfort,
}

/// <summary>What Caretaker says to a question or a remark that isn't about houses: "What's your name?", "How are you?", "Tell me a joke".</summary>
/// <param name="Topic">What the question reader calls it.</param>
/// <param name="Asks">What the player writes, as a pattern of the whole question in small letters.</param>
/// <param name="Says">What it answers. With more than one it takes turns, so asking again gives another.</param>
public sealed record ChatLine(AskTopic Topic, string Asks, params string[] Says)
{
    /// <summary>Gets how it says it.</summary>
    public ChatMood Mood { get; init; } = ChatMood.Glad;

    /// <summary>Gets what the player may want to say next. After a bar comes what's really asked: "My gil|How much gil do I have?".</summary>
    public IReadOnlyList<string> Then { get; init; } = [];

    /// <summary>Gets what it says instead while there's no snow on its roof, or null when that's all the same.</summary>
    public string? Snowless { get; init; }

    /// <summary>Gets a value indicating whether it's about gardens, which not every build has.</summary>
    public bool Garden { get; init; }

    internal Regex Whole { get; } = new($"^({Asks})$", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture);
}

/// <summary>
/// Caretaker's small talk. "Caretaker cant answer "What's your name?"" (Renomaly, 2026-12-29). A line only answers when the
/// whole question is small talk, so a question about a plot or a crop never gets a joke.
/// </summary>
public static partial class Chatter
{
    // More words than this, and it isn't small talk.
    private const int Longest = 14;

    // Nobody chats in longer words either, and a pasted page isn't looked through.
    private const int MostLetters = 160;

    /// <summary>Stands for the player's time of day in an answer.</summary>
    public const string Time = "{time}";

    /// <summary>Stands for the game's own time of day in an answer.</summary>
    public const string ServerTime = "{server}";

    /// <summary>What it says of itself when somebody asks in words it has no line for.</summary>
    public const string Who = "*Caretaker*, at your service! I keep an eye on your homes, the lottery and your shopping, and I answer your questions about them.";

    /// <summary>Finds the answer to small talk.</summary>
    /// <param name="text">What the player wrote.</param>
    /// <returns>The answer, or null when it isn't small talk.</returns>
    public static ChatLine? Of(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Of(AskWords.Of(text, new HashSet<string>()));
    }

    /// <summary>Finds the answer to small talk.</summary>
    /// <param name="words">What the player wrote.</param>
    internal static ChatLine? Of(AskWords words)
    {
        if (words.All.Count is 0 or > Longest || words.Text.Length > MostLetters)
        {
            return null;
        }

        // As it was typed first: "I hate you" isn't "I have you" with a typing mistake.
        foreach (var text in words.Typed == words.Text ? [words.Typed] : new[] { words.Typed, words.Text })
        {
            // Then without what stands around it: "Hey Caretaker, can you tell me your name please?"
            var whole = Written.Aggregate(text, (t, w) => w.Of.Replace(t, w.Is));
            var start = Before().Replace(whole, string.Empty);
            foreach (var bare in new[] { whole, start, After().Replace(start, string.Empty) })
            {
                if (ChatLines.All.FirstOrDefault(l => l.Whole.IsMatch(bare)) is { } line)
                {
                    return line;
                }
            }
        }

        return null;
    }

    private static readonly (Regex Of, string Is)[] Written =
    [
        .. new (string, string)[]
        {
            (@"\bu\b", "you"), (@"\bur\b", "your"), (@"\br\b", "are"), (@"\byou ?re\b", "you are"), (@"\b(it|that|there|he|she) s\b", "$1 is"), (@"\b(?:thats)\b", "that is"), (@"\blet s\b", "lets"), (@"\bwanna\b", "want to"), (@"\bgonna\b", "going to"), (@"\bfavorite\b", "favourite"), (@"\bcolor\b", "colour"), (@"\bthank u\b", "thank you"),
        }.Select(p => (new Regex(p.Item1, RegexOptions.CultureInvariant), p.Item2)),
    ];

    [GeneratedRegex(@"^(?:(?:hey|hi|hello|hiya|yo|ok|okay|so|well|and|but|please|caretaker|oh|um|uh|hmm|btw|just|lol|(?:ha ?)+|dear|my (?:dear|friend)|good (?:morning|evening|day|afternoon)) )*(?:(?:(?:can|could|would|will) you (?:please )?tell me|do you mind telling me|tell me|i (?:want|would like) to know|i wonder|may i ask) (?:please )?)?(?=\w)", RegexOptions.CultureInvariant)]
    private static partial Regex Before();

    [GeneratedRegex(@"(?: (?:caretaker|please|then|btw|by the way|though|anyway|mate|buddy|friend|my friend|little (?:one|guy)|lol|(?:ha ?)+|dude|bro|sir|xd))+$", RegexOptions.CultureInvariant)]
    private static partial Regex After();
}
