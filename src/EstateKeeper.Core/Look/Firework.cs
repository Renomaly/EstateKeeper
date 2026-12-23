using System.Numerics;

namespace EstateKeeper.Core.Look;

/// <summary>A firework's place in the sky over a win.</summary>
/// <param name="X">Its middle, as a share of the picture's width.</param>
/// <param name="Y">Its middle, as a share of the picture's height.</param>
/// <param name="Radius">How far its trails reach, in px at 100% UI scale.</param>
/// <param name="Colour">Its colour.</param>
/// <param name="Seed">What makes its shape different from the others'.</param>
/// <param name="Start">When the first one goes up, in seconds. All the places have theirs nearly together.</param>
/// <param name="Turn">When the next one goes up, in seconds after those first ones are over. From then on they take turns.</param>
/// <param name="Every">How long it takes until it's this place's turn again.</param>
public readonly record struct FireworkSpot(float X, float Y, float Radius, Rgb Colour, int Seed, float Start, float Turn, float Every)
{
    /// <summary>Gets how many trails it has.</summary>
    public int Trails => Radius > 90 ? 110 : Radius > 60 ? 84 : 60;
}

/// <summary>How far a firework has come.</summary>
/// <param name="Round">Which one at its place it is, from 0. Each has a shape of its own.</param>
/// <param name="Climb">How far its spark has climbed from the sea, 0 to 1.</param>
/// <param name="Open">How far it has opened, 0 to 1.</param>
/// <param name="Hang">How far its trails hang down; 1 as in the still picture.</param>
/// <param name="Fade">How far it has gone out, 0 to 1.</param>
public readonly record struct FireworkMoment(int Round, float Climb, float Open, float Hang, float Fade)
{
    private const float Climbing = 0.9f;
    private const float Opening = 1;
    private const float Hanging = 1;
    private const float Fading = 1.4f;

    /// <summary>How long one takes from its spark to its last light, in seconds.</summary>
    public const float Lasting = Climbing + Opening + Hanging + Fading;

    // How much later than its turn one may go up, so they don't keep time like a clock.
    private const double Late = 0.5;

    /// <summary>Gets the moment in the approved picture: open, with nothing gone out yet. It's what shows when nothing moves.</summary>
    public static FireworkMoment Still { get; } = new(0, 1, 1, 1, 0);

    /// <summary>Gets a value indicating whether there's nothing of it to see.</summary>
    public bool Dark => Climb <= 0 || Fade >= 1;

    /// <summary>Gets how much light it gives, 0 to 1.</summary>
    public float Light => Open * (1 - Fade) * (1 - Fade);

    /// <summary>Gets how far the firework at a place has come.</summary>
    /// <param name="spot">The place.</param>
    /// <param name="seconds">How long the fireworks have been going.</param>
    public static FireworkMoment At(in FireworkSpot spot, double seconds)
    {
        var round = 0;
        var at = (float)(seconds - spot.Start);
        var turns = Math.Floor((seconds - Lasting - spot.Turn) / spot.Every);
        if (turns >= 0)
        {
            round = 1 + (int)(turns % 1_000);
            at = (float)(seconds - Lasting - spot.Turn - (turns * spot.Every) - (Late * FireworkTrail.Chance((round * 13) + spot.Seed)));
        }

        var open = Math.Clamp((at - Climbing) / Opening, 0, 1);
        var after = Math.Max(0, at - Climbing - Opening);
        return at <= 0 ? default : new FireworkMoment(
            round,
            Math.Clamp(at / Climbing, 0, 1),
            1 - ((1 - open) * (1 - open) * (1 - open)),
            1 + (after * 0.45f),
            Math.Clamp((after - Hanging) / Fading, 0, 1));
    }
}

