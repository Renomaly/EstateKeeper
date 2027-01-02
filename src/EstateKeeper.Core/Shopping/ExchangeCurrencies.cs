namespace EstateKeeper.Core.Shopping;

/// <summary>
/// The currencies a shopping run may spend at an exchange (general shopping step 3, Renomaly approved
/// estatekeeper/currency-shopping-concept.png, 2026-12-18): Allagan Tomestones of Poetics, crafters' and gatherers'
/// scrips, since 2026-12-27 hunt seals, Bicolor gemstones and the allied societies' currencies, and since 2027-01-02
/// Allagan Tomestones of Mathematics. Any other token stays "get by hand". Currencies are told apart by their item, so it works in every language.
/// </summary>
public static class ExchangeCurrencies
{
    /// <summary>The most pieces one exchange hands over, as in a merchant's shop.</summary>
    public const int MostPerExchange = 99;

    /// <summary>Allagan Tomestone of Poetics.</summary>
    public const uint Poetics = 28;

    /// <summary>Allagan Tomestone of Mathematics, from the duties of Dawntrail.</summary>
    public const uint Mathematics = 48;

    // What kind of thing a shop's cost is, when its number is a place in a list rather than an item.
    private const byte TomestoneCost = 2;

    /// <summary>Purple Crafters' Scrip.</summary>
    public const uint PurpleCrafters = 33913;

    /// <summary>Purple Gatherers' Scrip.</summary>
    public const uint PurpleGatherers = 33914;

    /// <summary>Orange Crafters' Scrip.</summary>
    public const uint OrangeCrafters = 41784;

    /// <summary>Orange Gatherers' Scrip.</summary>
    public const uint OrangeGatherers = 41785;

    /// <summary>Allied Seal, from the hunts of A Realm Reborn. Shops name it by this number, which is below 100 like an index.</summary>
    public const uint AlliedSeal = 27;

    /// <summary>Centurio Seal, from the hunts of Heavensward and Stormblood.</summary>
    public const uint CenturioSeal = 10307;

    /// <summary>Sack of Nuts, from the hunts since Shadowbringers.</summary>
    public const uint SackOfNuts = 26533;

    /// <summary>Bicolor Gemstone, from FATEs since Shadowbringers.</summary>
    public const uint BicolorGemstone = 26807;

    // What each currency is called when there are several, as the game's own item list has it.
    private static readonly Dictionary<uint, string> Plurals = new()
    {
        [Poetics] = "Poetics",
        [Mathematics] = "Mathematics",
        [AlliedSeal] = "Allied Seals",
        [CenturioSeal] = "Centurio Seals",
        [SackOfNuts] = "Sacks of Nuts",
        [BicolorGemstone] = "Bicolor Gemstones",
    };

    // The currencies of the allied societies (tribes), each taken only by its own society's trader.
    private static readonly Dictionary<uint, string> Societies = new()
    {
        [21073] = "Ixali Oaknots",
        [21074] = "Vanu Whitebones",
        [21075] = "Sylphic Goldleaves",
        [21076] = "Steel Amalj'ok",
        [21077] = "Rainbowtide Psashps",
        [21078] = "Titan Cobaltpieces",
        [21079] = "Black Copper Gil",
        [21080] = "Carved Kupo Nuts",
        [21081] = "Kojin Sango",
        [21935] = "Ananta Dreamstaves",
        [22525] = "Namazu Koban",
        [28186] = "Fae Fancies",
        [28187] = "Qitari Compliments",
        [28188] = "Hammered Frogments",
        [36657] = "Arkasodara Pana",
        [37854] = "Omicron Omnitokens",
        [38952] = "Loporrit Carats",
        [44472] = "Pelu Pelplumes",
        [46178] = "Yok Huy Wards",
        [48084] = "Mamool Ja Nanook",
    };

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

