namespace EstateKeeper.Core.Asking;

/// <summary>A part of what Caretaker says that stands out: a name, and what lights up on the page when it's said.</summary>
/// <param name="Start">Its first letter.</param>
/// <param name="Length">How many letters it has.</param>
/// <param name="Keys">What lights up, or nothing.</param>
public readonly record struct SpeechMark(int Start, int Length, IReadOnlyList<string> Keys);

/// <summary>
/// What Caretaker says, letter by letter. In the text it's made from, a name stands between stars, with what lights up
/// after a bar: "Two crops are ready at *Frostlantern|home:1*."
/// </summary>
/// <param name="Text">The words.</param>
/// <param name="Marks">The names in them, in their order.</param>
public sealed record Speech(string Text, IReadOnlyList<SpeechMark> Marks)
{
    /// <summary>How many letters it says in a second, unless there are many.</summary>
    public const float LettersPerSecond = 26;

    // Nobody waits longer than this for the end of an answer.
    private const float Longest = 6;

    /// <summary>Gets how long it speaks, in seconds.</summary>
    public float Seconds => MathF.Min(Text.Length / LettersPerSecond, Longest);

    /// <summary>Reads a text with its names between stars.</summary>
    public static Speech Of(string marked)
    {
        ArgumentNullException.ThrowIfNull(marked);
        var parts = marked.Split('*');
        var text = string.Empty;
        List<SpeechMark> marks = [];
        for (var i = 0; i < parts.Length; i++)
        {
            if (i % 2 == 0)
            {
                text += parts[i];
                continue;
            }

            var keys = parts[i].Split('|');
            marks.Add(new SpeechMark(text.Length, keys[0].Length, keys[1..]));
            text += keys[0];
        }

        return new Speech(text, marks);
    }

    /// <summary>Gets a name as it goes into a text, with what lights up when it's said.</summary>
    public static string Name(string words, params ReadOnlySpan<string> keys)
    {
        ArgumentNullException.ThrowIfNull(words);
        var name = Plain(words);
        foreach (var key in keys)
        {
            name += "|" + key;
        }

        return $"*{name}*";
    }

    /// <summary>Gets words from somewhere else, such as a name the player chose, without what means something in a text here.</summary>
    public static string Plain(string words)
    {
        ArgumentNullException.ThrowIfNull(words);
        return words.Replace('*', '·').Replace('|', '/');
    }

    /// <summary>Gets the same with some words before it, such as "This comes first."</summary>
    /// <param name="words">The words, which have no names in them.</param>
    public Speech After(string words)
    {
        ArgumentNullException.ThrowIfNull(words);
        return new Speech($"{words} {Text}", [.. Marks.Select(m => m with { Start = m.Start + words.Length + 1 })]);
    }

    /// <summary>Gets the same with something said after it.</summary>
    /// <param name="next">What comes after it.</param>
    public Speech Before(Speech next)
    {
        ArgumentNullException.ThrowIfNull(next);
        return new Speech($"{Text} {next.Text}", [.. Marks, .. next.Marks.Select(m => m with { Start = m.Start + Text.Length + 1 })]);
    }

    /// <summary>Gets how many letters it has said after a time.</summary>
    /// <param name="seconds">How long it has been speaking.</param>
    public int Said(float seconds) => Seconds <= 0 ? Text.Length : Math.Clamp((int)(seconds / Seconds * Text.Length), 0, Text.Length);

    /// <summary>Gets how far its mouth is open at a letter: wide for a vowel, closed between words.</summary>
    /// <param name="letter">How many letters it has said.</param>
    public float Mouth(int letter) =>
        letter < 0 || letter >= Text.Length || !char.IsLetterOrDigit(Text[letter]) ? 0 : "aeiouyAEIOUY".Contains(Text[letter]) ? 0.9f : 0.35f;
}
