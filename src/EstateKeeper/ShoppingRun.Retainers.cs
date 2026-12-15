using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using EstateKeeper.Core.Decorating;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace EstateKeeper;

/// <summary>
/// The optional retainer drop-off (Renomaly, 2026-12-14: "It will empty items into retainers and keep going with
/// shopping run"). When the bags are full the run goes to the home world (retainers can't be called anywhere else),
/// hands the pieces THIS RUN bought to retainers at a summoning bell, then carries on where it was. Nothing the
/// player already had is moved. Logs never name a retainer.
/// </summary>
internal sealed unsafe partial class ShoppingRun
{
    private const int RetainerSlots = 175;
    private static readonly InventoryType[] Bags = [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4];
    private static readonly InventoryType[] RetainerPages =
    [
        InventoryType.RetainerPage1, InventoryType.RetainerPage2, InventoryType.RetainerPage3, InventoryType.RetainerPage4,
        InventoryType.RetainerPage5, InventoryType.RetainerPage6, InventoryType.RetainerPage7,
    ];

    // Pieces this run bought that are still in the bags, by item.
    private readonly Dictionary<uint, int> runBought = [];
    private readonly HashSet<ulong> retainersTried = [];
    private DropPhase dropPhase;
    private bool dropFromMerchant;
    private bool dropHomeSent;
    private bool dropGaveUp;
    private bool dropAsked;
    private bool dropPicked;
    private int dropMoved;
    private int dropTries;
    private long dropActedAt;
    private (InventoryType Bag, int Slot, uint Item, int Quantity)? dropPending;

    private enum DropPhase
    {
        Home,
        Bell,
        List,
        Menu,
        Move,
        Close,
    }

    /// <summary>Gets how many pieces the run has handed to retainers, for the report.</summary>
    public int HandedToRetainers { get; private set; }

    private void NoteBought(uint itemId, int quantity)
    {
        if (quantity > 0)
        {
            runBought[itemId] = runBought.GetValueOrDefault(itemId) + quantity;
            lastBoughtAt = Environment.TickCount64;
        }
    }

    private long lastBoughtAt;

    /// <summary>Why a full inventory stops the run, saying so when the retainer option had nothing of the run's to hand over.</summary>
    private string FullReason() =>
        plugin.Configuration.ShoppingUseRetainers && !dropGaveUp && !runBought.Values.Any(v => v > 0)
            ? "your inventory is full, and none of it is something this run bought, so there is nothing to hand to your retainers. Make some room and start again."
            : "your inventory is full.";

    private void ResetDropOff()
    {
        // A run restarted soon after it stopped may still hand over what the stopped run bought (Renomaly, 2026-12-14).
        if (Environment.TickCount64 - lastBoughtAt > 30 * 60_000)
        {
            runBought.Clear();
        }

        retainersTried.Clear();
        dropGaveUp = false;
        HandedToRetainers = 0;
    }

    /// <summary>
    /// Starts a trip to the retainers when the option is on and there's something of this run's to hand over.
    /// Returns false when the run should stop for a full inventory instead.
    /// </summary>
    private bool TryDropOff(bool fromMerchant)
    {
        if (!plugin.Configuration.ShoppingUseRetainers || dropGaveUp || !runBought.Values.Any(v => v > 0) || homeWorld.Length == 0)
        {
            return false;
        }

        if (!CurrentWorld().Equals(homeWorld, StringComparison.OrdinalIgnoreCase) && !CanChangeWorld)
        {
            return false;
        }

        if (fromMerchant)
        {
            var shop = Visible("Shop");
            if (shop != null)
            {
                shop->Close(true);
            }
        }
        else
        {
            CloseMarket();
        }

        StopWalking();
        dropFromMerchant = fromMerchant;
        dropPhase = DropPhase.Home;
        dropHomeSent = false;
        travel.Reset();
        travel.Sent();
        dropAsked = false;
        dropMoved = 0;
        dropTries = 0;
        dropPending = null;
        dropPicked = false;
        retainersTried.Clear();
        limsaSentAt = 0;
        Go(Step.Deposit, "Bags are full · taking this run's purchases to your retainers");
        Plugin.ChatGui.Print("Your inventory is full. Taking what this run bought to your retainers, then carrying on.", "EstateKeeper");
        return true;
    }

    private void DropOff()
    {
        switch (dropPhase)
        {
            case DropPhase.Home:
                DropGoHome();
                break;
            case DropPhase.Bell:
                DropFindBell();
                break;
            case DropPhase.List:
                DropPickRetainer();
                break;
            case DropPhase.Menu:
                DropOpenInventory();
                break;
            case DropPhase.Move:
                DropMoveItems();
                break;
            case DropPhase.Close:
                DropClose();
                break;
        }
    }

