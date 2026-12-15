using EstateKeeper.Core.Decorating;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace EstateKeeper;

/// <summary>
/// Collecting pieces a list needs from the player's retainers (plan Phase 7; Renomaly chose "Retrieve from
/// retainers", approved estatekeeper/retainer-collect-concept.png and asked that it also work without a shopping run,
/// 2026-12-15). It uses the drop-off's trip home, bell and retainer steps, moving the other way: only the planned
/// items, from the retainers that were seen holding them, into the bags. Logs never name a retainer.
/// </summary>
internal sealed unsafe partial class ShoppingRun
{
    /// <summary>One line of what a run collected.</summary>
    /// <param name="ItemId">The item.</param>
    /// <param name="Name">Its name.</param>
    /// <param name="Wanted">The pieces planned.</param>
    /// <param name="Got">The pieces taken.</param>
    /// <param name="Retainer">The retainer's name, for the player's own screens.</param>
    /// <param name="Problem">Why not all were taken; null when they were.</param>
    internal sealed record CollectResult(uint ItemId, string Name, int Wanted, int Got, string Retainer, string? Problem);

    private readonly List<CollectNeed> collectPlan = [];
    private readonly Dictionary<(ulong Retainer, uint Item), int> collectLeft = [];
    private readonly HashSet<ulong> collectCalled = [];
    private readonly HashSet<(ulong Retainer, uint Item)> collectStuck = [];
    private bool collecting;
    private bool collectFull;
    private ulong collectRetainer;
    private (InventoryType Page, int Slot, uint Item, int Quantity)? collectPending;

    /// <summary>Gets a value indicating whether the run is at the retainers to collect, not to hand over.</summary>
    public bool Collecting => collecting && step == Step.Deposit;

    /// <summary>Gets what the run collected from retainers, once that part is over.</summary>
    public IReadOnlyList<CollectResult> Collected { get; private set; } = [];

    /// <summary>Gets how many pieces the run set out to collect.</summary>
    public int CollectWanted => collectPlan.Sum(c => c.Quantity);

    /// <summary>Starts the trip to the retainers for the planned pieces. Returns false when there's nothing to do.</summary>
    private bool BeginCollect(IReadOnlyList<CollectNeed>? needs)
    {
        collectPlan.Clear();
        collectLeft.Clear();
        collectCalled.Clear();
        collectStuck.Clear();
        collecting = false;
        collectFull = false;
        collectPending = null;
        Collected = [];
        if (needs is not { Count: > 0 } || homeWorld.Length == 0)
        {
            return false;
        }

        if (!CurrentWorld().Equals(homeWorld, StringComparison.OrdinalIgnoreCase) && !CanChangeWorld)
        {
            Note("Skipped collecting from your retainers: Lifestream is needed to get to your home world.");
            return false;
        }

        collectPlan.AddRange(needs);
        foreach (var need in needs)
        {
            collectLeft[(need.RetainerId, need.ItemId)] = collectLeft.GetValueOrDefault((need.RetainerId, need.ItemId)) + need.Quantity;
        }

        // Renomaly, 2026-12-15: warn when the bags are full, and say why a piece wasn't collected.
        var free = (int)InventoryManager.Instance()->GetEmptySlotsInBag();
        if (free == 0)
        {
            collectFull = true;
            CloseCollect(null);
            Plugin.Log.Information($"{Tag} collect: the bags are full, nothing collected");
            Plugin.ChatGui.PrintError("Your inventory is full, so nothing was collected from your retainers. Free some slots, then collect again.", "EstateKeeper");
            Note("Your inventory is full, so nothing was collected from your retainers.");
            return false;
        }

        if (free < collectLeft.Count)
        {
            Plugin.ChatGui.PrintError($"Your inventory has {free} free slot{(free == 1 ? string.Empty : "s")}, which may not hold everything from your retainers. Whatever doesn't fit stays with them.", "EstateKeeper");
        }

        collecting = true;
        dropFromMerchant = false;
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
        Plugin.Log.Information($"{Tag} collect: {CollectWanted} pieces of {needs.Select(n => n.ItemId).Distinct().Count()} items from {needs.Select(n => n.RetainerId).Distinct().Count()} retainers");
        Go(Step.Deposit, "Collecting pieces from your retainers");
        return true;
    }

