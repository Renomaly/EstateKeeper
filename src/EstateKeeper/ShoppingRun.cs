using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Money;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Aetheryte = Lumina.Excel.Sheets.Aetheryte;
using GilShopItem = Lumina.Excel.Sheets.GilShopItem;
using Item = Lumina.Excel.Sheets.Item;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace EstateKeeper;

/// <summary>
/// The automatic shopping run (Renomaly, 2026-12-13: "automatically go and buy it from the merchant", fully automatic):
/// for each merchant on the route it teleports (the game's teleport, or Lifestream for housing districts and aethernet
/// shards), walks to the merchant with vnavmesh, talks to them, picks the shop in their menu and buys exactly what's
/// on the list, confirming the game's purchase prompt. It stops on combat, a duty, low gil, a full inventory or
/// anything it doesn't recognise, and says why in chat. Every step logs to /xllog with [shopping].
/// </summary>
internal sealed unsafe class ShoppingRun
{
    private const string Tag = "[shopping]";
    private const float InteractRange = 3.5f;

    private readonly Plugin plugin;
    private readonly Dictionary<uint, uint> mainAetheryte = [];
    private readonly Dictionary<uint, (uint Shard, uint Main)> shardAetheryte = [];

    private ShoppingRoute<Merchant>? route;
    private int stopIndex;
    private int itemIndex;
    private int boughtOfItem;
    private Step step;
    private long stepStarted;
    private long nextTick;
    private bool travelStarted;
    private bool walkStarted;
    private int countBefore;
    private long purchaseSent;
    private bool menuTried;

    public ShoppingRun(Plugin plugin)
    {
        this.plugin = plugin;
        foreach (var aetheryte in Plugin.DataManager.GetExcelSheet<Aetheryte>())
        {
            var territory = aetheryte.Territory.RowId;
            if (territory == 0)
            {
                continue;
            }

            if (aetheryte.IsAetheryte)
            {
                mainAetheryte.TryAdd(territory, aetheryte.RowId);
            }
        }

        foreach (var aetheryte in Plugin.DataManager.GetExcelSheet<Aetheryte>())
        {
            var territory = aetheryte.Territory.RowId;
            if (territory == 0 || aetheryte.IsAetheryte || aetheryte.AethernetGroup == 0 || shardAetheryte.ContainsKey(territory))
            {
                continue;
            }

            var main = Plugin.DataManager.GetExcelSheet<Aetheryte>()
                .FirstOrDefault(a => a.IsAetheryte && a.AethernetGroup == aetheryte.AethernetGroup);
            if (main.RowId != 0)
            {
                shardAetheryte[territory] = (aetheryte.RowId, main.RowId);
            }
        }
    }

    private enum Step
    {
        Idle,
        Travel,
        Shard,
        Walk,
        Talk,
        Menu,
        Buy,
        Confirm,
    }

    /// <summary>Gets a value indicating whether a run is going.</summary>
    public bool Running => step != Step.Idle;

    /// <summary>Gets what the run is doing now, for the Decorate tab.</summary>
    public string? Status { get; private set; }

    /// <summary>Gets a value indicating whether vnavmesh, which walks to the merchant, is loaded.</summary>
    public static bool CanWalk => PluginLoaded("vnavmesh");

    /// <summary>
    /// Gets how hard EstateKeeper finds it to reach a merchant: 0 here already, 1 a housing district, 2 a zone
    /// with an aetheryte, 3 a zone reached by aethernet shard. Null when it can't get there by itself.
    /// </summary>
    public int? Reach(ItemSources.Vendor vendor)
    {
        if (vendor.Territory == 0)
        {
            return null;
        }

        if (vendor.Territory == Plugin.ClientState.TerritoryType)
        {
            return 0;
        }

        if (PaissaMapping.DistrictWithId((int)vendor.Territory) is not null)
        {
            return LifestreamTravel.IsAvailable ? 1 : null;
        }

        if (mainAetheryte.ContainsKey(vendor.Territory))
        {
            return 2;
        }

        return shardAetheryte.ContainsKey(vendor.Territory) && LifestreamTravel.IsAvailable ? 3 : null;
    }

