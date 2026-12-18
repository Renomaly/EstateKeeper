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

    /// <summary>Allagan Tomestone of Poetics.</summary>
    public const uint Poetics = 28;

    /// <summary>Purple Crafters' Scrip.</summary>
    public const uint PurpleCrafters = 33913;

    /// <summary>Purple Gatherers' Scrip.</summary>
    public const uint PurpleGatherers = 33914;

    /// <summary>Orange Crafters' Scrip.</summary>
    public const uint OrangeCrafters = 41784;

    /// <summary>Orange Gatherers' Scrip.</summary>
    public const uint OrangeGatherers = 41785;

    /// <summary>
    /// Gets the currency item behind a scrip shop's cost (SpecialShop with UseCurrencyType 16), whose costs under 100
    /// are an index rather than an item. Read from the sheets' own shop names: index 2 is used by "Purple Scrip
    /// Exchange (Materia)", 4 by the purple gatherers' exchanges, 6 and 7 by "Orange Scrip Exchange" crafting and
    /// gathering gear, and 1 by Poetics gear. Any other index is unknown and gets null, so it's left out.
    /// </summary>
    /// <param name="costIndex">The cost's index.</param>
    /// <returns>The currency item, or null.</returns>
    public static uint? ScripShopCurrency(uint costIndex) => costIndex switch
    {
        1 => Poetics,
        2 => PurpleCrafters,
        4 => PurpleGatherers,
        6 => OrangeCrafters,
        7 => OrangeGatherers,
        _ => null,
    };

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
