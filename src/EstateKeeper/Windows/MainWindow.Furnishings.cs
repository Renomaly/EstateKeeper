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
/// A project's furnishings (Renomaly approved the Daylight mock-ups, 2026-12-23): how many it needs, has and still
/// misses, and what the rest costs. The search also adds, a click opens a row, the headings sort, and a row can be
/// dragged onto another project. Prices across worlds and trips are Shopping's; here a row says where the rest comes from.
/// </summary>
internal sealed partial class MainWindow
{
    private static readonly (FurnishingSort Sort, string Name)[] FurnishingSorts =
        [(FurnishingSort.Missing, "Missing"), (FurnishingSort.Name, "Name"), (FurnishingSort.Needed, "Needed"), (FurnishingSort.Owned, "Owned"), (FurnishingSort.Each, "Each"), (FurnishingSort.Cost, "Left to pay")];

    private static readonly (FurnishingFilter Filter, string Name, string Tip)[] FurnishingFilters =
    [
        (FurnishingFilter.All, "All", "Everything in this project."),
        (FurnishingFilter.Missing, "Missing", "Some pieces are still to get."),
        (FurnishingFilter.PartlyOwned, "Partly owned", "You have some of the pieces, and some are still to get."),
        (FurnishingFilter.Complete, "Complete", "You have every piece."),
        (FurnishingFilter.ToRetrieve, "To retrieve", "Some of your pieces are with a retainer or in a storeroom."),
        (FurnishingFilter.Cheaper, "Cheaper", "Cheaper now than the price in your list."),
    ];

    // In the order of FurnishingGrouping.
    private static readonly string[] FurnishingGroups = ["By kind", "By status", "No groups"];

    private string furnishingSearch = string.Empty;
    private FurnishingFilter furnishingFilter;

    // Whether the player turned the sorted column around.
    private bool furnishingTurned;

    // The furnishing whose row is open. Set to bring it into view once: an alert's item, or a new one.
    private Guid? decorOpenRow;
    private Guid? decorScrollTo;

    // Where every row stood when one was opened. They stay there while that row's numbers change, so it doesn't jump away.
    private Dictionary<Guid, (int At, string Section)> furnishingPlaces = [];
    private (Guid Project, FurnishingSort Sort, bool Down, FurnishingGrouping By)? furnishingPlacesFor;

    // The furnishing being dragged from the list toward a project beside it.
    private Guid? draggingItem;

    /// <summary>
    /// Where a row's parts go, at 100% UI scale and counted from the row's left. Figures stand against their right edge,
    /// words start at their left one. A part without a place isn't shown.
    /// </summary>
    private readonly record struct FurnishingShape(bool Narrow, bool TwoLines, float Width, float Height, float Picture, float PictureAt, float Name, float NameEnd, float Needed, float Owned, float Missing, float? Each)
    {
        /// <summary>Gets the shape for the room there is and the player's display option.</summary>
        /// <param name="width">The row's width.</param>
        /// <param name="narrow">Whether the window is a small one.</param>
        public static FurnishingShape For(float width, bool narrow)
        {
            const float Gap = 12, Figure = 72, Price = 84, Total = 106;
            if (narrow)
            {
                var (row, side) = Theme.Display switch { DisplayOption.Immersive => (50f, 36f), DisplayOption.Compact => (42f, 28f), _ => (34f, 22f) };
                return new FurnishingShape(true, row >= 50, width, row, side, 0, side + 10, width - Total, 0, 0, 0, null);
            }

            var (tall, picture) = Theme.Display switch { DisplayOption.Immersive => (42f, 34f), DisplayOption.Compact => (36f, 28f), _ => (28f, 22f) };
            var name = 24 + picture + Gap;

            // What one costs gives way before the names do.
            var each = width - Total - Gap;
            var priced = each - Price - Gap - (3 * Figure) - name >= 200;
            var missing = priced ? each - Price - Gap : each;
            return new FurnishingShape(false, false, width, tall, picture, 24, name, missing - (3 * Figure), missing - (2 * Figure), missing - Figure, missing, priced ? each : null);
        }
    }

