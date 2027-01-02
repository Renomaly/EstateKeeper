using EstateKeeper.Core.Decorating;

namespace EstateKeeper.Windows;

/// <summary>What the shopping run's window reads from the game: gil, currencies and room in the bags.</summary>
internal sealed partial class ShoppingWindow
{
    /// <summary>Gets how many bag slots are free, or null when that can't be read.</summary>
    private static unsafe int? FreeSlots()
    {
#if QA_BUILD
        // While a scenario is loaded the run shops with the simulated bags, so show those (DalamudQA finding F8).
        if (Qa.ShoppingSimulation.Active)
        {
            return (int)Qa.ShoppingSimulation.Game.FreeBagSlots;
        }

#endif
        if (!Plugin.ClientState.IsLoggedIn || Plugin.ObjectTable.LocalPlayer is null)
        {
            return null;
        }

        try
        {
            return (int)FFXIVClientStructs.FFXIV.Client.Game.InventoryManager.Instance()->GetEmptySlotsInBag();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string? InventoryCapacityText(int needed, int free) => InventoryCapacity.Shortfall(needed, free);

    /// <summary>Gets the bag slots the run's purchases need and how many are free, or no free count when it can't be read.</summary>
    internal static unsafe (int Needed, int? Free) InventorySpace(ShoppingRun.RunPlan plan)
    {
        var sheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Item>();
        var bought = plan.Merchants.Stops.Concat(plan.Exchanges.Stops).SelectMany(st => st.Items).Select(i => (i.ItemId, i.Quantity))
            .Concat(plan.Market.SelectMany(m => m.Items).Select(i => (i.ItemId, i.Quantity)))
            .GroupBy(i => i.ItemId)
            .Select(g => (g.Sum(i => i.Quantity), sheet.GetRowOrDefault(g.Key) is { } row ? Math.Max(1, (int)row.StackSize) : 1, 0));
        var needed = InventoryCapacity.SlotsNeeded(bought);
        return (needed, FreeSlots());
    }

    /// <summary>
    /// Gets how much of a currency (Poetics, scrips) the character holds, or null when not logged in. In the QA build
    /// with a scenario loaded, the simulated balance.
    /// </summary>
    internal static unsafe long? CurrencyHeld(uint currencyItemId)
    {
#if QA_BUILD
        if (Qa.ShoppingSimulation.Active)
        {
            return Qa.ShoppingSimulation.Game.CurrencyCount(currencyItemId);
        }

#endif
        if (!Plugin.ClientState.IsLoggedIn || Plugin.ObjectTable.LocalPlayer is null)
        {
            return null;
        }

        try
        {
            return Shopping.GameReads.CurrencyCount(currencyItemId);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static unsafe long? InventoryGil()
    {
#if QA_BUILD
        // While a scenario is loaded the run spends the simulated purse, so show that (DalamudQA finding F8).
        if (Qa.ShoppingSimulation.Active)
        {
            return Qa.ShoppingSimulation.Game.Gil;
        }

#endif
        // On the login screen and between characters the game reports 0 gil: that is "not known", not "none"
        // (Renomaly's report, 2026-12-15).
        if (!Plugin.ClientState.IsLoggedIn || Plugin.ObjectTable.LocalPlayer is null)
        {
            return null;
        }

        try
        {
            return FFXIVClientStructs.FFXIV.Client.Game.InventoryManager.Instance()->GetGil();
        }
        catch (Exception)
        {
            return null;
        }
    }
}
