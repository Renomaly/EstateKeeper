using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;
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
    /// <param name="Beside">A second amount, smaller and quieter, and what it is: the first of these words that fit.</param>
    /// <param name="Labels">What the amount is instead of <paramref name="Label"/>: the first of these words that fit.</param>
    private readonly record struct PageTotal(string Amount, (string Words, string Amount) First, (string Words, string Amount) Second, string? Label = null, string? Tip = null, (string First, string Second)? Brief = null, (string[] Labels, string Amount)? Beside = null, string[]? Labels = null)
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

        // Currencies have long names: smaller where they don't fit before the main button, then cut. What it says when
        // pointed at names all of them.
        var most = width - gap - (buttons.Length > 0 ? WindowFrame.WidthOf(buttons[^1]) / scale : 0);
        if (pen.Width(figure, total.Amount) > most)
        {
            figure = fonts.Strong;
        }

        var amount = pen.Width(figure, total.Amount) > most ? pen.Fit(figure, total.Amount, most) : total.Amount;

        // The longer label where the main button leaves room for it.
        var over = big || (small && tall > 50);
        var room = most - (over ? 0 : pen.Width(figure, amount) + 12);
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
            after = Math.Max(pen.Write(fonts.Note, 0, top, 18.9f, Theme.Muted, label), pen.Write(figure, 0, top + 18.9f - (big ? 0 : 1), line, Theme.Text, amount));
        }
        else
        {
            var foot = pen.Foot(fonts.Note, tall);
            after = pen.Stand(figure, pen.Stand(fonts.Note, 0, foot, Theme.Muted, label) + (small ? 12 : 10), foot + 1, Theme.Text, amount);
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
            LightAct(buttons[i].Id, pen.At(to - wide, (tall - (big ? 36 : 28)) / 2), pen.At(to, (tall + (big ? 36 : 28)) / 2));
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

        var (first, second) = (total.First, total.Second);
        if (total.Brief is { } brief && (Cut(first.Words) || Cut(second.Words)))
        {
            (first.Words, second.Words) = brief;
        }

        // Beside two amounts there may be room for no more than a few letters, which say nothing.
        var crumbs = total.Beside is not null && room < 110 && (Cut(first.Words) || Cut(second.Words));
        if (crumbs || first.Words.Length + second.Words.Length == 0)
        {
            return;
        }

        draw.AddLine(pen.At(x, (tall - 37.8f) / 2), pen.At(x, (tall + 37.8f) / 2), ImGui.GetColorU32(Theme.Border), scale);
        var column = Math.Max(pen.Width(fonts.Note, first.Words), pen.Width(fonts.Note, second.Words)) + 12;
        var amounts = column + Math.Max(pen.Width(fonts.Note, first.Amount), pen.Width(fonts.Note, second.Amount)) <= room;
        Say(first, second.Words.Length == 0 ? (tall - 18.9f) / 2 : (tall / 2) - 18.9f);
        Say(second, tall / 2);

        bool Cut(string words) => pen.FitParts(fonts.Note, words, room).EndsWith('…');

        void Say((string Words, string Amount) part, float y)
        {
            pen.Write(fonts.Note, x + 20, y, 18.9f, Theme.Muted, pen.FitParts(fonts.Note, part.Words, room));
            pen.Write(fonts.Note, x + 20 + column, y, 18.9f, Theme.Muted, amounts ? part.Amount : string.Empty);
        }
    }

    /// <summary>The To buy list's total, with "Copy list" and "Plan the trip".</summary>
    private void DrawBuyFoot(List<SourceItems> sources, ShoppingPlanner.View view)
    {
        var run = plugin.Shopping;
        var gil = BuyRows.Total(buyRows);
        var own = sources.Where(s => !s.Source.FromDecorate).SelectMany(s => s.Items).ToList();
        var other = InCurrencies(own.Where(i => !LeftOutOf(DecorProjectOf(i), i.ItemId)));
        var saved = BuyRows.Saved(buyRows);
        var slots = InventoryCapacity.SlotsNeeded(buyRows
            .Where(r => r.Buys > 0 && !InventoryCapacity.IsCrystal(r.ItemId))
            .Select(r => (r.Buys, plugin.Market.Find(r.ItemId)?.StackSize ?? 1, 0)));
        var needs = $"{Figure(slots)} bag slot{(slots == 1 ? string.Empty : "s")} needed";

        // Pieces nobody has a price for aren't in the total, so it says so. All of it in fewer words where there's little room.
        var unpriced = buyRows.Sum(r => r.Unpriced);
        var without = unpriced > 0 ? $"without {Figure(unpriced)} piece{(unpriced == 1 ? " that has" : "s that have")} no price" : null;
        var fewer = unpriced > 0 ? $"{Figure(unpriced)} without a price" : string.Empty;
        var less = $"{Figure(saved)}{Lettering.Coin}";
        var both = gil > 0 && other.Length > 0;
        var (selected, remaining) = (BuyRows.Selected(buyRows), buyMissing.Buy);

        // A small window has no room for words beside the total, so the currencies are in it, unless a second amount follows.
        var total = gil == 0 && other.Length > 0 ? other : Figure(gil) + Lettering.Coin + (both && SmallPage && selected >= remaining ? $", {other}" : string.Empty);
        ((string First, string Second) Words, (string, string)? Brief) more = plugin.Prices.IsFetching ? (("Fetching prices", needs), null)
            : both ? (($"and {other}", without ?? needs), ($"and {other}", fewer))
            : saved > 0 && without is not null ? (($"{less} less than at home,", without), ($"{less} saved,", fewer))
            : saved > 0 ? ((less, $"less than at home, on {view.Home}"), (less, "saved"))
            : selected > 0 ? ((without ?? needs, string.Empty), (fewer, string.Empty))
            : ((string.Empty, string.Empty), null);
        var tip = $"The cheapest price for each item, with the market's 5% tax{(without is null ? string.Empty : $", {without}")}. The plan weighs that against visiting fewer worlds.\n{needs}.\n{PricesText(view)}.";
        if (other.Length > 0)
        {
            tip = $"{AllCosts(gil, other)}\n{tip}";
        }

        if (saved > 0)
        {
            tip += $"\nItems that aren't for sale on {view.Home} don't count in what you save.";
        }

        // What this trip buys and what everything left would cost are two amounts, unless everything is ticked.
        string[] ofAll = [$"Total remaining, {PiecesOf(remaining)}", $"Total remaining, {Figure(remaining)}", "Total remaining", "Remaining"];
        string[] ofTrip = selected > 0 ? [$"Selected, {PiecesOf(selected)}", $"Selected, {Figure(selected)}", "Selected"] : ["Nothing selected"];
        var whole = BuyRows.Whole(buyRows);
        var open = buyRows.Sum(r => r.WholeUnpriced);
        var comes = new PageTotal(total, (more.Words.First, string.Empty), (more.Words.Second, string.Empty), Tip: tip, Brief: more.Brief, Labels: ofAll);
        if (selected < remaining)
        {
            // What isn't in the second amount is said beside it as well.
            string[] rest = open > 0 ? [$"{ofAll[0]}, {Figure(open)} without a price", $"{ofAll[1]}, {Figure(open)} without a price", .. ofAll] : ofAll;
            comes = comes with { Labels = ofTrip, Beside = (rest, whole == 0 && InCurrencies(own) is { Length: > 0 } others ? others : Figure(whole) + Lettering.Coin) };
        }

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

        string InCurrencies(IEnumerable<WishlistItem> items) => string.Join(" and ", CurrencyTotals(items).Select(c => $"{Figure(c.Cost)} {c.Offer.Short}"));

        static string PiecesOf(int pieces) => $"{Figure(pieces)} piece{(pieces == 1 ? string.Empty : "s")}";
    }
}