    /// <summary>Opens a furnishing's row and brings it into view.</summary>
    private void OpenFurnishingRow(Guid line)
    {
        ShowFurnishings(FurnishingFilter.All);
        decorOpenRow = line;
        decorScrollTo = line;
        furnishingPlacesFor = null;
    }

    /// <summary>Shows the furnishings under one filter, and nothing else that hides any.</summary>
    private void ShowFurnishings(FurnishingFilter filter)
    {
        furnishingFilter = filter;
        furnishingSearch = string.Empty;
    }

    private void DrawFurnishings(DecorProject? project, List<WishlistItem> items, Dictionary<uint, int> owned, ProjectBreakdown breakdown)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var config = plugin.Configuration;
        var sort = (FurnishingSort)Math.Clamp(config.DecorChecklistSort, 0, FurnishingSorts.Length - 1);
        var down = FurnishingRows.StartsDown(sort) != furnishingTurned;
        var by = (FurnishingGrouping)Math.Clamp(config.DecorGrouping, 0, FurnishingGroups.Length - 1);
        var rows = items.ConvertAll(RowOf);

        // A filter goes when its last row does. The search also finds furnishings to add, so it hides rows only when it
        // matches some.
        furnishingFilter = rows.Exists(r => r.Fits(furnishingFilter)) ? furnishingFilter : FurnishingFilter.All;
        var search = rows.Shown(FurnishingFilter.All, furnishingSearch).Any() ? furnishingSearch : string.Empty;
        List<FurnishingRow> shown = [.. rows.Shown(furnishingFilter, search)];
        var sections = ArrangeFurnishings(rows, shown, (project?.Id ?? UnsortedProject, sort, down, by));
        var shape = FurnishingShape.For(ImGui.GetContentRegionAvail().X / scale, SmallPage);
        DrawFurnishingBar(project, items, rows, sort, down, by, shape);
        if (shown.Count > 0 && !shape.Narrow)
        {
            DrawFurnishingHeadings(sort, down, shape);
        }