    /// <summary>The wording for a problem at the bell: the drop-off's, or its collecting counterpart.</summary>
    private string AtBell(string whenFull) => !collecting
        ? whenFull
        : "couldn't collect from your retainers: " + whenFull
            .Replace("your inventory is full, and ", string.Empty, StringComparison.Ordinal)
            .Replace("Hand the purchases to a retainer yourself, then start the run again.", "Collect the pieces yourself, or switch collecting off, then start again.", StringComparison.Ordinal)
            .Replace("Hand the purchases over yourself, then start the run again.", "Collect the pieces yourself, or switch collecting off, then start again.", StringComparison.Ordinal);

    private bool CollectAnythingLeft() => !collectFull && collectLeft.Any(p => p.Value > 0 && !collectCalled.Contains(p.Key.Retainer));

    private bool CollectWants(RetainerManager.Retainer* retainer) =>
        retainer->RetainerId != 0 && retainer->Available && !collectCalled.Contains(retainer->RetainerId)
        && collectLeft.Any(p => p.Key.Retainer == retainer->RetainerId && p.Value > 0);

    private bool CollectRetainerLeft()
    {
        var manager = RetainerManager.Instance();
        var count = manager->GetRetainerCount();
        for (uint i = 0; i < count; i++)
        {
            var retainer = manager->GetRetainerBySortedIndex(i);
            if (retainer != null && CollectWants(retainer))
            {
                return true;
            }
        }

        return false;
    }

    private void CollectMoveItems()
    {
        if (Refused(AutomatedAction.Retainers))
        {
            return;
        }

        var inventory = InventoryManager.Instance();
        var now = Environment.TickCount64;

        // One move at a time: wait until the retainer's slot is empty before the next.
        if (collectPending is { } pending)
        {
            var slot = inventory->GetInventorySlot(pending.Page, pending.Slot);
            if (slot != null && slot->ItemId == pending.Item && slot->Quantity > 0)
            {
                if (now - dropActedAt > 5_000)
                {
                    Plugin.Log.Information($"{Tag} collect: a move didn't go through (item {pending.Item}); leaving this retainer");
                    collectStuck.Add((collectRetainer, pending.Item));
                    collectPending = null;
                    DropTo(DropPhase.Close, "Closing the retainer");
                }

                return;
            }

            collectPending = null;
            var key = (collectRetainer, pending.Item);
            var counted = Math.Min(pending.Quantity, collectLeft.GetValueOrDefault(key));
            collectLeft[key] = collectLeft.GetValueOrDefault(key) - counted;
            dropMoved += counted;
            stepStarted = now;
        }

        if (now - dropActedAt < 350)
        {
            return;
        }

        var from = NextToCollect(inventory);
        var to = from is null ? null : EmptyBagSlot(inventory);
        if (from is null || to is null)
        {
            if (from is not null)
            {
                collectFull = true;
            }

            Plugin.Log.Information($"{Tag} collect: {(from is null ? "nothing more to take here" : "the bags are full")}, {dropMoved} pieces collected so far");
            DropTo(DropPhase.Close, "Closing the retainer");
            return;
        }

        var (page, index, item, quantity) = from.Value;
        dropActedAt = now;
        collectPending = from;
        Status = $"Taking {ItemSources.Name(item)} from a retainer";
        var result = inventory->MoveItemSlot(page, (ushort)index, to.Value.Bag, (ushort)to.Value.Slot, true);
        Plugin.Log.Information($"{Tag} collect: move {quantity}x item {item} from {page} slot {index} to {to.Value.Bag} slot {to.Value.Slot} (result {result})");
    }

