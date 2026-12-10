namespace EstateKeeper.Core.Live;

/// <summary>Lottery odds, assuming each plot draws one winner uniformly from its entries.</summary>
public static class WinOdds
{
    /// <summary>
    /// Odds of winning a plot "if entries stopped now". When <paramref name="includesYou"/> is true the count
    /// already includes your entry; otherwise your entry would be one more.
    /// </summary>
    public static double Now(int entries, bool includesYou)
    {
        var total = includesYou ? Math.Max(entries, 1) : Math.Max(entries, 0) + 1;
        return 1.0 / total;
    }

    /// <summary>Odds that at least one of several entries (on different plots) wins.</summary>
    public static double AtLeastOne(IEnumerable<double> odds)
    {
        ArgumentNullException.ThrowIfNull(odds);
        return 1.0 - odds.Aggregate(1.0, (miss, p) => miss * (1.0 - Math.Clamp(p, 0, 1)));
    }

    /// <summary>Formats odds as "1 in 12 (8%)", or "Likely uncontested" when nobody else has entered.</summary>
    public static string Describe(int entries, bool includesYou)
    {
        var others = includesYou ? entries - 1 : entries;
        if (others <= 0)
        {
            return "No other entries yet";
        }

        var total = others + 1;
        return $"1 in {total} ({Percent(1.0 / total)})";
    }

    /// <summary>Formats a chance with more detail for small values, such as "0.95%" or "25%".</summary>
    public static string PercentFine(double p) => p > 0.99 ? ">99%" : p >= 0.1 ? $"{Math.Round(p * 100):0}%" : p >= 0.0001 ? $"{p * 100:0.##}%" : "<0.01%";

    /// <summary>Formats a probability as a whole percentage, "<1%" or ">99%" (never "100%": nothing here is certain).</summary>
    public static string Percent(double p) => p < 0.005 ? "<1%" : p > 0.99 ? ">99%" : $"{Math.Round(p * 100):0}%";
}
