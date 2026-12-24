namespace EstateKeeper.Core.Look;

/// <summary>
/// What a status means for the player. It's all that a status says about its looks: which colour a tone has is decided once,
/// in <see cref="Meanings"/>, for every window (Renomaly, 2026-12-24: "shared semantic colour tokens and centralised status
/// definitions, rather than assigning colours and wording independently within each window").
/// </summary>
/// <remarks>
/// The three that stand out the most are kept for what deserves it. <see cref="Attention"/> is for what the player can and
/// should do something about, never only for an old observation. <see cref="Pick"/> is for the few plots that one of the
/// player's characters goes for, not for everything that fits. <see cref="Lost"/> isn't for a lottery that somebody else won,
/// which is how most of them end.
/// </remarks>
public enum Tone
{
    /// <summary>There's nothing to do about it. It has the colour of the words around it.</summary>
    Plain,

    /// <summary>Open to the player now, done, or good news.</summary>
    Good,

    /// <summary>Under way, later, or somewhere else for now. How it ends isn't known yet.</summary>
    Pending,

    /// <summary>An estimate, which nobody has seen yet.</summary>
    Estimate,

    /// <summary>Something the player should look at.</summary>
    Attention,

    /// <summary>Lost or about to be, or not possible.</summary>
    Lost,

    /// <summary>The one to go for: the plot a character enters for, or has won.</summary>
    Pick,
}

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
