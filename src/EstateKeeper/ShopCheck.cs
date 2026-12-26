using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace EstateKeeper;

/// <summary>
/// Phase 0 of the shopping assistant (Renomaly approved the plan, 2026-12-13): `/estate shopcheck` reads, and only
/// reads, what the shopping run depends on, and writes it to /xllog with [shopcheck] so the guesses in the run can be
/// checked against the game: the shop window's values, menus, the purchase prompt, the market board's listings,
/// nearby objects, and what Lifestream and vnavmesh report. It clicks nothing and buys nothing. It never logs other
/// players' or retainers' names.
/// </summary>
internal static unsafe class ShopCheck
{
    private const string Tag = "[shopcheck]";

    // ECommons' AddonMaster.Shop: the line count is value 2, item ids start at value 441 and prices at value 75.
    private const int ShopCountValue = 2;
    private const int ShopItemIdValue = 441;
    private const int ShopPriceValue = 75;

    // ECommons' AddonMaster.ShopExchangeCurrency: count at value 4, item ids from 1066, costs from 456, and from 1310 the
    // line's index the exchange callback takes (logged as "held" by shopcheck before step 3).
    private const int ExchangeCountValue = 4;
    private const int ExchangeItemIdValue = 1066;
    private const int ExchangeCostValue = 456;
    private const int ExchangeHeldValue = 1310;

    // ECommons' AddonMaster.InclusionShop: the page's line count at value 298, then 18 values a line from 300: the item
    // id first, its cost 11 values on. The callback takes the line's place on the page.
    private const int InclusionCountValue = 298;
    private const int InclusionFirstValue = 300;
    private const int InclusionStride = 18;
    private const int InclusionCostOffset = 11;

    /// <summary>Gets the line on the InclusionShop window's current page that hands over <paramref name="itemId"/>.</summary>
    public static (int Index, long Cost)? InclusionLine(AtkUnitBase* shop, uint itemId)
    {
        if (shop == null || shop->AtkValuesCount <= InclusionCountValue)
        {
            return null;
        }

        var count = (int)Math.Min(UInt(shop->AtkValues[InclusionCountValue]), 200u);
        for (var i = 0; i < count; i++)
        {
            var at = InclusionFirstValue + (i * InclusionStride);
            if (at + InclusionCostOffset >= shop->AtkValuesCount)
            {
                break;
            }

            if (UInt(shop->AtkValues[at]) == itemId)
            {
                return (i, UInt(shop->AtkValues[at + InclusionCostOffset]));
            }
        }

        return null;
    }

