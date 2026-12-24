using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Look;

/// <summary>
/// The colours a window takes from its district (Renomaly chose the three colours of each, 2026-12-23, "with slightly
/// darker, less saturated surfaces to make the furnishings easier to read"). What a colour means never comes from here:
/// see <see cref="Meanings"/>.
/// </summary>
public sealed record Palette
{
    private Palette(Rgb dark, Rgb middle, Rgb pale, double raised = 0.24)
    {
        Page = dark.Shade(s => s * 0.74, 0.72);
        Panel = dark;
        Raised = dark.Mix(middle, raised);
        Line = dark.Mix(middle, 0.28);
        Middle = middle;
        Pale = pale;
        Quiet = pale.Mix(new Rgb(0xC4, 0xCB, 0xD2), 0.45);
        OnBright = dark.Shade(s => Math.Min(0.5, s * 1.1), 0.5);
        Ink = dark.Shade(s => Math.Min(0.55, s * 1.25), 0.55);
        Pressed = dark.Mix(middle, raised + 0.12);
    }

    /// <summary>Gets the colour behind everything.</summary>
    public Rgb Page { get; private init; }

    /// <summary>Gets the colour of side lists, cards and quiet buttons.</summary>
    public Rgb Panel { get; private init; }

    /// <summary>Gets the colour of the chosen row, and of controls that stand on a panel.</summary>
    public Rgb Raised { get; private init; }

    /// <summary>Gets the colour of a raised control under the mouse.</summary>
    public Rgb Pressed { get; private init; }

    /// <summary>Gets the colour of the thin lines between rows.</summary>
    public Rgb Line { get; private init; }

    /// <summary>Gets the district's middle colour, for outlines and marks that carry no meaning.</summary>
    public Rgb Middle { get; private init; }

    /// <summary>Gets the district's light colour, for the names of sections.</summary>
    public Rgb Pale { get; private init; }

    /// <summary>Gets the colour of notes, labels and column headings.</summary>
    public Rgb Quiet { get; private init; }

    /// <summary>Gets the colour of the least important details, on the page and on panels.</summary>
    public Rgb Faint => Quiet.Mix(Page, 0.14);

    /// <summary>Gets the colour of words that stand on the picture by day.</summary>
    public Rgb Ink { get; private init; }

    /// <summary>Gets the colour of words on the yellow and white controls.</summary>
    public Rgb OnBright { get; private init; }

    /// <summary>Gets Mist's ocean blue, turquoise and ivory. The pages that aren't one home use it too.</summary>
    public static Palette Mist { get; } = Of("#193B4B", "#578EAA", "#EDE5D5");

    /// <summary>Gets the Lavender Beds' forest green, sage and lavender.</summary>
    public static Palette LavenderBeds { get; } = Of("#303F35", "#789873", "#BDA3D3", 0.16);

    /// <summary>Gets the Goblet's burgundy, terracotta and sandstone.</summary>
    public static Palette Goblet { get; } = Of("#49232D", "#AD705B", "#EBC68E");

    /// <summary>Gets Shirogane's plum, crimson and cherry blossom.</summary>
    public static Palette Shirogane { get; } = Of("#432B35", "#B76359", "#E8C5AE");

    /// <summary>Gets Empyreum's slate blue, silver and frost.</summary>
    public static Palette Empyreum { get; } = Of("#26354B", "#7B9AB7", "#E1E8EF");

    /// <summary>Gets the drafting table's brown and paper, for a project without a home.</summary>
    public static Palette Project { get; } = Of("#3B342C", "#A98A62", "#EFE3CB");

    /// <summary>Gets the colours after the lottery's last sunset, while results are out.</summary>
    public static Palette Night { get; } = new(Rgb.Parse("#1B2D3F"), Rgb.Parse("#5D86A3"), Rgb.Parse("#DCE7EE"))
    {
        Page = Rgb.Parse("#121D29"),
        Raised = Rgb.Parse("#28435A"),
        Pressed = Rgb.Parse("#325068"),
        Line = Rgb.Parse("#2E475C"),
        Quiet = Rgb.Parse("#B7C6D2"),
        Ink = Rgb.Parse("#F2F8F7"),
        OnBright = Rgb.Parse("#0D1824"),
    };

