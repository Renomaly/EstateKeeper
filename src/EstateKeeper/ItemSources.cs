using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Shopping;
using Lumina.Excel.Sheets;

namespace EstateKeeper;

/// <summary>
/// Where an item comes from, read once from the game's data (Renomaly's approved Decorate concept, 2026-12-13):
/// its crafting recipe, the gil shops that sell it (any item) and special shops that trade a furnishing or a crop's seeds for
/// scrips, seals or tokens.
/// Everything else (events, achievements, quests, dungeons) shows as "other source".
/// </summary>
internal sealed class ItemSources
{
    /// <summary>A merchant and where they stand. Place is empty when the game doesn't place them on a map.</summary>
    public sealed record Vendor(string Name, string Place, uint Territory, uint Map, float X, float Z, string Coords, uint NpcId = 0, float Y = 0)
    {
        /// <summary>"Housing Merchant, Mist" or just the name.</summary>
        public string Label => Place.Length > 0 ? $"{Name}, {Place}" : Name;
    }

    // The hunt's currency. Its shops name the item itself, though its number is as low as the places in the other lists.
    private const uint AlliedSeal = 27;

    private static readonly string[] Jobs = ["CRP", "BSM", "ARM", "GSM", "LTW", "WVR", "ALC", "CUL"];

    private readonly Dictionary<uint, CraftRecipe> recipes = [];
    private readonly Dictionary<uint, long> gilShops = [];
    private readonly Dictionary<uint, string> specialShops = [];
    private readonly Dictionary<uint, HashSet<uint>> gilShopIds = [];

    // The quests an item needs in a gil shop, where it needs any; the shop's own quest is read from its row.
    private readonly Dictionary<(uint Shop, uint Item), List<uint>> gilItemQuests = [];

    // The achievement an item needs in a gil shop, where it needs one.
    private readonly Dictionary<(uint Shop, uint Item), uint> gilItemAchievements = [];
    private readonly Dictionary<uint, HashSet<uint>> specialShopIds = [];
    private volatile Dictionary<uint, List<Vendor>>? vendorsByShop;

    // Every place a merchant stands, by NPC and territory. A housing district's merchants stand in each ward and
    // subdivision, so the shopping run walks to the nearest copy, not the first one in the sheet (Renomaly, 2026-12-14).
    private static readonly Dictionary<(uint Npc, uint Territory), List<System.Numerics.Vector3>> AllSpots = [];
    private readonly Dictionary<uint, IReadOnlyList<(uint ItemId, string Name)>> shopLines = [];

    // Exchanges that trade an item for a currency the run may spend, by the item they hand over (general shopping step 3).
    private readonly Dictionary<uint, List<CurrencyOffer>> currencyOffers = [];

    /// <summary>
    /// One exchange line: the special shop, the currency it takes (an Item row), what one trade costs and how many
    /// pieces it hands over (always one: trades for a bundle are left for the player).
    /// </summary>
    public sealed record CurrencyOffer(uint ShopId, uint Currency, string CurrencyName, long Cost, int Yield)
    {
        /// <summary>Gets the short plural shown in the Shopping tab, such as "Poetics".</summary>
        public string Short => Core.Shopping.ExchangeCurrencies.Short(Currency, CurrencyName);

        /// <summary>Gets the quests the shop and this line of it need; 0 is none.</summary>
        public IReadOnlyList<uint> Quests { get; init; } = [];

        /// <summary>Gets the achievement this line needs, or 0.</summary>
        public uint Achievement { get; init; }

        /// <summary>Gets the cost of one piece, rounded up when a trade hands over several.</summary>
        public long Each => (Cost + Math.Max(1, Yield) - 1) / Math.Max(1, Yield);
    }

