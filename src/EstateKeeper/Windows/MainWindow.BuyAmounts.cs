using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Windows;

/// <summary>
/// The amounts in the To buy list, which a click opens for a new one (Renomaly, 2026-12-24: "The amount should be easily
/// editable by clicking on it"). On the player's own list that's how many to buy. A project goes on needing what it needs:
/// fewer is only for this trip, more is more for the project.
/// </summary>
internal sealed partial class MainWindow
{
    // The room the longest amount shown needs, so the fields stand under each other in one width.
    private float buyAmountWide;

    // Rows keep their order once an amount was typed, until the list is sorted again.
    private bool buyOrderKept;

    // " of 4", when the trip buys fewer than the project needs.
    private static string RestOf(BuyRow row) => row.Needs is { } all ? $" of {Figure(all)}" : string.Empty;

    /// <summary>Draws a row's amount, and returns where it starts and ends.</summary>
    private (float Start, float End) DrawBuyAmount(BuyRow row, Lettering pen, IFontHandle font, in Widgets.AmountLook look)
    {
        var shown = $"{look.Sign}{Figure(row.Amount)}";
        if (!row.Buyable)
        {
            // Nothing a trip buys: only the number.
            var x = look.FromRight ? look.X - 9 - pen.Width(font, shown) : look.X;
            return (x, pen.Write(font, x, look.Middle - (look.Tall / 2), look.Tall, Theme.Muted, shown));
        }

        var typed = row.Amount;
        var changed = Widgets.AmountBox(pen, $"buy-amount-{row.Lines[0].Item.Id}", ref typed, MostOf(row), font, look with { Ink = row.Needs is null ? look.Ink : Theme.Accent, After = RestOf(row) }, out var start, out var end);
#if TEST_COMMANDS
        var before = typed;
        Qa.TestHook.Number($"buy.amount.{row.Name}", ref typed);
        changed |= typed != before;
#endif
        if (ImGui.IsItemActive())
        {
            buyOrderKept = true;
        }
        else if (OnRow(pen.At(start, look.Middle - (look.Tall / 2)), pen.At(end, look.Middle + (look.Tall / 2))))
        {
            Widgets.Tooltip(row.Needs is { } all ? $"This trip buys {Figure(row.Amount)}. {row.Lines[0].Source.Name} still needs {Figure(all)}."
                : row.Lines[0].Source.Source.FromDecorate ? "Click to change how many this trip buys."
                : "Click to change how many to buy.");
        }

        if (changed)
        {
            SetAmount(row, typed);
        }

        return (start, end);
    }

    private int MostOf(BuyRow row) => plugin.Market.Find(row.ItemId)?.Unique == true ? 1 : ShoppingLists.MaxQuantity;

    private void SetAmount(BuyRow row, int amount)
    {
        var (source, item) = row.Lines[0];
        if (amount == 0)
        {
            LeaveOut(LinesOf(row), true);
            return;
        }

        if (row.LeftOut)
        {
            LeaveOut(LinesOf(row), false);
        }

        var project = source.Source.FromDecorate;
        var all = row.Needs ?? row.Amount;
        if (project)
        {
            SetRun(source.Project, (overrides, _) => overrides.BuyOnly(row.ItemId, amount, plugin.Plans.LeftAlone(item)));
        }

        if (amount > all || !project)
        {
            var before = item.Quantity;
            item.Quantity = Math.Clamp(item.Quantity + amount - all, 1, MostOf(row));
            KeepWhatItNeeds(source.Project, row.ItemId);
            if (project)
            {
                OfferUndo($"{row.Name}: {source.Name} needs {Figure(item.Quantity)} now.", () =>
                {
                    item.Quantity = before;
                    KeepWhatItNeeds(source.Project, row.ItemId);
                });
            }
        }

        SaveListChange();
    }
}
