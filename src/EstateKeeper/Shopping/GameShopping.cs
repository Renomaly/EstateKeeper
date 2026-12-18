using EstateKeeper.Core.Housing;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using System.Runtime.CompilerServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using FFXIVClientStructs.FFXIV.Component.GUI;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace EstateKeeper.Shopping;

/// <summary>The game itself, for the shopping run: each member is the call the run used to make directly.</summary>
internal sealed unsafe class GameShopping : IShoppingGame, IDisposable
{
    public GameShopping()
    {
        Plugin.ChatGui.ChatMessage += OnChatMessage;
    }

    /// <inheritdoc/>
    public event Action<string>? ChatLine;

    /// <inheritdoc/>
    public long Now => Environment.TickCount64;

    /// <inheritdoc/>
    public void Print(string text, string tag) => Plugin.ChatGui.Print(text, tag);

    /// <inheritdoc/>
    public void PrintError(string text, string tag) => Plugin.ChatGui.PrintError(text, tag);

    /// <inheritdoc/>
    public bool IsLoggedIn => Plugin.ClientState.IsLoggedIn;

    /// <inheritdoc/>
    public bool PlayerLoaded => Plugin.PlayerState.IsLoaded;

    /// <inheritdoc/>
    public ulong ContentId => Plugin.PlayerState.ContentId;

    /// <inheritdoc/>
    public uint Territory => Plugin.ClientState.TerritoryType;

    /// <inheritdoc/>
    public Vector3? Position => Plugin.ObjectTable.LocalPlayer is { } me ? me.Position : null;

    /// <inheritdoc/>
    public string CurrentWorld =>
        Plugin.ObjectTable.LocalPlayer is { } player && player.CurrentWorld.IsValid ? player.CurrentWorld.Value.Name.ToString() : string.Empty;

    /// <inheritdoc/>
    public string HomeWorld =>
        Plugin.ObjectTable.LocalPlayer is { } player && player.HomeWorld.IsValid ? player.HomeWorld.Value.Name.ToString() : string.Empty;

    /// <inheritdoc/>
    public bool InCombat => Plugin.Condition[ConditionFlag.InCombat];

    /// <inheritdoc/>
    public bool InDuty => Plugin.Condition[ConditionFlag.BoundByDuty] || Plugin.Condition[ConditionFlag.BoundByDuty56] || Plugin.Condition[ConditionFlag.BoundByDuty95];