        var crafting = CraftsOf(project, items);
        var foot = ImGui.GetWindowPos().Y + ImGui.GetWindowHeight() - (items.Count > 0 ? PageFootHeight * scale : 0);
        DrawScroll("##decor-rows", foot, () =>
        {
            DrawHomeHint(project);
            DrawPlacementWarning(project, items);
            for (var i = 0; i < sections.Count; i++)
            {
                if (sections[i].Name.Length > 0)
                {
                    DrawFurnishingSection(sections[i], shape, first: i == 0);
                }

                foreach (var row in sections[i].Rows)
                {
                    DrawFurnishingRow(row, owned, shape);
                    if (row.Item.Id == decorOpenRow)
                    {
                        DrawFurnishingDetails(project, row, shape);
                    }
                }
            }

            DrawFurnishingNotes(project, items, shown.Count, crafting);
        });
        if (items.Count > 0)
        {
            DrawFurnishingFoot(project, items, breakdown, crafting);
        }
    }

    private FurnishingRow RowOf(WishlistItem item)
    {
        var known = plugin.Furniture.Find(item.ItemId);
        var kind = known?.Category is { Length: > 0 } category ? category : item.Outdoor ? "Outdoor furnishings" : "Indoor furnishings";
        var cheaper = IsCheaperNow(item);
        var line = plugin.Plans.LineAlone(item);
        var each = cheaper && item.PriceDrop is { } drop ? MarketRun.WithTax(drop.Price) : line.Each ?? UnitPrice(item);
        return new FurnishingRow(item, line, kind, known?.Icon ?? 0, each, cheaper);
    }

    /// <summary>The price in the list for one piece: the known market price with tax, else the merchant's price.</summary>
    private long? UnitPrice(WishlistItem item) =>
        item.EstimatedPrice > 0 ? (item.PriceWorld is null ? item.EstimatedPrice : MarketRun.WithTax(item.EstimatedPrice))
        : item.ItemId != 0 ? plugin.Sources.GilPrice(item.ItemId)
        : null;

    /// <summary>Sorts and groups what is shown. While a row is open, every row stays where it was when it opened.</summary>
    private List<FurnishingSection> ArrangeFurnishings(List<FurnishingRow> all, List<FurnishingRow> shown, (Guid Project, FurnishingSort Sort, bool Down, FurnishingGrouping By) order)
    {
        if (!all.Exists(r => r.Item.Id == decorOpenRow))
        {
            furnishingPlacesFor = null;
        }
        else if (furnishingPlacesFor == order && all.TrueForAll(r => furnishingPlaces.ContainsKey(r.Item.Id)))
        {
            return [.. shown.OrderBy(r => furnishingPlaces[r.Item.Id].At).GroupBy(r => furnishingPlaces[r.Item.Id].Section).Select(g => new FurnishingSection(g.Key, [.. g]))];
        }
        else
        {
            furnishingPlacesFor = order;
            furnishingPlaces = Arrange(all).SelectMany(s => s.Rows.Select(r => (r.Item.Id, s.Name))).Select((r, i) => (r.Id, Place: (i, r.Name))).ToDictionary(r => r.Id, r => r.Place);
        }

        return Arrange(shown);

        List<FurnishingSection> Arrange(List<FurnishingRow> rows) =>
            FurnishingRows.Grouped(FurnishingRows.Sorted(rows, order.Sort, order.Down), order.By, last: FurnitureCatalog.DyeCategory);
    }

    // A second click on the same column turns it around.
    private void SortFurnishings(FurnishingSort sort)
    {
        var config = plugin.Configuration;
        furnishingTurned = config.DecorChecklistSort == (int)sort && !furnishingTurned;
        config.DecorChecklistSort = (int)sort;
        plugin.SaveConfiguration();
    }

    /// <summary>The search, which also adds, the filters over the rows and what they stand under.</summary>
    private void DrawFurnishingBar(DecorProject? project, List<WishlistItem> items, List<FurnishingRow> rows, FurnishingSort sort, bool down, FurnishingGrouping by, in FurnishingShape shape)
    {
        // Only filters that show some of the rows and hide others.
        var filters = FurnishingFilters.Where(f => f.Filter == FurnishingFilter.All || (rows.Exists(r => r.Fits(f.Filter)) && !rows.TrueForAll(r => r.Fits(f.Filter)))).ToList();
        filters = filters.Count > 1 ? filters : [];
        List<ListChoice> choices = [];
        if (rows.Count > 1)
        {
            choices.Add(new("group", "Groups", FurnishingGroups, (int)by, i =>
            {
                plugin.Configuration.DecorGrouping = i;
                plugin.SaveConfiguration();
            }, Hides: false));
        }

        DrawListBar(
            "decor",
            shape.Width,
            shape.Narrow,
            236,
            width =>
            {
                DrawFurnishingSearch(project, items, width);
#if QA_BUILD
                Qa.QaProbe.MarkItem("decor.search");
#endif
            },
            new([.. filters.Select(f => (f.Name, Figure(rows.Count(r => r.Fits(f.Filter))), f.Tip))], filters.FindIndex(f => f.Filter == furnishingFilter), i => furnishingFilter = filters[i].Filter),
            choices,
            rows.Count > 1 ? new([.. FurnishingSorts.Select(s => s.Name)], Array.FindIndex(FurnishingSorts, s => s.Sort == sort), down, i => SortFurnishings(FurnishingSorts[i].Sort)) : null);
    }

    private void DrawFurnishingSearch(DecorProject? project, List<WishlistItem> items, float width)
    {
        DrawAddSearch(
            "##decor-search",
            "Find or add a furnishing",
            ref furnishingSearch,
            width,
            text => [.. plugin.Furniture.Search(text).Take(10).Select(f => new Found(f.ItemId, f.Icon, f.Name, f.Outdoor ? "outdoor" : "indoor", items.Find(w => w.ItemId == f.ItemId) is { } line ? $"{Figure(line.Quantity)} in this project" : null))],
            "No furnishing has that name.",
            null,
            Take);

        void Take(uint itemId)
        {
            // One that's in the project already opens instead: its row says how many.
            var line = items.Find(w => w.ItemId == itemId);
            if (line is null && plugin.Furniture.Find(itemId) is { } found)
            {
                var data = plugin.Store.Data;
                line = new WishlistItem
                {
                    ItemId = found.ItemId,
                    Name = found.Name,
                    Outdoor = found.Outdoor,
                    ProjectId = project?.Id,
                    GoalId = project is null ? data.Budgets.FirstOrDefault()?.Id : project.GoalId,
                };
                data.Wishlist.Add(line);
                SaveListChange();
            }

            if (line is not null)
            {
                OpenFurnishingRow(line.Id);
            }
        }
    }

    private void DrawFurnishingHeadings(FurnishingSort sort, bool down, in FurnishingShape shape)
    {
        var tall = shape.Height < 30 ? 22f : 26f;
        var start = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        Heading("Furnishing", shape.Name, false, FurnishingSort.Name);
        Heading("Needed", shape.Needed, true, FurnishingSort.Needed);
        Heading("Owned", shape.Owned, true, FurnishingSort.Owned);
        Heading("Missing", shape.Missing, true, FurnishingSort.Missing);
        if (shape.Each is { } each)
        {
            Heading("Each", each, true, FurnishingSort.Each);
        }

        Heading("Left to pay", shape.Width, true, FurnishingSort.Cost);
        ImGui.SetCursorScreenPos(start + new Vector2(0, tall * ImGuiHelpers.GlobalScale));

        void Heading(string text, float at, bool right, FurnishingSort by)
        {
            if (DrawSortHeading(pen, $"decor.sort.{by}", text, at, right, tall, sort == by, down))
            {
                SortFurnishings(by);
            }
        }
    }

    /// <summary>The name of a group of rows, with how many of its pieces are still to get.</summary>
    private void DrawFurnishingSection(FurnishingSection section, in FurnishingShape shape, bool first)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var above = first ? 0 : shape.Height < 30 ? 4 : 9;
        var start = ImGui.GetCursorScreenPos();
        if (first)
        {
            Widgets.Rule(start, shape.Width * scale);
        }

        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        var end = pen.Write(plugin.Fonts.NoteStrong, 0, above, 27, Theme.Pale, section.Name);
        var missing = section.Missing;
        var count = $"{Figure(section.Rows.Count)} furnishing{(section.Rows.Count == 1 ? string.Empty : "s")}";
        pen.Write(plugin.Fonts.Note, end + 9, above, 27, Theme.Muted, missing > 0 ? $"{count}, {Figure(missing)} missing" : count);
        ImGui.Dummy(new Vector2(shape.Width, above + 27) * scale);
    }

    /// <summary>Gets what there is to do or to know about a furnishing in a few words, when its numbers don't say it all.</summary>
    private static List<(string Words, Vector4 Ink)> NotesOf(FurnishingRow row)
    {
        List<(string, Vector4)> notes = [];
        if (row.Cheaper)
        {
            notes.Add((CheaperTag(row.Item), Theme.Good));
        }

        if (row.Have.InFlight > 0)
        {
            notes.Add(($"{Figure(row.Have.InFlight)} being bought", Theme.Accent));
        }

        if (row.Have.ToRetrieve > 0)
        {
            notes.Add(($"{Figure(row.Have.ToRetrieve)} to retrieve", Theme.Of(Meanings.Away)));
        }

        if (row.NotSold)
        {
            notes.Add(("not sold", Theme.Muted));
        }

        return notes;
    }

    private void DrawFurnishingRow(FurnishingRow row, Dictionary<uint, int> owned, in FurnishingShape shape)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var item = row.Item;
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(shape.Width, shape.Height) * scale;
        if (decorScrollTo == item.Id)
        {
            ImGui.SetScrollHereY(0.3f);
            decorScrollTo = null;
        }
        else if (!ImGui.IsRectVisible(start, start + size))
        {
            ImGui.Dummy(size);
            return;
        }

        var clicked = ImGui.InvisibleButton($"##decor-row-{item.Id}", size);
        var open = decorOpenRow == item.Id;