    public ItemSources(HashSet<uint> furnishings)
    {
        // Seeds come for seals too: seven crops for Allied Seals and two for those of a Grand Company.
        HashSet<uint> named = [.. furnishings, .. Core.Gardening.Crops.All.Select(c => c.Seed)];
        foreach (var recipe in Plugin.DataManager.GetExcelSheet<Recipe>())
        {
            var result = recipe.ItemResult.RowId;
            if (result == 0 || recipes.ContainsKey(result))
            {
                continue;
            }

            var ingredients = new List<(uint, int)>();
            for (var i = 0; i < recipe.Ingredient.Count && i < recipe.AmountIngredient.Count; i++)
            {
                var id = recipe.Ingredient[i].RowId;
                var amount = recipe.AmountIngredient[i];
                if (id != 0 && amount > 0)
                {
                    ingredients.Add((id, amount));
                }
            }

            if (ingredients.Count == 0)
            {
                continue;
            }

            var job = recipe.CraftType.RowId < Jobs.Length ? Jobs[recipe.CraftType.RowId] : "Crafter";
            var level = recipe.RecipeLevelTable.IsValid ? recipe.RecipeLevelTable.Value.ClassJobLevel : 0;
            recipes[result] = new CraftRecipe(recipe.RowId, result, Math.Max(1, (int)recipe.AmountResult), job, level, ingredients);
        }

        var items = Plugin.DataManager.GetExcelSheet<Item>();
        foreach (var shop in Plugin.DataManager.GetSubrowExcelSheet<GilShopItem>())
        {
            foreach (var entry in shop)
            {
                // Every item a gil shop sells, not just furnishings: the Shopping tab's lists buy any item from
                // merchants too (general shopping step 2, 2026-12-18).
                var id = entry.Item.RowId;
                if (id == 0)
                {
                    continue;
                }

                if (!gilShops.ContainsKey(id) && items.GetRowOrDefault(id) is { } item && item.PriceMid > 0)
                {
                    gilShops[id] = item.PriceMid;
                }

                AddShop(gilShopIds, id, entry.RowId);
                var quests = entry.QuestRequired.Select(q => q.RowId).Where(q => q != 0).ToList();
                if (quests.Count > 0)
                {
                    gilItemQuests[(entry.RowId, id)] = quests;
                }

                if (entry.AchievementRequired.RowId != 0)
                {
                    gilItemAchievements[(entry.RowId, id)] = entry.AchievementRequired.RowId;
                }
            }
        }

        var tomestones = Plugin.DataManager.GetExcelSheet<TomestonesItem>().Where(t => t.Tomestones.RowId != 0 && t.Item.RowId != 0)
            .GroupBy(t => t.Tomestones.RowId).ToDictionary(g => g.Key, g => g.First().Item.RowId);
        // A gemstone trader of a later zone opens a bigger shop at each shared FATE rank. EstateKeeper can't read the rank,
        // so only what the first one has is planned, which the bigger ones have too.
        var rankShops = Plugin.DataManager.GetExcelSheet<FateShop>().SelectMany(f => f.SpecialShop.Skip(1)).Select(s => s.RowId).Where(id => id != 0).ToHashSet();
        foreach (var shop in Plugin.DataManager.GetExcelSheet<SpecialShop>())
        {
            foreach (var entry in shop.Item)
            {
                // Trades of a currency for any item: one currency in, one item out (general shopping step 3).
                var costs = entry.ItemCosts.Where(c => c.ItemCost.RowId != 0 && c.CurrencyCost > 0).ToList();
                var gets = entry.ReceiveItems.Where(r => r.Item.RowId != 0 && r.ReceiveCount > 0).ToList();
                // Trades that hand over one piece only, so pieces and trades are the same count for the run.
                if (costs.Count == 1 && gets.Count == 1 && gets[0].ReceiveCount == 1 && !gets[0].ReceiveHq
                    && !rankShops.Contains(shop.RowId) && !Core.Shopping.ExchangeCurrencies.NeedsMoreThanAQuest(entry.Quest.RowId)
                    && CurrencyItem(costs[0].ItemCost.RowId, shop.UseCurrencyType, tomestones) is { } paidIn
                    && items.GetRowOrDefault(paidIn) is { } currencyRow
                    && Core.Shopping.ExchangeCurrencies.Supported(paidIn))
                {
                    var got = gets[0].Item.RowId;
                    if (!currencyOffers.TryGetValue(got, out var offers))
                    {
                        currencyOffers[got] = offers = [];
                    }

                    if (!offers.Any(o => o.ShopId == shop.RowId))
                    {
                        offers.Add(new CurrencyOffer(shop.RowId, paidIn, currencyRow.Name.ToString(), costs[0].CurrencyCost, (int)gets[0].ReceiveCount)
                        {
                            Quests = [shop.Quest.RowId, entry.Quest.RowId],
                            Achievement = entry.AchievementUnlock.RowId,
                        });
                    }
                }

                foreach (var receive in entry.ReceiveItems)
                {
                    var id = receive.Item.RowId;
                    if (!named.Contains(id))
                    {
                        continue;
                    }

                    AddShop(specialShopIds, id, shop.RowId);
                    if (specialShops.ContainsKey(id))
                    {
                        continue;
                    }

                    var cost = entry.ItemCosts.FirstOrDefault(c => c.ItemCost.RowId != 0 && c.CurrencyCost > 0);
                    var currency = cost.ItemCost.RowId >= 100 && items.GetRowOrDefault(cost.ItemCost.RowId) is { } c ? c.Name.ToString()
                        : cost.ItemCost.RowId == AlliedSeal && !tomestones.ContainsKey(AlliedSeal) ? AlliedSeals(items)
                        : string.Empty;
                    specialShops[id] = currency.Length > 0 && cost.CurrencyCost > 0 ? $"{cost.CurrencyCost:N0} {currency}" : "special currency";
                }
            }
        }

        // Grand Company seals and company credits buy furnishings too (Mog Station items sold in game, 2026-12-21).
        // They only name the cost: these trades are done by hand, so no vendor is added.
        foreach (var shop in Plugin.DataManager.GetSubrowExcelSheet<GCScripShopItem>())
        {
            foreach (var entry in shop)
            {
                var id = entry.Item.RowId;
                if (named.Contains(id) && !specialShops.ContainsKey(id) && entry.CostGCSeals > 0)
                {
                    specialShops[id] = $"{entry.CostGCSeals:N0} company seals";
                }
            }
        }

        foreach (var shop in Plugin.DataManager.GetExcelSheet<FccShop>())
        {
            foreach (var entry in shop.ItemData)
            {
                var id = entry.Item.RowId;
                if (named.Contains(id) && !specialShops.ContainsKey(id) && entry.Cost > 0)
                {
                    specialShops[id] = $"{entry.Cost:N0} company credits";
                }
            }
        }
    }

    // No shop takes only one of them, so they're named as many.
    private static string AlliedSeals(Lumina.Excel.ExcelSheet<Item> items) =>
        items.GetRowOrDefault(AlliedSeal) is not { } seal ? string.Empty : seal.Plural.ToString() is { Length: > 0 } many ? many : seal.Name.ToString();

    /// <summary>
    /// Gets the item a special shop's cost id stands for. Ids under 100 are an index, not an item: scrip shops
    /// (currency type 16) use a fixed list (CurrencyScripConvert isn't it: DalamudQA found no scrip item planned,
    /// 2026-12-18), tomestone shops (2 and 4) index the Tomestones sheet. Anything that doesn't resolve is null, so a
    /// cost read wrongly is left out rather than shown as the wrong currency.
    /// </summary>
    private static uint? CurrencyItem(uint costId, byte currencyType, Dictionary<uint, uint> tomestones)
    {
        if (costId >= 100)
        {
            return costId;
        }

        return currencyType switch
        {
            16 => Core.Shopping.ExchangeCurrencies.ScripShopCurrency(costId),
            4 when costId == Core.Shopping.ExchangeCurrencies.AlliedSeal => costId,
            2 or 4 when tomestones.TryGetValue(costId, out var tomestone) => tomestone,
            _ => null,
        };
    }