    /// <summary>Gets the shop line that sells <paramref name="itemId"/>, read from the item ids in the shop window, or -1.</summary>
    public static int ShopLineById(AtkUnitBase* shop, uint itemId)
    {
        if (shop == null || shop->AtkValuesCount <= ShopCountValue)
        {
            return -1;
        }

        var count = (int)Math.Min(UInt(shop->AtkValues[ShopCountValue]), 200u);
        for (var i = 0; i < count && ShopItemIdValue + i < shop->AtkValuesCount; i++)
        {
            if (UInt(shop->AtkValues[ShopItemIdValue + i]) == itemId)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Gets the exchange window's line that hands over <paramref name="itemId"/>: ECommons reads the item ids from
    /// value 1066, costs from 456 and the index the game wants back from 1310 (general shopping step 3).
    /// </summary>
    public static (int Index, long Cost)? ExchangeLine(AtkUnitBase* shop, uint itemId)
    {
        if (shop == null || shop->AtkValuesCount <= ExchangeCountValue)
        {
            return null;
        }

        var count = (int)Math.Min(UInt(shop->AtkValues[ExchangeCountValue]), 200u);
        for (var i = 0; i < count && ExchangeHeldValue + i < shop->AtkValuesCount; i++)
        {
            if (UInt(shop->AtkValues[ExchangeItemIdValue + i]) == itemId)
            {
                return ((int)UInt(shop->AtkValues[ExchangeHeldValue + i]), UInt(shop->AtkValues[ExchangeCostValue + i]));
            }
        }

        return null;
    }

    /// <summary>Runs `/estate shopcheck [mode id|name | args 3|4]`.</summary>
    public static void Run(Plugin plugin, string args)
    {
        var parts = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var config = plugin.Configuration;
        if (parts.Length == 2 && parts[0].Equals("mode", StringComparison.OrdinalIgnoreCase))
        {
            config.ShopLookupByName = parts[1].Equals("name", StringComparison.OrdinalIgnoreCase);
            plugin.SaveConfiguration();
            Plugin.ChatGui.Print($"Shopping run now finds shop lines by {(config.ShopLookupByName ? "name" : "item id")}.", "EstateKeeper");
            return;
        }

        if (parts.Length == 2 && parts[0].Equals("args", StringComparison.OrdinalIgnoreCase) && parts[1] is "3" or "4")
        {
            config.ShopCallbackArgs = parts[1] == "3" ? 3 : 4;
            plugin.SaveConfiguration();
            Plugin.ChatGui.Print($"Shopping run now sends {config.ShopCallbackArgs} values when it buys from a shop.", "EstateKeeper");
            return;
        }

        var lines = new List<string>();
        try
        {
            Collect(plugin, lines);
        }
        catch (Exception e)
        {
            lines.Add($"failed: {e.GetType().Name}: {e.Message}");
        }

        foreach (var line in lines)
        {
            Plugin.Log.Information($"{Tag} {line}");
        }

        Plugin.ChatGui.Print($"Shop check: {lines.Count} lines written to /xllog (search for {Tag}). It only reads; nothing was clicked or bought.", "EstateKeeper");
    }

    private static void Collect(Plugin plugin, List<string> lines)
    {
        var config = plugin.Configuration;
        lines.Add($"settings: shop lines by {(config.ShopLookupByName ? "name" : "id")}, {config.ShopCallbackArgs} callback values, cap {config.ShoppingPriceCap}%, keep {config.ShoppingMinGil:N0} gil");
        var inventory = InventoryManager.Instance();
        lines.Add($"gil {inventory->GetGil():N0}, empty bag slots {inventory->GetEmptySlotsInBag()}");

        Shop(lines);
        Exchange(lines);
        foreach (var name in new[] { "SelectString", "SelectIconString", "SelectYesno" })
        {
            Strings(lines, name);
        }

        Market(lines);
        Objects(lines);
        Travel(plugin, lines);
    }

    private static void Shop(List<string> lines)
    {
        var shop = Visible("Shop");
        if (shop == null)
        {
            lines.Add("Shop: not open");
            return;
        }

        var count = shop->AtkValuesCount > ShopCountValue ? UInt(shop->AtkValues[ShopCountValue]) : 0;
        lines.Add($"Shop: {shop->AtkValuesCount} values, value {ShopCountValue} (line count) = {count}");
        for (var i = 0; i < Math.Min(count, 60u); i++)
        {
            var idAt = ShopItemIdValue + (int)i;
            var priceAt = ShopPriceValue + (int)i;
            var id = idAt < shop->AtkValuesCount ? UInt(shop->AtkValues[idAt]) : 0;
            var price = priceAt < shop->AtkValuesCount ? UInt(shop->AtkValues[priceAt]) : 0;
            lines.Add($"Shop line {i}: id {id} ({(id != 0 ? ItemSources.Name(id) : "?")}), price {price}");
        }

        Strings(lines, "Shop", shop);
    }

    private static void Exchange(List<string> lines)
    {
        var shop = Visible("ShopExchangeCurrency");
        if (shop == null)
        {
            return;
        }

        var count = shop->AtkValuesCount > ExchangeCountValue ? UInt(shop->AtkValues[ExchangeCountValue]) : 0;
        lines.Add($"ShopExchangeCurrency: {shop->AtkValuesCount} values, value {ExchangeCountValue} (line count) = {count}");
        for (var i = 0; i < Math.Min(count, 60u); i++)
        {
            uint At(int start) => start + i < shop->AtkValuesCount ? UInt(shop->AtkValues[start + (int)i]) : 0;
            var id = At(ExchangeItemIdValue);
            lines.Add($"Exchange line {i}: id {id} ({(id != 0 ? ItemSources.Name(id) : "?")}), cost {At(ExchangeCostValue)}, held {At(ExchangeHeldValue)}");
        }

        Strings(lines, "ShopExchangeCurrency", shop);
    }

    private static void Strings(List<string> lines, string name, AtkUnitBase* addon = null)
    {
        addon = addon == null ? Visible(name) : addon;
        if (addon == null)
        {
            lines.Add($"{name}: not open");
            return;
        }

        var texts = new List<string>();
        for (var i = 0; i < addon->AtkValuesCount; i++)
        {
            var value = addon->AtkValues[i];
            if (value.Type is AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString && value.String.ToString() is { Length: > 0 } text)
            {
                texts.Add($"{i}={Shopping.GameReads.Plain(value)}");
            }
        }

        lines.Add($"{name} text: {string.Join(" | ", texts)}");
    }

    private static void Market(List<string> lines)
    {
        lines.Add($"ItemSearch open: {Visible("ItemSearch") != null}, ItemSearchResult open: {Visible("ItemSearchResult") != null}");
        var proxy = (InfoProxyItemSearch*)InfoModule.Instance()->GetInfoProxyById(InfoProxyId.ItemSearch);
        if (proxy == null)
        {
            lines.Add("market: no search proxy");
            return;
        }

        var count = (int)Math.Min(proxy->ListingCount, 100u);
        lines.Add($"market: searched item {proxy->SearchItemId} ({(proxy->SearchItemId != 0 ? ItemSources.Name(proxy->SearchItemId) : "none")}), {proxy->ListingCount} listings loaded");
        for (var i = 0; i < Math.Min(count, 10); i++)
        {
            ref var l = ref proxy->Listings[i];
            var before = (long)l.UnitPrice * l.Quantity;
            var percent = before > 0 ? l.TotalTax * 100.0 / before : 0;
            // Prices and quantities only: the retainer and seller names stay out of the log.
            lines.Add($"listing {i}: item {l.ItemId}, {l.Quantity} at {l.UnitPrice:N0} each, tax {l.TotalTax:N0} ({percent:0.0}%), {(l.IsHqItem ? "HQ" : "NQ")}");
        }
    }

    private static void Objects(List<string> lines)
    {
        if (Plugin.ObjectTable.LocalPlayer is not { } me)
        {
            lines.Add("objects: not logged in");
            return;
        }

        var near = Plugin.ObjectTable
            .Where(o => o.IsTargetable && o is not IPlayerCharacter && o.ObjectKind is not ObjectKind.BattleNpc and not ObjectKind.Companion)
            .Select(o => (Object: o, Distance: Vector3.Distance(me.Position, o.Position)))
            .Where(x => x.Distance < 30)
            .OrderBy(x => x.Distance)
            .DistinctBy(x => (x.Object.BaseId, x.Object.ObjectKind))
            .Take(20);
        foreach (var (obj, distance) in near)
        {
            lines.Add($"object: {obj.ObjectKind} base id {obj.BaseId} \"{obj.Name.TextValue}\" {distance:0.0} yalms");
        }

        if (Plugin.TargetManager.Target is { } target)
        {
            lines.Add(target is IPlayerCharacter
                ? "target: a player (name not logged)"
                : $"target: {target.ObjectKind} base id {target.BaseId} \"{target.Name.TextValue}\"");
        }
    }

    private static void Travel(Plugin plugin, List<string> lines)
    {
        lines.Add($"walking with {NavmeshWalker.Provider ?? "nothing (no vnavmesh or MappingTheRealm)"}, ready {NavmeshWalker.IsReady}, build progress {NavmeshWalker.BuildProgress?.ToString("0.00") ?? "n/a"}");
        lines.Add($"Lifestream loaded {LifestreamTravel.IsAvailable}, busy {LifestreamTravel.IsBusy}");
        if (!LifestreamTravel.IsAvailable || Plugin.ObjectTable.LocalPlayer is not { } me || !me.CurrentWorld.IsValid)
        {
            return;
        }

        var current = me.CurrentWorld.Value.Name.ToString();
        var home = me.HomeWorld.IsValid ? me.HomeWorld.Value.Name.ToString() : string.Empty;
        var worlds = plugin.Worlds.Worlds;
        var here = worlds.FirstOrDefault(w => w.Name.Equals(current, StringComparison.OrdinalIgnoreCase));
        var sameDc = worlds.FirstOrDefault(w => here is not null && w.DataCenter == here.DataCenter && w.Name != current);
        var otherDc = worlds.FirstOrDefault(w => here is not null && w.Region == here.Region && w.DataCenter != here.DataCenter);
        foreach (var (label, world) in new[] { ("home", home), ("same data centre", sameDc?.Name ?? string.Empty), ("other data centre", otherDc?.Name ?? string.Empty) })
        {
            if (world.Length == 0)
            {
                continue;
            }

            var (same, cross) = LifestreamTravel.CanVisitParts(world);
            lines.Add($"Lifestream {label} {world}: same-DC visit {same?.ToString() ?? "n/a"}, cross-DC visit {cross?.ToString() ?? "n/a"}");
        }
    }

    private static AtkUnitBase* Visible(string name)
    {
        var addon = Plugin.GameGui.GetAddonByName(name);
        if (addon.Address == nint.Zero)
        {
            return null;
        }

        var unit = (AtkUnitBase*)addon.Address;
        return unit->IsVisible ? unit : null;
    }

    private static uint UInt(AtkValue value) => value.Type switch
    {
        AtkValueType.UInt => value.UInt,
        AtkValueType.Int => (uint)Math.Max(0, value.Int),
        _ => 0,
    };

    private static string Clean(string text) => new string(text.Where(c => !char.IsControl(c) && c != '￼').ToArray()).Trim();
}