    /// <summary>Gets every palette, by name.</summary>
    public static IReadOnlyDictionary<string, Palette> All { get; } = new Dictionary<string, Palette>
    {
        ["Mist"] = Mist,
        ["Lavender Beds"] = LavenderBeds,
        ["Goblet"] = Goblet,
        ["Shirogane"] = Shirogane,
        ["Empyreum"] = Empyreum,
        ["Project"] = Project,
        ["Night"] = Night,
    };

    /// <summary>Gets a district's palette.</summary>
    public static Palette For(ResidentialDistrict district) => district switch
    {
        ResidentialDistrict.LavenderBeds => LavenderBeds,
        ResidentialDistrict.Goblet => Goblet,
        ResidentialDistrict.Shirogane => Shirogane,
        ResidentialDistrict.Empyreum => Empyreum,
        _ => Mist,
    };

    private static Palette Of(string dark, string middle, string pale, double raised = 0.24) =>
        new(Rgb.Parse(dark), Rgb.Parse(middle), Rgb.Parse(pale), raised);
}

/// <summary>
/// What a colour means: one for each <see cref="Tone"/>, and nowhere else are they given out. The same in every district,
/// and always with a word or a mark beside it, because not everyone can tell them apart.
/// </summary>
public static class Meanings
{
    /// <summary>Gets the off-white of what there's nothing to do about, and of a chosen part of a switch.</summary>
    public static Rgb Plain { get; } = Rgb.Parse("#F6F1EA");

    /// <summary>Gets the green of what is open now, done, or good news.</summary>
    public static Rgb Good { get; } = Rgb.Parse("#86E3B4");

    /// <summary>Gets the light blue of what is under way, comes later, or is somewhere else for now.</summary>
    public static Rgb Pending { get; } = Rgb.Parse("#93C5FA");

    /// <summary>Gets the lilac of an estimate: chances and expected numbers.</summary>
    public static Rgb Estimate { get; } = Rgb.Parse("#D2BEFF");

    /// <summary>Gets the orange of what the player should look at.</summary>
    public static Rgb Attention { get; } = Rgb.Parse("#FFAE78");

    /// <summary>Gets the red of what is lost or about to be, or isn't possible.</summary>
    public static Rgb Lost { get; } = Rgb.Parse("#FFA69C");

    /// <summary>Gets the gold of the one to go for: the plot a character enters for, and a page's one main button.</summary>
    public static Rgb Pick { get; } = Rgb.Parse("#FFD766");

    /// <summary>Gets the blue of things that are with the player already. For bars and large numbers only.</summary>
    public static Rgb Here { get; } = Rgb.Parse("#4A90E8");

    /// <summary>Gets the deep red behind white words: the last day in the navigation, and buttons that delete.</summary>
    public static Rgb StopFill { get; } = Rgb.Parse("#B8342B");

    /// <summary>Gets the colour of a tone.</summary>
    /// <param name="tone">What something means for the player.</param>
    public static Rgb Of(Tone tone) => tone switch
    {
        Tone.Good => Good,
        Tone.Pending => Pending,
        Tone.Estimate => Estimate,
        Tone.Attention => Attention,
        Tone.Lost => Lost,
        Tone.Pick => Pick,
        _ => Plain,
    };

    /// <summary>Gets what a tone's colour means, in the words of the list in Settings › Help.</summary>
    /// <param name="tone">The tone.</param>
    public static string About(Tone tone) => tone switch
    {
        Tone.Good => "Green: open to you now, done, or good news.",
        Tone.Pending => "Light blue: under way, later, or somewhere else for now. An entry waits for its result here.",
        Tone.Estimate => "Lilac: an estimate, not seen yet.",
        Tone.Attention => "Orange: needs a look from you.",
        Tone.Lost => "Red: lost or about to be, or not possible.",
        Tone.Pick => "Gold: the one to go for, such as the plot a character enters for, and the main button.",
        _ => "No colour: good to know, with nothing to do about it.",
    };
}
