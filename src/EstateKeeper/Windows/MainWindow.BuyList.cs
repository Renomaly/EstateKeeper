using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Windows;

/// <summary>
/// The To buy list (Renomaly approved the Daylight mock-ups, 2026-12-23): what to buy, where it's cheapest, what one costs
/// there and at home, and what they all cost. A tick leaves an item out of the trip, a click opens it, the headings sort,
/// and the total stands at the page's foot beside the button that plans the trip.
/// </summary>
internal sealed partial class MainWindow
{
    private static readonly (BuySort Sort, string Name)[] BuySorts =
        [(BuySort.Total, "Total"), (BuySort.Name, "Name"), (BuySort.Amount, "Amount"), (BuySort.Place, "Cheapest on"), (BuySort.Each, "Each"), (BuySort.AtHome, "At home")];

    private static readonly (BuyFilter Filter, string Name, string Tip)[] BuyFilters =
    [
        (BuyFilter.All, "All", "Everything that is still to get."),
        (BuyFilter.Market, "Market", "From the market board."),
        (BuyFilter.Merchants, "Merchants", "From a merchant, for gil."),
        (BuyFilter.Exchanges, "Exchanges", "At an exchange, for Poetics, Mathematics, scrips, hunt seals, gemstones or another currency."),
        (BuyFilter.NotBought, "Not bought", "You craft them, get them another way, or they have no price right now."),
        (BuyFilter.Cheaper, "Cheaper", "Cheaper now than the price in your list."),
        (BuyFilter.Done, "Done", "You have them all."),
    ];

    private string buySearch = string.Empty;
    private BuyFilter buyFilter;
    private string? buyKind;
    private string? buyWorld;
    private BuySort buySort;
    private bool buyDown = true;

    // The line whose row is open. Set to bring it into view once: Decorate's "Compare prices in Shopping", or a new item.
    private Guid? shoppingOpenRow;
    private Guid? shoppingScrollTo;

    // The rows' order when one was opened. It stays while that row's numbers change, so it doesn't jump away.
    private List<uint> buyOrder = [];
    private (BuySort Sort, bool Down)? buyOrderFor;

    /// <summary>
    /// Where a row's parts go, at 100% UI scale and counted from the row's left. Amounts stand against their right edge,
    /// words start at their left one. A part without a place isn't shown.
    /// </summary>
    internal readonly record struct BuyShape(bool Narrow, bool TwoLines, float Width, float Height, float Picture, float PictureAt, float Name, float NameEnd, float Amount, float Place, float PlaceEnd, float? Each, float? AtHome, float Total)
    {
        /// <summary>The room a total in gil takes, and every total when none of them needs more.</summary>
        public const float UsualTotal = 106;

        /// <summary>The most room a place takes from the other columns.</summary>
        public const float UsualPlace = 124;

        /// <summary>Gets whether it's one of a few rows that have more room.</summary>
        public bool Tall => !Narrow && Height >= TallRow;

        /// <summary>Gets the shape for the room there is and the player's display option.</summary>
        /// <param name="width">The row's width.</param>
        /// <param name="narrow">Whether the window is a small one.</param>
        /// <param name="places">The room the longest place needs. Past the usual room for one it only takes what the names leave.</param>
        /// <param name="names">The room the longest name needs.</param>
        /// <param name="total">The room the longest total needs: a currency's name takes more than gil's coin.</param>
        /// <param name="tall">Whether there are so few rows that each has more room (HasTallRows).</param>
        public static BuyShape For(float width, bool narrow, float places, float names, float total, bool tall)
        {
            const float Gap = 12;
            if (narrow)
            {
                var (row, side) = Theme.Display switch { DisplayOption.Immersive => (50f, 36f), DisplayOption.Compact => (42f, 28f), _ => (34f, 22f) };
                return new BuyShape(true, row >= 50, width, row, side, 28, 28 + side + 10, width - total, 0, 0, 0, null, null, total);
            }

            var (height, picture) = Theme.Display switch { _ when tall => (TallRow, TallPicture), DisplayOption.Immersive => (42f, 34f), DisplayOption.Compact => (36f, 28f), _ => (28f, 22f) };
            var name = 30 + picture + Gap;

            // The total stands at the right, and the two prices before it take 88 px each. They give way before the names do.
            foreach (var (each, home) in new[] { (true, true), (true, false), (false, false) })
            {
                var right = width - total - Gap;
                float? homeAt = home ? right : null;
                right -= home ? 88 + Gap : 0;
                float? eachAt = each ? right : null;
                right -= each ? 88 + Gap : 0;
                var place = right - Math.Min(places, UsualPlace);
                var amount = place - Gap;
                var end = amount - 62 - Gap;
                if (end - name >= 170 || !each)
                {
                    var spare = Math.Clamp(places - UsualPlace, 0, Math.Max(0, end - name - Math.Max(names, 170)));
                    (place, amount, end) = (place - spare, amount - spare, end - spare);
                    return new BuyShape(false, false, width, height, picture, 30, name, end, amount, place, right, eachAt, homeAt, total);
                }
            }

            throw new System.Diagnostics.UnreachableException();
        }
    }

