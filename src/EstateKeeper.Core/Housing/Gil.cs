using System.Globalization;

namespace EstateKeeper.Core.Housing;

/// <summary>Formats gil amounts.</summary>
public static class Gil
{
    /// <summary>
    /// Formats compactly, to the nearest tenth of a million: "950", "450,000", "3M", "3.2M" for a plot of 3,187,500, "1.2B".
    /// No "K", which not every player knows.
    /// </summary>
    public static string Short(long gil) => Math.Abs(gil) switch
    {
        >= 999_950_000 => Tenths(gil, 1_000_000_000) + "B",
        >= 1_000_000 => Tenths(gil, 1_000_000) + "M",
        _ => gil.ToString("N0", CultureInfo.InvariantCulture),
    };

    /// <summary>Formats with thousands separators: "3,000,000 gil".</summary>
    public static string Full(long gil) => gil.ToString("N0", CultureInfo.InvariantCulture) + " gil";

    private static string Tenths(long gil, long unit) =>
        (Math.Round(gil * 10d / unit, MidpointRounding.AwayFromZero) / 10).ToString("0.#", CultureInfo.InvariantCulture);
}
