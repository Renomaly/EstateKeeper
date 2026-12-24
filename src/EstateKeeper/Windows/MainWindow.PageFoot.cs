using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Windows;

/// <summary>
/// The bar at a page's foot: what it all costs, beside the button that gets it (Renomaly approved the Daylight mock-ups,
/// 2026-12-23). It stands still while the rows above it scroll. In a small window it's a bar in the panel's colour from
/// edge to edge.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>Gets how tall the bar is, at 100% UI scale.</summary>
    private float PageFootHeight => Theme.Display switch
    {
        DisplayOption.Immersive => SmallPage ? 56 : 62,
        DisplayOption.Compact => SmallPage ? 56 : 50,
        _ => 44,
    };

    // The frame it was last drawn in: what lies over the page's end keeps clear of it.
    private int footFrame = -1;

    /// <summary>What a page comes to.</summary>
    /// <param name="Amount">The amount, with a coin when it's gil.</param>
    /// <param name="First">A few words beside it when there's room, and an amount of their own.</param>
    /// <param name="Second">The line under those words, and its amount.</param>
    /// <param name="Label">What the amount is, when that needs more words than "Estimated total".</param>
    /// <param name="Tip">What it says when it's pointed at.</param>
    /// <param name="Brief">Fewer words for both lines, for where the others don't fit.</param>
    private readonly record struct PageTotal(string Amount, (string Words, string Amount) First, (string Words, string Amount) Second, string? Label = null, string? Tip = null, (string First, string Second)? Brief = null, (string[] Labels, string Amount)? Beside = null, string[]? Labels = null, bool Ticked = false)
    {
        /// <summary>Gets the words on one line. Words with amounts of their own are parts of the total, and those stay out of it.</summary>
        public string Line => First.Amount.Length > 0 && Second.Words.Length > 0 ? $"{First.Words}, {Second.Words}" : $"{First.Words} {Second.Words}".Trim();
    }

    /// <summary>Draws the bar.</summary>
    /// <param name="page">What DalamudQA calls the page.</param>
    /// <param name="total">What it comes to.</param>
    /// <param name="buttons">The buttons, from left to right. The main one always shows, the others when they fit.</param>
    private void DrawPageFoot(string page, in PageTotal total, params ReadOnlySpan<WindowFrame.Button> buttons)
    {
        const string Short = "Estimated total";
        footFrame = ImGui.GetFrameCount();
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var small = SmallPage;
        var tall = PageFootHeight;
        var big = tall > 60;
        var window = ImGui.GetWindowPos();
        var at = new Vector2(window.X + ImGui.GetCursorStartPos().X, window.Y + ImGui.GetWindowHeight() - (tall * scale));
        var width = ImGui.GetContentRegionAvail().X / scale;
        var draw = ImGui.GetWindowDrawList();
        if (small)
        {
            var edge = new Vector2(window.X, at.Y);
            var end = edge + new Vector2(ImGui.GetWindowWidth(), tall * scale);
            draw.PushClipRect(edge, end, false);
            draw.AddRectFilled(edge, end, ImGui.GetColorU32(Theme.Surface), 12 * scale, ImDrawFlags.RoundCornersBottom);
            Widgets.Rule(edge, ImGui.GetWindowWidth());
            draw.PopClipRect();
        }
        else
        {
            Widgets.Rule(at, width * scale);
        }

        var pen = new Lettering(draw, at);
        var (figure, line) = big ? (fonts.Hero, 30.8f) : small && tall < 50 ? (fonts.Stat, 22.5f) : (fonts.Heading, 26.4f);
        var gap = big ? 24 : 18;

        var frame = new WindowFrame(page, Low: !big);
        using var shape = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, frame.ButtonPad);

        // The longer label where the main button leaves room for it.
        var over = big || (small && tall > 50);
        var room = width - gap - (buttons.Length > 0 ? WindowFrame.WidthOf(buttons[^1]) / scale : 0) - (over ? 0 : pen.Width(figure, total.Amount) + 12);
        var label = total.Label is { } longer && pen.Width(fonts.Note, longer) <= room ? longer : Short;
        if (total.Labels is { } ways)
        {
            label = pen.Fit(fonts.Note, ways, total.Beside is null ? room : over ? (room - (small ? 34 : 60)) / 2 : (room - 200) / 2);
        }

        float after;
        if (over)
        {
            // The label over the amount.
            var top = (tall - 18.9f - line) / 2;
            after = Math.Max(pen.Write(fonts.Note, 0, top, 18.9f, Theme.Muted, label), pen.Write(figure, 0, top + 18.9f - (big ? 0 : 1), line, Theme.Text, total.Amount));
        }
        else
        {
            var foot = pen.Foot(fonts.Note, tall);
            after = pen.Stand(figure, pen.Stand(fonts.Note, 0, foot, Theme.Muted, label) + (small ? 12 : 10), foot + 1, Theme.Text, total.Amount);
        }

        if (total.Tip is { } tip && OnRow(pen.At(0, 4), pen.At(after, tall - 4)))
        {
            Widgets.Tooltip(tip);
        }

        // A second amount, smaller and quieter: what everything left would cost, beside what's selected.
        if (total.Beside is { } rest)
        {
            var end = width - (buttons.Length > 0 ? WindowFrame.WidthOf(buttons[^1]) / scale : 0) - gap;
            var side = after + (small ? 18 : gap);
            var inner = small ? 16 : 20;
            var font = big ? fonts.Stat : fonts.Strong;
            var foot = over ? ((tall - 18.9f - line) / 2) + 18.9f - (big ? 0 : 1) + pen.Foot(figure, line) : pen.Foot(fonts.Note, tall) + 1;
            var free = end - side - inner;
            if (over)
            {
                draw.AddLine(pen.At(side, (tall - 37.8f) / 2), pen.At(side, (tall + 37.8f) / 2), ImGui.GetColorU32(Theme.Border), scale);
                var words = pen.Fit(fonts.Note, rest.Labels, free);
                after = Math.Max(
                    pen.Write(fonts.Note, side + inner, (tall - 18.9f - line) / 2, 18.9f, Theme.Muted, words),
                    pen.Stand(font, side + inner, foot, Theme.Muted, rest.Amount));
            }
            else if (rest.Labels.FirstOrDefault(w => pen.Width(fonts.Note, w) + 8 + pen.Width(font, rest.Amount) <= free) is { } words)
            {
                draw.AddLine(pen.At(side, (tall - 20) / 2), pen.At(side, (tall + 20) / 2), ImGui.GetColorU32(Theme.Border), scale);
                after = pen.Stand(font, pen.Stand(fonts.Note, side + inner, foot - 1, Theme.Muted, words) + 8, foot, Theme.Muted, rest.Amount);
            }
        }

        // The buttons, from the right.
        using var onBar = Theme.OnPanel(small);
        var to = width;
        for (var i = buttons.Length - 1; i >= 0; i--)
        {
            var wide = WindowFrame.WidthOf(buttons[i]) / scale;
            if (!buttons[i].Main && to - wide < after + gap)
            {
                continue;
            }

            ImGui.SetCursorScreenPos(pen.At(to - wide, (tall - (big ? 36 : 28)) / 2));
            frame.Draw(buttons[i]);
            to -= wide + 10;
        }

        // What there is to say about the total, in the room between.
        if (small || total.Line.Length == 0)
        {
            return;
        }

        if (!big)
        {
            if (after + 28 + pen.Width(fonts.Note, total.Line) < to)
            {
                pen.Write(fonts.Note, after + 28, 0, tall, Theme.Muted, total.Line);
            }

            return;
        }

        // Two lines after a rule, with their amounts under each other. Those give way first.
        var x = after + gap;
        room = to - x - 30;
        if (room <= 60)
        {
            return;
        }

        draw.AddLine(pen.At(x, (tall - 37.8f) / 2), pen.At(x, (tall + 37.8f) / 2), ImGui.GetColorU32(Theme.Border), scale);
        var (first, second) = (total.First, total.Second);
        if (total.Brief is { } brief && Math.Max(pen.Width(fonts.Note, first.Words), pen.Width(fonts.Note, second.Words)) > room)
        {
            (first.Words, second.Words) = brief;
        }

        var column = Math.Max(pen.Width(fonts.Note, first.Words), pen.Width(fonts.Note, second.Words)) + 12;
        var amounts = column + Math.Max(pen.Width(fonts.Note, first.Amount), pen.Width(fonts.Note, second.Amount)) <= room;
        Say(first, second.Words.Length == 0 ? (tall - 18.9f) / 2 : (tall / 2) - 18.9f);
        Say(second, tall / 2);

        void Say((string Words, string Amount) part, float y)
        {
            pen.Write(fonts.Note, x + 20, y, 18.9f, Theme.Muted, pen.FitParts(fonts.Note, part.Words, room));
            pen.Write(fonts.Note, x + 20 + column, y, 18.9f, Theme.Muted, amounts ? part.Amount : string.Empty);
        }
    }

    /// <summary>Counts the pieces a trip could buy, selected or not.</summary>
    private static int RemainingPieces(IEnumerable<BuyRow> rows) => rows.Sum(r => !r.Buyable ? 0 : r.LeftOut ? r.Amount : r.Needs ?? r.Buys);

    /// <summary>The To buy list's total, with "Copy list" and "Plan the trip".</summary>
    private void DrawBuyFoot(List<SourceItems> sources, ShoppingPlanner.View view)
    {
        var run = plugin.Shopping;
        var gil = BuyRows.Total(buyRows);
        var currencies = CurrencyTotals(sources.Where(s => !s.Source.FromDecorate).SelectMany(s => s.Items).Where(i => !LeftOutOf(DecorProjectOf(i), i.ItemId)));
        var other = string.Join(" and ", currencies.Select(c => $"{Figure(c.Cost)} {c.Offer.Short}"));
        var total = gil > 0 || other.Length == 0 ? Figure(gil) + Lettering.Coin : other;
        var saved = BuyRows.Saved(buyRows);
        var slots = InventoryCapacity.SlotsNeeded(buyRows
            .Where(r => r.Buys > 0 && !InventoryCapacity.IsCrystal(r.ItemId))
            .Select(r => (r.Buys, plugin.Market.Find(r.ItemId)?.StackSize ?? 1, 0)));
        var needs = $"{Figure(slots)} bag slot{(slots == 1 ? string.Empty : "s")} needed";

        // Pieces nobody has a price for aren't in the total, so it says so, in fewer words where there's little room.
        var unpriced = buyRows.Where(r => !r.LeftOut).SelectMany(r => r.Lines)
            .Sum(l => plugin.Plans.Line(l.Item).Unresolved is { Reason: not (UnresolvedReason.Excluded or UnresolvedReason.NoSource) } u ? u.Quantity : 0);
        var without = unpriced > 0 ? $"without {Figure(unpriced)} piece{(unpriced == 1 ? " that has" : "s that have")} no price" : null;
        var both = gil > 0 && other.Length > 0;
        var (first, second) = plugin.Prices.IsFetching ? ("Fetching prices", needs)
            : both ? ($"and {other}", without ?? needs)
            : saved > 0 && without is not null ? ($"{Figure(saved)}{Lettering.Coin} less than at home,", without)
            : saved > 0 ? ($"{Figure(saved)}{Lettering.Coin}", $"less than at home, on {view.Home}")
            : buyPieces > 0 ? ($"{Figure(buyPieces)} piece{(buyPieces == 1 ? string.Empty : "s")} to buy,", without ?? needs)
            : (string.Empty, without ?? string.Empty);
        (string, string)? brief = without is null || plugin.Prices.IsFetching ? null : (saved > 0 && !both ? $"{Figure(saved)}{Lettering.Coin} saved," : first, $"{Figure(unpriced)} without a price");
        var tip = $"The cheapest price for each item, with the market's 5% tax{(without is null ? string.Empty : $", {without}")}. The plan weighs that against visiting fewer worlds.\n{needs}.\n{PricesText(view)}.";
        if (saved > 0)
        {
            tip += $"\nItems that aren't for sale on {view.Home} don't count in what you save.";
        }

        // What a trip buys and what everything left would cost are two amounts, unless everything is selected.
        var left = buyRows.Where(r => r is { Buyable: true } && (r.LeftOut || r.Needs is not null)).ToList();
        var remaining = RemainingPieces(buyRows);
        string[] ofAll = [$"Total remaining, {Figure(remaining)} piece{(remaining == 1 ? string.Empty : "s")}", $"Total remaining, {Figure(remaining)}", "Total remaining", "Remaining"];
        string[] ofTrip = buyPieces > 0 ? [$"Selected, {Figure(buyPieces)} piece{(buyPieces == 1 ? string.Empty : "s")}", $"Selected, {Figure(buyPieces)}", "Selected"] : ["Nothing selected"];
        var comes = new PageTotal(total, (first, string.Empty), (second, string.Empty), Tip: tip, Brief: brief,
            Labels: left.Count > 0 ? ofTrip : ofAll,
            Beside: left.Count > 0 ? (ofAll, Figure(gil + left.Where(r => r.Currency is null).Sum(r => r.LeftOut ? r.Total ?? 0 : Math.Max(0, (r.Whole ?? 0) - (r.Total ?? 0)))) + Lettering.Coin) : null);
        if (run.Running)
        {
            DrawPageFoot("shopping", comes,
                new("stop", "Stop the run", () => run.Stop()),
                new("show-run", "Show the run", plugin.ShowShoppingWindow, Main: true));
        }
        else
        {
            var plans = buyPieces > 0;
            DrawPageFoot("shopping", comes,
                new("copy-list", "Copy list", () => ImGui.OpenPopup("##shopping-export"), On: view.Run.ExportLines().Any()),
                new("plan-trip", "Plan the trip", () => ShowShoppingView(1), plans ? null : "Nothing here can be bought on a trip right now.", FontAwesomeIcon.Route, Main: true, On: plans));
        }

        DrawShoppingExport(sources[0].Project, view.Run);
    }
}