    /// <summary>Plans the route for a project's items that merchants sell for gil.</summary>
    public ShoppingRoute<Merchant> Plan(IEnumerable<WishlistItem> items, IReadOnlyDictionary<uint, int> owned)
    {
        var sources = plugin.Sources;
        var needs = new List<ShoppingNeed>();
        foreach (var item in items)
        {
            var left = DecorProjects.Left(item, owned);
            if (item.ItemId != 0 && left > 0 && sources.GilPrice(item.ItemId) is { } price)
            {
                needs.Add(new ShoppingNeed(item.ItemId, ItemSources.Name(item.ItemId), left, price));
            }
        }

        return ShoppingPlan.Plan(
            needs,
            id => sources.GilOffers(id).Select(o => new Merchant(o.Vendor, o.ShopId)),
            stop => Reach(stop.Vendor));
    }

    /// <summary>Starts a run along the route.</summary>
    public void Start(ShoppingRoute<Merchant> planned)
    {
        if (planned.Stops.Count == 0)
        {
            return;
        }

        var gil = InventoryManager.Instance()->GetGil();
        if (gil < planned.Total)
        {
            Plugin.ChatGui.PrintError($"The shopping run costs {planned.Total:N0} gil and you have {gil:N0}.", "EstateKeeper");
            return;
        }

        route = planned;
        stopIndex = 0;
        BeginStop();
        Plugin.Log.Information($"{Tag} start: {planned.Stops.Count} merchants, {planned.Total:N0} gil");
        Plugin.ChatGui.Print($"Shopping run started: {planned.Stops.Count} merchant{(planned.Stops.Count == 1 ? string.Empty : "s")}, {planned.Total:N0} gil. Click Stop in the Decorate tab to stop.", "EstateKeeper");
    }

    /// <summary>Stops the run, with an optional reason for chat.</summary>
    public void Stop(string? reason = null)
    {
        if (step == Step.Idle)
        {
            return;
        }

        StopWalking();
        if (LifestreamTravel.IsBusy)
        {
            LifestreamTravel.Abort();
        }

        step = Step.Idle;
        route = null;
        Status = reason;
        Plugin.Log.Information($"{Tag} stopped: {reason ?? "by the player"}");
        if (reason is not null)
        {
            Plugin.ChatGui.PrintError($"Shopping run stopped: {reason}", "EstateKeeper");
        }
    }

    /// <summary>Moves the run on. Called every frame; works a few times a second.</summary>
    public void Tick()
    {
        if (step == Step.Idle || route is null || Environment.TickCount64 < nextTick)
        {
            return;
        }

        nextTick = Environment.TickCount64 + 250;
        try
        {
            if (Plugin.Condition[ConditionFlag.InCombat])
            {
                Stop("you're in combat.");
                return;
            }

            if (Plugin.Condition[ConditionFlag.BoundByDuty] || Plugin.Condition[ConditionFlag.BoundByDuty56] || Plugin.Condition[ConditionFlag.BoundByDuty95])
            {
                Stop("you're in a duty.");
                return;
            }

            var stop = route.Stops[stopIndex];
            switch (step)
            {
                case Step.Travel:
                    Travel(stop);
                    break;
                case Step.Shard:
                    TakeShard(stop);
                    break;
                case Step.Walk:
                    Walk(stop);
                    break;
                case Step.Talk:
                    Talk(stop);
                    break;
                case Step.Menu:
                    PickMenu(stop);
                    break;
                case Step.Buy:
                    Buy(stop);
                    break;
                case Step.Confirm:
                    Confirm(stop);
                    break;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, $"{Tag} failed");
            Stop("something went wrong. /xllog has the details.");
        }
    }

    private static bool PluginLoaded(string name) =>
        Plugin.PluginInterface.InstalledPlugins.Any(p => p.InternalName == name && p.IsLoaded);