/// <summary>One trail of a firework, counted from its middle.</summary>
/// <param name="Way">The way it flies, one long.</param>
/// <param name="Reach">How far it gets, in px at 100% UI scale.</param>
/// <param name="Sag">How far its tip hangs down at the end.</param>
/// <param name="Width">How thick it is.</param>
/// <param name="Tip">How large the spark at its tip is.</param>
/// <param name="Ember">Where the ember under its tip is, or null for a trail without one.</param>
/// <param name="Lasting">How long it stays lit while the firework goes out, 0 to 1.</param>
public readonly record struct FireworkTrail(Vector2 Way, float Reach, float Sag, float Width, float Tip, Vector2? Ember, float Lasting)
{
    /// <summary>Works out a trail (the shapes in the mock-ups Renomaly approved, 2026-12-23).</summary>
    /// <param name="spot">The firework.</param>
    /// <param name="round">Which one at its place it is.</param>
    /// <param name="index">Which trail.</param>
    public static FireworkTrail Of(in FireworkSpot spot, int round, int index)
    {
        var seed = spot.Seed + (round * 7);
        var (u, v, w) = (Chance(index + (seed * 91)), Chance((index * 3.3) + (seed * 17)), Chance((index * 7.7) + (seed * 5)));
        var (sin, cos) = Math.SinCos((index + (u * 0.9)) / spot.Trails * 6.283);

        // As if it flew out of a ball: those that come towards the player look shorter.
        var reach = spot.Radius * Math.Sqrt(1 - (v * 0.92 * v * 0.92)) * (0.86 + (0.2 * w));
        Vector2? ember = w > 0.6 ? new Vector2((float)(cos * 7 * u), (float)(5 + (9 * v))) : null;
        return new FireworkTrail(
            new Vector2((float)cos, (float)sin),
            (float)reach,
            (float)(spot.Radius * 0.13 * (0.6 + (0.7 * w))),
            (float)(0.7 + (0.9 * w)),
            (float)(0.7 + (1.1 * w)),
            ember,
            (float)(0.55 + (0.45 * u)));
    }

    /// <summary>Gets a point of the trail, counted from the firework's middle.</summary>
    /// <param name="along">How far along it, from 0 at its inner end to 1 at its tip.</param>
    /// <param name="moment">How far the firework has come.</param>
    public Vector2 At(float along, in FireworkMoment moment)
    {
        // A curve that leaves the middle straight and bends down towards its tip.
        var back = 1 - along;
        var way = (0.12f * back * back) + (1.1f * back * along) + (along * along);
        var down = (along * along) - (0.1f * back * along);
        return (Way * Reach * way * moment.Open) + new Vector2(0, Sag * down * moment.Open * moment.Open * moment.Hang);
    }

    // The same number between 0 and 1 for the same seed, every time.
    internal static double Chance(double seed)
    {
        var value = Math.Sin((seed * 127.1) + 311.7) * 43758.5453;
        return value - Math.Floor(value);
    }
}

/// <summary>The picture behind a win: fireworks over the sea, and the new home's island in front of them.</summary>
public static class WinPicture
{
    // Up to these sizes the fireworks are as large as in the mock-ups. In a smaller window they're smaller, to stay out of the words.
    private const float WideAt = 900;
    private const float NarrowAt = 560;
    private const float TallAt = 600;

    private static readonly FireworkSpot[] Wide =
    [
        new(0.13f, 0.25f, 104, Rgb.Parse("#FFD766"), 1, 0, 0, 6.2f),
        new(0.885f, 0.215f, 118, Rgb.Parse("#FF9E8C"), 2, 0.5f, 1.2f, 6.2f),
        new(0.27f, 0.47f, 58, Rgb.Parse("#8FE0B5"), 3, 1.6f, 3.7f, 6.2f),
        new(0.765f, 0.47f, 66, Rgb.Parse("#9CC9F5"), 4, 1.1f, 2.5f, 6.2f),
        new(0.945f, 0.52f, 42, Rgb.Parse("#FFD766"), 5, 2.1f, 5, 6.2f),
    ];

    private static readonly FireworkSpot[] Narrow =
    [
        new(0.16f, 0.3f, 62, Rgb.Parse("#FFD766"), 1, 0, 0, 5.2f),
        new(0.86f, 0.27f, 74, Rgb.Parse("#FF9E8C"), 2, 0.6f, 1.7f, 5.2f),
        new(0.62f, 0.4f, 40, Rgb.Parse("#9CC9F5"), 3, 1.4f, 3.5f, 5.2f),
    ];

    /// <summary>Gets where the fireworks are in a window.</summary>
    /// <param name="width">The window's width.</param>
    /// <param name="height">The window's height.</param>
    /// <param name="words">Where the words end that stand in the middle at the top. A firework under them stays clear of them.</param>
    public static IReadOnlyList<FireworkSpot> Spots(float width, float height, float words)
    {
        var (spots, full) = HeaderShape.WidthOf(width) == WindowWidth.Wide ? (Wide, WideAt) : (Narrow, NarrowAt);
        var size = Math.Min(1, Math.Min(width / full, height / TallAt));
        return
        [
            .. spots.Select(s => s with
            {
                Radius = s.Radius * size,
                Y = s.X is > 0.3f and < 0.7f ? Math.Max(s.Y, (words + 6 + (s.Radius * size)) / height) : s.Y,
            }),
        ];
    }

    /// <summary>
    /// Gets where the sea starts, and how large the island is, so that it stands clear between the words and the buttons.
    /// </summary>
    /// <param name="width">The window's width.</param>
    /// <param name="height">The window's height.</param>
    /// <param name="words">Where the words over the island end.</param>
    /// <param name="foot">Where the panel with the buttons starts.</param>
    /// <param name="above">How much of the island's painting is empty above it, at size 1.</param>
    public static (float Sea, float Size) Fit(float width, float height, float words, float foot, float above)
    {
        // The painting meets the sea 196 px down, and its rocks end 84 px under that.
        const float line = 196;
        const float rocks = 84;
        const float gap = 8;
        var narrow = HeaderShape.WidthOf(width) != WindowWidth.Wide;
        var size = Math.Min(narrow ? width / 480 : Math.Min(1.72f, width / 640), Math.Max(0.1f, (foot - words - gap) / (line - above + rocks)));
        return (Math.Min(MathF.Round(height * (narrow ? 0.6f : 0.655f)), MathF.Floor(foot - (rocks * size))), size);
    }
}
