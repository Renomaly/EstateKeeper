using System.Text.RegularExpressions;

namespace EstateKeeper.Core.Asking;

/// <content>
/// Questions that hold an item's whole name, as his own rows and buttons ask them. Many names have a word in them that means
/// something else: "Chocobo Mansion Walls" was taken for a question about the rest of the game (DalamudQA, 2027-01-02), and a
/// painting for a plant. So the question is read with a word in the name's place that means nothing, however it's asked.
/// </content>
public sealed partial class QuestionReader
{
    // Like no words that are known here, so that they aren't taken for some with a typing mistake either. As many as names tend to have.
    private const string Stand = "Zyqxwvzyq Qyzxwvqyz Xwqzyvxwq";

    private Asked? AboutItem(string text, Asked? before)
    {
        if (ItemNamed(text) is not var (at, name) || OfGarden(name))
        {
            return null;
        }

        var read = ReadWords(string.Concat(text.AsSpan(0, at), Stand, text.AsSpan(at + name.Length)), before);
        return read.Rest.Contains(Stand, StringComparison.OrdinalIgnoreCase)
            ? read with { Text = text.Trim(), Rest = read.Rest.Replace(Stand, name, StringComparison.OrdinalIgnoreCase) }
            : null;
    }

    // The longest name of an item in it, and where that starts.
    private (int At, string Name)? ItemNamed(string text)
    {
        // No item has a longer name, and no question to him with one is this long.
        const int Most = 40;
        var words = Word().Matches(text);
        if (words.Count > Most)
        {
            return null;
        }

        for (var count = words.Count; count > 0; count--)
        {
            for (var first = 0; first + count <= words.Count; first++)
            {
                var (at, last) = (words[first].Index, words[first + count - 1]);
                var whole = text[at..(last.Index + last.Length)];

                // A name can end with a mark of its own.
                foreach (var name in (ReadOnlySpan<string>)[whole, whole.TrimEnd('?', '!', '.', ',', ';', ':')])
                {
                    if (name.Length > 2 && (names.IsItem(name) || names.IsItem(name + "s") || (name[^1] is 's' or 'S' && names.IsItem(name[..^1]))))
                    {
                        return (at, name);
                    }
                }
            }
        }

        return null;
    }

    // Crops, seeds and what a garden needs have answers of their own.
    private bool OfGarden(string item) => GardenThing().IsMatch(item) || names.Crops.Any(c => c.Name.Equals(item, StringComparison.OrdinalIgnoreCase) || (c.Name + "s").Equals(item, StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex(@"\b(?:seeds?|\w*soil|garden patch(?:es)?|flowerpots?|fish ?meal)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GardenThing();

    [GeneratedRegex(@"\S+", RegexOptions.CultureInvariant)]
    private static partial Regex Word();
}
