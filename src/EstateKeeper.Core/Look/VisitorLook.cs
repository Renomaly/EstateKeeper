namespace EstateKeeper.Core.Look;

/// <summary>The playable races, numbered as in the game.</summary>
public enum VisitorRace
{
    /// <summary>Hyur.</summary>
    Hyur = 1,

    /// <summary>Elezen.</summary>
    Elezen = 2,

    /// <summary>Lalafell.</summary>
    Lalafell = 3,

    /// <summary>Miqo'te.</summary>
    Miqote = 4,

    /// <summary>Roegadyn.</summary>
    Roegadyn = 5,

    /// <summary>Au Ra.</summary>
    AuRa = 6,

    /// <summary>Hrothgar.</summary>
    Hrothgar = 7,

    /// <summary>Viera.</summary>
    Viera = 8,
}

/// <summary>Which of the sixteen painted visitors stands for a player: the one of their race and gender.</summary>
/// <param name="Race">Their race.</param>
/// <param name="Female">Whether they're female.</param>
public sealed record VisitorLook(VisitorRace Race, bool Female)
{
    /// <summary>Gets all of them.</summary>
    public static IEnumerable<VisitorLook> All => Enum.GetValues<VisitorRace>().SelectMany(r => new VisitorLook[] { new(r, false), new(r, true) });

    /// <summary>Gets the name of their painting.</summary>
    public string Painting => $"visitor-{Race.ToString().ToLowerInvariant()}-{(Female ? "female" : "male")}";

    /// <summary>Gets how tall they are beside a Hyur.</summary>
    public float Height => Race switch
    {
        VisitorRace.Lalafell => 0.7f,
        VisitorRace.Miqote => 0.95f,
        VisitorRace.AuRa => 0.94f,
        VisitorRace.Viera => 0.98f,
        VisitorRace.Hrothgar => 1.03f,
        VisitorRace.Roegadyn => 1.05f,
        VisitorRace.Elezen => 1.06f,
        _ => 1,
    };

    /// <summary>Gets the one for what the game says about a player, or null when it doesn't say.</summary>
    /// <param name="race">The race's number.</param>
    /// <param name="gender">0 for male and 1 for female.</param>
    public static VisitorLook? Of(byte race, byte gender) =>
        Enum.IsDefined((VisitorRace)race) && gender <= 1 ? new VisitorLook((VisitorRace)race, gender == 1) : null;
}

/// <summary>What the card about visitors says.</summary>
/// <param name="Title">Who it is, or how many.</param>
/// <param name="Detail">What they did, or the names of several.</param>
public sealed record VisitorWords(string Title, string Detail)
{
    /// <summary>Gets the words for some visitors.</summary>
    /// <param name="names">Their names.</param>
    /// <param name="arrived">Whether they arrived, or left.</param>
    public static VisitorWords For(IReadOnlyList<string> names, bool arrived)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (names.Count == 1)
        {
            return new VisitorWords(names[0], arrived ? "has just arrived" : "has left");
        }

        // First names are enough here: the chat line has them in full.
        var first = names.Select(n => n.Split(' ')[0]).ToList();
        var shown = first.Count > 3 ? [.. first.Take(2), $"{first.Count - 2} more"] : first;
        return new VisitorWords($"{names.Count} visitors {(arrived ? "arrived" : "left")}", shown.Count == 0 ? string.Empty : $"{string.Join(", ", shown.SkipLast(1))} and {shown[^1]}");
    }
}
