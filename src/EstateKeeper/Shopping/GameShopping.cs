using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using System.Runtime.CompilerServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Info;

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

    private static InfoProxyItemSearch* SearchProxy() =>
        (InfoProxyItemSearch*)InfoModule.Instance()->GetInfoProxyById(InfoProxyId.ItemSearch);

    private static BagSlot? Read(InventoryItem* slot) =>
        slot == null ? null : new BagSlot(slot->ItemId, slot->GetBaseItemId(), slot->Quantity, (int)slot->GetQuantity(), slot->IsHighQuality());

    /// <inheritdoc/>
    public void Dispose() => Plugin.ChatGui.ChatMessage -= OnChatMessage;

    private void OnChatMessage(Dalamud.Game.Chat.IHandleableChatMessage message) => ChatLine?.Invoke(message.Message.TextValue);
}