    /// <summary>Opens an item's row and brings it into view.</summary>
    private void OpenBuyRow(Guid line)
    {
        ShowBuyFilter(BuyFilter.All);
        shoppingOpenRow = line;
        shoppingScrollTo = line;
    }

    /// <summary>Shows the rows under one filter, and nothing else that hides any.</summary>
    private void ShowBuyFilter(BuyFilter filter)
    {
        buyFilter = filter;
        buyKind = null;
        buyWorld = null;
        buySearch = string.Empty;
    }

    private void DrawToBuy(List<SourceItems> sources, ShoppingPlanner.View view)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var list = sources is [{ Project: { IsOwnList: true } only }] ? only : null;

        // A filter goes when its last row does. A search in a list also finds items to add, so it hides rows only when
        // it matches some.
        buyFilter = buyFilter == BuyFilter.All || buyRows.Exists(r => r.Fits(buyFilter)) ? buyFilter : BuyFilter.All;
        buyKind = buyRows.Exists(r => r.Kind == buyKind) ? buyKind : null;
        buyWorld = buyRows.Exists(r => r.Parts.Any(p => p.Where == buyWorld)) ? buyWorld : null;
        var search = list is not null && !buyRows.Shown(BuyFilter.All, null, null, buySearch).Any() ? string.Empty : buySearch;
        var rows = BuyRows.Sorted(buyRows.Shown(buyFilter, buyKind, buyWorld, search), buySort, buyDown);
        var (frame, showing) = (ImGui.GetFrameCount(), (buyFilter, buyKind, buyWorld));
        buyOrderKept &= buyShown == showing && frame - buyShownFrame <= 1;
        (buyShown, buyShownFrame) = (showing, frame);
        if (!buyOrderKept && !buyRows.Exists(r => r.Lines.Any(l => l.Item.Id == shoppingOpenRow)))
        {
            buyOrderFor = null;
        }
        else if (buyOrderFor != (buySort, buyDown))
        {
            (buyOrderFor, buyOrder) = ((buySort, buyDown), [.. BuyRows.Sorted(buyRows, buySort, buyDown).Select(r => r.ItemId)]);
        }
        else
        {
            rows = [.. rows.OrderBy(r => buyOrder.IndexOf(r.ItemId) is var at && at < 0 ? int.MaxValue : at)];
        }

        var goods = sources.TrueForAll(s => s.Source.FromDecorate) ? "furnishings" : "items";
        var width = ImGui.GetContentRegionAvail().X / scale;
        DrawBuyBar(list, goods, width);

        // Under the rows is room for a line about what the trip leaves out.
        const float Headings = 26, Notes = 40;
        var shape = BuyShape.For(width, SmallPage, PlacesWidth(rows), NamesWidth(rows), TotalsWidth(rows), HasTallRows(buyRows.Count, RoomBelow() - Headings - Notes - PageFootHeight));
        var ruler = new Lettering(ImGui.GetWindowDrawList(), Vector2.Zero);
        buyAmountWide = Math.Max(40, 18 + rows.Select(r => ruler.Width(shape.Height < 30 ? plugin.Fonts.Note : plugin.Fonts.Body, Figure(r.Amount))).DefaultIfEmpty(0).Max());
        if (rows.Count > 0 && !shape.Narrow)
        {
            DrawBuyHeadings(rows, goods == "items" ? "Item" : "Furnishing", shape);
        }