    private void DropTo(DropPhase phase, string status)
    {
        dropPhase = phase;
        dropTries = 0;
        dropActedAt = 0;
        Go(Step.Deposit, status);
    }

    private void DropGoHome()
    {
        if (Refused(AutomatedAction.Retainers))
        {
            return;
        }

        if (Arrived(homeWorld))
        {
            limsaSentAt = 0;
            DropTo(DropPhase.Bell, "Going to a summoning bell");
            return;
        }

        if (Elapsed > 360_000)
        {
            Stop(AtBell($"your inventory is full, and the trip home to {homeWorld} for your retainers didn't work."));
            return;
        }

        if (dropHomeSent && TravelStalled())
        {
            if (!travel.Retry())
            {
                Stop(AtBell($"your inventory is full, and the trip home to {homeWorld} for your retainers kept being interrupted."));
                return;
            }

            Plugin.Log.Information($"{Tag} retainers: the trip home stalled (teleport cancelled?); trying again ({travel.Retries} of 3)");
            dropHomeSent = false;
        }

        if (dropHomeSent || Busy || WalkingToWorldAetheryte())
        {
            return;
        }

        dropHomeSent = true;
        travel.Sent();
        Plugin.Log.Information($"{Tag} retainers: going home to {homeWorld}");
        if (!LifestreamTravel.ChangeWorldVia(homeWorld, LifestreamTravel.LimsaGateway))
        {
            Stop(AtBell($"your inventory is full, and Lifestream couldn't start the trip home to {homeWorld} for your retainers."));
        }
    }

