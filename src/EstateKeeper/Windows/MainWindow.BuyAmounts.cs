using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Windows;

/// <summary>
/// The amounts in the To buy list, which a click opens for a new one (Renomaly, 2026-12-24: "The amount should be easily
/// editable by clicking on it"). A row that several lists share opens instead, and has an amount for each of them.
/// </summary>
internal sealed partial class MainWindow
{
    // The room the longest amount shown needs, so the fields stand under each other in one width.
    private float buyAmountWide;

    // Rows keep their order once an amount was typed: until they're sorted again, other ones show or the page was left.
    private bool buyOrderKept;
    private (BuyFilter Filter, string? Kind, string? World) buyShown;
    private int buyShownFrame;

    /// <summary>Draws a row's amount, and returns where it starts and ends.</summary>
    private (float Start, float End) DrawBuyAmount(BuyRow row, Lettering pen, IFontHandle font, in Widgets.AmountLook look)
    {
        if (!row.Buyable)
        {
            // Nothing a trip buys: only the number.
            var shown = $"{look.Sign}{Figure(row.Amount)}";
            var x = look.FromRight ? look.X - 9 - pen.Width(font, shown) : look.X;
            return (x, pen.Write(font, x, look.Middle - (look.Tall / 2), look.Tall, Theme.Muted, shown));
        }

        // A growing plan knows how many it takes, and writes its list again when that changes.
        if (row.Lines is [{ Source.Project.PlanId: not null }])
        {
            var sure = $"{look.Sign}{Figure(row.Amount)}";
            var at = look.FromRight ? look.X - 9 - pen.Width(font, sure) : look.X;
            return (at, pen.Write(font, at, look.Middle - (look.Tall / 2), look.Tall, look.Ink, sure));
        }

        if (row.Lines is [var only])
        {
            return DrawLineAmount($"buy.amount.{row.Name}", only, row.Amount, row.Amount + row.Later, pen, font, look);
        }

        var id = row.Lines[0].Item.Id;
        var clicked = Widgets.AmountButton(pen, $"buy-amounts-{id}", row.Amount, font, Fewer(look, row.Amount, row.Amount + row.Later), out var start, out var end);
#if TEST_COMMANDS
        Qa.TestHook.Press($"buy.amount.{row.Name}", ref clicked);
#endif
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip($"For {row.Lines.Count} lists. Click to change how many each of them gets.");
        }

        if (clicked)
        {
            (shoppingOpenRow, rowRevealed) = (id, null);
        }

        return (start, end);
    }

    /// <summary>Draws the amount of one list, and returns where it starts and ends.</summary>
    /// <param name="name">What DalamudQA calls it.</param>
    /// <param name="line">The list and its item.</param>
    /// <param name="now">How many this trip buys.</param>
    /// <param name="all">How many a trip could buy.</param>
    /// <param name="pen">Where it's drawn.</param>
    /// <param name="font">Its typeface.</param>
    /// <param name="look">Where it stands.</param>
    private (float Start, float End) DrawLineAmount(string name, (SourceItems Source, WishlistItem Item) line, int now, int all, Lettering pen, IFontHandle font, in Widgets.AmountLook look)
    {
        if (line.Source.Project?.PlanId is not null)
        {
            var sure = $"{look.Sign}{Figure(now)}";
            var at = look.FromRight ? look.X - 9 - pen.Width(font, sure) : look.X;
            return (at, pen.Write(font, at, look.Middle - (look.Tall / 2), look.Tall, look.Ink, sure));
        }

        var typed = now;
        var changed = Widgets.AmountBox(pen, AmountId(line.Item), ref typed, MostOf(line.Item.ItemId), font, Fewer(look, now, all), out var start, out var end);
#if TEST_COMMANDS
        var before = typed;
        Qa.TestHook.Number(name, ref typed);
        changed |= typed != before;
#endif
        if (ImGui.IsItemActive())
        {
            buyOrderKept = true;
        }
        else if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(LeftOutOf(line.Source.Project, line.Item.ItemId) ? $"This trip buys none for {line.Source.Name}. Tick it, or click here for another amount."
                : now < all ? $"This trip buys {Figure(now)}. {line.Source.Name} still needs {Figure(all)}."
                : line.Source.Source.FromDecorate ? "Click to change how many this trip buys."
                : "Click to change how many to buy.");
        }

        if (changed)
        {
            SetAmount(line, all, typed);
        }

        return (start, end);
    }

    // Fewer than a trip could buy: the player's own choice, with how many there are beside it.
    private static Widgets.AmountLook Fewer(in Widgets.AmountLook look, int now, int all) =>
        now < all ? look with { Ink = Theme.Text, After = $" of {Figure(all)}" } : look;

    private static string AmountId(WishlistItem item) => $"buy-amount-{item.Id}";

    // A character can have only one of some items.
    private int MostOf(uint itemId) => plugin.Market.Find(itemId)?.Unique == true ? 1 : ShoppingLists.MaxQuantity;

    /// <summary>How many pieces of a line this trip buys, and how many it could.</summary>
    private (int Now, int All) AmountsOf((SourceItems Source, WishlistItem Item) line)
    {
        var project = line.Source.Project;
        return (LeftOutOf(project, line.Item.ItemId) ? 0 : SplitOf(project, plugin.Plans.TripLine(line.Item)).Buy, SplitOf(project, plugin.Plans.Line(line.Item)).Buy);
    }

    private void SetAmount((SourceItems Source, WishlistItem Item) line, int all, int amount)
    {
        var (source, item) = line;
        var leftOut = LeftOutOf(source.Project, item.ItemId);
        if (leftOut != (amount == 0))
        {
            LeaveOut([(source.Project, item.ItemId)], amount == 0);
        }

        if (amount > 0)
        {
            var (project, before) = (source.Source.FromDecorate, (item.Quantity, item.ThisTrip));
            if (BuyAmounts.Set(item, amount, all, MostOf(item.ItemId), !project, plugin.Plans.LineAlone(item).Availability))
            {
                KeepWhatItNeeds(source.Project, item.ItemId);
                if (project)
                {
                    OfferUndo($"{item.Name}: {source.Name} needs {Figure(item.Quantity)} now.", () =>
                    {
                        (item.Quantity, item.ThisTrip) = before;
                        LeaveOut([(source.Project, item.ItemId)], leftOut);
                        KeepWhatItNeeds(source.Project, item.ItemId);
                    });
                }
            }
        }

        SaveListChange();

        // The rows are counted again in the next frame, or the old number would show for a moment.
        buyStarted = 0;
    }
}