#if QA_BUILD
        Qa.QaProbe.MarkItem($"decor.row.{item.Name}", open ? "open" : null);
#endif
        var hovered = ImGui.IsItemHovered();
        if (listBeside && ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 6 * scale))
        {
            draggingItem = item.Id;
        }

        ImGui.OpenPopupOnItemClick($"##decor-menu-{item.Id}", ImGuiPopupFlags.MouseButtonRight);
        var draw = ImGui.GetWindowDrawList();
        var reach = new Vector2(8 * scale, 0);
        if (hovered)
        {
            draw.AddRectFilled(start - reach, start + size + reach, ImGui.GetColorU32(Theme.WithAlpha(Theme.Surface, 0.6f)), 10 * scale);
        }

        Widgets.Rule(start, size.X);
        Widgets.Outline(start - reach, start + size, 10 * scale);
        var pen = new Lettering(draw, start);
        if (!shape.Narrow)
        {
            pen.Icon(open ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight, 5, shape.Height / 2, 10, open || hovered ? Theme.Text : Theme.Middle);
        }

        Widgets.PiecePicture(row.Icon, pen.At(shape.PictureAt, (shape.Height - shape.Picture) / 2), shape.Picture * scale);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        // What a part of the row says when it's pointed at. Nothing while a row is dragged.
        var tips = draggingItem is null;
        if (shape.Narrow)
        {
            DrawFurnishingNarrow(row, owned, shape, pen, tips);
        }
        else
        {
            DrawFurnishingWide(row, owned, shape, pen, tips);
        }

        if (hovered && tips && OnRow(pen.At(shape.PictureAt, 0), pen.At(shape.PictureAt + shape.Picture, shape.Height)))
        {
            DrawPiecePreview(item.Name, row.Icon, row.Kind);
        }

        if (draggingItem == item.Id)
        {
            DrawDragged(item.Name);
        }
        else if (clicked)
        {
            decorOpenRow = open ? null : item.Id;
        }

        DrawFurnishingMenu(row);
        ImGui.SetCursorScreenPos(start + new Vector2(0, size.Y));
    }

    // The name of what is being dragged, beside the mouse.
    private void DrawDragged(string name)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetForegroundDrawList();
        var pen = new Lettering(draw, ImGui.GetMousePos() + (new Vector2(14, 10) * scale));
        var width = pen.Width(plugin.Fonts.Medium, name) + 24;
        draw.AddRectFilled(pen.At(0, 0), pen.At(width, 28), ImGui.GetColorU32(Theme.Surface2), 14 * scale);
        draw.AddRect(pen.At(0, 0), pen.At(width, 28), ImGui.GetColorU32(Theme.Accent), 14 * scale, ImDrawFlags.None, 1.5f * scale);
        pen.Write(plugin.Fonts.Medium, 12, 0, 28, Theme.Text, name);
    }

    private void DrawFurnishingWide(FurnishingRow row, Dictionary<uint, int> owned, in FurnishingShape shape, Lettering pen, bool tips)
    {
        var fonts = plugin.Fonts;
        var have = row.Have;
        var tall = shape.Height;
        var dense = tall < 30;
        var (name, body, strong) = dense ? (fonts.NoteStrong, fonts.Note, fonts.NoteStrong) : (fonts.Medium, fonts.Body, fonts.Strong);
        var done = have.Missing == 0;

        // The name, then the notes there's room for.
        var shown = pen.Fit(name, row.Item.Name, shape.NameEnd - shape.Name);
        var end = pen.Write(name, shape.Name, 0, tall, done ? Theme.Muted : Theme.Text, shown);
        List<string> hidden = shown == row.Item.Name ? [] : [row.Item.Name];
        foreach (var (text, ink) in NotesOf(row))
        {
            if (hidden.Count == 0 && end + 9 + pen.Width(fonts.Note, text) <= shape.NameEnd)
            {
                end = pen.Write(fonts.Note, end + 9, 0, tall, ink, text);
            }
            else
            {
                hidden.Add(Capitalised(text));
            }
        }

        hidden.AddRange(AboutNotes(row, owned));
        if (tips && hidden.Count > 0)
        {
            Tell(pen, shape.Name, shape.NameEnd, tall, string.Join('\n', hidden));
        }

        pen.Right(body, shape.Needed, 0, tall, done ? Theme.Muted : Theme.Text, Figure(have.Required));
        pen.Right(body, shape.Owned, 0, tall, done || have.Counted == 0 ? Theme.Muted : Theme.Text, Figure(have.Counted));
        if (done)
        {
            pen.Icon(FontAwesomeIcon.Check, shape.Missing - 6, tall / 2, 12, Theme.Good);
            Tell(pen, shape.Missing - 30, shape.Missing, tall, tips ? "You have every piece." : null);
        }
        else
        {
            pen.Right(strong, shape.Missing, 0, tall, Theme.Text, Figure(have.Missing));
        }

        var ink2 = row.Cheaper ? Theme.Good : Theme.Text;
        if (shape.Each is { } one && row.Each is { } price && !done)
        {
            var left = pen.Right(body, one, 0, tall, ink2, Priced(pen, body, price, null, 84));
            Tell(pen, left, one, tall, tips ? AboutPrice(row) : null);
        }

        if (row.Cost is { } cost)
        {
            pen.Right(strong, shape.Width, 0, tall, Theme.Text, Priced(pen, strong, cost, null, 106));
        }
        else if (!done)
        {
            var left = pen.Right(fonts.Note, shape.Width, 0, tall, Theme.Muted, "no gil price");
            Tell(pen, left, shape.Width, tall, tips ? "Nobody sells it for gil that EstateKeeper knows of. Open the row for other ways to get it." : null);
        }
    }

    /// <summary>A small window's row: the name with how many, what's missing under it, and what that costs.</summary>
    private void DrawFurnishingNarrow(FurnishingRow row, Dictionary<uint, int> owned, in FurnishingShape shape, Lettering pen, bool tips)
    {
        var fonts = plugin.Fonts;
        var tall = shape.Height;
        var have = row.Have;
        var done = have.Missing == 0;
        var ink = done ? Theme.Muted : Theme.Text;
        var amount = $"×{Figure(have.Required)}";
        var end = row.Cost is { } cost ? pen.Right(fonts.Strong, shape.Width, 0, tall, Theme.Text, Priced(pen, fonts.Strong, cost, null, 106)) - 10 : shape.Width;

        // What's missing, then what there is to know about it, in its colour.
        List<(string Text, Vector4 Ink)> about = [done ? ("Complete", Theme.Good) : ($"{Figure(have.Missing)} missing", Theme.Muted), .. NotesOf(row)];

        string shown;
        if (shape.TwoLines)
        {
            const float First = 21, Second = 18.9f;
            var top = (tall - First - Second) / 2;
            shown = pen.Fit(fonts.Strong, row.Item.Name, end - shape.Name - 8 - pen.Width(fonts.Body, amount));
            pen.Write(fonts.Body, pen.Write(fonts.Strong, shape.Name, top, First, ink, shown) + 8, top, First, Theme.Muted, amount);
            var x = shape.Name;
            for (var i = 0; i < about.Count; i++)
            {
                var text = i < about.Count - 1 ? about[i].Text + "," : about[i].Text;
                if (x + pen.Width(fonts.Note, text) > end && i > 0)
                {
                    break;
                }

                x = pen.Write(fonts.Note, x, top + First, Second, about[i].Ink, pen.Fit(fonts.Note, text, end - x)) + 5;
            }
        }
        else
        {
            // One line has room for one thing to know: the last, which says what there is to do.
            var x = end;
            if (about.Count > 0)
            {
                var (text, colour) = about[^1];
                x = pen.Right(fonts.Note, Math.Min(end, row.Cost is null ? shape.Width : shape.NameEnd), 0, tall, colour, text) - 10;
            }

            shown = pen.Fit(fonts.Strong, row.Item.Name, x - shape.Name - 8 - pen.Width(fonts.Body, amount));
            pen.Write(fonts.Body, pen.Write(fonts.Strong, shape.Name, 0, tall, ink, shown) + 8, 0, tall, Theme.Muted, amount);
        }

        if (tips)
        {
            List<string> more = [.. shown == row.Item.Name ? Enumerable.Empty<string>() : [row.Item.Name], .. AboutNotes(row, owned)];
            Tell(pen, shape.Name, end, tall, more.Count > 0 ? string.Join('\n', more) : null);
        }
    }

    // What a row's notes mean, and the pieces the player has too many.
    private static IEnumerable<string> AboutNotes(FurnishingRow row, Dictionary<uint, int> owned)
    {
        if (row.Cheaper)
        {
            yield return CheaperTip(row.Item);
        }

        if (row.Have.ToRetrieve > 0)
        {
            yield return "Those with a retainer or in a storeroom count as yours. Take them out before you decorate.";
        }

        if (row.NotSold)
        {
            yield return "No market board, merchant or exchange sells it, and nobody can craft it.";
        }

        if (DecorProjects.Surplus(row.Item, owned, row.Have.AlreadyDyed) is > 0 and var spare)
        {
            yield return $"You own {Figure(spare)} more than this project needs.";
        }
    }

    private string AboutPrice(FurnishingRow row)
    {
        var item = row.Item;
        if (row.Cheaper && UnitPrice(item) is { } listed)
        {
            return $"{CheaperTip(item)}\nWhat's left to pay still counts {Figure(listed)} gil each, the price in your list.";
        }

        List<Fulfilment> bought = [.. row.Line.Lines.Where(l => l.Kind is SourceKind.Merchant or SourceKind.Market)];
        return bought.Count > 1 || bought.Exists(l => l.Listings.Select(x => x.Unit).Distinct().Count() > 1) ? $"On average, from {string.Join(", ", bought.Select(l => l.Where).Distinct())}."
            : bought is [{ Kind: SourceKind.Merchant } merchant] ? $"{merchant.Where} sells it."
            : item.EstimatedPrice > 0 && item.PriceWorld is { Length: > 0 } ? MarketTip(item)
            : item.EstimatedPrice > 0 ? "The price in your list."
            : "A merchant's price.";
    }

    private void DrawFurnishingMenu(FurnishingRow row)
    {
        using var popup = Widgets.Popup($"##decor-menu-{row.Item.Id}");
        if (!popup)
        {
            return;
        }

        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(10, 7) * ImGuiHelpers.GlobalScale);
        foreach (var action in ActionsOf(row))
        {
            using var red = ImRaii.PushColor(ImGuiCol.Text, Theme.Bad, action.Deletes);
            if (ImGui.Selectable(action.Words))
            {
                action.Do();
            }
        }
    }

    /// <summary>What stands under the rows: why none show, the materials for what is crafted, and what counts as owned.</summary>
    private void DrawFurnishingNotes(DecorProject? project, List<WishlistItem> items, int shown, CraftPlan crafting)
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (shown == 0)
        {
            ImGuiHelpers.ScaledDummy(22f);
            Widgets.CentredText(Theme.Muted, items.Count > 0 ? "Nothing here matches."
                : project is null ? "Search for a furnishing above to add it. This is the place for wishes that aren't in a project."
                : "Search for a furnishing above to add it, or import a Re:MakePlace layout as a new project.");
            if (items.Count == 0)
            {
                return;
            }

            const string all = "Show everything";
            ImGuiHelpers.ScaledDummy(6f);
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ((ImGui.GetContentRegionAvail().X - Widgets.LinkWidth(all)) / 2));
            if (Widgets.LinkText(all))
            {
                ShowFurnishings(FurnishingFilter.All);
            }
        }
        else
        {
            Widgets.Rule(ImGui.GetCursorScreenPos(), ImGui.GetContentRegionAvail().X);
        }

        DrawCraftingFold(crafting);
        ImGui.Dummy(new Vector2(0, 9 * scale));
        using (plugin.Fonts.Note.Push())
        {
            Widgets.WrappedText(Theme.Muted, "Owned is what EstateKeeper has seen in your houses, storerooms, bags and retainers, or what you set in a row.");
        }

        ImGui.Dummy(new Vector2(0, 10 * scale));
    }

    /// <summary>What the project still costs, with the way to Shopping: Decorate says what is needed, Shopping gets it.</summary>
    private void DrawFurnishingFoot(DecorProject? project, List<WishlistItem> items, ProjectBreakdown b, CraftPlan crafting)
    {
        // The project's own figure, the same as in the list beside it (Renomaly, 2026-12-16).
        var gil = items.Sum(plugin.WishCost);
        List<string> without = [];
        if (b.Unpriced > 0)
        {
            without.Add($"{Figure(b.Unpriced)} without a price yet");
        }

        if (b.NotSold > 0)
        {
            without.Add($"{Figure(b.NotSold)} nobody sells");
        }

        // How old the prices are: the oldest among the pieces still to buy.
        var oldest = items.Where(i => plugin.Plans.LineAlone(i).Availability.Missing > 0).Min(i => i.PriceFetchedAt);
        var old = oldest is { } from && DateTimeOffset.UtcNow - from > TimeSpan.FromDays(1) ? "Prices are over a day old." : null;
        var first = b.Missing > 0 ? $"{Figure(b.Missing)} piece{(b.Missing == 1 ? string.Empty : "s")} to get{(without.Count > 0 ? "," : string.Empty)}"
            : b.Required > 0 ? "Nothing left to get" : string.Empty;
        var second = without.Count > 0 ? string.Join(", ", without) : plugin.Prices.IsFetching ? "Fetching prices" : old ?? string.Empty;
        var tip = $"Every missing piece that has a price in gil, at the cheapest EstateKeeper knows, with the market's 5% tax. Pieces you craft or pay for with another currency aren't in it.{(without.Count > 0 ? $"\n{Capitalised(string.Join(", ", without))}." : string.Empty)}{(old is null ? string.Empty : $"\n{old}")}\nShopping shows what a trip would cost.";
        var shop = new WindowFrame.Button(
            "shop",
            b.Missing > 0 ? $"Shop for {Figure(b.Missing)}" : "Shop",
            () => OpenShoppingSource(ShoppingSource.Of(project), 0),
            b.Missing > 0 ? "Opens this project in Shopping: prices across your region, a trip plan and its route." : "There's nothing left to get.",
            FontAwesomeIcon.ShoppingCart,
            Main: true,
            On: b.Missing > 0);
        if (crafting.Final.Count > 0 && ArtisanLoaded())
        {
            DrawPageFoot("decorate", Figure(gil) + Lettering.Coin, first, second, tip, new("copy-artisan", "Copy for Artisan", () => ImGui.OpenPopup("##artisan"), "Makes a crafting list of what this project still needs that Artisan can import."), shop);
        }
        else
        {
            DrawPageFoot("decorate", Figure(gil) + Lettering.Coin, first, second, tip, shop);
        }

        DrawArtisanPopup(crafting);
    }
}
