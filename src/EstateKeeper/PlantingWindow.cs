// The QA build only ever gardens in pretend gardens (Qa/).
#if !QA_BUILD
using EstateKeeper.Core.Gardening;
using EstateKeeper.Shopping;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace EstateKeeper;

/// <summary>
/// Hands a bed what it gets, after "Plant Seeds" or "Fertilize Crop" was chosen from its menu. The planting window keeps the soil and
/// the seed that were picked, and asks before it uses them (recorded in the game by DalamudQA, 2026-12-27). Fertilizer is chosen in
/// the player's bags.
/// </summary>
/// <param name="game">What the game shows, and clicks on it.</param>
internal sealed unsafe class PlantingWindow(GameShopping game)
{
    // What the game has the window open for: planting a bed, and planting a flowerpot. For fertilizer a bed has 15, and a
    // flowerpot's number hasn't been seen.
    private const uint PlantsBed = 14, PlantsPot = 27;

    // "Fertilize", in the menu of an item.
    private const uint FertilizeLabel = 6417;

    private const string Name = "HousingGardening";
    private const string Question = "SelectYesno";
    private const string ItemMenu = "ContextMenu";

    private const long BeatMs = 300;
    private const long AnswerMs = 4_000;

    private static readonly InventoryType[] Bags = [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4];

    private long? handedAt;
    private bool started;
    private bool agreed;
    private long next;

    /// <summary>Goes on handing it over. Called every frame until the game says what came of it.</summary>
    /// <param name="step">What's to be done, and with what.</param>
    /// <returns>Whether that may still work.</returns>
    public bool Give(TendStep step)
    {
        var agent = AgentHousingPlant.Instance();
        var now = Environment.TickCount64;
        started = true;
        if (agent == null || now - handedAt > AnswerMs)
        {
            return false;
        }

        // It takes a moment to open, and is closed once it's done.
        if (now < next || !agent->IsAgentActive())
        {
            return true;
        }

        next = now + BeatMs;
        return (step.Job == TendJob.Fertilize) != (agent->PlotType is PlantsBed or PlantsPot) && (step.Job == TendJob.Fertilize ? Fertilize(now) : Plant(agent, step, now));
    }

    /// <summary>Takes back what wasn't used, and closes the window.</summary>
    public void TakeBack()
    {
        var agent = AgentHousingPlant.Instance();
        if (started && agent != null && agent->IsAgentActive())
        {
            if (Asks(agent))
            {
                game.FireCallbackInt(Question, 1);
            }

            game.Close(ItemMenu);
            if (game.IsOpen(Name))
            {
                game.Close(Name);
            }
            else
            {
                agent->Hide();
            }
        }

        (handedAt, started, agreed, next) = (null, false, false, 0);
    }

    private bool Plant(AgentHousingPlant* agent, TendStep step, long now)
    {
        if (handedAt is null)
        {
            if (Find(step.Soil) is not { } soil || Find(step.Crop!.Seed) is not { } seed)
            {
                return false;
            }

            handedAt = now;
            agent->SelectedItems[0] = new() { InventoryType = soil.Bag, InventorySlot = soil.Slot, ItemId = step.Soil };
            agent->SelectedItems[1] = new() { InventoryType = seed.Bag, InventorySlot = seed.Slot, ItemId = step.Crop.Seed };
            agent->ConfirmSeedAndSoilSelection();
            return true;
        }

        if (agreed || !Asks(agent))
        {
            return true;
        }

        // Only what was handed over is used up, and only as long as it's still where it was.
        agreed = Holds(agent->SelectedItems[0], step.Soil) && Holds(agent->SelectedItems[1], step.Crop!.Seed);
        if (agreed)
        {
            handedAt = now;
            game.FireCallbackInt(Question, 0);
        }

        return agreed;
    }

    private bool Fertilize(long now)
    {
        var menu = AgentInventoryContext.Instance();
        if (menu == null)
        {
            return false;
        }

        if (handedAt is null)
        {
            var bags = AgentModule.Instance()->GetAgentByInternalId(AgentId.Inventory);
            if (bags == null || Find(TendPlan.Fertilizer) is not { } meal)
            {
                return false;
            }

            handedAt = now;
            menu->OpenForItemSlot(meal.Bag, meal.Slot, 0, bags->GetAddonId());
            return true;
        }

        if (agreed || !game.IsOpen(ItemMenu))
        {
            return true;
        }

        for (var i = 0; i < menu->ContextItemCount; i++)
        {
            if (GameReads.Text(menu->EventParams[menu->ContexItemStartIndex + i])?.Trim() == GameShopping.AddonText(FertilizeLabel) && !menu->IsContextItemDisabled(i))
            {
                (agreed, handedAt) = (true, now);
                game.ChooseFromItemMenu(i);
                return true;
            }
        }

        return false;
    }

    // Whether the question on the screen is the planting window's own.
    private bool Asks(AgentHousingPlant* agent) => agent->ConfirmationAddonId != 0 && game.IdOf(Question) == agent->ConfirmationAddonId;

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