        var foot = ImGui.GetWindowPos().Y + ImGui.GetWindowHeight() - (PageFootHeight * scale);
        DrawScroll("##buy-rows", foot, () =>
        {
            DrawPasteMessage(sources);
            foreach (var row in rows)
            {
                DrawBuyRow(row, shape);
                if (row.Lines.Any(l => l.Item.Id == shoppingOpenRow))
                {
                    DrawBuyDetails(row, view, shape);
                }
            }

            DrawBuyNotes(sources, list, rows.Count);
        });
        DrawBuyFoot(sources, view);
        DrawUndo();
    }

    // As much room as the longest place needs: a world's name, or a city's whole name such as "Limsa Lominsa Lower Decks".
    private float PlacesWidth(List<BuyRow> rows)
    {
        var pen = new Lettering(ImGui.GetWindowDrawList(), Vector2.Zero);
        var font = Theme.Display == DisplayOption.Minimal ? plugin.Fonts.Note : plugin.Fonts.Body;
        var longest = rows.Where(r => r.Place is BuyPlace.Market or BuyPlace.Merchant or BuyPlace.Exchange).Select(WhereOf).Distinct().Select(w => pen.Width(font, w)).DefaultIfEmpty(0).Max();
        return Math.Clamp(longest + 4, 96, 220);
    }

    // As much room as the longest name needs, with the words after it.
    private float NamesWidth(List<BuyRow> rows)
    {
        var pen = new Lettering(ImGui.GetWindowDrawList(), Vector2.Zero);
        var fonts = plugin.Fonts;
        return rows.Select(r => pen.Width(fonts.Strong, r.Name) + NotesOf(r).Sum(n => 8 + pen.Width(fonts.Note, n.Text))).DefaultIfEmpty(0).Max() + 4;
    }

    // As much room as the longest total in a currency needs: "20 Mathematics" was cut short at the usual width (DalamudQA on
    // PR 239). Past the most it's given, an amount in millions is shortened as gil is.
    private float TotalsWidth(List<BuyRow> rows)
    {
        var pen = new Lettering(ImGui.GetWindowDrawList(), Vector2.Zero);
        var font = !SmallPage && Theme.Display == DisplayOption.Minimal ? plugin.Fonts.NoteStrong : plugin.Fonts.Strong;
        var longest = rows.Where(r => r is { Currency: not null, Total: not null }).Select(r => pen.Width(font, $"{Figure(r.Total!.Value)} {r.Currency}")).DefaultIfEmpty(0).Max();
        return Math.Clamp(MathF.Ceiling(longest) + 1, BuyShape.UsualTotal, 172);
    }

    // "Siren", or "Siren +2" when the rest comes from two more places.
    private static string WhereOf(BuyRow row) => row.Parts.Count > 1 ? $"{row.Where} +{row.Parts.Count - 1}" : row.Where;

    private static string[] WaysToSay(BuyRow row) => [WhereOf(row), .. row.Place == BuyPlace.Exchange && Core.Shopping.CityNames.Short(row.Where) is { } city ? [city] : Array.Empty<string>()];

    /// <summary>The search and the filters over the rows.</summary>
    private void DrawBuyBar(DecorProject? list, string goods, float wide)
    {
        // Only filters that show some of the rows and hide others, and only lists with something to choose.
        var filters = BuyFilters.Where(f => f.Filter == BuyFilter.All || (buyRows.Exists(r => r.Fits(f.Filter)) && !buyRows.TrueForAll(r => r.Fits(f.Filter)))).ToList();
        filters = filters.Count > 1 ? filters : [];
        List<string> kinds = [.. buyRows.Select(r => r.Kind).Where(k => k.Length > 0).Distinct().Order(StringComparer.CurrentCultureIgnoreCase)];
        List<string> worlds = [.. buyRows.SelectMany(r => r.Parts).Where(p => p.Place == BuyPlace.Market).Select(p => p.Where).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase)];
        List<ListChoice> choices = [];
        if (kinds.Count > 1)
        {
            choices.Add(new("kind", "Kind", ["All kinds", .. kinds], kinds.FindIndex(k => k == buyKind) + 1, i => buyKind = i > 0 ? kinds[i - 1] : null));
        }

        if (worlds.Count > 1)
        {
            choices.Add(new("world", "World", ["Any world", .. worlds], worlds.FindIndex(w => w == buyWorld) + 1, i => buyWorld = i > 0 ? worlds[i - 1] : null));
        }

        DrawListBar(
            "buy",
            wide,
            SmallPage,
            list is null ? 210 : 300,
            width =>
            {
                if (list is null)
                {
                    ImGui.SetNextItemWidth(width);
                    Widgets.SearchField("##buy-search", $"Search {goods}", ref buySearch, 80, shorter: "Search");
                }
                else
                {
                    DrawListSearch(list, width);
                }

#if QA_BUILD
                Qa.QaProbe.MarkItem("buy.search");
#endif
            },
            new([.. filters.Select(f => (f.Name, Figure(BuyRows.Count(buyRows, f.Filter)), f.Tip))], filters.FindIndex(f => f.Filter == buyFilter), i => buyFilter = filters[i].Filter),
            choices,
            buyRows.Count > 1 ? new([.. BuySorts.Select(s => s.Name)], Array.FindIndex(BuySorts, s => s.Sort == buySort), buyDown, i => SortBuyRows(BuySorts[i].Sort)) : null);
    }

    // A second click on the same column turns it around.
    private void SortBuyRows(BuySort sort)
    {
        buyOrderKept = false;
        buyDown = buySort == sort ? !buyDown : BuyRows.StartsDown(sort);
        buySort = sort;
    }

    /// <summary>The headings over the columns, and a tick that takes every row shown in or out of the trip.</summary>
    private void DrawBuyHeadings(List<BuyRow> rows, string thing, in BuyShape shape)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var tall = shape.Height < 30 ? 22f : 26f;
        var start = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        var tickable = rows.Where(r => r.Buyable).ToList();
        if (tickable.Count > 0)
        {
            var all = tickable.TrueForAll(r => !r.LeftOut);
            var clicked = ImGui.InvisibleButton("##buy-tick-all", new Vector2(24, tall) * scale);
#if TEST_COMMANDS
            Qa.TestHook.Press("buy.tick-all", ref clicked, all ? "ticked" : null);
#endif
            var hovered = ImGui.IsItemHovered();
            Widgets.Tick(pen.At(0, (tall - 18) / 2), 18 * scale, all, hovered, tickable.Exists(r => !r.LeftOut));
            Widgets.Outline(pen.At(0, (tall - 18) / 2), pen.At(18, (tall + 18) / 2), 5 * scale);
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.Tooltip(all ? "Leave them all out of this trip." : "Buy them all on this trip.");
            }

            if (clicked)
            {
                LeaveOut(tickable.SelectMany(LinesOf), all);
            }
        }

        Heading(thing, shape.Name, false, BuySort.Name);
        Heading("Amount", shape.Amount - 9, true, BuySort.Amount);
        Heading("Cheapest on", shape.Place, false, BuySort.Place);
        if (shape.Each is { } each)
        {
            Heading("Each", each, true, BuySort.Each);
        }

        if (shape.AtHome is { } home)
        {
            Heading("At home", home, true, BuySort.AtHome, "What one costs on your home world.");
        }

        Heading("Total", shape.Width, true, BuySort.Total);
        ImGui.SetCursorScreenPos(start + new Vector2(0, tall * scale));

        void Heading(string text, float at, bool right, BuySort sort, string? about = null)
        {
            if (DrawSortHeading(pen, $"buy.sort.{sort}", text, at, right, tall, buySort == sort, buyDown, about))
            {
                SortBuyRows(sort);
            }
        }
    }

    private static IEnumerable<(DecorProject? Project, uint ItemId)> LinesOf(BuyRow row) => row.Lines.Select(l => (l.Source.Project, l.Item.ItemId));

    private void DrawBuyRow(BuyRow row, in BuyShape shape)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var id = row.Lines[0].Item.Id;
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(shape.Width, shape.Height) * scale;
        if (shoppingScrollTo is { } to && row.Lines.Any(l => l.Item.Id == to))
        {
            ImGui.SetScrollHereY(0.3f);
            shoppingScrollTo = null;
        }
        else if (!ImGui.IsRectVisible(start, start + size) && !Widgets.IsTyping(AmountId(row.Lines[0].Item)))
        {
            // One whose amount is being typed is still drawn, or the number would be lost.
            ImGui.Dummy(size);
            return;
        }

        // The left end belongs to the tick, the rest opens the row.
        var (toggled, onTick) = (false, false);
        if (row.Buyable)
        {
            ImGui.SetCursorScreenPos(start - new Vector2(6 * scale, 0));
            toggled = ImGui.InvisibleButton($"##buy-tick-{id}", new Vector2(31, shape.Height) * scale);
#if TEST_COMMANDS
            Qa.TestHook.Press($"buy.tick.{row.Name}", ref toggled, row.LeftOut ? null : "ticked");
#endif
            onTick = ImGui.IsItemHovered();
        }

        ImGui.SetCursorScreenPos(start + new Vector2(25 * scale, 0));
        var opened = ImGui.InvisibleButton($"##buy-row-{id}", new Vector2(shape.Width - 25, shape.Height) * scale);
        ImGui.SetItemAllowOverlap();
        var open = row.Lines.Any(l => l.Item.Id == shoppingOpenRow);