    /// <summary>
    /// Gets the exchanges that trade the item for a currency (general shopping step 3), cheapest first. Only
    /// exchanges whose merchant the game places on a map are returned with a vendor; see <see cref="CurrencyVendors"/>.
    /// </summary>
    public IReadOnlyList<CurrencyOffer> CurrencyOffers(uint itemId)
    {
#if QA_BUILD
        // While a QA scenario is loaded its exchanges are the only ones, as with gil merchants (DalamudQA, 2026-12-18).
        if (Qa.ShoppingSimulation.Merchants is { } simulated)
        {
            return [.. simulated.Where(m => m.Currency != 0).SelectMany(m => m.Items.Where(i => i.ItemId == itemId)
                .Select(i => new CurrencyOffer(m.ShopId, m.Currency, Name(m.Currency), i.Price, 1))).OrderBy(o => o.Each).ThenBy(o => o.ShopId)];
        }
#endif
        return currencyOffers.TryGetValue(itemId, out var offers) ? [.. offers.OrderBy(o => o.Each).ThenBy(o => o.ShopId)] : [];
    }

    /// <summary>Gets every item an exchange hands over for a currency the run may spend, for the Shopping tab's search.</summary>
    public IReadOnlyCollection<uint> CurrencyItemIds => currencyOffers.Keys;

    /// <summary>Gets the merchants that run an exchange, with the shop, for the shopping run.</summary>
    public IReadOnlyList<(Vendor Vendor, uint ShopId)> CurrencyVendors(uint shopId)
    {
#if QA_BUILD
        if (Qa.ShoppingSimulation.Merchants is { } simulated)
        {
            return [.. simulated.Where(m => m.Currency != 0 && m.ShopId == shopId).Select(m => (Qa.ShoppingSimulation.VendorOf(m), m.ShopId))];
        }
#endif
        return EnsureVendors().TryGetValue(shopId, out var vendors) ? [.. vendors.Where(v => v.Territory != 0).Select(v => (v, shopId))] : [];
    }

    /// <summary>
    /// Gets the cheapest exchange for the item in each currency a merchant on a map takes from this character now. One the
    /// character can pay for comes first, then the cheapest.
    /// </summary>
    public IReadOnlyList<CurrencyOffer> ReachableCurrencyOffers(uint itemId)
    {
        var offers = CurrencyOffers(itemId).Where(o => CurrencyVendors(o.ShopId).Count > 0 && ExchangeLock(o, itemId) is null && Serves(o))
            .GroupBy(o => o.Currency).Select(g => g.First()).ToList();
        return offers.Count < 2 ? offers : [.. offers.OrderBy(o => Windows.ShoppingWindow.CurrencyHeld(o.Currency) >= o.Each ? 0 : 1).ThenBy(o => o.Each)];
    }

    /// <summary>Gets the quest or achievement every exchange on a map needs before it hands the item over, or null when one does now or none is on a map.</summary>
    public MerchantLock? ExchangeLockedBy(uint itemId)
    {
        var locks = CurrencyOffers(itemId).Where(o => CurrencyVendors(o.ShopId).Count > 0 && Serves(o)).Select(o => ExchangeLock(o, itemId)).ToList();
        return locks.Contains(null) ? null : locks.FirstOrDefault();
    }

    // Whether the exchange is for this character's Grand Company, or for anyone.
    private static bool Serves(CurrencyOffer offer) =>
        Core.Shopping.ExchangeCurrencies.CompanyOf(offer.ShopId) is var company && (company == 0 || !Plugin.PlayerState.IsLoaded || Plugin.PlayerState.GrandCompany.RowId == company);

    private static MerchantLock? ExchangeLock(CurrencyOffer offer, uint itemId)
    {
#if QA_BUILD
        if (Qa.ShoppingSimulation.Merchants is { } simulated)
        {
            return simulated.FirstOrDefault(m => m.ShopId == offer.ShopId)?.Lock;
        }
#endif
        return LockOf(0, offer.Quests, offer.Achievement, itemId);
    }

    /// <summary>Gets an item's recipe, or null when it isn't crafted.</summary>
    public CraftRecipe? Recipe(uint itemId) => recipes.GetValueOrDefault(itemId);

    /// <summary>Gets the price at gil shops, or null when no gil shop sells it.</summary>
    public long? GilPrice(uint itemId)
    {
#if QA_BUILD
        if (Qa.ShoppingSimulation.Merchants is { } simulated)
        {
            return simulated.Where(m => m.Currency == 0).SelectMany(m => m.Items).Where(i => i.ItemId == itemId).Select(i => (long?)i.Price).Min();
        }
#endif
        return gilShops.TryGetValue(itemId, out var price) ? price : null;
    }

    /// <summary>Gets what a special shop wants for it, such as "30 White Crafters' Scrip", or null.</summary>
    public string? SpecialCost(uint itemId) => specialShops.GetValueOrDefault(itemId);

    /// <summary>Gets the merchants whose gil shop sells the item, best known location first (issue #5).</summary>
    public IReadOnlyList<Vendor> GilVendors(uint itemId)
    {
#if QA_BUILD
        if (Qa.ShoppingSimulation.Merchants is not null)
        {
            return [.. GilOffers(itemId).Select(o => o.Vendor)];
        }
#endif
        // Merchants the character can buy from now; the locked ones only when there is no other.
        return VendorsFor(gilShopIds, itemId, shop => LockOn(shop, itemId) is null) is { Count: > 0 } open ? open : VendorsFor(gilShopIds, itemId);
    }