    private static NpcSpot? FindBell()
    {
        if (Plugin.ObjectTable.LocalPlayer is not { } me)
        {
            return null;
        }

        NpcSpot? best = null;
        var bestDistance = float.MaxValue;
        foreach (var obj in Plugin.ObjectTable)
        {
            if (!obj.IsTargetable || obj.ObjectKind != ObjectKind.EventObj || !obj.Name.TextValue.Equals("Summoning Bell", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var distance = Vector3.Distance(me.Position, obj.Position);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = new NpcSpot(obj.Address, obj.Position);
            }
        }

        return best;
    }

    private void DropFindBell()
    {
        if (Refused(AutomatedAction.Retainers))
        {
            return;
        }

        if (Visible("RetainerList") != null)
        {
            StopWalking();
            DropTo(DropPhase.List, "Calling a retainer");
            return;
        }

        if (Plugin.ObjectTable.LocalPlayer is not { } me)
        {
            return;
        }

        if (Elapsed > 240_000)
        {
            Stop(AtBell("your inventory is full, and the summoning bell didn't open. Hand the purchases to a retainer yourself, then start the run again."));
            return;
        }

        var bell = FindBell();
        if (bell is null)
        {
            if (Busy || Environment.TickCount64 - settledFrom < 3_000)
            {
                return;
            }

            // The bell beside Limsa's market board is the one the run knows how to reach.
            if (TeleportToLimsa())
            {
                return;
            }

            if (Elapsed > 45_000 && Environment.TickCount64 - settledFrom > 8_000)
            {
                Stop(AtBell("your inventory is full, and there's no summoning bell near here. Hand the purchases to a retainer yourself, then start the run again."));
            }

            return;
        }

        var away = Vector3.Distance(me.Position, bell.Position);
        if (away <= InteractRange)
        {
            StopWalking();
            var now = Environment.TickCount64;
            if (now - dropActedAt > 4_000)
            {
                dropActedAt = now;
                dropTries++;
                var target = (GameObjectStruct*)bell.Address;
                TargetSystem.Instance()->Target = target;
                var result = TargetSystem.Instance()->InteractWithObject(target, dropTries % 2 == 1);
                Plugin.Log.Information($"{Tag} retainers: ring the summoning bell ({away:0.0} yalms, try {dropTries}, result {result})");
                if (dropTries == 6 && !dropAsked)
                {
                    dropAsked = true;
                    Plugin.ChatGui.Print("Ring the summoning bell and EstateKeeper hands over the purchases.", "EstateKeeper");
                }
            }

            return;
        }

        if (!CanWalk)
        {
            if (!dropAsked)
            {
                dropAsked = true;
                Plugin.ChatGui.Print("Walk to a summoning bell and ring it. EstateKeeper hands over the purchases from there.", "EstateKeeper");
            }

            return;
        }

        Status = "Walking to the summoning bell";
        WalkWithNavmesh(bell.Position, "the summoning bell");
    }

    private void DropPickRetainer()
    {
        if (Refused(AutomatedAction.Retainers))
        {
            return;
        }

        var list = Visible("RetainerList");
        if (list == null)
        {
            // A retainer has been picked: their greeting, then their menu.
            if (dropPicked && AdvanceTalk())
            {
                return;
            }

            if (dropPicked && Visible("SelectString") != null)
            {
                DropTo(DropPhase.Menu, "Opening the retainer's inventory");
                return;
            }

            if (Elapsed > 30_000)
            {
                Stop(AtBell("your inventory is full, and the retainer list closed. Hand the purchases to a retainer yourself, then start the run again."));
            }

            return;
        }

        if (collecting ? !CollectAnythingLeft() : !Remaining().Any())
        {
            DropTo(DropPhase.Close, "Closing the retainer list");
            return;
        }

        var manager = RetainerManager.Instance();
        if (!manager->IsReady)
        {
            return;
        }

        var now = Environment.TickCount64;
        if (now - dropActedAt < 5_000)
        {
            return;
        }

        var count = manager->GetRetainerCount();
        for (uint i = 0; i < count; i++)
        {
            var retainer = manager->GetRetainerBySortedIndex(i);
            if (retainer == null || (collecting ? !CollectWants(retainer) : !MayUse(manager, retainer) || retainersTried.Contains(retainer->RetainerId)))
            {
                continue;
            }

            retainersTried.Add(retainer->RetainerId);
            collectCalled.Add(retainer->RetainerId);
            collectRetainer = retainer->RetainerId;
            dropActedAt = now;
            dropPicked = true;
            Plugin.Log.Information($"{Tag} retainers: call retainer {i + 1} of {count} ({retainer->ItemCount} of {RetainerSlots} slots used)");
            var values = stackalloc AtkValue[4];
            values[0].Type = AtkValueType.Int;
            values[0].Int = 2;
            values[1].Type = AtkValueType.Int;
            values[1].Int = (int)i;
            values[2].Type = 0;
            values[2].Int = 0;
            values[3].Type = 0;
            values[3].Int = 0;
            list->FireCallback(4, values, true);
            stepStarted = now;
            return;
        }

        // Nobody left with room.
        Plugin.Log.Information($"{Tag} retainers: no retainer with room is left ({count} retainers)");
        DropTo(DropPhase.Close, "Closing the retainer list");
    }

    private void DropOpenInventory()
    {
        if (Refused(AutomatedAction.Retainers))
        {
            return;
        }

        if (RetainerInventory() != null)
        {
            dropPending = null;
            collectPending = null;
            DropTo(DropPhase.Move, collecting ? "Taking pieces from the retainer" : "Handing purchases to the retainer");
            return;
        }

        if (AdvanceTalk())
        {
            return;
        }

        if (Elapsed > 30_000)
        {
            Stop(AtBell("your inventory is full, and the retainer's inventory didn't open. Hand the purchases over yourself, then start the run again."));
            return;
        }

        var now = Environment.TickCount64;
        if (now - dropActedAt < 3_000)
        {
            return;
        }

        if (PickLine("Entrust or withdraw items", contains: true))
        {
            dropActedAt = now;
        }
    }

    private void DropMoveItems()
    {
        if (Refused(AutomatedAction.Retainers))
        {
            return;
        }

        var inventory = InventoryManager.Instance();
        if (RetainerInventory() == null)
        {
            if (Elapsed > 10_000)
            {
                Stop(AtBell("the retainer's inventory closed while handing over purchases. Check your bags and the retainer, then start the run again."));
            }

            return;
        }

        if (collecting)
        {
            CollectMoveItems();
            return;
        }

        var now = Environment.TickCount64;

        // One move at a time: wait until the slot we moved is empty before the next.
        if (dropPending is { } pending)
        {
            var slot = inventory->GetInventorySlot(pending.Bag, pending.Slot);
            if (slot != null && slot->ItemId == pending.Item && slot->Quantity > 0)
            {
                if (now - dropActedAt > 5_000)
                {
                    Plugin.Log.Information($"{Tag} retainers: a move didn't go through (item {pending.Item}); leaving this retainer");
                    dropPending = null;
                    DropTo(DropPhase.Close, "Closing the retainer");
                }

                return;
            }

            dropPending = null;
            dropMoved += pending.Quantity;
            HandedToRetainers += pending.Quantity;
            runBought[pending.Item] = Math.Max(0, runBought.GetValueOrDefault(pending.Item) - pending.Quantity);
            stepStarted = now;
        }

        if (now - dropActedAt < 350)
        {
            return;
        }

        var from = NextToHandOver(inventory);
        var to = from is null ? null : EmptyRetainerSlot(inventory);
        if (from is null || to is null)
        {
            Plugin.Log.Information($"{Tag} retainers: {(from is null ? "nothing more to hand over" : "this retainer is full")}, {dropMoved} pieces handed over so far");
            DropTo(DropPhase.Close, "Closing the retainer");
            return;
        }

        var (bag, index, item, quantity) = from.Value;
        dropActedAt = now;
        dropPending = from;
        Status = $"Handing {ItemSources.Name(item)} to a retainer";
        var result = inventory->MoveItemSlot(bag, (ushort)index, to.Value.Page, (ushort)to.Value.Slot, true);
        Plugin.Log.Information($"{Tag} retainers: move {quantity}x item {item} from {bag} slot {index} to {to.Value.Page} slot {to.Value.Slot} (result {result})");
    }

    private void DropClose()
    {
        var now = Environment.TickCount64;
        if (now - dropActedAt < 1_200)
        {
            return;
        }

        if (Elapsed > 40_000)
        {
            Stop(AtBell("couldn't close the retainer window. Close it, then start the run again."));
            return;
        }

        var open = RetainerInventory();
        if (open != null)
        {
            dropActedAt = now;
            open->Close(true);
            return;
        }

        if (AdvanceTalk())
        {
            dropActedAt = now;
            return;
        }

        if (Visible("SelectString") != null)
        {
            dropActedAt = now;
            PickLine("Quit", contains: false);
            return;
        }

        var list = Visible("RetainerList");
        if (list != null)
        {
            // Another retainer, when there's more to hand over and someone has room.
            if (collecting ? CollectAnythingLeft() && CollectRetainerLeft() : Remaining().Any() && AnyRetainerLeft())
            {
                dropPicked = false;
                DropTo(DropPhase.List, "Calling the next retainer");
                return;
            }

            dropActedAt = now;
            list->Close(true);
            return;
        }

        if (Plugin.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.OccupiedSummoningBell])
        {
            return;
        }

        DropResume();
    }

