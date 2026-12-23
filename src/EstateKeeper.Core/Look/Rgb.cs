namespace EstateKeeper.Core.Look;

/// <summary>An opaque colour.</summary>
/// <param name="R">Red, 0 to 255.</param>
/// <param name="G">Green, 0 to 255.</param>
/// <param name="B">Blue, 0 to 255.</param>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    /// <summary>Reads a colour written as "#49232D".</summary>
    public static Rgb Parse(string hex)
    {
        ArgumentNullException.ThrowIfNull(hex);
        var value = Convert.ToInt32(hex.TrimStart('#'), 16);
        return new Rgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    /// <summary>Gets the colour a share of the way from this one to another.</summary>
    /// <param name="other">The colour to go towards.</param>
    /// <param name="share">0 keeps this colour, 1 gives the other.</param>
    public Rgb Mix(Rgb other, double share) => new(
        Channel(R + ((other.R - R) * share)),
        Channel(G + ((other.G - G) * share)),
        Channel(B + ((other.B - B) * share)));

    /// <summary>Gets the same hue with its saturation capped and its lightness changed, as the district's own near-black.</summary>
    /// <param name="saturation">Works the new saturation out from the old one, both 0 to 1.</param>
    /// <param name="lightness">Multiplies the lightness.</param>
    public Rgb Shade(Func<double, double> saturation, double lightness)
    {
        ArgumentNullException.ThrowIfNull(saturation);
        var (h, s, l) = ToHsl();
        return FromHsl(h, saturation(s), l * lightness);
    }

    /// <summary>
    /// Gets how well text in one colour reads on another, by the WCAG formula: 21 is black on white, 4.5 is the least for
    /// text and 3 for large numbers.
    /// </summary>
    public static double Contrast(Rgb a, Rgb b)
    {
        var (light, dark) = (a.Luminance, b.Luminance);
        if (light < dark)
        {
            (light, dark) = (dark, light);
        }

        return (light + 0.05) / (dark + 0.05);
    }

    /// <inheritdoc/>
    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";

    private double Luminance => (0.2126 * Linear(R)) + (0.7152 * Linear(G)) + (0.0722 * Linear(B));

    private static double Linear(byte channel)
    {
        var c = channel / 255d;
        return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    private static byte Channel(double value) => (byte)Math.Clamp(Math.Floor(value + 0.5), 0, 255);

    private (double Hue, double Saturation, double Lightness) ToHsl()
    {
        double r = R / 255d, g = G / 255d, b = B / 255d;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var lightness = (max + min) / 2;
        var range = max - min;
        if (range == 0)
        {
            return (0, 0, lightness);
        }

        var hue = max == r ? (((g - b) / range) + 6) % 6 : max == g ? ((b - r) / range) + 2 : ((r - g) / range) + 4;
        return (hue * 60, range / (1 - Math.Abs((2 * lightness) - 1)), lightness);
    }

    private static Rgb FromHsl(double hue, double saturation, double lightness)
    {
        var reach = saturation * Math.Min(lightness, 1 - lightness);
        double At(int n)
        {
            var k = (n + (hue / 30)) % 12;
            return 255 * (lightness - (reach * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1))));
        }

        return new Rgb(Channel(At(0)), Channel(At(8)), Channel(At(4)));
    }
}
