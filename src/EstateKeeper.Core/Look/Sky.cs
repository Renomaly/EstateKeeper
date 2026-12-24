using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Look;

/// <summary>One colour of a sky.</summary>
/// <param name="Colour">The colour.</param>
/// <param name="At">How far down the picture it stands, from 0 at the top to 1 at the bottom.</param>
public readonly record struct SkyStop(Rgb Colour, float At);

/// <summary>The skies behind the paintings, each three colours from the top down.</summary>
public static class Skies
{
    /// <summary>How much of the words' colour the badge around a number on a sky has. More would hide the number.</summary>
    public const float Badge = 0.1f;

    /// <summary>Gets the open sea by day.</summary>
    public static IReadOnlyList<SkyStop> Sea { get; } = Of(("#5FA8D0", 0), ("#A3D2E0", 0.44f), ("#F0EADA", 0.76f));

    /// <summary>Gets the open sea at dawn, before the next lottery.</summary>
    public static IReadOnlyList<SkyStop> Dawn { get; } = Of(("#7FB2D8", 0), ("#EFCBC2", 0.52f), ("#FFEBC6", 0.8f));

    /// <summary>Gets the open sea by night, while results are out.</summary>
    public static IReadOnlyList<SkyStop> Night { get; } = Of(("#071A32", 0), ("#133C5C", 0.45f), ("#4E8598", 0.8f));

    /// <summary>Gets the night sky over a win, behind the fireworks, from the window's top down to the sea.</summary>
    public static IReadOnlyList<SkyStop> Win { get; } = Of(("#06152B", 0), ("#0E2F4D", 0.53f), ("#2B627E", 1));

    /// <summary>Gets the sky over a home after dark.</summary>
    public static IReadOnlyList<SkyStop> HomeNight { get; } = Of(("#0C1B33", 0), ("#1D3D5C", 0.59f), ("#4A7088", 1));

    /// <summary>Gets the sky over a project without a home.</summary>
    public static IReadOnlyList<SkyStop> Project { get; } = Of(("#86C3CF", 0), ("#CFE5DA", 0.51f), ("#F1E6CC", 0.84f));

    /// <summary>Gets the sky over the places to visit: the market, the storeroom and the terrace.</summary>
    public static IReadOnlyList<SkyStop> Place { get; } = Of(("#5FA8D0", 0), ("#A3D2E0", 0.56f), ("#F0EADA", 0.97f));

    /// <summary>Gets the sky over a home by day.</summary>
    public static IReadOnlyList<SkyStop> For(ResidentialDistrict district) => district switch
    {
        ResidentialDistrict.LavenderBeds => LavenderBeds,
        ResidentialDistrict.Goblet => Goblet,
        ResidentialDistrict.Shirogane => Shirogane,
        ResidentialDistrict.Empyreum => Empyreum,
        _ => Mist,
    };

    private static readonly IReadOnlyList<SkyStop> Mist = Of(("#5C9FC6", 0), ("#A6CFDB", 0.54f), ("#EDE5D5", 0.87f));
    private static readonly IReadOnlyList<SkyStop> LavenderBeds = Of(("#8F86C6", 0), ("#C0A6D2", 0.51f), ("#F2D9C6", 0.87f));
    private static readonly IReadOnlyList<SkyStop> Goblet = Of(("#8FA2CC", 0), ("#D2B0B4", 0.49f), ("#F2D09A", 0.87f));
    private static readonly IReadOnlyList<SkyStop> Shirogane = Of(("#95A6D4", 0), ("#E4B0BC", 0.49f), ("#F3D5BE", 0.87f));
    private static readonly IReadOnlyList<SkyStop> Empyreum = Of(("#7B9AB7", 0), ("#B6CADB", 0.51f), ("#E9EFF4", 0.87f));

    /// <summary>Gets the colour of a sky at a height, from 0 at the top to 1 at the bottom.</summary>
    public static Rgb At(IReadOnlyList<SkyStop> sky, float height)
    {
        ArgumentNullException.ThrowIfNull(sky);
        for (var i = 1; i < sky.Count; i++)
        {
            if (height <= sky[i].At)
            {
                return sky[i - 1].Colour.Mix(sky[i].Colour, (height - sky[i - 1].At) / (sky[i].At - sky[i - 1].At));
            }
        }

        return sky[^1].Colour;
    }

    private static IReadOnlyList<SkyStop> Of(params (string Colour, float At)[] stops) =>
        [.. stops.Select(s => new SkyStop(Rgb.Parse(s.Colour), s.At))];
}
