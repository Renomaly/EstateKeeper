using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using System.Runtime.CompilerServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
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
    public int ItemCount(uint itemId)
    {
        // The game counts normal and high quality apart. A run buys either when the list says "Any", so a high quality
        // piece must count too, or a purchase that went through looks like gil left with nothing arriving (live Dev
        // run, 2026-12-18: an HQ Maple Lumber paused the run as "can't tell whether it was bought").
        var inventory = InventoryManager.Instance();
        return inventory->GetInventoryItemCount(itemId) + inventory->GetInventoryItemCount(itemId, true);
    }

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

    /// <summary>
    /// Teleports to a house someone shares with the character, by its entry in the game's teleport list. Those are the only
    /// entries with a ward and a plot. Returns false when the list doesn't have it or the game refuses.
    /// </summary>
    public bool TeleportToShared(Core.Travel.TravelPlace place)
    {
        var telepo = FFXIVClientStructs.FFXIV.Client.Game.UI.Telepo.Instance();
        if (telepo == null || Plugin.ObjectTable.LocalPlayer is null)
        {
            return false;
        }

        telepo->UpdateAetheryteList();
        foreach (ref readonly var entry in telepo->TeleportList.AsSpan())
        {
            if (entry.IsSharedHouse && entry.Ward == place.Ward && entry.Plot == place.Plot
                && Core.Live.PaissaMapping.DistrictWithId(entry.TerritoryId) == place.District)
            {
                var (aetheryte, index) = (entry.AetheryteId, entry.SubIndex);
                var started = telepo->Teleport(aetheryte, index);
                Plugin.Log.Information($"[shared house] teleport to aetheryte {aetheryte}/{index} for {entry.GilCost} gil: {(started ? "asked for" : "refused")}");
                return started;
            }
        }

        Plugin.Log.Warning($"[shared house] {place.Address} isn't in the teleport list");
        return false;
    }

    // The teleport fees last read, where and when. They depend on where the player stands, so they're read again in
    // another zone and every few seconds.
    private readonly Dictionary<uint, uint> teleportFees = [];
    private uint teleportFeesIn;
    private long teleportFeesUntil;

    /// <inheritdoc/>
    public uint? TeleportCost(uint aetheryte)
    {
        if (Now >= teleportFeesUntil || teleportFeesIn != Territory)
        {
            ReadTeleportFees();
        }

        return teleportFees.TryGetValue(aetheryte, out var fee) ? fee : null;
    }

    // Reads the game's teleport list once. Dalamud's AetheryteList makes the game work out every fee again twice for
    // each entry it steps over, and the planner looks up many merchants' fees each time it refreshes: a stutter every
    // two seconds that grew with the list (DalamudQA on PR 98).
    private void ReadTeleportFees()
    {
        teleportFees.Clear();
        teleportFeesUntil = 0;
        var telepo = FFXIVClientStructs.FFXIV.Client.Game.UI.Telepo.Instance();
        if (telepo == null || Plugin.ObjectTable.LocalPlayer is null)
        {
            return;
        }

        telepo->UpdateAetheryteList();
        foreach (ref readonly var entry in telepo->TeleportList.AsSpan())
        {
            // An aetheryte can be listed more than once (housing); the first entry counts, as before.
            teleportFees.TryAdd(entry.AetheryteId, entry.GilCost);
        }

        teleportFeesIn = Territory;
        teleportFeesUntil = Now + 5_000;
    }

    /// <inheritdoc/>
    public bool CanWalk => NavmeshWalker.IsAvailable;

    /// <inheritdoc/>
    public string HowToWalk => NavmeshWalker.HowToWalk;

    /// <inheritdoc/>
    public bool NavReady => NavmeshWalker.IsReady;

    /// <inheritdoc/>
    public float? NavBuildProgress => NavmeshWalker.BuildProgress;

    /// <inheritdoc/>
    public bool NavMoving => NavmeshWalker.IsMoving;

    /// <inheritdoc/>
    public bool NavSearching => NavmeshWalker.IsSearching;

    /// <inheritdoc/>
    public bool NavHeld => NavmeshWalker.IsHeld;

    /// <inheritdoc/>
    public bool WalkTo(Vector3 target, float range) => NavmeshWalker.MoveCloseTo(target, range);

    /// <inheritdoc/>
    public bool WalkAlong(List<Vector3> points) => NavmeshWalker.MoveAlong(points);

    /// <inheritdoc/>
    public Vector3? PlotGate
    {
        get
        {
            var housing = HousingManager.Instance();
            if (housing == null || !housing->IsOutside())
            {
                return null;
            }

            // Counts from 0, and is negative off a plot.
            var plot = housing->GetCurrentPlot() + 1;
            return plot is < 1 or > HousingInfo.PlotsPerWard ? null : LifestreamTravel.PlotEntrance(Territory, plot);
        }
    }

    /// <inheritdoc/>
    public Core.Travel.ISolids? Solids =>