#if TEST_COMMANDS
        Qa.TestHook.Press($"buy.row.{row.Name}", ref opened, open ? "open" : null);
#endif
        var hovered = ImGui.IsItemHovered();
        ImGui.OpenPopupOnItemClick($"##buy-menu-{id}", ImGuiPopupFlags.MouseButtonRight);
        var draw = ImGui.GetWindowDrawList();
        var reach = new Vector2(8 * scale, 0);
        if (hovered || onTick)
        {
            draw.AddRectFilled(start - reach, start + size + reach, ImGui.GetColorU32(Theme.WithAlpha(Theme.Surface, 0.6f)), 10 * scale);
        }

        Widgets.Rule(start, size.X);
        Widgets.Outline(start - reach, start + size, 10 * scale);
        var pen = new Lettering(draw, start);
        if (row.Buyable)
        {
            Widgets.Tick(pen.At(0, (shape.Height - 18) / 2), 18 * scale, !row.LeftOut, onTick);
        }

        // An item left out of the trip is dimmed.
        using (ImRaii.PushStyle(ImGuiStyleVar.Alpha, 0.55f, row is { LeftOut: true, Buyable: true }))
        {
            Widgets.PiecePicture(row.Icon, pen.At(shape.PictureAt, (shape.Height - shape.Picture) / 2), shape.Picture * scale);
            if (shape.Narrow)
            {
                DrawBuyNarrow(row, shape, pen);
            }
            else
            {
                DrawBuyWide(row, shape, pen);
            }
        }

        if (onTick)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip(row.LeftOut ? "Left out of this trip. Tick it to buy it." : "Untick it to leave it out of this trip.");
        }
        else if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (OnRow(pen.At(shape.PictureAt, 0), pen.At(shape.PictureAt + shape.Picture, shape.Height)))
            {
                DrawPiecePreview(row.Name, row.Icon, row.Kind);
            }
        }

        if (toggled)
        {
            LeaveOut(LinesOf(row), !row.LeftOut);
        }

        if (opened)
        {
            (shoppingOpenRow, rowRevealed) = (open ? null : id, null);
        }

        DrawBuyRowMenu(row, id);
        ImGui.SetCursorScreenPos(start + new Vector2(0, size.Y));
    }

    // A few words after the name: the quality asked for, and that it's cheaper now.
    private static IEnumerable<(string Text, Vector4 Ink, string? Tip)> NotesOf(BuyRow row)
    {
        if (row.Quality is { } quality)
        {
            yield return (quality, Theme.Muted, AboutQuality);
        }

        if (row.Cheaper is { } cheaper)
        {
            yield return (cheaper, Theme.Good, row.CheaperTip);
        }
    }

    private void DrawBuyWide(BuyRow row, in BuyShape shape, Lettering pen)
    {
        var fonts = plugin.Fonts;
        var dense = shape.Height < 30;
        var tall = shape.Height;
        var (name, body, strong) = dense ? (fonts.NoteStrong, fonts.Note, fonts.NoteStrong) : (fonts.Medium, fonts.Body, fonts.Strong);
        var nameEnd = shape.NameEnd;
        if (row.Place != BuyPlace.Done)
        {
            var amount = DrawBuyAmount(row, pen, body, new(shape.Amount, true, tall / 2, dense ? 21 : 26, buyAmountWide, Theme.Text));
            nameEnd = Math.Min(nameEnd, amount.Start - 12);
        }

        if (shape.Tall)
        {
            DrawBuyNameTall(row, shape, pen, nameEnd);
        }
        else
        {
            DrawBuyName(row, shape, pen, name, nameEnd);
        }

        if (row.Place == BuyPlace.Done)
        {
            pen.Icon(FontAwesomeIcon.Check, shape.Place + 6, tall / 2, 11, Theme.Good);
            pen.Write(fonts.Note, shape.Place + 17, 0, tall, Theme.Good, row.Where);
            return;
        }

        if (row.Total is not { } total)
        {
            // Why the trip doesn't buy it, over the columns it leaves empty.
            var reason = pen.Fit(fonts.Note, row.Where, shape.Width - shape.Place);
            Tell(pen, shape.Place, pen.Write(fonts.Note, shape.Place, 0, tall, Theme.Muted, reason), tall, MoreOf(row, reason == row.Where));
            return;
        }

        // Another currency is blue and named after the total; gil has its coin.
        // Without room for a city's whole name its short one does, and pointing at it says the rest.
        var where = pen.Fit(body, WaysToSay(row), shape.PlaceEnd - shape.Place);
        Tell(pen, shape.Place, pen.Write(body, shape.Place, 0, tall, row.Place == BuyPlace.Merchant ? Theme.Muted : Theme.Text, where), tall, MoreOf(row, where == WhereOf(row)));
        var ink = row.Currency is null ? Theme.Text : CurrencyBlue;
        if (shape.Each is { } each && row.Each is { } one)
        {
            pen.Right(body, each, 0, tall, ink, row.Currency is null ? Priced(pen, body, one, null, 88) : Figure(one));
        }

        if (shape.AtHome is { } home && row.AtHome is { } there)
        {
            pen.Right(body, home, 0, tall, Theme.Muted, Priced(pen, body, there, null, 88));
        }

        pen.Right(strong, shape.Width, 0, tall, ink, Priced(pen, strong, total, row.Currency, shape.Total));
    }

    // The item's name, then a few words about it as long as they fit. What doesn't is said while the pointer is on it.
    private void DrawBuyName(BuyRow row, in BuyShape shape, Lettering pen, IFontHandle font, float end)
    {
        var note = plugin.Fonts.Note;
        var tall = shape.Height;
        var shown = pen.Fit(font, row.Name, end - shape.Name);
        var at = pen.Write(font, shape.Name, 0, tall, Theme.Text, shown);
        List<string> hidden = shown == row.Name ? [] : [row.Name];
        foreach (var (text, colour, tip) in NotesOf(row))
        {
            if (hidden.Count == 0 && at + 8 + pen.Width(note, text) <= end)
            {
                var from = at + 8;
                at = pen.Write(note, from, 0, tall, colour, text);
                Tell(pen, from, at, tall, tip);
            }
            else
            {
                hidden.Add(text);
            }
        }

        if (hidden.Count > 0 && OnRow(pen.At(shape.Name, 0), pen.At(end, tall)))
        {
            Widgets.Tooltip(string.Join('\n', hidden));
        }
    }

    // In a row with more room those words stand under the name, after what sort of item it is.
    private void DrawBuyNameTall(BuyRow row, in BuyShape shape, Lettering pen, float end)
    {
        const float First = 21, Second = 18.9f;
        var fonts = plugin.Fonts;
        var (room, top) = (end - shape.Name, (shape.Height - First - Second) / 2);
        var shown = pen.Fit(fonts.Strong, row.Name, room);
        var to = pen.Write(fonts.Strong, shape.Name, top, First, Theme.Text, shown);
        if (shown != row.Name)
        {
            Tell(pen, shape.Name, to, top + First, row.Name);
        }

        // What sort it is gives way when they don't all fit.
        var notes = NotesOf(row).ToList();
        var words = string.Join(", ", notes.Select(n => n.Text).Prepend(row.Kind).Where(t => t.Length > 0));
        if (row.Kind.Length > 0 && (notes.Count == 0 || pen.Width(fonts.Note, words) <= room))
        {
            notes.Insert(0, (pen.Fit(fonts.Note, row.Kind, room), Theme.Muted, null));
        }

        var at = shape.Name;
        for (var i = 0; i < notes.Count; i++)
        {
            var (text, ink, tip) = notes[i];
            var from = at;
            at = pen.Write(fonts.Note, from, top + First, Second, ink, pen.Fit(fonts.Note, text, end - from));
            if (tip is not null && OnRow(pen.At(from, top + First), pen.At(at, shape.Height)))
            {
                Widgets.Tooltip(tip);
            }

            at = i < notes.Count - 1 ? pen.Write(fonts.Note, at, top + First, Second, Theme.Muted, ", ") : at;
        }
    }

    /// <summary>A small window's row: the name with how many, where it's bought, and the total.</summary>
    private void DrawBuyNarrow(BuyRow row, in BuyShape shape, Lettering pen)
    {
        var fonts = plugin.Fonts;
        var tall = shape.Height;
        var amount = row.Place == BuyPlace.Done ? string.Empty : $"×{Figure(row.Amount)}{(row.Later > 0 ? $" of {Figure(row.Amount + row.Later)}" : string.Empty)}";
        var amountWidth = amount.Length > 0 ? 8 + Math.Max(34, pen.Width(fonts.Body, amount) + 19) : 0;
        var end = shape.Width;
        if (row.Total is { } total)
        {
            end = pen.Right(fonts.Strong, end, 0, tall, row.Currency is null ? Theme.Text : CurrencyBlue, Priced(pen, fonts.Strong, total, row.Currency, shape.Total)) - 10;
        }

        var ink = row.Place == BuyPlace.Done || row.Cheaper is not null ? Theme.Good : Theme.Muted;
        string shown;
        if (shape.TwoLines)
        {
            const float First = 21, Second = 18.9f;
            var top = (tall - First - Second) / 2;
            shown = pen.Fit(fonts.Strong, row.Name, end - shape.Name - amountWidth);
            Amount(pen.Write(fonts.Strong, shape.Name, top, First, Theme.Text, shown) + 8, top + (First / 2));
            var place = row.Place switch
            {
                BuyPlace.Market => $"on {WhereOf(row)}",
                BuyPlace.Merchant => "sold by a merchant",
                BuyPlace.Exchange => $"at {row.Where}",
                _ => row.Where,
            };
            var about = string.Join(", ", new[] { row.Cheaper, place, row.Quality }.OfType<string>());
            var fits = pen.Fit(fonts.Note, about, end - shape.Name);
            var more = string.Join('\n', new[] { row.CheaperTip, MoreOf(row, fits == about) }.OfType<string>());
            Tell(pen, shape.Name, pen.Write(fonts.Note, shape.Name, top + First, Second, ink, fits), tall, more.Length > 0 ? more : null);
        }
        else
        {
            // The place ends where every row's does, before the longest total; a reason has the total's room as well.
            var right = row.Total is null ? shape.Width : Math.Min(end, shape.NameEnd);
            var place = WhereOf(row);
            var fits = pen.Fit(fonts.Note, WaysToSay(row), (right - shape.Name) * (row.Total is null ? 0.6f : 0.4f));
            var left = pen.Right(fonts.Note, right, 0, tall, ink, fits);
            Tell(pen, left, right, tall, MoreOf(row, fits == place));
            shown = pen.Fit(fonts.Strong, row.Name, left - 10 - shape.Name - amountWidth);
            Amount(pen.Write(fonts.Strong, shape.Name, 0, tall, Theme.Text, shown) + 8, tall / 2);
        }

        if (shown != row.Name)
        {
            Tell(pen, shape.Name, shape.Name + pen.Width(fonts.Strong, shown), shape.TwoLines ? tall / 2 : tall, row.Name);
        }

        void Amount(float x, float middle)
        {
            if (row.Place != BuyPlace.Done)
            {
                DrawBuyAmount(row, pen, fonts.Body, new(x, false, middle, 21, 34, Theme.Text, "×"));
            }
        }
    }

    // What there is to say about where an item is bought: the place too, when it was cut short.
    private static string? MoreOf(BuyRow row, bool whole) =>
        whole ? row.About : row.About is null ? WithGil(WhereOf(row)) : $"{WithGil(WhereOf(row))}\n{row.About}";

    private void DrawBuyRowMenu(BuyRow row, Guid id)
    {
        using var popup = Widgets.Popup($"##buy-menu-{id}");
        if (!popup)
        {
            return;
        }

        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(10, 7) * ImGuiHelpers.GlobalScale);
        foreach (var action in ActionsOf(row))
        {
            using var red = ImRaii.PushColor(ImGuiCol.Text, Theme.Lost, action.Deletes);
            if (ImGui.Selectable(action.Words))
            {
                action.Do();
            }
        }
    }

    /// <summary>What can be done with an item, in its menu and under its open row.</summary>
    private List<(string Words, Action Do, bool Deletes)> ActionsOf(BuyRow row)
    {
        List<(string, Action, bool)> actions = [];
        if (row.Cheaper is not null)
        {
            actions.Add(("Use the cheaper price", () => plugin.PriceDrops.UsePrices([.. row.Lines.Select(l => l.Item.Id)]), false));
        }

        if (row.Buyable)
        {
            actions.Add((row.LeftOut ? "Buy it on this trip" : "Leave out of this trip", () => LeaveOut(LinesOf(row), !row.LeftOut), false));
        }

        foreach (var source in row.Lines.Select(l => l.Source).DistinctBy(s => s.Source))
        {
            // A project's quantities are changed on its own page, a list's in the list itself (DalamudQA on PR 39).
            var one = row.Lines.Count == 1;
            if (source.Source.FromDecorate)
            {
                actions.Add((one ? "Change how many in Homes" : $"Change how many in {source.Name}", () => OpenFurnishings(source.Project?.Id), false));
            }
            else if (source.Project is { PlanId: not null } written)
            {
                if (plugin.Supplies.PlanOf(written.Id) is { } use)
                {
                    actions.Add((one ? "Open the plan" : $"Open {source.Name}", () => OpenPlan(use), false));
                }
            }
            else if (!one)
            {
                actions.Add(($"Change how many in {source.Name}", () => OpenShoppingItem(source.Source, row.Lines.First(l => l.Source == source).Item), false));
            }
        }

        if (row.Lines is [{ Source.Source.FromDecorate: false, Source.Project.PlanId: null, Item: var item }])
        {
            actions.Add(("Remove", () => RemoveFromList(item), true));
        }

        return actions;
    }

    private void RemoveFromList(WishlistItem item)
    {
        plugin.Store.Data.Wishlist.Remove(item);
        shoppingOpenRow = null;
        SaveListChange();
    }

    /// <summary>What the rows don't say: balances of other currencies, pieces with retainers, and why no row shows.</summary>
    private void DrawBuyNotes(List<SourceItems> sources, DecorProject? list, int shown)
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (shown == 0)
        {
            ImGuiHelpers.ScaledDummy(22f);
            Widgets.CentredText(Theme.Muted, buyRows.Count > 0 ? "Nothing here matches."
                : sources is [{ Project.PlanId: not null }] ? "Nothing to buy right now. The plan fills this list again for its next stage."
                : list is not null ? "Search for an item above to add it, or use Paste a list."
                : "Nothing left to buy: you have everything for this. Raise a quantity in Homes to shop again.");
            if (buyRows.Count > 0)
            {
                const string all = "Show everything";
                ImGuiHelpers.ScaledDummy(6f);
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ((ImGui.GetContentRegionAvail().X - Widgets.LinkWidth(all)) / 2));
                if (Widgets.LinkText(all))
                {
                    ShowBuyFilter(BuyFilter.All);
                }
            }
        }
        else
        {
            Widgets.Rule(ImGui.GetCursorScreenPos(), ImGui.GetContentRegionAvail().X);
        }

        List<(string Text, Vector4 Ink)> notes = [];
        foreach (var (offer, cost, held) in CurrencyTotals(sources.Where(s => !s.Source.FromDecorate).SelectMany(s => s.Items)))
        {
            // It never spends past the balance. Below the price of one the plan leaves the exchange out, so say that
            // rather than "buys what 0 cover".
            notes.Add(held is not { } have ? ($"This needs {Figure(cost)} {offer.Short}.", Theme.Muted)
                : have >= cost ? ($"This needs {Figure(cost)} {offer.Short}. You have {Figure(have)}.", Theme.Muted)
                : have < offer.Each ? ($"You have {(have <= 0 ? "no" : Figure(have))} {offer.Short}{(have <= 0 ? string.Empty : ", not enough for one")}, so the trip skips what needs them.", Theme.Attention)
                : (ShortBy(have, cost, offer.Short), Theme.Attention));
        }

        if (sources.Where(s => s.Source.FromDecorate).SelectMany(s => s.Items).Sum(i => plugin.Plans.Line(i).Availability.ToRetrieve) is var retrieve && retrieve > 0)
        {
            notes.Add(($"{Figure(retrieve)} more {(retrieve == 1 ? "is" : "are")} with your retainers{(plugin.Configuration.ShoppingCollectFromRetainers && Features.AutomaticShopping ? ": the trip collects them first." : ".")}", Theme.Muted));
        }

        foreach (var (text, ink) in notes)
        {
            ImGui.Dummy(new Vector2(0, 9 * scale));
            using var font = plugin.Fonts.Note.Push();
            Widgets.WrappedText(ink, text);
        }

        ImGui.Dummy(new Vector2(0, 10 * scale));
    }
}