    /// <summary>A slot of the open retainer holding something still wanted from them.</summary>
    private (InventoryType Page, int Slot, uint Item, int Quantity)? NextToCollect(InventoryManager* inventory)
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
                if (slot == null || slot->ItemId == 0 || slot->Quantity <= 0)
                {
                    continue;
                }

                if (collectLeft.GetValueOrDefault((collectRetainer, slot->ItemId)) > 0)
                {
                    return (page, i, slot->ItemId, slot->Quantity);
                }
            }
        }

        return null;
    }

    private static (InventoryType Bag, int Slot)? EmptyBagSlot(InventoryManager* inventory)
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
                if (slot != null && slot->ItemId == 0)
                {
                    return (bag, i);
                }
            }
        }

        return null;
    }

    /// <summary>Writes down what was collected, whichever way that part ended.</summary>
    private void CloseCollect(string? unfinished)
    {
        if (collectPlan.Count == 0)
        {
            return;
        }

        Collected =
        [
            .. collectPlan.Select(need =>
            {
                var left = Math.Clamp(collectLeft.GetValueOrDefault((need.RetainerId, need.ItemId)), 0, need.Quantity);

                // Two lines for one retainer and item share what's left; the later line carries the shortfall.
                collectLeft[(need.RetainerId, need.ItemId)] = collectLeft.GetValueOrDefault((need.RetainerId, need.ItemId)) - left;
                var why = left == 0 ? null
                    : unfinished ?? (collectStuck.Contains((need.RetainerId, need.ItemId)) ? $"the game didn't move it out of {need.Retainer}'s inventory"
                        : collectFull ? "your inventory was full"
                        : !collectCalled.Contains(need.RetainerId) ? $"{need.Retainer} couldn't be called"
                        : left < need.Quantity ? $"{need.Retainer} had only {need.Quantity - left}"
                        : $"{need.Retainer} no longer had it");
                return new CollectResult(need.ItemId, need.Name, need.Quantity, need.Quantity - left, need.Retainer, why);
            }),
        ];
        collectPlan.Clear();
        collectLeft.Clear();
        collecting = false;
    }

    /// <summary>Tells the player in chat which pieces stayed behind and why (Renomaly, 2026-12-15).</summary>
    private void PrintNotCollected()
    {
        var behind = Collected.Where(c => c.Got < c.Wanted).ToList();
        foreach (var piece in behind.Take(5))
        {
            Plugin.ChatGui.Print($"Not collected: {piece.Name} ({piece.Got} of {piece.Wanted}), {piece.Problem ?? "no reason known"}.", "EstateKeeper");
        }

        if (behind.Count > 5)
        {
            Plugin.ChatGui.Print($"And {behind.Count - 5} more: the report in the shopping run window lists them all.", "EstateKeeper");
        }
    }

    /// <summary>After the retainers: on with the shopping, or the end when there was nothing to buy.</summary>
    private void CollectDone()
    {
        var wanted = CollectWanted;
        CloseCollect(null);
        var got = Collected.Sum(c => c.Got);
        var full = collectFull;
        Plugin.Log.Information($"{Tag} collect: {got} of {wanted} pieces collected{(full ? ", bags full" : string.Empty)}{(collectStuck.Count > 0 ? $", {collectStuck.Count} moves stuck" : string.Empty)}");
        Plugin.ChatGui.Print($"Collected {got} of {wanted} piece{(wanted == 1 ? string.Empty : "s")} from your retainers.", "EstateKeeper");
        PrintNotCollected();
        if (full)
        {
            Plugin.ChatGui.PrintError("Your inventory is full. Free some slots, then collect the rest.", "EstateKeeper");
            Note("Your inventory is full: some pieces stayed with your retainers.");
        }

        BeginStops();
    }

    /// <summary>Starts the buying part of a run: merchants first, then the market boards (which also ends a run with neither).</summary>
    private void BeginStops()
    {
        if (route is { Stops.Count: > 0 })
        {
            BeginStop();
        }
        else
        {
            BeginWorld();
        }
    }
}