    private static bool Busy =>
        Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BetweenAreas51] || Plugin.Condition[ConditionFlag.Casting]
        || LifestreamTravel.IsBusy;

    private static string Clean(string text) => new string(text.Where(c => !char.IsControl(c) && c != '￼').ToArray()).Trim();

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

    private static string? Text(AtkValue value) =>
        value.Type is AtkValueType.String or AtkValueType.ManagedString or AtkValueType.String8 ? Clean(value.String.ToString()) : null;

    private long Elapsed => Environment.TickCount64 - stepStarted;

    private void Go(Step next, string? status = null)
    {
        step = next;
        stepStarted = Environment.TickCount64;
        if (status is not null)
        {
            Status = status;
        }

        Plugin.Log.Information($"{Tag} {next}: {Status}");
    }

    private void BeginStop()
    {
        var stop = route!.Stops[stopIndex];
        itemIndex = 0;
        boughtOfItem = 0;
        travelStarted = false;
        walkStarted = false;
        menuTried = false;
        Go(Step.Travel, $"Going to {stop.Vendor.Vendor.Label} ({stopIndex + 1} of {route.Stops.Count})");
    }

    private void NextStop()
    {
        var shop = Visible("Shop");
        if (shop != null)
        {
            shop->Close(true);
        }

        stopIndex++;
        if (stopIndex >= route!.Stops.Count)
        {
            var total = route.Total;
            step = Step.Idle;
            route = null;
            Status = "Shopping run finished.";
            Plugin.Log.Information($"{Tag} finished");
            Plugin.ChatGui.Print($"Shopping run finished. Everything on the list is bought ({total:N0} gil).", "EstateKeeper");
            return;
        }

        BeginStop();
    }

    private void Travel(ShoppingStop<Merchant> stop)
    {
        var territory = Plugin.ClientState.TerritoryType;
        if (territory == stop.Vendor.Vendor.Territory)
        {
            if (!Busy)
            {
                Go(Step.Walk, $"Walking to {stop.Vendor.Vendor.Name}");
            }

            return;
        }

        if (Busy)
        {
            if (Elapsed > 120_000)
            {
                Stop($"the trip to {stop.Vendor.Vendor.Place} took too long.");
            }

            return;
        }

        if (travelStarted)
        {
            // Arrived at the shard's city: take the aethernet the rest of the way.
            if (shardAetheryte.TryGetValue(stop.Vendor.Vendor.Territory, out var shard)
                && Plugin.DataManager.GetExcelSheet<Aetheryte>().GetRowOrDefault(shard.Main) is { } main && main.Territory.RowId == territory)
            {
                Go(Step.Shard);
                return;
            }

            if (Elapsed > 30_000)
            {
                Stop($"couldn't get to {stop.Vendor.Vendor.Place}. Is its aetheryte attuned?");
            }

            return;
        }

        travelStarted = true;
        stepStarted = Environment.TickCount64;
        if (PaissaMapping.DistrictWithId((int)stop.Vendor.Vendor.Territory) is { } district)
        {
            var world = Plugin.ObjectTable.LocalPlayer is { } player && player.CurrentWorld.IsValid ? player.CurrentWorld.Value.Name.ToString() : string.Empty;
            Plugin.Log.Information($"{Tag} Lifestream to {district} ward 1, {world}");
            if (world.Length == 0 || !LifestreamTravel.GoToWard(world, district, 1))
            {
                Stop($"couldn't start the trip to {stop.Vendor.Vendor.Place}.");
            }

            return;
        }

        var aetheryte = mainAetheryte.TryGetValue(stop.Vendor.Vendor.Territory, out var id) ? id
            : shardAetheryte.TryGetValue(stop.Vendor.Vendor.Territory, out var viaShard) ? viaShard.Main : 0u;
        if (aetheryte == 0)
        {
            Stop($"EstateKeeper can't travel to {stop.Vendor.Vendor.Place} by itself.");
            return;
        }

        Plugin.Log.Information($"{Tag} teleport to aetheryte {aetheryte}");
        if (!FFXIVClientStructs.FFXIV.Client.Game.UI.Telepo.Instance()->Teleport(aetheryte, 0))
        {
            Stop($"the teleport to {stop.Vendor.Vendor.Place} didn't start.");
        }
    }

    private void TakeShard(ShoppingStop<Merchant> stop)
    {
        if (Plugin.ClientState.TerritoryType == stop.Vendor.Vendor.Territory && !Busy)
        {
            walkStarted = false;
            Go(Step.Walk, $"Walking to {stop.Vendor.Vendor.Name}");
            return;
        }

        if (Busy)
        {
            return;
        }

        if (Elapsed > 45_000)
        {
            Stop($"the aethernet to {stop.Vendor.Vendor.Place} didn't work.");
            return;
        }

        if (!walkStarted && shardAetheryte.TryGetValue(stop.Vendor.Vendor.Territory, out var shard))
        {
            walkStarted = true;
            Plugin.Log.Information($"{Tag} aethernet shard {shard.Shard}");
            Plugin.PluginInterface.GetIpcSubscriber<uint, bool>("Lifestream.AethernetTeleportById").InvokeFunc(shard.Shard);
        }
    }

    private NpcSpot? FindNpc(ShoppingStop<Merchant> stop)
    {
        foreach (var obj in Plugin.ObjectTable)
        {
            if (obj.BaseId == stop.Vendor.Vendor.NpcId && obj.IsTargetable)
            {
                return new NpcSpot(obj.Address, obj.Position);
            }
        }

        return null;
    }

    private void Walk(ShoppingStop<Merchant> stop)
    {
        if (Plugin.ObjectTable.LocalPlayer is not { } me)
        {
            return;
        }

        var npc = FindNpc(stop);
        var target = npc?.Position ?? new Vector3(stop.Vendor.Vendor.X, stop.Vendor.Vendor.Y, stop.Vendor.Vendor.Z);
        if (npc is not null && Vector3.Distance(me.Position, target) <= InteractRange)
        {
            StopWalking();
            Go(Step.Talk, $"Talking to {stop.Vendor.Vendor.Name}");
            return;
        }

        if (Elapsed > 240_000)
        {
            Stop($"couldn't reach {stop.Vendor.Vendor.Name}.");
            return;
        }

        if (!CanWalk)
        {
            if (!walkStarted)
            {
                walkStarted = true;
                Plugin.GameGui.OpenMapWithMapLink(new Dalamud.Game.Text.SeStringHandling.Payloads.MapLinkPayload(stop.Vendor.Vendor.Territory, stop.Vendor.Vendor.Map, (int)(stop.Vendor.Vendor.X * 1000), (int)(stop.Vendor.Vendor.Z * 1000)));
                Plugin.ChatGui.Print($"Walk to {stop.Vendor.Vendor.Name} ({stop.Vendor.Vendor.Coords}). Install vnavmesh and EstateKeeper walks there for you.", "EstateKeeper");
            }

            return;
        }

        try
        {
            if (!Plugin.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady").InvokeFunc())
            {
                return;
            }

            var moving = Plugin.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning").InvokeFunc()
                || Plugin.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.SimpleMove.PathfindInProgress").InvokeFunc();
            if (!moving)
            {
                Plugin.Log.Information($"{Tag} walk to {target}");
                Plugin.PluginInterface.GetIpcSubscriber<Vector3, bool, float, bool>("vnavmesh.SimpleMove.PathfindAndMoveCloseTo").InvokeFunc(target, false, 2.5f);
                walkStarted = true;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, $"{Tag} vnavmesh failed");
            Stop("vnavmesh couldn't walk to the merchant. Check that it's up to date.");
        }
    }

    private static void StopWalking()
    {
        if (!CanWalk)
        {
            return;
        }

        try
        {
            Plugin.PluginInterface.GetIpcSubscriber<object>("vnavmesh.Path.Stop").InvokeAction();
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, $"{Tag} vnavmesh stop failed");
        }
    }

    private void Talk(ShoppingStop<Merchant> stop)
    {
        if (Visible("Shop") != null)
        {
            Go(Step.Buy, $"Buying from {stop.Vendor.Vendor.Name}");
            return;
        }

        if (Visible("SelectString") != null || Visible("SelectIconString") != null)
        {
            Go(Step.Menu);
            return;
        }

        // Talk once right away, and once more if nothing opened.
        if (Elapsed < 300 || (Elapsed > 4_000 && Elapsed < 4_300))
        {
            if (FindNpc(stop) is { } npc)
            {
                Plugin.Log.Information($"{Tag} interact with {stop.Vendor.Vendor.Name}");
                TargetSystem.Instance()->InteractWithObject((GameObjectStruct*)npc.Address, true);
            }
        }

        if (Elapsed > 15_000)
        {
            Plugin.ChatGui.Print($"Open {stop.Vendor.Vendor.Name}'s shop and EstateKeeper buys the list.", "EstateKeeper");
            Go(Step.Menu);
        }
    }

    private void PickMenu(ShoppingStop<Merchant> stop)
    {
        if (Visible("Shop") != null)
        {
            Go(Step.Buy, $"Buying from {stop.Vendor.Vendor.Name}");
            return;
        }

        if (Elapsed > 60_000)
        {
            Stop($"{stop.Vendor.Vendor.Name}'s shop didn't open.");
            return;
        }

        if (menuTried)
        {
            return;
        }

        var unit = Visible("SelectString");
        var isIcon = false;
        if (unit == null)
        {
            unit = Visible("SelectIconString");
            isIcon = true;
        }

        if (unit == null)
        {
            return;
        }

        var menu = isIcon ? (PopupMenu*)&((AddonSelectIconString*)unit)->PopupMenu : (PopupMenu*)&((AddonSelectString*)unit)->PopupMenu;
        var entries = new List<string>();
        for (var i = 0; i < menu->EntryCount; i++)
        {
            entries.Add(Clean(Dalamud.Memory.MemoryHelper.ReadStringNullTerminated((nint)(byte*)menu->EntryNames[i])));
        }

        Plugin.Log.Information($"{Tag} menu: {string.Join(" | ", entries)}");
        var labels = plugin.Sources.MenuLabels(stop.Vendor.ShopId).Select(Clean).ToList();
        var index = entries.FindIndex(e => labels.Any(l => e.Equals(l, StringComparison.OrdinalIgnoreCase)));
        if (index < 0)
        {
            index = entries.FindIndex(e => labels.Any(l => e.Contains(l, StringComparison.OrdinalIgnoreCase) || l.Contains(e, StringComparison.OrdinalIgnoreCase)));
        }

        menuTried = true;
        if (index < 0)
        {
            Plugin.Log.Information($"{Tag} no menu line matches: {string.Join(" | ", labels)}");
            Plugin.ChatGui.Print($"Pick the shop in {stop.Vendor.Vendor.Name}'s menu and EstateKeeper buys the list.", "EstateKeeper");
            return;
        }

        Plugin.Log.Information($"{Tag} pick menu line {index}: {entries[index]}");
        unit->FireCallbackInt(index);
    }

    private void Buy(ShoppingStop<Merchant> stop)
    {
        var shop = Visible("Shop");
        if (shop == null)
        {
            if (Elapsed > 5_000)
            {
                Stop($"{stop.Vendor.Vendor.Name}'s shop closed.");
            }

            return;
        }

        var items = stop.Items;
        if (itemIndex >= items.Count)
        {
            NextStop();
            return;
        }

        var need = items[itemIndex];
        var left = need.Quantity - boughtOfItem;
        if (left <= 0)
        {
            itemIndex++;
            boughtOfItem = 0;
            return;
        }

        var inventory = InventoryManager.Instance();
        if (inventory->GetGil() < need.UnitPrice)
        {
            Stop($"not enough gil for {need.Name}.");
            return;
        }

        if (inventory->GetEmptySlotsInBag() == 0)
        {
            Stop("your inventory is full.");
            return;
        }

        var index = ShopIndex(shop, stop.Vendor.ShopId, need.Name);
        if (index < 0)
        {
            Stop($"couldn't find {need.Name} in {stop.Vendor.Vendor.Name}'s shop.");
            return;
        }

        var stack = Plugin.DataManager.GetExcelSheet<Item>().GetRowOrDefault(need.ItemId) is { } row ? (int)row.StackSize : 1;
        var amount = (int)Math.Min(Math.Min(left, Math.Max(1, stack)), Math.Min(99, inventory->GetGil() / Math.Max(1, need.UnitPrice)));
        countBefore = inventory->GetInventoryItemCount(need.ItemId);
        Plugin.Log.Information($"{Tag} buy {amount}x {need.Name} (shop line {index})");
        var values = stackalloc AtkValue[4];
        values[0].Type = AtkValueType.Int;
        values[0].Int = 0;
        values[1].Type = AtkValueType.Int;
        values[1].Int = index;
        values[2].Type = AtkValueType.Int;
        values[2].Int = amount;
        values[3].Type = 0;
        values[3].Int = 0;
        shop->FireCallback(4, values);
        purchaseSent = Environment.TickCount64;
        Go(Step.Confirm, $"Buying {need.Name} from {stop.Vendor.Vendor.Name}");
    }

    private void Confirm(ShoppingStop<Merchant> stop)
    {
        var need = stop.Items[itemIndex];
        var count = InventoryManager.Instance()->GetInventoryItemCount(need.ItemId);
        if (count > countBefore)
        {
            boughtOfItem += count - countBefore;
            Plugin.Log.Information($"{Tag} bought {count - countBefore}x {need.Name}");
            Go(Step.Buy);
            nextTick = Environment.TickCount64 + 400;
            return;
        }

        var yesno = Visible("SelectYesno");
        if (yesno != null && yesno->AtkValuesCount > 0)
        {
            var text = Text(yesno->AtkValues[0]) ?? string.Empty;
            Plugin.Log.Information($"{Tag} prompt: {text}");
            if (text.Contains(need.Name, StringComparison.OrdinalIgnoreCase) || text.Contains("gil", StringComparison.OrdinalIgnoreCase))
            {
                yesno->FireCallbackInt(0);
                return;
            }

            Stop($"the game asked something EstateKeeper doesn't recognise: \"{text}\"");
            return;
        }

        if (Environment.TickCount64 - purchaseSent > 8_000)
        {
            Stop($"buying {need.Name} didn't go through.");
        }
    }

    /// <summary>
    /// Finds the item's line in the shop window. The window lists item names as a run of text values, so the line
    /// is the name's place in that run. Logs the window's values the first time, for checking against the game.
    /// </summary>
    private int ShopIndex(AtkUnitBase* shop, uint shopId, string name)
    {
        var shopNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = Plugin.DataManager.GetExcelSheet<Item>();
        foreach (var subrows in Plugin.DataManager.GetSubrowExcelSheet<GilShopItem>())
        {
            foreach (var entry in subrows)
            {
                if (entry.RowId != shopId)
                {
                    break;
                }

                if (items.GetRowOrDefault(entry.Item.RowId) is { } item)
                {
                    shopNames.Add(Clean(item.Name.ToString()));
                }
            }
        }

        var texts = new string?[shop->AtkValuesCount];
        for (var i = 0; i < shop->AtkValuesCount; i++)
        {
            texts[i] = Text(shop->AtkValues[i]);
        }

        if (itemIndex == 0 && boughtOfItem == 0)
        {
            Plugin.Log.Information($"{Tag} shop values: {string.Join(" | ", texts.Select((t, i) => t is { Length: > 0 } ? $"{i}={t}" : null).Where(t => t is not null))}");
        }

        for (var p = 0; p < texts.Length; p++)
        {
            if (texts[p] is { } text && text.Equals(Clean(name), StringComparison.OrdinalIgnoreCase))
            {
                var q = p;
                while (q > 0 && texts[q - 1] is { } before && shopNames.Contains(before))
                {
                    q--;
                }

                return p - q;
            }
        }

        return -1;
    }

    /// <summary>A merchant and the gil shop of theirs that sells the items.</summary>
    internal sealed record Merchant(ItemSources.Vendor Vendor, uint ShopId);

    private sealed record NpcSpot(nint Address, Vector3 Position);
}