#if QA_BUILD
        null;
#else
        Position is { } me && GameSolids.CanSee(me) ? GameSolids.Instance : null;
#endif

    /// <inheritdoc/>
    public bool LooksAhead
    {
        get
        {
            var housing = HousingManager.Instance();
            return !KnowsYards && housing != null && housing->IsOutside();
        }
    }

    /// <inheritdoc/>
    public bool KnowsYards => NavmeshWalker.KnowsYards;

    /// <inheritdoc/>
    public bool MoveToFrontGate()
    {
        // The game's own menu offers it in any yard, and refuses it on a mount (DalamudQA, 2026-12-28).
#if DEV_BUILD
        if (Dev.FrontGate.Refused)
        {
            Plugin.Log.Information("Move to Front Gate: refused by /estatedev frontgate");
            return false;
        }
#endif
        var moved = PlotGate is not null && HousingManager.Instance()->MoveToEntry();
        Plugin.Log.Information($"Move to Front Gate: {(moved ? "asked for" : "refused by the game")}{(Mounted ? ", mounted" : string.Empty)}");
        return moved;
    }

    /// <inheritdoc/>
    public System.Threading.Tasks.Task<List<Vector3>>? FindPath(Vector3 from, Vector3 to) => NavmeshWalker.FindPath(from, to);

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
            texts[i] = GameReads.Text(unit->AtkValues[i]);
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

    /// <summary>Gets the number the game gave an open window, or null when it isn't open.</summary>
    /// <param name="addon">The window.</param>
    public uint? IdOf(string addon)
    {
        var unit = Visible(addon);
        return unit == null ? null : unit->Id;
    }

    /// <summary>Chooses a line of the menu that a right-click on an item opens.</summary>
    /// <param name="line">The line, from 0.</param>
    public void ChooseFromItemMenu(int line)
    {
        var menu = Visible("ContextMenu");
        if (menu == null)
        {
            return;
        }

        var values = stackalloc AtkValue[5];
        for (var i = 0; i < 5; i++)
        {
            values[i].Type = AtkValueType.Int;
            values[i].Int = i == 1 ? line : 0;
        }

        menu->FireCallback(5, values, true);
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
    public long CurrencyCount(uint currencyItemId) => GameReads.CurrencyCount(currencyItemId);

    /// <inheritdoc/>
    public ExchangeLineInfo? ExchangeLine(uint itemId)
    {
        var inclusion = Visible("InclusionShop");
        if (inclusion != null)
        {
            return ShopCheck.InclusionLine(inclusion, itemId) is { } page ? new ExchangeLineInfo(page.Index, page.Cost) : null;
        }

        var shop = Visible("ShopExchangeCurrency");
        return shop != null && ShopCheck.ExchangeLine(shop, itemId) is { } line ? new ExchangeLineInfo(line.Index, line.Cost) : null;
    }

    /// <inheritdoc/>
    public void BuyFromExchange(int index, int amount)
    {
        // ECommons' AddonMaster.ShopExchangeCurrency.ShopItemInfo.Select: callback 0, the line's index, the amount.
        // InclusionShop's (AddonMaster.InclusionShop.ShopItemInfo.Select): callback 14, the line, the amount.
        var inclusion = Visible("InclusionShop");
        var shop = inclusion != null ? inclusion : Visible("ShopExchangeCurrency");
        if (shop == null)
        {
            return;
        }

        var values = stackalloc AtkValue[3];
        values[0].Type = AtkValueType.Int;
        values[0].Int = inclusion != null ? 14 : 0;
        values[1].Type = AtkValueType.Int;
        values[1].Int = index;
        values[2].Type = AtkValueType.Int;
        values[2].Int = amount;
        shop->FireCallback(3, values, true);
    }

    /// <inheritdoc/>
    public bool ConfirmExchangeDialog()
    {
        // InclusionShop asks in ShopExchangeItemDialog, answered with callback 0 (as community scrip scripts do).
        var itemDialog = Visible("ShopExchangeItemDialog");
        if (itemDialog != null)
        {
            itemDialog->FireCallbackInt(0);
            return true;
        }

        // ECommons' AddonMaster.ShopExchangeCurrencyDialog: Exchange is button 17.
        var dialog = Visible("ShopExchangeCurrencyDialog");
        if (dialog == null)
        {
            return false;
        }

        var button = dialog->GetComponentButtonById(17);
        if (button == null || !button->IsEnabled)
        {
            return false;
        }

        // As ECommons' ClickAddonButton: send the button node's own registered event to the window.
        var evt = button->AtkComponentBase.OwnerNode->AtkResNode.AtkEventManager.Event;
        if (evt == null)
        {
            return false;
        }

        var data = stackalloc AtkEventData[1];
        dialog->ReceiveEvent(evt->State.EventType, (int)evt->Param, evt, data);
        return true;
    }

    /// <summary>
    /// Picks a ward (1 to 30) in the game's ward list (HousingSelectBlock), as Lifestream does at the aetheryte. Used by
    /// plot travel's ward hop at the ferry skipper, not by the shopping run. Returns false until the list is open.
    /// </summary>
    public bool SelectHousingWard(int ward)
    {
        var block = Visible("HousingSelectBlock");
        if (block == null || !block->IsReady)
        {
            return false;
        }

        var values = stackalloc AtkValue[2];
        values[0].Type = AtkValueType.Int;
        values[0].Int = 1;
        values[1].Type = AtkValueType.Int;
        values[1].Int = ward - 1;
        block->FireCallback(2, values, true);
        return true;
    }

    /// <summary>Presses the ward list's travel button (button 34, as Lifestream). Returns false until it can be pressed.</summary>
    public bool PressHousingWardGo()
    {
        var block = Visible("HousingSelectBlock");
        if (block == null || !block->IsReady)
        {
            return false;
        }

        var button = block->GetComponentButtonById(34);
        if (button == null || !button->IsEnabled)
        {
            return false;
        }

        var evt = button->AtkComponentBase.OwnerNode->AtkResNode.AtkEventManager.Event;
        if (evt == null)
        {
            return false;
        }

        var data = stackalloc AtkEventData[1];
        block->ReceiveEvent(evt->State.EventType, (int)evt->Param, evt, data);
        return true;
    }

    /// <summary>Gets how many milliseconds the player's cast still takes, or null when nothing is being cast.</summary>
    public long? CastLeft => Plugin.ObjectTable.LocalPlayer is { IsCasting: true } me ? (long)Math.Max(0, (me.TotalCastTime - me.CurrentCastTime) * 1000) : null;

    /// <summary>Calls off the player's cast, as moving does. A teleport that's called off costs nothing.</summary>
    public void CancelCast() => UIState.Instance()->Hotbar.CancelCast();

    /// <summary>Gets a value indicating whether a loading screen or a visit to another world has started.</summary>
    public bool Leaving =>
        Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BetweenAreas51]
        || Plugin.Condition[ConditionFlag.ReadyingVisitOtherWorld] || Plugin.Condition[ConditionFlag.WaitingToVisitOtherWorld];

    /// <summary>Gets a value indicating whether the player is on a mount.</summary>
    public bool Mounted => Plugin.Condition[ConditionFlag.Mounted];

    /// <summary>
    /// Calls a mount with Mount Roulette (general action 9), for plot travel's longer walks. Returns false when the game
    /// says it can't be used here and now.
    /// </summary>
    public bool MountUp()
    {
        var actions = ActionManager.Instance();
        return actions != null && actions->GetActionStatus(ActionType.GeneralAction, 9) == 0 && actions->UseAction(ActionType.GeneralAction, 9);
    }

    /// <summary>Gets off the mount (general action 23, Dismount).</summary>
    public bool Dismount()
    {
        var actions = ActionManager.Instance();
        return actions != null && actions->UseAction(ActionType.GeneralAction, 23);
    }

    /// <summary>Gets the game's own text for an Addon sheet row (menu wording in the player's language).</summary>
    public static string AddonText(uint row) =>
        Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Addon>().GetRowOrDefault(row)?.Text.ToString().Trim() ?? string.Empty;

    /// <inheritdoc/>
    public bool TickYesnoCheckbox()
    {
        var yesno = (AddonSelectYesno*)Visible("SelectYesno");
        if (yesno == null || yesno->ConfirmCheckBox == null)
        {
            return false;
        }

        var box = yesno->ConfirmCheckBox;
        var owner = box->AtkComponentButton.AtkComponentBase.OwnerNode;
        if (owner == null || !owner->AtkResNode.IsVisible())
        {
            return false;
        }

        // As YesAlready does: tick the box, then let Yes be pressed.
        if (!box->IsChecked)
        {
            box->SetChecked(true);
        }

        if (yesno->YesButton != null)
        {
            yesno->YesButton->SetEnabledState(true);
        }

        return true;
    }

    /// <inheritdoc/>
    public void ShowExchangePage(int list, int position)
    {
        var shop = Visible("InclusionShop");
        if (shop == null)
        {
            return;
        }

        var values = stackalloc AtkValue[2];
        values[0].Type = AtkValueType.Int;
        values[0].Int = list;
        values[1].Type = AtkValueType.Int;
        values[1].Int = position;
        shop->FireCallback(2, values, true);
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
    public IReadOnlyList<AetheryteRow> Aetherytes()
    {
        var rows = new List<AetheryteRow>();
        foreach (var a in Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Aetheryte>())
        {
            rows.Add(new AetheryteRow(a.RowId, a.Territory.RowId, a.IsAetheryte, a.AethernetGroup)
            {
                Position = a.IsAetheryte || a.AethernetGroup == 0 ? null : ShardPosition(a),
            });
        }

        return rows;
    }

    // An aethernet shard's place on the ground plane, read from its zone map's marker (the marker's key is the shard's
    // aethernet name), so the run takes the shard nearest the merchant (Renomaly's scrip exchange run, 2026-12-19).
    private static System.Numerics.Vector2? ShardPosition(Lumina.Excel.Sheets.Aetheryte shard)
    {
        try
        {
            if (!shard.Territory.IsValid || !shard.Territory.Value.Map.IsValid || shard.AethernetName.RowId == 0)
            {
                return null;
            }

            var map = shard.Territory.Value.Map.Value;
            var scale = map.SizeFactor / 100f;
            if (scale <= 0 || !Plugin.DataManager.GetSubrowExcelSheet<Lumina.Excel.Sheets.MapMarker>().TryGetRow(map.MapMarkerRange, out var markers))
            {
                return null;
            }

            foreach (var marker in markers)
            {
                if (marker.DataType == 4 && marker.DataKey.RowId == shard.AethernetName.RowId)
                {
                    return new System.Numerics.Vector2(((marker.X - 1024f) / scale) - map.OffsetX, ((marker.Y - 1024f) / scale) - map.OffsetY);
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, $"Couldn't place aethernet shard {shard.RowId}.");
        }

        return null;
    }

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
