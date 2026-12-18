namespace EstateKeeper.Core.Shopping;

/// <summary>
/// The currencies a shopping run may spend at an exchange (general shopping step 3, Renomaly approved
/// estatekeeper/currency-shopping-concept.png, 2026-12-18): Allagan Tomestones of Poetics and crafters' and
/// gatherers' scrips. Other tokens (tribe currencies, hunt seals, Bicolor gemstones) stay "get by hand".
/// </summary>
public static class ExchangeCurrencies
{
    /// <summary>The most pieces one exchange hands over, as in a merchant's shop.</summary>
    public const int MostPerExchange = 99;

    /// <summary>Gets whether the run may spend the currency with this name.</summary>
    /// <param name="currencyName">The currency item's name in the client's language.</param>
    /// <returns>True for Poetics and scrips.</returns>
    public static bool Supported(string? currencyName)
    {
        var name = currencyName?.Trim() ?? string.Empty;
        return name.EndsWith("Tomestone of Poetics", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("Crafters' Scrip", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("Gatherers' Scrip", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Gets the short plural the Shopping tab shows: "Poetics", "Purple Crafters' Scrips".</summary>
    /// <param name="currencyName">The currency item's name.</param>
    /// <returns>The short name.</returns>
    public static string Short(string currencyName)
    {
        var name = currencyName.Trim();
        if (name.EndsWith("Tomestone of Poetics", StringComparison.OrdinalIgnoreCase))
        {
            return "Poetics";
        }

        return name.EndsWith("Scrip", StringComparison.OrdinalIgnoreCase) ? name + "s" : name;
    }

    /// <summary>Gets how many pieces one exchange buys: what's still needed, a stack, 99, and what the balance covers.</summary>
    /// <param name="left">Pieces still needed.</param>
    /// <param name="cost">What one costs in the currency.</param>
    /// <param name="stack">The item's stack size.</param>
    /// <param name="held">The currency on hand.</param>
    /// <returns>The pieces to exchange for now; 0 when the balance doesn't cover one.</returns>
    public static int Amount(int left, long cost, int stack, long held)
    {
        if (left <= 0 || cost <= 0 || held < cost)
        {
            return 0;
        }

        return (int)Math.Min(Math.Min(left, Math.Max(1, stack)), Math.Min(MostPerExchange, held / cost));
    }
}