    /// <summary>
    /// Gets the quest or achievement needed first when every merchant on a map who sells the item for gil needs one, or
    /// null when one of them sells it now or none is on a map (DalamudQA on PR 100).
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <returns>What the first of them needs, or null.</returns>
    public MerchantLock? MerchantLockedBy(uint itemId)
    {
#if QA_BUILD
        if (Qa.ShoppingSimulation.Merchants is { } simulated)
        {
            var sellers = simulated.Where(m => m.Currency == 0 && m.Items.Any(i => i.ItemId == itemId)).ToList();
            return sellers.All(m => m.Lock is not null) ? sellers.FirstOrDefault()?.Lock : null;
        }
#endif
        if (!gilShopIds.TryGetValue(itemId, out var shops))
        {
            return null;
        }

        var byShop = EnsureVendors();
        MerchantLock? needed = null;
        foreach (var shop in shops.Order().Where(s => byShop.TryGetValue(s, out var vendors) && vendors.Any(v => v.Territory != 0)))
        {
            if (LockOn(shop, itemId) is not { } found)
            {
                return null;
            }

            needed ??= found;
        }

        return needed;
    }

    // What this character still needs before the shop sells them the item. Nothing is locked while no character is
    // loaded, as the game doesn't know their quests then.
    private MerchantLock? LockOn(uint shopId, uint itemId) =>
        LockOf(
            Plugin.DataManager.GetExcelSheet<GilShop>().GetRowOrDefault(shopId)?.Quest.RowId ?? 0,
            gilItemQuests.GetValueOrDefault((shopId, itemId)) ?? [],
            gilItemAchievements.GetValueOrDefault((shopId, itemId)),
            itemId);

    private static MerchantLock? LockOf(uint shopQuest, IReadOnlyList<uint> itemQuests, uint needed, uint itemId)
    {
        if (!Plugin.PlayerState.IsLoaded)
        {
            return null;
        }

        var quests = Plugin.DataManager.GetExcelSheet<Quest>();
        var missing = MerchantQuests.Missing(shopQuest, itemQuests, id => quests.GetRowOrDefault(id) is not { } quest || Plugin.UnlockState.IsQuestCompleted(quest));
        var achievement = needed != 0 ? Plugin.DataManager.GetExcelSheet<Achievement>().GetRowOrDefault(needed) : null;
        return MerchantLock.Of(
            missing is { } row ? quests.GetRow(row).Name.ToString() : null,
            achievement?.Name.ToString(),
            achievement is { } reward && Plugin.UnlockState.IsAchievementListLoaded ? Plugin.UnlockState.IsAchievementComplete(reward) : null,
            achievement?.Item.RowId == itemId);
    }

    /// <summary>Gets the merchants who trade the item for scrips or tokens.</summary>
    public IReadOnlyList<Vendor> SpecialVendors(uint itemId) => VendorsFor(specialShopIds, itemId);

    /// <summary>
    /// Gets every merchant that sells the item for gil with the shop they sell it from, for the shopping run.
    /// Only merchants the game places on a map are returned, and only those that sell it to this character now.
    /// </summary>
    public IReadOnlyList<(Vendor Vendor, uint ShopId)> GilOffers(uint itemId)
    {
#if QA_BUILD
        // While a QA scenario is loaded its merchants are the only ones, so the planner sends the run to merchants the
        // simulation has (DalamudQA check, 2026-12-18: the planner picked real Limsa merchants the scenario lacked).
        if (Qa.ShoppingSimulation.Merchants is { } simulated)
        {
            return [.. simulated.Where(m => m.Currency == 0 && m.Lock is null && m.Items.Any(i => i.ItemId == itemId)).Select(m => (Qa.ShoppingSimulation.VendorOf(m), m.ShopId))];
        }
#endif
        if (!gilShopIds.TryGetValue(itemId, out var shops))
        {
            return [];
        }

        var byShop = EnsureVendors();
        var result = new List<(Vendor, uint)>();
        foreach (var shop in shops.Order())
        {
            if (byShop.TryGetValue(shop, out var vendors) && LockOn(shop, itemId) is null)
            {
                result.AddRange(vendors.Where(v => v.Territory != 0).Select(v => (v, shop)));
            }
        }

        return result;
    }

    /// <summary>
    /// Gets the menu lines that may lead to a gil shop when talking to its merchant: the shop's own name and the names
    /// of topic menus that open it.
    /// </summary>
    /// <summary>
    /// Gets a gil shop's items in sheet order, with their names as the shop window shows them. Read once per shop and
    /// kept, so the shopping run doesn't scan the whole sheet for every purchase.
    /// </summary>
    public IReadOnlyList<(uint ItemId, string Name)> ShopLines(uint shopId)
    {
#if QA_BUILD
        if (Qa.ShoppingSimulation.Merchants is { } simulated)
        {
            return [.. simulated.Where(m => m.ShopId == shopId).SelectMany(m => m.Items).Select(i => (i.ItemId, i.Name ?? Name(i.ItemId)))];
        }
#endif
        if (shopLines.TryGetValue(shopId, out var cached))
        {
            return cached;
        }

        var lines = new List<(uint, string)>();
        var items = Plugin.DataManager.GetExcelSheet<Item>();
        if (Plugin.DataManager.GetSubrowExcelSheet<GilShopItem>().TryGetRow(shopId, out var rows))
        {
            foreach (var entry in rows)
            {
                if (items.GetRowOrDefault(entry.Item.RowId) is { } item)
                {
                    lines.Add((item.RowId, item.Name.ToString()));
                }
            }
        }

        shopLines[shopId] = lines;
        return lines;
    }

    public IReadOnlyCollection<string> MenuLabels(uint shopId)
    {
#if QA_BUILD
        if (Qa.ShoppingSimulation.Merchants is { } simulated)
        {
            return [.. simulated.Where(m => m.ShopId == shopId).SelectMany(m => m.Labels.Count > 0 ? m.Labels : m.Menus.Select(x => x.Opens))];
        }
#endif
        EnsureVendors();
        var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Plugin.DataManager.GetExcelSheet<GilShop>().GetRowOrDefault(shopId) is { } shop && shop.Name.ToString() is { Length: > 0 } name)
        {
            labels.Add(name);
        }

