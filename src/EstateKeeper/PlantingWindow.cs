// The QA build only ever gardens in pretend gardens (Qa/).
#if !QA_BUILD
using EstateKeeper.Core.Gardening;
using EstateKeeper.Shopping;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace EstateKeeper;

/// <summary>
/// The game's planting window, and the bags it has the player choose a fertilizer from. What's clicked there, and when, is
/// decided in <see cref="PlantingHands"/>.
/// </summary>
/// <param name="game">What the game shows, and clicks on it.</param>
internal sealed unsafe class PlantingWindow(GameShopping game) : IPlantingGame
{
    // "Fertilize", in the menu of an item.
    private const uint FertilizeLabel = 6417;

    private const string Name = "HousingGardening";
    private const string Question = "SelectYesno";
    private const string ItemMenu = "ContextMenu";

    private static readonly InventoryType[] Bags = [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4];

    // The bags look like one of these, by the player's settings.
    private static readonly string[] BagWindows = ["Inventory", "InventoryLarge", "InventoryExpansion"];

    /// <inheritdoc/>
    public uint? ChoosesFor => AgentHousingPlant.Instance() is var agent && agent == null ? null : (uint)agent->PlotType;

    /// <inheritdoc/>
    public bool WindowOpen => AgentHousingPlant.Instance() is var agent && agent != null && agent->IsAgentActive();

    /// <inheritdoc/>
    public bool BagsOpen => BagWindows.Any(game.IsOpen);

    /// <inheritdoc/>
    public bool Asks => AgentHousingPlant.Instance() is var agent && agent != null && agent->ConfirmationAddonId != 0 && game.IdOf(Question) == agent->ConfirmationAddonId;

    /// <inheritdoc/>
    public bool ItemMenuOpen => game.IsOpen(ItemMenu);

    /// <inheritdoc/>
    public int? FertilizeLine
    {
        get
        {
            var menu = AgentInventoryContext.Instance();
            for (var i = 0; menu != null && i < menu->ContextItemCount; i++)
            {
                if (GameReads.Text(menu->EventParams[menu->ContexItemStartIndex + i])?.Trim() == GameShopping.AddonText(FertilizeLabel) && !menu->IsContextItemDisabled(i))
                {
                    return i;
                }
            }

            return null;
        }
    }

    /// <inheritdoc/>
    public bool HandOver(uint soil, uint seed)
    {
        var agent = AgentHousingPlant.Instance();
        if (agent == null || Find(soil) is not { } first || Find(seed) is not { } second)
        {
            return false;
        }

        agent->SelectedItems[0] = new() { InventoryType = first.Bag, InventorySlot = first.Slot, ItemId = soil };
        agent->SelectedItems[1] = new() { InventoryType = second.Bag, InventorySlot = second.Slot, ItemId = seed };
        agent->ConfirmSeedAndSoilSelection();
        return true;
    }

    /// <inheritdoc/>
    public bool Holds(uint soil, uint seed) =>
        AgentHousingPlant.Instance() is var agent && agent != null && Holds(agent->SelectedItems[0], soil) && Holds(agent->SelectedItems[1], seed);

    /// <inheritdoc/>
    public void Answer(bool yes) => game.FireCallbackInt(Question, yes ? 0 : 1);

    /// <inheritdoc/>
    public bool OpenItemMenu(uint item)
    {
        var menu = AgentInventoryContext.Instance();
        var bags = AgentModule.Instance()->GetAgentByInternalId(AgentId.Inventory);
        if (menu == null || bags == null || Find(item) is not { } at)
        {
            return false;
        }

        menu->OpenForItemSlot(at.Bag, at.Slot, 0, bags->GetAddonId());
        return true;
    }

    /// <inheritdoc/>
    public void ChooseLine(int line) => game.ChooseFromItemMenu(line);

    /// <inheritdoc/>
    public void CloseItemMenu() => game.Close(ItemMenu);

    /// <inheritdoc/>
    public void CloseWindow()
    {
        if (game.IsOpen(Name))
        {
            game.Close(Name);
        }
        else if (AgentHousingPlant.Instance() is var agent && agent != null)
        {
            agent->Hide();
        }
    }

    /// <inheritdoc/>
    public void CloseBags()
    {
        foreach (var window in BagWindows)
        {
            game.Close(window);
        }
    }

    private static bool Holds(AgentHousingPlant.SelectedItem pick, uint item)
    {
        var slot = InventoryManager.Instance()->GetInventorySlot(pick.InventoryType, pick.InventorySlot);
        return pick.ItemId == item && slot != null && slot->ItemId == item && slot->Quantity > 0;
    }

    private static (InventoryType Bag, ushort Slot)? Find(uint item)
    {
        var inventory = InventoryManager.Instance();
        foreach (var type in Bags)
        {
            var bag = inventory->GetInventoryContainer(type);
            for (var i = 0; bag != null && i < bag->Size; i++)
            {
                var slot = bag->GetInventorySlot(i);
                if (slot != null && slot->ItemId == item && slot->Quantity > 0)
                {
                    return (type, (ushort)i);
                }
            }
        }

        return null;
    }
}
#endif
