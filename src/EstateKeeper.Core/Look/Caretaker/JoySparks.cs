using System.Numerics;

namespace EstateKeeper.Core.Look.Caretaker;

/// <summary>One spark of a shower.</summary>
/// <param name="From">Where it is, from where the shower started, in the model's units: right and down.</param>
/// <param name="Size">How large it is.</param>
/// <param name="Light">How bright it is, 0 to 1.</param>
/// <param name="Colour">Which of the colours it has, from 0.</param>
public readonly record struct JoySpark(Vector2 From, float Size, float Light, int Colour);

/// <summary>The sparks that fly up from Caretaker's lantern while it dances: one shower at the start, when it turns around, and at the end.</summary>
public static class JoySparks
{
    /// <summary>How many sparks one shower has.</summary>
    public const int Count = 34;

    /// <summary>How long a shower lasts, in seconds.</summary>
    public const float Lasting = 2.1f;

    /// <summary>How many colours there are.</summary>
    public const int Colours = 3;

    /// <summary>When each shower starts, in seconds from the start of the dance.</summary>
    public static readonly IReadOnlyList<float> Starts = [0.15f, 3.2f, 5.9f];

    /// <summary>Works out one spark, or null when it has gone out or hasn't come yet.</summary>
    /// <param name="shower">Which shower it belongs to.</param>
    /// <param name="index">Which spark of it.</param>
    /// <param name="seconds">How long the dance has gone on.</param>
    public static JoySpark? At(int shower, int index, float seconds)
    {
        var seed = (shower * 61) + index;
        float Chance(double by) => (float)FireworkTrail.Chance(seed * by);
        var age = seconds - Starts[shower] - (0.35f * Chance(1.7));
        var lasts = 1.1f + (0.6f * Chance(2.9));
        if (age <= 0 || age >= lasts)
        {
            return null;
        }

        // Up and out in a fan, slower and slower, and then down.
        var (sin, cos) = MathF.SinCos((-0.5f + (0.88f * (Chance(4.3) - 0.5f))) * MathF.PI);
        var way = (9 + (8 * Chance(5.1))) * (1 - MathF.Exp(-1.6f * age)) / 1.6f;
        var part = age / lasts;
        var twinkle = 0.75f + (0.25f * MathF.Sin((age * 21) + seed));
        return new(
            new Vector2((cos * way) + (0.18f * MathF.Sin((age * 5) + seed)), (sin * way) + (3.4f * age * age)),
            (0.08f + (0.1f * Chance(7.7))) * (1 - (0.5f * part)),
            Math.Min(1, (1 - part) * 2.2f) * twinkle,
            seed % Colours);
    }
}