    private void DropResume()
    {
        if (collecting)
        {
            CollectDone();
            return;
        }

        var free = InventoryManager.Instance()->GetEmptySlotsInBag();
        Plugin.Log.Information($"{Tag} retainers: handed over {dropMoved} pieces, {free} bag slots free");
        if (dropMoved == 0 || free == 0)
        {
            dropGaveUp = true;
            Stop(dropMoved == 0
                ? "your inventory is full and your retainers have no room for this run's purchases."
                : "your inventory is still full after handing purchases to your retainers.");
            return;
        }

        Plugin.ChatGui.Print($"Handed {dropMoved} piece{(dropMoved == 1 ? string.Empty : "s")} to your retainers. Carrying on with the shopping run.", "EstateKeeper");
        if (dropFromMerchant && route is not null)
        {
            var stop = route.Stops[stopIndex];
            travelStarted = false;
            walkStarted = false;
            menuTried = false;
            housingShardSent = false;
            loggedAetheryte = false;
            Go(Step.Travel, $"Going back to {stop.Vendor.Vendor.Label}");
            return;
        }

        if (marketIndex >= market.Count)
        {
            BeginWorld();
            return;
        }

        worldStarted = false;
        walkStarted = false;
        boardSpot = null;
        boardSide = 0;
        boardTries = 0;
        boardSideSince = 0;
        boardAsked = false;
        limsaSentAt = 0;
        Go(Step.World, $"Going back to {market[marketIndex].World} for the market board");
    }

