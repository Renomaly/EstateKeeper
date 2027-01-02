namespace EstateKeeper.Core.Shopping;

/// <summary>Short names for the cities the game splits into several zones, for a narrow column.</summary>
public static class CityNames
{
    /// <summary>Gets the city of a zone: "Limsa Lominsa" for its Lower Decks, "Ul'dah" for the Steps of Nald.</summary>
    /// <param name="zone">The zone's name, as the game has it in English.</param>
    /// <returns>The city, or null when the name has no shorter one.</returns>
    public static string? Short(string zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        const string Limsa = "Limsa Lominsa";
        return zone.Length > Limsa.Length && zone.StartsWith(Limsa, StringComparison.Ordinal) ? Limsa
            : zone.IndexOf(" - ", StringComparison.Ordinal) is > 0 and var dash ? zone[..dash]
            : null;
    }
}
