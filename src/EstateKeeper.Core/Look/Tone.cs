namespace EstateKeeper.Core.Look;

/// <summary>A status as every window says it: its words, and what it means for the player.</summary>
/// <param name="Words">Its words, such as "Taking entries".</param>
/// <param name="Tone">What it means for the player.</param>
/// <param name="About">What there is to say about it when it's pointed at, or nothing.</param>
/// <param name="Short">Its words where there's little room, or null when they're the same.</param>
public readonly record struct StatusText(string Words, Tone Tone, string About = "", string? Short = null)
{
    /// <summary>Gets the words for where there's little room.</summary>
    public string Brief => Short ?? Words;

    /// <summary>
    /// Gets the words in fewer and fewer of them, to take the first that fit. What comes after a comma only adds to a status
    /// ("not entered yet, playing now"), so it goes first.
    /// </summary>
    public IReadOnlyList<string> Ways => Words.IndexOf(", ", StringComparison.Ordinal) is > 0 and var comma ? [Words, Words[..comma], Brief] : [Words, Brief];

    /// <summary>Takes the words and what they mean apart.</summary>
    /// <param name="words">The words.</param>
    /// <param name="tone">What they mean for the player.</param>
    public void Deconstruct(out string words, out Tone tone) => (words, tone) = (Words, Tone);
}