    /// <inheritdoc/>
    public bool BetweenAreasOrCasting =>
        Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BetweenAreas51] || Plugin.Condition[ConditionFlag.Casting];

    /// <inheritdoc/>
    public bool AtSummoningBell => Plugin.Condition[ConditionFlag.OccupiedSummoningBell];

    /// <inheritdoc/>
    public uint Gil => InventoryManager.Instance()->GetGil();

    /// <inheritdoc/>
    public uint FreeBagSlots => InventoryManager.Instance()->GetEmptySlotsInBag();

    /// <inheritdoc/>
    public int ItemCount(uint itemId) => InventoryManager.Instance()->GetInventoryItemCount(itemId);

    /// <inheritdoc/>
    public IReadOnlyList<BagSlot?>? Container(InventoryType type)
    {
        var container = InventoryManager.Instance()->GetInventoryContainer(type);
        if (container == null || !container->IsLoaded)
        {
            return null;
        }

        var slots = new BagSlot?[container->Size];
        for (var i = 0; i < container->Size; i++)
        {
            slots[i] = Read(container->GetInventorySlot(i));
        }

        return slots;
    }

    /// <inheritdoc/>
    public BagSlot? Slot(InventoryType type, int slot) => Read(InventoryManager.Instance()->GetInventorySlot(type, slot));

    /// <inheritdoc/>
    public int MoveItem(InventoryType from, int fromSlot, InventoryType to, int toSlot) =>
        InventoryManager.Instance()->MoveItemSlot(from, (ushort)fromSlot, to, (ushort)toSlot, true);

    /// <inheritdoc/>
    public void RequestListings(uint itemId)
    {
        var proxy = SearchProxy();
        ((InfoProxyInterface*)proxy)->ClearListData();
        proxy->ListingCount = 0;
        proxy->SearchItemId = itemId;
        ((InfoProxyInterface*)proxy)->RequestData();
    }

    /// <inheritdoc/>
    public IReadOnlyList<MarketListing> Listings()
    {
        var proxy = SearchProxy();
        var count = (int)Math.Min(proxy->ListingCount, 100u);
        var listings = new MarketListing[count];
        for (var i = 0; i < count; i++)
        {
            ref var listing = ref proxy->Listings[i];
            listings[i] = new MarketListing(listing.ItemId, listing.Quantity, listing.UnitPrice, listing.TotalTax, listing.IsHqItem);
        }

        return listings;
    }

    /// <inheritdoc/>
    public bool BuyListing(int index)
    {
        var proxy = SearchProxy();
        var chosen = (MarketBoardListing*)Unsafe.AsPointer(ref proxy->Listings[index]);
        return proxy->SetLastPurchasedItem(chosen) && proxy->SendPurchaseRequestPacket();
    }

    /// <inheritdoc/>
    public bool CanChangeWorld => LifestreamTravel.IsAvailable;

    /// <inheritdoc/>
    public bool TravelBusy => LifestreamTravel.IsBusy;

    /// <inheritdoc/>
    public void AbortTravel() => LifestreamTravel.Abort();

    /// <inheritdoc/>
    public bool GoToWard(string world, ResidentialDistrict district, int ward) => LifestreamTravel.GoToWard(world, district, ward);

    /// <inheritdoc/>
    public bool ChangeWorldViaLimsa(string world) => LifestreamTravel.ChangeWorldVia(world, LifestreamTravel.LimsaGateway);

    /// <inheritdoc/>
    public (bool? SameDc, bool? CrossDc) CanVisitParts(string world) => LifestreamTravel.CanVisitParts(world);

    /// <inheritdoc/>
    public bool HousingShard(uint housingAethernetRow) => LifestreamTravel.HousingShard(housingAethernetRow);

    /// <inheritdoc/>
    public bool AethernetTeleport(uint aetheryteRow) => LifestreamTravel.AethernetTeleport(aetheryteRow);

    /// <inheritdoc/>
    public bool Teleport(uint aetheryte) => FFXIVClientStructs.FFXIV.Client.Game.UI.Telepo.Instance()->Teleport(aetheryte, 0);

    /// <inheritdoc/>
    public uint? TeleportCost(uint aetheryte)
    {
        foreach (var entry in Plugin.AetheryteList)
        {
            if (entry.AetheryteId == aetheryte)
            {
                return entry.GilCost;
            }
        }

        return null;
    }

    /// <inheritdoc/>
    public bool CanWalk => NavmeshWalker.IsAvailable;

    /// <inheritdoc/>
    public bool NavReady => NavmeshWalker.IsReady;

    /// <inheritdoc/>
    public float? NavBuildProgress => NavmeshWalker.BuildProgress;

    /// <inheritdoc/>
    public bool NavMoving => NavmeshWalker.IsMoving;

    /// <inheritdoc/>
    public bool WalkTo(Vector3 target, float range) => NavmeshWalker.MoveCloseTo(target, range);

    /// <inheritdoc/>
    public void StopWalking() => NavmeshWalker.Stop();

    /// <inheritdoc/>
    public IReadOnlyList<WorldObject> TargetableObjects()
    {
        var objects = new List<WorldObject>();
        foreach (var obj in Plugin.ObjectTable)
        {
            if (obj.IsTargetable)
            {
                objects.Add(new WorldObject(obj.Address, obj.Position, obj.BaseId, obj.ObjectKind, obj.Name.TextValue));
            }
        }

        return objects;
    }

    /// <inheritdoc/>
    public string Interact(nint handle, bool checkLineOfSight, bool setTarget)
    {
        var target = (GameObjectStruct*)handle;
        if (setTarget)
        {
            TargetSystem.Instance()->Target = target;
        }

        return TargetSystem.Instance()->InteractWithObject(target, checkLineOfSight).ToString();
    }

    /// <inheritdoc/>
    public void OpenMap(uint territory, uint map, int rawX, int rawY) =>
        Plugin.GameGui.OpenMapWithMapLink(new Dalamud.Game.Text.SeStringHandling.Payloads.MapLinkPayload(territory, map, rawX, rawY));

    /// <inheritdoc/>
    public bool IsOpen(string addon) => Visible(addon) != null;

    /// <inheritdoc/>
    public void Close(string addon)
    {
        var unit = Visible(addon);
        if (unit != null)
        {
            unit->Close(true);
        }
    }

    /// <inheritdoc/>
    public List<string>? MenuEntries(string addon)
    {
        var unit = Visible(addon);
        if (unit == null)
        {
            return null;
        }

        var menu = addon == "SelectIconString" ? (PopupMenu*)&((AddonSelectIconString*)unit)->PopupMenu : (PopupMenu*)&((AddonSelectString*)unit)->PopupMenu;
        var entries = new List<string>();
        for (var i = 0; i < menu->EntryCount; i++)
        {
            entries.Add(ShoppingRun.Clean(Dalamud.Memory.MemoryHelper.ReadSeStringNullTerminated((nint)(byte*)menu->EntryNames[i]).TextValue));
        }

        return entries;
    }

    /// <inheritdoc/>
    public void FireCallbackInt(string addon, int value)
    {
        var unit = Visible(addon);
        if (unit != null)
        {
            unit->FireCallbackInt(value);
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<string?>? TextValues(string addon)
    {
        var unit = Visible(addon);
        if (unit == null)
        {
            return null;
        }

        var texts = new string?[unit->AtkValuesCount];
        for (var i = 0; i < unit->AtkValuesCount; i++)
        {
            texts[i] = Text(unit->AtkValues[i]);
        }

        return texts;
    }

    /// <inheritdoc/>
    public int ShopLineById(uint itemId)
    {
        var shop = Visible("Shop");
        return shop == null ? -1 : ShopCheck.ShopLineById(shop, itemId);
    }

    /// <inheritdoc/>
    public void BuyFromShop(int line, int amount, int argCount)
    {
        var shop = Visible("Shop");
        if (shop == null)
        {
            return;
        }

        var values = stackalloc AtkValue[4];
        values[0].Type = AtkValueType.Int;
        values[0].Int = 0;
        values[1].Type = AtkValueType.Int;
        values[1].Int = line;
        values[2].Type = AtkValueType.Int;
        values[2].Int = amount;
        values[3].Type = 0;
        values[3].Int = 0;
        shop->FireCallback((uint)argCount, values);
    }

    /// <inheritdoc/>
    public void CallRetainer(int sortedIndex)
    {
        var list = Visible("RetainerList");
        if (list == null)
        {
            return;
        }

        var values = stackalloc AtkValue[4];
        values[0].Type = AtkValueType.Int;
        values[0].Int = 2;
        values[1].Type = AtkValueType.Int;
        values[1].Int = sortedIndex;
        values[2].Type = 0;
        values[2].Int = 0;
        values[3].Type = 0;
        values[3].Int = 0;
        list->FireCallback(4, values, true);
    }

    /// <inheritdoc/>
    public bool AdvanceTalk()
    {
        var talk = Visible("Talk");
        if (talk == null)
        {
            return false;
        }

        var evt = stackalloc AtkEvent[1];
        evt->Listener = (AtkEventListener*)talk;
        evt->Target = &AtkStage.Instance()->AtkEventTarget;
        evt->State.StateFlags = (AtkEventStateFlags)132;
        var data = stackalloc AtkEventData[1];
        talk->ReceiveEvent(AtkEventType.MouseClick, 0, evt, data);
        return true;
    }

    /// <inheritdoc/>
    public bool RetainersReady => RetainerManager.Instance()->IsReady;

    /// <inheritdoc/>
    public IReadOnlyList<RetainerInfo?> Retainers()
    {
        var manager = RetainerManager.Instance();
        var count = manager->GetRetainerCount();
        var retainers = new RetainerInfo?[count];
        for (uint i = 0; i < count; i++)
        {
            var retainer = manager->GetRetainerBySortedIndex(i);
            retainers[i] = retainer == null ? null : new RetainerInfo(retainer->RetainerId, retainer->Available, retainer->ItemCount);
        }

        return retainers;
    }

    /// <inheritdoc/>
    public IReadOnlyList<AetheryteRow> Aetherytes() =>
        [.. Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Aetheryte>().Select(a => new AetheryteRow(a.RowId, a.Territory.RowId, a.IsAetheryte, a.AethernetGroup))];

    // Housing district shards are event objects named "Aethernet shard", not aetheryte objects; Lifestream finds them by
    // these EObjName rows' names (Utils.AethernetShards): 2000151 aethernet shard, 2003395 the housing one, 2014665.
    private static HashSet<uint>? shardObjectIds;

    /// <inheritdoc/>
    public IReadOnlySet<uint> ShardObjectIds()
    {
        if (shardObjectIds is not null)
        {
            return shardObjectIds;
        }

        var ids = new HashSet<uint>();
        try
        {
            var sheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.EObjName>();
            var names = new[] { 2000151u, 2003395u, 2014665u }
                .Select(id => sheet.GetRowOrDefault(id)?.Singular.ToString() ?? string.Empty)
                .Where(n => n.Length > 0)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var row in sheet)
            {
                if (names.Contains(row.Singular.ToString()))
                {
                    ids.Add(row.RowId);
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "[shopping] shard names");
        }

        return shardObjectIds = ids;
    }

    /// <inheritdoc/>
    public int? StackSize(uint itemId) =>
        Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Item>().GetRowOrDefault(itemId) is { } row ? (int)row.StackSize : null;

    internal static string? Text(AtkValue value) =>
        value.Type is AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString ? Plain(value) : null;

    /// <summary>
    /// Reads a string value as plain text. Shop and menu strings carry SeString payloads (item links, colours) that
    /// showed as "H%I&amp;Riviera ChairIH" when read as raw bytes (Renomaly's shop check, 2026-12-14).
    /// </summary>
    internal static string Plain(AtkValue value)
    {
        if (value.String.Value == null)
        {
            return string.Empty;
        }

        return ShoppingRun.Clean(Dalamud.Memory.MemoryHelper.ReadSeStringNullTerminated((nint)value.String.Value).TextValue);
    }

    /// <summary>
    /// The logged-in character's retainers for Settings: from the game once a summoning bell has been rung this
    /// session, otherwise the ones whose inventory EstateKeeper has seen.
    /// </summary>
    internal static List<(ulong Id, string Name)> KnownRetainers(Plugin plugin)
    {
        var known = new List<(ulong Id, string Name)>();
        var manager = RetainerManager.Instance();
        if (manager != null && manager->IsReady)
        {
            var count = manager->GetRetainerCount();
            for (uint i = 0; i < count; i++)
            {
                var retainer = manager->GetRetainerBySortedIndex(i);
                if (retainer != null && retainer->RetainerId != 0)
                {
                    known.Add((retainer->RetainerId, retainer->NameString));
                }
            }
        }

        if (known.Count > 0 || !Plugin.PlayerState.IsLoaded)
        {
            return known;
        }

        var me = Plugin.PlayerState.ContentId;
        foreach (var stock in plugin.Store.Data.Furnishings)
        {
            if (stock.Place == Core.Decorating.StockPlace.Retainer && stock.CharacterId == me
                && stock.Key.StartsWith("retainer:", StringComparison.Ordinal) && ulong.TryParse(stock.Key.AsSpan(9), out var id))
            {
                known.Add((id, stock.Label));
            }
        }

        return known;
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

    private static InfoProxyItemSearch* SearchProxy() =>
        (InfoProxyItemSearch*)InfoModule.Instance()->GetInfoProxyById(InfoProxyId.ItemSearch);

    private static BagSlot? Read(InventoryItem* slot) =>
        slot == null ? null : new BagSlot(slot->ItemId, slot->GetBaseItemId(), slot->Quantity, (int)slot->GetQuantity(), slot->IsHighQuality());

    /// <inheritdoc/>
    public void Dispose() => Plugin.ChatGui.ChatMessage -= OnChatMessage;

    private void OnChatMessage(Dalamud.Game.Chat.IHandleableChatMessage message) => ChatLine?.Invoke(message.Message.TextValue);
}
