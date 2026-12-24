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

    /// <summary>Draws the bar.</summary>
    /// <param name="page">What DalamudQA calls the page.</param>
    /// <param name="total">The amount, with a coin when it's gil.</param>
    /// <param name="first">A few words beside it, when there's room.</param>
    /// <param name="second">The line under those words.</param>
    /// <param name="tip">What the amount says when it's pointed at.</param>
    /// <param name="buttons">The buttons, from left to right. The main one always shows, the others when they fit.</param>
    private void DrawPageFoot(string page, string total, string first, string second, string? tip, params ReadOnlySpan<WindowFrame.Button> buttons)
    {
        const string Label = "Estimated total";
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
        float after;
        if (big || (small && tall > 50))
        {
            // The label over the amount.
            var top = (tall - 18.9f - line) / 2;
            after = Math.Max(pen.Write(fonts.Note, 0, top, 18.9f, Theme.Muted, Label), pen.Write(figure, 0, top + 18.9f - (big ? 0 : 1), line, Theme.Text, total));
        }
        else
        {
            var foot = pen.Foot(fonts.Note, tall);
            after = pen.Stand(figure, pen.Stand(fonts.Note, 0, foot, Theme.Muted, Label) + (small ? 12 : 10), foot + 1, Theme.Text, total);
        }

        if (tip is not null && OnRow(pen.At(0, 4), pen.At(after, tall - 4)))
        {
            Widgets.Tooltip(tip);
        }

        // The buttons, from the right.
        var frame = new WindowFrame(page, Low: !big);
        using var shape = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, frame.ButtonPad);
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
        if (small || first.Length + second.Length == 0)
        {
            return;
        }

        if (big)
        {
            var x = after + gap;
            var room = to - x - 30;
            var (above, below) = (pen.FitParts(fonts.Note, first, room), pen.FitParts(fonts.Note, second, room));
            if (room > 60)
            {
                draw.AddLine(pen.At(x, (tall - 37.8f) / 2), pen.At(x, (tall + 37.8f) / 2), ImGui.GetColorU32(Theme.Border), scale);
                var lines = second.Length == 0 ? 18.9f : 37.8f;
                pen.Write(fonts.Note, x + 20, (tall - lines) / 2, 18.9f, Theme.Muted, above);
                pen.Write(fonts.Note, x + 20, tall / 2, 18.9f, Theme.Muted, below);
            }
        }
        else if ($"{first} {second}".Trim() is var both && after + 28 + pen.Width(fonts.Note, both) < to)
        {
            pen.Write(fonts.Note, after + 28, 0, tall, Theme.Muted, both);
        }
    }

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

        // Pieces nobody has a price for aren't in the total, so it says so.
        var unpriced = buyRows.Where(r => !r.LeftOut).SelectMany(r => r.Lines)
            .Sum(l => plugin.Plans.Line(l.Item).Unresolved is { Reason: not UnresolvedReason.Excluded } u ? u.Quantity : 0);
        var without = unpriced > 0 ? $"without {Figure(unpriced)} piece{(unpriced == 1 ? " that has" : "s that have")} no price" : null;
        var (first, second) = plugin.Prices.IsFetching ? ("Fetching prices", needs)
            : gil > 0 && other.Length > 0 ? ($"and {other}", without ?? needs)
            : saved > 0 && without is not null ? ($"{Figure(saved)}{Lettering.Coin} less than at home,", without)
            : saved > 0 ? ($"{Figure(saved)}{Lettering.Coin}", $"less than at home, on {view.Home}")
            : buyPieces > 0 ? ($"{Figure(buyPieces)} piece{(buyPieces == 1 ? string.Empty : "s")} to buy,", without ?? needs)
            : (string.Empty, without ?? string.Empty);
        var tip = $"The cheapest price for each item, with the market's 5% tax{(without is null ? string.Empty : $", {without}")}. The plan weighs that against visiting fewer worlds.\n{needs}.\n{PricesText(view)}.";
        if (saved > 0)
        {
            tip += $"\nItems that aren't for sale on {view.Home} don't count in what you save.";
        }

        if (run.Running)
        {
            DrawPageFoot("shopping", total, first, second, tip,
                new("stop", "Stop the run", () => run.Stop()),
                new("show-run", "Show the run", plugin.ShowShoppingWindow, Main: true));
        }
        else
        {
            var plans = buyPieces > 0;
            DrawPageFoot("shopping", total, first, second, tip,
                new("copy-list", "Copy list", () => ImGui.OpenPopup("##shopping-export"), On: view.Run.ExportLines().Any()),
                new("plan-trip", "Plan the trip", () => ShowShoppingView(1), plans ? null : "Nothing here can be bought on a trip right now.", FontAwesomeIcon.Route, Main: true, On: plans));
        }

        DrawShoppingExport(sources[0].Project, view.Run);
    }
}