    /// <summary>
    /// Before leaving the home world for a market board elsewhere: hand over now when the bags can't hold what's
    /// left to buy, instead of coming all the way back later. Returns true when a drop-off started.
    /// </summary>
    private bool DropOffBeforeLeaving()
    {
        if (!plugin.Configuration.ShoppingUseRetainers || dropGaveUp || marketIndex >= market.Count || homeWorld.Length == 0)
        {
            return false;
        }

        var here = CurrentWorld();
        if (!here.Equals(homeWorld, StringComparison.OrdinalIgnoreCase) || market[marketIndex].World.Equals(homeWorld, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var left = market.Skip(marketIndex).Sum(m => m.Items.Sum(i => i.Quantity));
        var free = (int)InventoryManager.Instance()->GetEmptySlotsInBag();
        if (free >= left || !Remaining().Any())
        {
            return false;
        }

        retainersTried.Clear();
        if (RetainerManager.Instance()->IsReady && !AnyRetainerLeft())
        {
            return false;
        }

        Plugin.Log.Information($"{Tag} retainers: {left} pieces still to buy and {free} bag slots free, handing over before leaving {homeWorld}");
        return TryDropOff(false);
    }

    private IEnumerable<uint> Remaining() => runBought.Where(p => p.Value > 0).Select(p => p.Key);

    private bool AnyRetainerLeft()
    {
        var manager = RetainerManager.Instance();
        var count = manager->GetRetainerCount();
        for (uint i = 0; i < count; i++)
        {
            var retainer = manager->GetRetainerBySortedIndex(i);
            if (retainer != null && MayUse(manager, retainer) && !retainersTried.Contains(retainer->RetainerId))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a retainer has room and is one the player picked in Settings › Decorate. When none of this character's
    /// retainers are picked (nothing chosen, or the choice belongs to another character), any retainer will do.
    /// </summary>
    private bool MayUse(RetainerManager* manager, RetainerManager.Retainer* retainer)
    {
        if (retainer->RetainerId == 0 || !retainer->Available || retainer->ItemCount >= RetainerSlots)
        {
            return false;
        }

        var chosen = plugin.Configuration.ShoppingRetainers;
        if (chosen.Count == 0 || chosen.Contains(retainer->RetainerId))
        {
            return true;
        }

        var count = manager->GetRetainerCount();
        for (uint i = 0; i < count; i++)
        {
            var other = manager->GetRetainerBySortedIndex(i);
            if (other != null && chosen.Contains(other->RetainerId))
            {
                return false;
            }
        }

        return true;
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

    /// <summary>A bag slot holding something this run bought, never more of it than the run bought.</summary>
    private (InventoryType Bag, int Slot, uint Item, int Quantity)? NextToHandOver(InventoryManager* inventory)
    {
        foreach (var bag in Bags)
        {
            var container = inventory->GetInventoryContainer(bag);
            if (container == null || !container->IsLoaded)
            {
                continue;
            }

            for (var i = 0; i < container->Size; i++)
            {
                var slot = inventory->GetInventorySlot(bag, i);
                if (slot == null || slot->ItemId == 0 || slot->Quantity <= 0)
                {
                    continue;
                }

                var left = runBought.GetValueOrDefault(slot->ItemId);
                if (left > 0 && slot->Quantity <= left)
                {
                    return (bag, i, slot->ItemId, slot->Quantity);
                }
            }
        }

        return null;
    }

    private static (InventoryType Page, int Slot)? EmptyRetainerSlot(InventoryManager* inventory)
    {
        foreach (var page in RetainerPages)
        {
            var container = inventory->GetInventoryContainer(page);
            if (container == null || !container->IsLoaded)
            {
                continue;
            }

            for (var i = 0; i < container->Size; i++)
            {
                var slot = inventory->GetInventorySlot(page, i);
                if (slot != null && slot->ItemId == 0)
                {
                    return (page, i);
                }
            }
        }

        return null;
    }

    private static AtkUnitBase* RetainerInventory()
    {
        var large = Visible("InventoryRetainerLarge");
        return large != null ? large : Visible("InventoryRetainer");
    }

    /// <summary>Clicks through a line of NPC talk. Returns true while a talk window is up.</summary>
    private static bool AdvanceTalk()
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

    /// <summary>Picks a line of an open SelectString menu by its text. Returns true when one was picked.</summary>
    private bool PickLine(string text, bool contains)
    {
        if (Refused(AutomatedAction.Retainers))
        {
            return false;
        }

        var unit = Visible("SelectString");
        if (unit == null)
        {
            return false;
        }

        var menu = (PopupMenu*)&((AddonSelectString*)unit)->PopupMenu;
        var entries = new List<string>();
        for (var i = 0; i < menu->EntryCount; i++)
        {
            entries.Add(Clean(Dalamud.Memory.MemoryHelper.ReadSeStringNullTerminated((nint)(byte*)menu->EntryNames[i]).TextValue));
        }

        var index = entries.FindIndex(e => contains ? e.Contains(text, StringComparison.OrdinalIgnoreCase) : e.StartsWith(text, StringComparison.OrdinalIgnoreCase));
        Plugin.Log.Information($"{Tag} retainers: menu has {entries.Count} lines, \"{text}\" is line {index}");
        if (index < 0)
        {
            return false;
        }

        unit->FireCallbackInt(index);
        return true;
    }
}
