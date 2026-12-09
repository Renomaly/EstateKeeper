using System.Globalization;

namespace EstateKeeper.Core.Housing;

/// <summary>Formats gil amounts.</summary>
public static class Gil
{
    /// <summary>Formats compactly: "950", "450,000", "3M", "16.5M", "1.2B". No "K", which not every player knows.</summary>
    public static string Short(long gil)
    {
        var culture = CultureInfo.InvariantCulture;
        var abs = Math.Abs(gil);
        return abs switch
        {
            >= 1_000_000_000 => Trim(gil / 1_000_000_000d, culture) + "B",
            >= 1_000_000 => Trim(gil / 1_000_000d, culture) + "M",
            _ => gil.ToString("N0", culture),
        };
    }

    /// <summary>Formats with thousands separators: "3,000,000 gil".</summary>
    public static string Full(long gil) => gil.ToString("N0", CultureInfo.InvariantCulture) + " gil";

    private static string Trim(double value, CultureInfo culture) =>
        (Math.Truncate(value * 10) / 10).ToString("0.#", culture);
}