    /// <summary>
    /// Gets the item a special shop's cost stands for. Numbers under 100 are a place in a list, not an item: scrip shops
    /// (currency type 16) use a fixed list, tomestone shops (2 and 4) the game's tomestones. A few shops of type 4 take
    /// scrips, such as Quinnana's Splendorous tools, and their cost says so: read as tomestones, they'd ask for
    /// Mathematics. Anything that doesn't resolve is null, so a cost is left out rather than shown in the wrong currency.
    /// </summary>
    /// <param name="cost">The cost's number.</param>
    /// <param name="costType">The cost's own type: 2 for a tomestone, 3 for a scrip.</param>
    /// <param name="shopType">The shop's currency type.</param>
    /// <param name="tomestones">The tomestone item at each place of the game's list.</param>
    /// <returns>The currency item, or null.</returns>
    public static uint? CostItem(uint cost, byte costType, byte shopType, IReadOnlyDictionary<uint, uint> tomestones)
    {
        if (cost >= 100)
        {
            return cost;
        }

        return shopType switch
        {
            16 => ScripShopCurrency(cost),
            4 when cost == AlliedSeal => cost,
            2 or 4 when costType == TomestoneCost && tomestones.TryGetValue(cost, out var tomestone) => tomestone,
            _ => null,
        };
    }

    /// <summary>Gets whether the run may spend a currency.</summary>
    /// <param name="currency">The currency's item.</param>
    /// <returns>True for Poetics, Mathematics, scrips, hunt seals, Bicolor gemstones and the allied societies' currencies.</returns>
    public static bool Supported(uint currency) =>
        currency is PurpleCrafters or PurpleGatherers or OrangeCrafters or OrangeGatherers || Plurals.ContainsKey(currency) || Societies.ContainsKey(currency);

    /// <summary>Gets the short plural the Shopping tab shows: "Poetics", "Purple Crafters' Scrips", "Bicolor Gemstones".</summary>
    /// <param name="currency">The currency's item.</param>
    /// <param name="currencyName">The item's name.</param>
    /// <returns>The short name.</returns>
    public static string Short(uint currency, string currencyName)
    {
        if (Plurals.TryGetValue(currency, out var plural) || Societies.TryGetValue(currency, out plural))
        {
            return plural;
        }

        var name = currencyName.Trim();
        return name.EndsWith("Scrip", StringComparison.OrdinalIgnoreCase) ? name + "s" : name;
    }

    /// <summary>Gets one word for a currency, for a narrow column.</summary>
    /// <param name="currency">The currency's item.</param>
    /// <returns>The word, such as "scrips".</returns>
    public static string Tiny(uint currency) => currency switch
    {
        Poetics => "Poetics",
        Mathematics => "Mathematics",
        AlliedSeal or CenturioSeal => "seals",
        SackOfNuts => "nuts",
        BicolorGemstone => "gemstones",
        _ => Societies.ContainsKey(currency) ? "tokens" : "scrips",
    };

    /// <summary>
    /// Gets the Grand Company whose members a hunt's exchange serves, or 0 for anyone. The three shops with the elite gear
    /// of each company are named after it and have nothing else.
    /// </summary>
    /// <param name="shop">The special shop.</param>
    /// <returns>1 for the Maelstrom, 2 for the Twin Adder, 3 for the Immortal Flames, or 0.</returns>
    public static uint CompanyOf(uint shop) => shop is >= 1769514 and <= 1769516 ? shop - 1769513 : 0;

    /// <summary>
    /// Gets the trader of a Shadowbringers gemstone shop, or null for any other shop. The game's data names the traders of
    /// later zones (FateShop), but these eight only in a script. The shops hold their own zone's riding map, and the
    /// traders stand in those zones, which is how they were matched.
    /// </summary>
    /// <param name="trader">The merchant.</param>
    /// <returns>The special shop, or null.</returns>
    public static uint? GemstoneShopOf(uint trader) => trader switch
    {
        1027998 => 1769957, // Gramsol, the Crystarium
        1027538 => 1769958, // Pedronille, Eulmore
        1027385 => 1769959, // Siulmet, Lakeland
        1027497 => 1769960, // Zumutt, Kholusia
        1027892 => 1769961, // Halden, Amh Araeng
        1027665 => 1769962, // Sul Lad, Il Mheg
        1027709 => 1769963, // Nacille, the Rak'tika Greatwood
        1027766 => 1769964, // Goushs Ooan, the Tempest
        _ => null,
    };

    /// <summary>
    /// Gets whether a number in an exchange line's quest field is no quest. Gemstone traders keep the shared FATE rank a
    /// line needs there, which EstateKeeper can't read, so those lines stay by hand.
    /// </summary>
    /// <param name="quest">The number in the field.</param>
    /// <returns>True when the line needs something other than a quest.</returns>
    public static bool NeedsMoreThanAQuest(uint quest) => quest is > 0 and < 65_536;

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
