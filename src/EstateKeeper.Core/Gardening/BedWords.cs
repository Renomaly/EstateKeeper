namespace EstateKeeper.Core.Gardening;

/// <summary>
/// Understands what the game says when the player clicks a bed: the crop's name, and below it how the crop does. It goes by the
/// game's own texts, so it works in every language.
/// </summary>
/// <param name="says">What the game says about a bed, and what that means.</param>
/// <param name="names">What the game can call a crop: one of them, more of them, and their name as an item.</param>
public sealed class BedWords(IReadOnlyCollection<(string Words, BedLook Look)> says, Func<Crop, IEnumerable<string>> names)
{
    private readonly List<(string Words, BedLook Look)> known = [.. says.Select(s => (Words: Plain(s.Words), s.Look)).Where(s => s.Words.Length > 0).OrderByDescending(s => s.Words.Length)];
    private List<(string Name, Crop Crop)>? crops;

    /// <summary>Gets what a key of the game's texts about garden beds and flowerpots says about the crop, or null when it says nothing about it.</summary>
    /// <param name="key">The key, such as "TEXT_CMNDEFHOUSINGGARDENINGPLANT_00151_TALK_RIPE".</param>
    public static BedLook? LookOf(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key.IndexOf("_TALK_", StringComparison.Ordinal) is >= 0 and var at ? key[(at + 6)..] switch
        {
            "NONE" => BedLook.Empty,
            "VIGOROUS" or "FLOWER_VIGOROUS" => BedLook.Well,
            "DEPRESSED" or "FLOWER_DEPRESSED" => BedLook.Wilting,
            "RIPE" => BedLook.Ready,
            "DEAD" => BedLook.Dead,
            _ => null,
        }
        : key.EndsWith("_FLOWERED", StringComparison.Ordinal) ? BedLook.Ready : null;
    }

    /// <summary>Gets what a key of those texts offers in the menu, or null when it's no line of it.</summary>
    /// <param name="key">The key, such as "TEXT_CMNDEFHOUSINGGARDENINGPLANT_00151_CARE".</param>
    public static BedLine? ChoiceOf(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        // What comes before is the name of the texts, and ends in their number.
        var parts = key.Split('_');
        var number = Array.FindIndex(parts, p => p.Length == 5 && p.All(char.IsAsciiDigit));
        return string.Join('_', parts[(number + 1)..]) switch
        {
            "SET_SEED" => BedLine.Plant,
            "SET_FERTILIZER" => BedLine.Fertilize,
            "CARE" => BedLine.Tend,
            "DISPOSE" => BedLine.Remove,
            "HARVEST" => BedLine.Harvest,
            "END_EVENT" => BedLine.Quit,
            "ASK_DISPOSE_YES" => BedLine.Yes,
            "ASK_DISPOSE_NO" => BedLine.No,
            _ => null,
        };
    }

    /// <summary>Reads what a window says.</summary>
    /// <param name="text">All of its words.</param>
    /// <returns>How the crop does and which it is, as far as the game names it, or null when it isn't about a bed.</returns>
    public (BedLook Look, Crop? Crop)? Read(string text)
    {
        text = Plain(text);
        var found = known.Find(k => text.Contains(k.Words, StringComparison.OrdinalIgnoreCase));
        if (found.Words is null)
        {
            return null;
        }

        // A name can be part of another one, so the longest that fits is the crop.
        crops ??= [.. Crops.All.SelectMany(c => names(c).Select(n => (Name: Plain(n), Crop: c))).Where(n => n.Name.Length > 0).Distinct().OrderByDescending(n => n.Name.Length)];
        var rest = text.Replace(found.Words, " ", StringComparison.OrdinalIgnoreCase);
        return (found.Look, found.Look == BedLook.Empty ? null : crops.Find(c => rest.Contains(c.Name, StringComparison.OrdinalIgnoreCase)).Crop);
    }

    // The game breaks its lines where it likes.
    private static string Plain(string text) => string.Join(' ', (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
