namespace EstateKeeper.Core.Housing;

/// <summary>Builds the housing address text that Lifestream's <c>/li</c> command understands.</summary>
public static class TravelAddress
{
    /// <summary>Gets an address such as "Adamantoise, Mist, W5, P12". Ward and plot are 1-based, as shown in game.</summary>
    public static string For(string world, ResidentialDistrict district, int ward, int plot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(world);
        ArgumentOutOfRangeException.ThrowIfLessThan(ward, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(plot, 1);
        return $"{world.Trim()}, {CityWord(district)}, W{ward}, P{plot}";
    }

    /// <summary>Gets a ward address such as "Adamantoise, Mist, W5": Lifestream teleports to that ward without walking to a plot.</summary>
    public static string Ward(string world, ResidentialDistrict district, int ward)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(world);
        ArgumentOutOfRangeException.ThrowIfLessThan(ward, 1);
        return $"{world.Trim()}, {CityWord(district)}, W{ward}";
    }

    /// <summary>Gets the address to copy and share, such as "Lavender Beds · W9 P33" (no world: Renomaly, 2026-12-11).</summary>
    public static string Copyable(ResidentialDistrict district, int ward, int plot) =>
        $"{HousingInfo.Name(district).Replace("The ", string.Empty, StringComparison.Ordinal)} · W{ward} P{plot}";

    // Lifestream matches districts by keyword ("mist", "lavender", "goblet", "shiro", "empy").
    private static string CityWord(ResidentialDistrict district) => district switch
    {
        ResidentialDistrict.LavenderBeds => "Lavender Beds",
        ResidentialDistrict.Goblet => "Goblet",
        _ => HousingInfo.Name(district),
    };
}