        // A merchant with several exchanges lists them by the special shop's own name, such as Hismena's "Allagan
        // Tomestones of Poetics (Other)" in Idyllshire (Renomaly's run, 2026-12-19: no label, so no line matched).
        if (Plugin.DataManager.GetExcelSheet<SpecialShop>().GetRowOrDefault(shopId) is { } special && special.Name.ToString() is { Length: > 0 } specialName)
        {
            labels.Add(specialName);
        }

        if (TopicLabels.TryGetValue(shopId, out var topics))
        {
            labels.UnionWith(topics);
        }

        return labels;
    }

    // Topic menu names that lead to each shop, filled while vendors are built.
    private static readonly Dictionary<uint, HashSet<string>> TopicLabels = [];

    // The line in a gemstone trader's menu that opens the shop: their shops have no name of their own.
    private static readonly string[] GemstoneMenu = ["Trade gemstones", "gemstones"];

    // Exchanges the game shows inside an InclusionShop window (the Agora merchant, the scrip exchanges): the shop's
    // place in that window's category and subcategory lists, for each merchant (DalamudQA recheck of PR 25, 2026-12-18).
    private static readonly Dictionary<(uint Shop, uint Npc), (int Category, int Subcategory)> InclusionPages = [];

    // Exchanges a merchant opens directly, in their own ShopExchangeCurrency window.
    private static readonly HashSet<(uint Shop, uint Npc)> DirectShops = [];

    /// <summary>
    /// Gets where an exchange sits in its merchant's InclusionShop window, or null when the merchant opens it in a
    /// window of its own.
    /// </summary>
    public (int Category, int Subcategory)? ExchangePage(uint shopId, uint npcId)
    {
#if QA_BUILD
        if (Qa.ShoppingSimulation.Merchants is { } simulated)
        {
            return simulated.FirstOrDefault(m => m.ShopId == shopId && m.NpcId == npcId)?.Inclusion is { Length: 2 } shown ? (shown[0], shown[1]) : null;
        }
#endif
        EnsureVendors();
        return DirectShops.Contains((shopId, npcId)) ? null : InclusionPages.TryGetValue((shopId, npcId), out var page) ? page : null;
    }

    private static void AddShop(Dictionary<uint, HashSet<uint>> map, uint itemId, uint shopId)
    {
        if (!map.TryGetValue(itemId, out var shops))
        {
            map[itemId] = shops = [];
        }

        shops.Add(shopId);
    }

    private IReadOnlyList<Vendor> VendorsFor(Dictionary<uint, HashSet<uint>> map, uint itemId, Func<uint, bool>? open = null)
    {
        if (!map.TryGetValue(itemId, out var shops))
        {
            return [];
        }

        var byShop = EnsureVendors();
        var result = new List<Vendor>();
        foreach (var shop in shops.Where(s => open?.Invoke(s) ?? true))
        {
            if (byShop.TryGetValue(shop, out var vendors))
            {
                foreach (var vendor in vendors)
                {
                    if (!result.Any(v => v.Name == vendor.Name && v.Place == vendor.Place))
                    {
                        result.Add(vendor);
                    }
                }
            }
        }

        return result
            .OrderBy(v => v.Place.Length == 0)
            .ThenBy(v => v.Place, StringComparer.OrdinalIgnoreCase)
            .ThenBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    // Event handler ids carry their kind in the high 16 bits.
    private const uint GilShopKind = 0x04;
    private const uint CustomTalkKind = 0x0B;
    private const uint SpecialShopKind = 0x1B;
    private const uint TopicSelectKind = 0x32;
    private const uint PreHandlerKind = 0x36;

    /// <summary>
    /// Maps each gil and special shop to the merchants that open it: an NPC's event list names the shop directly,
    /// or through a topic menu, a pre-handler or a custom talk. The NPC's position comes from the Level sheet.
    /// </summary>
    /// <summary>Gets where a merchant stands in a territory that is nearest to <paramref name="from"/>, or null.</summary>
    public System.Numerics.Vector3? NearestSpot(Vendor vendor, System.Numerics.Vector3 from)
    {
#if QA_BUILD
        if (Qa.ShoppingSimulation.Merchants is not null)
        {
            return MerchantSpots(vendor).MinBy(p => System.Numerics.Vector3.DistanceSquared(p, from));
        }
#endif
        EnsureVendors();
        return AllSpots.TryGetValue((vendor.NpcId, vendor.Territory), out var places) && places.Count > 0
            ? places.MinBy(p => System.Numerics.Vector3.DistanceSquared(p, from))
            : null;
    }

    /// <summary>Gets every spot where a merchant stands in their territory; none when the game's data has none.</summary>
    public IReadOnlyList<System.Numerics.Vector3> MerchantSpots(Vendor vendor)
    {
#if QA_BUILD
        if (Qa.ShoppingSimulation.Merchants is { } simulated)
        {
            return simulated.FirstOrDefault(m => m.NpcId == vendor.NpcId)?.AllSpots ?? [new System.Numerics.Vector3(vendor.X, vendor.Y, vendor.Z)];
        }
#endif
        EnsureVendors();
        return AllSpots.GetValueOrDefault((vendor.NpcId, vendor.Territory)) ?? [];
    }

    /// <summary>
    /// Gets a housing district's aethernet shards, or none for any other territory. Positions come from the map markers,
    /// as Lifestream reads them; subdivision shards are moved by the district's subdivision offset.
    /// </summary>
    public IReadOnlyList<Core.Decorating.HousingShardSpot> HousingShards(uint territory)
    {
#if QA_BUILD
        if (Qa.ShoppingSimulation.Merchants is not null)
        {
            return Qa.ShoppingSimulation.Game.HousingShards(territory);
        }
#endif
        return [.. ShardsOf(territory).Select(s => new Core.Decorating.HousingShardSpot(s.Row, s.Name, s.Position))];
    }

    private List<(uint Row, string Name, System.Numerics.Vector2 Position)> ShardsOf(uint territory)
    {
        if (!housingShards.TryGetValue(territory, out var shards))
        {
            housingShards[territory] = shards = ReadHousingShards(territory);
        }

        return shards;
    }

    private readonly Dictionary<uint, List<(uint Row, string Name, System.Numerics.Vector2 Position)>> housingShards = [];

    private static List<(uint Row, string Name, System.Numerics.Vector2 Position)> ReadHousingShards(uint territory)
    {
        var list = new List<(uint, string, System.Numerics.Vector2)>();
        try
        {
            var map = Plugin.DataManager.GetExcelSheet<Map>().FirstOrDefault(m => m.TerritoryType.RowId == territory);
            var scale = map.SizeFactor / 100f;
            if (scale <= 0)
            {
                return list;
            }

            // Lifestream's subdivision offsets (ResidentialAethernet.ZoneInfo): Empyreum differs.
            var offset = territory == 979 ? new System.Numerics.Vector2(-704f, -654f) : new System.Numerics.Vector2(-700f, -700f);
            var shards = Plugin.DataManager.GetExcelSheet<HousingAethernet>().Where(a => a.TerritoryType.RowId == territory).OrderBy(a => a.Order).ToList();
            var markers = Plugin.DataManager.GetSubrowExcelSheet<MapMarker>().SelectMany(r => r).Where(m => m.DataType == 4).ToList();
            foreach (var shard in shards)
            {
                var marker = markers.FirstOrDefault(m => m.DataKey.RowId == shard.PlaceName.RowId);
                if (marker.DataKey.RowId == 0)
                {
                    continue;
                }

                var position = new System.Numerics.Vector2((marker.X - 1024f) / scale, (marker.Y - 1024f) / scale);
                if (shard.Order >= shards.Count / 2)
                {
                    position += offset;
                }

                list.Add((shard.RowId, shard.PlaceName.ValueNullable?.Name.ToString() ?? string.Empty, position));
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Couldn't read the housing aethernet shards.");
        }

        return list;
    }

    private static readonly object VendorsLock = new();

    /// <summary>
    /// Builds the merchant lookup once. The plugin warms it on a background thread (reading town layouts takes a moment),
    /// and the lock keeps a Shopping tab opened meanwhile from building a second copy into the shared tables.
    /// </summary>
    public Dictionary<uint, List<Vendor>> EnsureVendors()
    {
        if (vendorsByShop is { } built)
        {
            return built;
        }

        lock (VendorsLock)
        {
            return vendorsByShop ??= BuildVendors();
        }
    }

    private static Dictionary<uint, List<Vendor>> BuildVendors()
    {
        var byShop = new Dictionary<uint, List<Vendor>>();
        try
        {
            var shopNpcs = new Dictionary<uint, HashSet<uint>>();
            foreach (var npc in Plugin.DataManager.GetExcelSheet<ENpcBase>())
            {
                foreach (var data in npc.ENpcData)
                {
                    if (data.RowId != 0)
                    {
                        Resolve(data.RowId, npc.RowId, shopNpcs, 0);
                    }
                }

                ResolveGemstones(npc.RowId, shopNpcs);
            }

            var wanted = shopNpcs.Values.SelectMany(n => n).ToHashSet();
            var residents = Plugin.DataManager.GetExcelSheet<ENpcResident>();
            var names = new Dictionary<uint, string>();
            foreach (var id in wanted)
            {
                var name = residents.GetRowOrDefault(id) is { } resident ? resident.Singular.ToString() : string.Empty;
                if (name.Length > 0)
                {
                    names[id] = char.ToUpperInvariant(name[0]) + name[1..];
                }
            }

            var spots = new Dictionary<uint, Vendor>();
            foreach (var level in Plugin.DataManager.GetExcelSheet<Level>())
            {
                var id = level.Object.RowId;
                if (names.ContainsKey(id) && level.Territory.RowId != 0)
                {
                    var key = (id, level.Territory.RowId);
                    if (!AllSpots.TryGetValue(key, out var places))
                    {
                        AllSpots[key] = places = [];
                    }

                    places.Add(new System.Numerics.Vector3(level.X, level.Y, level.Z));
                }

                if (!names.TryGetValue(id, out var name) || spots.ContainsKey(id) || !level.Territory.IsValid || !level.Map.IsValid)
                {
                    continue;
                }

                var territory = level.Territory.Value;
                var place = territory.PlaceName.IsValid ? territory.PlaceName.Value.Name.ToString() : string.Empty;
                if (place.Length == 0)
                {
                    continue;
                }

                var map = level.Map.Value;
                var scale = map.SizeFactor / 100f;
                float Coord(float value, short offset) => (41f / scale * (((value + offset) * scale) + 1024f) / 2048f) + 1f;
                var coords = $"X {Coord(level.X, map.OffsetX):0.0}, Y {Coord(level.Z, map.OffsetY):0.0}";
                spots[id] = new Vendor(name, place, territory.RowId, map.RowId, level.X, level.Z, coords, id, level.Y);
            }

            // Some merchants have no Level row (the Limsa Lominsa and Gridania scrip exchanges): find them in the towns'
            // and zones' layout files instead, so the run can pick the nearest one (Renomaly, 2026-12-19).
            var missing = names.Keys.Where(id => !spots.ContainsKey(id)).ToHashSet();
            if (missing.Count > 0)
            {
                FindInLayouts(missing, names, spots);
            }

            foreach (var (shop, npcs) in shopNpcs)
            {
                var list = new List<Vendor>();
                foreach (var npc in npcs)
                {
                    if (spots.TryGetValue(npc, out var spot))
                    {
                        list.Add(spot);
                    }
                    else if (names.TryGetValue(npc, out var name))
                    {
                        list.Add(new Vendor(name, string.Empty, 0, 0, 0, 0, string.Empty, npc));
                    }
                }

                byShop[shop] = list;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Couldn't look up which merchants sell furnishings.");
        }

        return byShop;
    }

    /// <summary>
    /// Finds merchants the Level sheet doesn't place by reading the event and planner layouts of every town and field
    /// zone. Festival layers are skipped, so a seasonal copy of a merchant isn't used.
    /// </summary>
    // Most merchants stand in planevent.lgb; the Limsa Lominsa and Gridania scrip exchanges stand in planner.lgb
    // (found live on the Dev build, 2026-12-19).
    private static readonly string[] LayoutFiles = ["planevent", "planner"];

    private static void FindInLayouts(HashSet<uint> missing, Dictionary<uint, string> names, Dictionary<uint, Vendor> spots)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        var folder = Plugin.PluginInterface.GetPluginConfigDirectory();
        var file = Path.Combine(folder, MerchantPlaces.FileName);
        var game = string.Join(", ", Plugin.DataManager.GameData.Repositories.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => $"{r.Key} {r.Value.Version?.Trim()}"));
        var known = MerchantPlaces.Together(MerchantPlaces.Shipped(), MerchantPlaces.Load(file));
        var unknown = missing.Except(known.LookedFor).ToHashSet();
#if DEV_BUILD || QA_BUILD
        CheckList(folder, game, missing, known);
#endif
        if (unknown.Count > 0)
        {
            var read = new MerchantPlaces { LookedFor = [.. unknown], Spots = ReadLayouts(unknown, out var complete) };
            known = MerchantPlaces.Together(known, read);
            if (complete && !MerchantPlaces.Save(file, game, known.LookedFor, known.Spots))
            {
                Plugin.Log.Information("Couldn't keep where the new merchants stand. They're looked for again at the next load.");
            }
        }

        var places = known.Spots.Where(s => missing.Contains(s.Npc));
        var found = 0;
        foreach (var spot in places)
        {
            var key = (spot.Npc, spot.Territory);
            if (!AllSpots.TryGetValue(key, out var all))
            {
                AllSpots[key] = all = [];
            }

            all.Add(spot.At);
            if (spots.ContainsKey(spot.Npc) || Plugin.DataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault(spot.Territory) is not { } territory
                || !territory.PlaceName.IsValid || !territory.Map.IsValid)
            {
                continue;
            }

            var place = territory.PlaceName.Value.Name.ToString();
            var map = territory.Map.Value;
            var scale = map.SizeFactor / 100f;
            if (place.Length == 0 || scale <= 0)
            {
                continue;
            }

            float Coord(float value, short offset) => (41f / scale * (((value + offset) * scale) + 1024f) / 2048f) + 1f;
            spots[spot.Npc] = new Vendor(names[spot.Npc], place, territory.RowId, map.RowId, spot.X, spot.Z, $"X {Coord(spot.X, map.OffsetX):0.0}, Y {Coord(spot.Z, map.OffsetY):0.0}", spot.Npc, spot.Y);
            found++;
        }

        Plugin.Log.Information($"Found {found} of {missing.Count} merchants without a map spot, {unknown.Count} of them looked for in the map files ({started.ElapsedMilliseconds} ms).");
    }

#if DEV_BUILD || QA_BUILD
    /// <summary>
    /// For the list EstateKeeper comes with. When a file called read-merchants.txt lies in the test build's folder, all merchants
    /// are looked for in the map files again. The log says what differs from the list, and merchant-places-read.json has the new
    /// one. After an update of the game, copy that over EstateKeeper.Core/Shopping/merchant-places.json.
    /// </summary>
    private static void CheckList(string folder, string game, HashSet<uint> missing, MerchantPlaces known)
    {
        if (!File.Exists(Path.Combine(folder, "read-merchants.txt")))
        {
            return;
        }

        var started = System.Diagnostics.Stopwatch.StartNew();
        var read = ReadLayouts(missing, out var complete);
        var took = started.ElapsedMilliseconds;
        var kept = known.Spots.Where(s => missing.Contains(s.Npc)).ToHashSet();
        var wrote = MerchantPlaces.Save(Path.Combine(folder, "merchant-places-read.json"), game, missing, read);
        Plugin.Log.Information($"[perf] all map files read in {took} ms ({(complete ? "complete" : "not complete")}): {read.Count} places of {read.Select(s => s.Npc).Distinct().Count()} merchants, {read.Count(s => !kept.Contains(s))} not in the list, {kept.Except(read).Count()} only in the list. The new list was {(wrote ? "written" : "not written")}.");
    }
#endif

    // Every town's and zone's, so only for merchants that no list has: see MerchantPlaces.
    private static List<MerchantSpot> ReadLayouts(HashSet<uint> missing, out bool complete)
    {
#if DEV_BUILD || QA_BUILD
        using var watched = LoadWatch.Part("merchants in the layouts");
#endif
        complete = true;
        var places = new List<MerchantSpot>();
        var layoutsRead = new HashSet<string>(StringComparer.Ordinal);
        using var files = new MapFiles(Plugin.DataManager.GameData);
        foreach (var territory in Plugin.DataManager.GetExcelSheet<TerritoryType>())
        {
            // Towns (0) and open zones (1) only: quest and cutscene copies of a city (Limsa's e0091) share its layout
            // but aren't somewhere a run can go.
            var bg = territory.Bg.ToString();
            var level = bg.IndexOf("/level/", StringComparison.Ordinal);
            if (level < 0 || territory.TerritoryIntendedUse.RowId > 1
                || !(bg.Contains("/twn/", StringComparison.Ordinal) || bg.Contains("/fld/", StringComparison.Ordinal))
                || !territory.PlaceName.IsValid || !territory.Map.IsValid || !layoutsRead.Add(bg))
            {
                continue;
            }

            foreach (var file in LayoutFiles)
            {
                try
                {
                    if (files.TryRead($"bg/{bg[..(level + 1)]}level/{file}.lgb", out var layout))
                    {
                        MapLayout.Find(layout, missing, (npc, at) => places.Add(new MerchantSpot(npc, territory.RowId, at.X, at.Y, at.Z)));
                    }
                }
                catch (Exception ex)
                {
                    // A file that can't be opened now may open next time. One that makes no sense won't.
                    complete &= ex is not IOException or FileNotFoundException;
                    Plugin.Log.Debug(ex, $"Couldn't read the {file} layout of territory {territory.RowId}.");
                }
            }
        }

        return places;
    }

    // Gemstone traders open their shop from a script that all of them share. The FateShop sheet has the shops by trader.
    private static void ResolveGemstones(uint npc, Dictionary<uint, HashSet<uint>> shopNpcs)
    {
        IEnumerable<uint> shops = Core.Shopping.ExchangeCurrencies.GemstoneShopOf(npc) is { } known ? [known]
            : Plugin.DataManager.GetExcelSheet<FateShop>().GetRowOrDefault(npc) is { } fate ? fate.SpecialShop.Select(s => s.RowId).Where(id => id != 0).Distinct()
            : [];
        foreach (var shop in shops)
        {
            TopicLabels[shop] = new HashSet<string>(GemstoneMenu, StringComparer.OrdinalIgnoreCase);
            Resolve(shop, npc, shopNpcs, 1);
        }
    }

    private static void Resolve(uint handler, uint npc, Dictionary<uint, HashSet<uint>> shopNpcs, int depth, bool inInclusion = false)
    {
        if (depth > 3)
        {
            return;
        }

        // Inclusion shops (one NPC, several currency shops by category) lead to special shops too.
        // Matched by row, not by handler kind, so a kind number we got wrong can't hide them.
        if (Plugin.DataManager.GetExcelSheet<InclusionShop>().GetRowOrDefault(handler) is { } inclusion)
        {
            var series = Plugin.DataManager.GetSubrowExcelSheet<InclusionShopSeries>();
            // The merchant's menu line for the window is the inclusion shop's name ("Scrip Exchange"), so the run can pick
            // it (Renomaly's scrip exchange run stuck on that menu, 2026-12-19).
            var shopName = inclusion.ShopName.ToString();
            var position = -1;
            foreach (var category in inclusion.Category)
            {
                if (category.RowId == 0)
                {
                    continue;
                }

                position++;
                if (Plugin.DataManager.GetExcelSheet<InclusionShopCategory>().GetRowOrDefault(category.RowId) is not { } row
                    || series.GetRowOrDefault(row.InclusionShopSeries.RowId) is not { } lines)
                {
                    continue;
                }

                var subcategory = -1;
                foreach (var line in lines)
                {
                    subcategory++;
                    if (line.SpecialShop.RowId != 0)
                    {
                        if (shopName.Length > 0)
                        {
                            if (!TopicLabels.TryGetValue(line.SpecialShop.RowId, out var named))
                            {
                                TopicLabels[line.SpecialShop.RowId] = named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            }

                            named.Add(shopName);
                        }

                        InclusionPages.TryAdd((line.SpecialShop.RowId, npc), (position, subcategory));
                        Resolve(line.SpecialShop.RowId, npc, shopNpcs, depth + 1, inInclusion: true);
                    }
                }
            }

            return;
        }

        switch (handler >> 16)
        {
            case GilShopKind:
            case SpecialShopKind:
                if (!inInclusion)
                {
                    DirectShops.Add((handler, npc));
                }

                if (!shopNpcs.TryGetValue(handler, out var npcs))
                {
                    shopNpcs[handler] = npcs = [];
                }

                npcs.Add(npc);
                break;
            case TopicSelectKind when Plugin.DataManager.GetExcelSheet<TopicSelect>().GetRowOrDefault(handler) is { } topic:
                foreach (var shop in topic.Shop)
                {
                    if (shop.RowId != 0)
                    {
                        if (topic.Name.ToString() is { Length: > 0 } topicName)
                        {
                            if (!TopicLabels.TryGetValue(shop.RowId, out var labels))
                            {
                                TopicLabels[shop.RowId] = labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            }

                            labels.Add(topicName);
                        }

                        Resolve(shop.RowId, npc, shopNpcs, depth + 1);
                    }
                }

                break;
            case PreHandlerKind when Plugin.DataManager.GetExcelSheet<PreHandler>().GetRowOrDefault(handler) is { } pre:
                if (pre.Target.RowId != 0)
                {
                    Resolve(pre.Target.RowId, npc, shopNpcs, depth + 1);
                }

                break;
            case CustomTalkKind when Plugin.DataManager.GetExcelSheet<CustomTalk>().GetRowOrDefault(handler) is { } talk:
                foreach (var script in talk.Script)
                {
                    var kind = script.ScriptArg >> 16;
                    if (kind is GilShopKind or SpecialShopKind or TopicSelectKind or PreHandlerKind)
                    {
                        Resolve(script.ScriptArg, npc, shopNpcs, depth + 1);
                    }
                }

                break;
        }
    }

    /// <summary>Gets any item's name.</summary>
    public static string Name(uint itemId) =>
        Plugin.DataManager.GetExcelSheet<Item>().GetRowOrDefault(itemId) is { } item ? item.Name.ToString() : $"Item {itemId}";

    /// <summary>Gets a number of an item as people say it: "two Manor Fireplaces" or "five lengths of Maple Lumber".</summary>
    public static string Some(uint itemId, string name, int count, string? figure = null)
    {
        var item = Plugin.DataManager.GetExcelSheet<Item>().GetRowOrDefault(itemId);
        return Core.Asking.ItemWords.Some(count, name, (count == 1 ? item?.Singular.ToString() : item?.Plural.ToString()) ?? string.Empty, figure);
    }

    /// <summary>Gets any item's icon.</summary>
    public static uint Icon(uint itemId) =>
        Plugin.DataManager.GetExcelSheet<Item>().GetRowOrDefault(itemId) is { } item ? (uint)item.Icon : 0u;
}
