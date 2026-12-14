namespace EstateKeeper.Core.Decorating;

/// <summary>Which dye item a colour takes since patch 7.5 merged most dyes into three spectrum dyes.</summary>
public enum DyeBin
{
    /// <summary>The colour keeps its own dye item (Pure White, Jet Black, general-purpose dyes).</summary>
    Own,

    /// <summary>Standard Spectrum Dye: the merchant and crafted colours.</summary>
    Standard,

    /// <summary>Wide Spectrum #1 Dye: mostly Ishgardian Restoration colours.</summary>
    Wide1,

    /// <summary>Wide Spectrum #2 Dye: mostly Cosmic Exploration colours.</summary>
    Wide2,
}

/// <summary>
/// Sorts stain colours into the patch 7.5 spectrum dyes by their English stain name (Renomaly, 2026-12-14:
/// "There's Standard Spectrum Dye, Wide Spectrum #1 Dye and Wide Spectrum #2 Dye"). Lists from the community wiki's Dye page.
/// </summary>
public static class DyeSpectrum
{
    /// <summary>English item names of the three spectrum dyes.</summary>
    public const string StandardName = "Standard Spectrum Dye";

    /// <summary>English name of Wide Spectrum #1 Dye.</summary>
    public const string Wide1Name = "Wide Spectrum #1 Dye";

    /// <summary>English name of Wide Spectrum #2 Dye.</summary>
    public const string Wide2Name = "Wide Spectrum #2 Dye";

    private static readonly HashSet<string> Wide1 = new(StringComparer.OrdinalIgnoreCase)
    {
        "Ruby Red", "Cherry Pink", "Canary Yellow", "Vanilla Yellow", "Dragoon Blue", "Turquoise Blue", "Gunmetal Black", "Pearl White", "Metallic Brass",
    };

    private static readonly HashSet<string> Wide2 = new(StringComparer.OrdinalIgnoreCase)
    {
        "Bright Orange", "Carmine Red", "Neon Pink", "Neon Yellow", "Neon Green", "Azure Blue", "Violet Purple",
        "Metallic Pink", "Metallic Ruby Red", "Metallic Cobalt Green", "Metallic Dark Blue",
    };

    private static readonly HashSet<string> Standard = new(StringComparer.OrdinalIgnoreCase)
    {
        "Snow White", "Ash Grey", "Goobbue Grey", "Slate Grey", "Charcoal Grey", "Soot Black", "Rose Pink", "Lilac Purple", "Rolanberry Red",
        "Dalamud Red", "Rust Red", "Wine Red", "Coral Pink", "Blood Red", "Salmon Pink", "Sunset Orange", "Mesa Red", "Bark Brown",
        "Chocolate Brown", "Russet Brown", "Kobold Brown", "Cork Brown", "Qiqirn Brown", "Opo-opo Brown", "Aldgoat Brown", "Pumpkin Orange",
        "Acorn Brown", "Orchard Brown", "Chestnut Brown", "Gobbiebag Brown", "Shale Brown", "Mole Brown", "Loam Brown", "Bone White",
        "Ul Brown", "Desert Yellow", "Honey Yellow", "Millioncorn Yellow", "Coeurl Yellow", "Cream Yellow", "Halatali Yellow", "Raisin Brown",
        "Mud Green", "Sylph Green", "Lime Green", "Moss Green", "Meadow Green", "Olive Green", "Marsh Green", "Apple Green", "Cactuar Green",
        "Hunter Green", "Ochu Green", "Adamantoise Green", "Nophica Green", "Deepwood Green", "Celeste Green", "Turquoise Green", "Morbol Green",
        "Ice Blue", "Sky Blue", "Seafog Blue", "Peacock Blue", "Rhotano Blue", "Corpse Blue", "Ceruleum Blue", "Woad Blue", "Ink Blue",
        "Raptor Blue", "Othard Blue", "Storm Blue", "Void Blue", "Royal Blue", "Midnight Blue", "Shadow Blue", "Abyssal Blue",
        "Lavender Purple", "Gloom Purple", "Currant Purple", "Iris Purple", "Grape Purple", "Lotus Pink", "Colibri Pink", "Plum Purple", "Regal Purple",
    };

    /// <summary>Gets the dye a colour uses from its English stain name ("Dalamud Red", with or without " Dye").</summary>
    public static DyeBin Of(string englishStainName)
    {
        var name = englishStainName.Trim();
        if (name.EndsWith(" Dye", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }

        return Wide1.Contains(name) ? DyeBin.Wide1
            : Wide2.Contains(name) ? DyeBin.Wide2
            : Standard.Contains(name) ? DyeBin.Standard
            : DyeBin.Own;
    }

    /// <summary>Gets the English item name of a spectrum dye, or null for colours that keep their own dye.</summary>
    public static string? ItemName(DyeBin bin) => bin switch
    {
        DyeBin.Standard => StandardName,
        DyeBin.Wide1 => Wide1Name,
        DyeBin.Wide2 => Wide2Name,
        _ => null,
    };
}
