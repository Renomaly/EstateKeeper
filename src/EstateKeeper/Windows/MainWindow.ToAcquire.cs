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
/// To acquire: the furnishings a project is missing (Renomaly approved the Homes mock-ups, 2026-12-23), whether they're
/// bought or crafted, how many and what they cost. The search and the choices beside it leave rows out, the headings sort, a
/// click opens a row, and a row can be dragged onto another project. Prices across worlds and trips are Shopping's.
/// </summary>
internal sealed partial class MainWindow
{
    private static readonly (FurnishingSort Sort, string Name)[] FurnishingSorts =
        [(FurnishingSort.Total, "Total"), (FurnishingSort.Name, "Name"), (FurnishingSort.Way, "Get it by"), (FurnishingSort.Amount, "Amount"), (FurnishingSort.Each, "Each")];

    // The tabs over the list. "Other" stands for every way but the first two.
    private static readonly (GetBy? Way, string Name, string Tip)[] FurnishingWays =
    [
        (null, "All", "Everything you don't have yet."),
        (GetBy.Buy, "Buy", "What you buy for gil."),
        (GetBy.Craft, "Craft", "What you craft."),
        (GetBy.Exchange, "Other", "What costs another currency, and what nobody sells."),
    ];

    private string furnishingSearch = string.Empty;
    private FurnishingFilter furnishingFilter;

    // Whether the player turned the sorted column around.
    private bool furnishingTurned;

    // Where every row stood when one was opened. They stay there while that row's numbers change, so it doesn't jump away.
    private Dictionary<Guid, int> furnishingPlaces = [];
    private (Guid Project, FurnishingSort Sort, bool Down)? furnishingPlacesFor;

    /// <summary>
    /// Where a row's parts go, at 100% UI scale and counted from the row's left. Figures stand against their right edge,
    /// words start at their left one. A part without a place isn't shown.
    /// </summary>
    private readonly record struct FurnishingShape(bool Narrow, float Width, float Height, float Picture, float PictureAt, float Name, float NameEnd, float Way, float Amount, float? Each)
    {
        // The room for the figures, with the gap before each.
        public const float Gap = 12, EachWide = 104, TotalWide = 124, NarrowTotal = 98;

        /// <summary>Gets whether the row is low enough for the small letters.</summary>
        public bool Dense => !Narrow && Height < 30;

        /// <summary>Gets whether it's one of a few rows that have more room.</summary>
        public bool Tall => !Narrow && Height >= TallRow;

        /// <summary>Gets whether the switch in it is the smaller one.</summary>
        public bool SmallSwitch => Narrow || Height < 40;

        /// <summary>Gets the shape for the room there is and the player's display option.</summary>
        /// <param name="width">The row's width.</param>
        /// <param name="narrow">Whether the window is a small one.</param>
        /// <param name="tall">Whether there are so few rows that each has more room (HasTallRows).</param>
        public static FurnishingShape For(float width, bool narrow, bool tall)
        {
            if (narrow)
            {
                var (row, side) = Theme.Display switch { DisplayOption.Immersive => (50f, 36f), DisplayOption.Compact => (42f, 28f), _ => (34f, 22f) };
                return new FurnishingShape(true, width, row, side, 0, side + 10, 0, width - NarrowTotal - 10, 0, null);
            }

            const float WayWide = 116, AmountWide = 56;
            var (height, picture, at) = Theme.Display switch
            {
                _ when tall => (TallRow, TallPicture, 26f),
                DisplayOption.Immersive => (42f, 34f, 26f),
                DisplayOption.Compact => (36f, 28f, 24f),
                _ => (28f, 22f, 24f),
            };
            var name = at + picture + Gap;

            // What one costs gives way before the names do.
            var each = width - TotalWide - Gap;
            var way = each - AmountWide - Gap - WayWide;
            var priced = way - EachWide - Gap - Gap - name >= 200;
            way -= priced ? EachWide + Gap : 0;
            return new FurnishingShape(false, width, height, picture, at, name, way - Gap, way, way + WayWide + Gap + AmountWide, priced ? each : null);
        }
    }

    /// <summary>Opens a furnishing's row and brings it into view.</summary>
    private void OpenFurnishingRow(Guid line)
    {
        ShowFurnishings(default);
        (decorOpenRow, decorOpenAt, decorScrollTo, furnishingPlacesFor) = (line, string.Empty, line, null);
    }

    /// <summary>Shows the missing furnishings under one filter, and nothing else that hides any.</summary>
    private void ShowFurnishings(FurnishingFilter filter) => (furnishingFilter, furnishingSearch) = (filter, string.Empty);

    private void DrawToAcquire(DecorProject? project, List<WishlistItem> items)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var pieces = PiecesOf(project, items);

        // The open row stays when its last piece is there, or it would go while the player still counts.
        var rows = pieces.Rows.FindAll(r => r.Amount > 0 || r.Item.Id == decorOpenRow);
        SettleFilter(rows);
        var sort = plugin.Configuration.MissingSort;
        sort = Array.Exists(FurnishingSorts, s => s.Sort == sort) ? sort : FurnishingSort.Total;
        var down = FurnishingRows.StartsDown(sort) != furnishingTurned;
        List<FurnishingRow> shown = [.. InOrder(rows, (project?.Id ?? UnsortedProject, sort, down)).Shown(furnishingFilter with { Search = furnishingSearch })];
        var crafts = CraftsOf(project, items);
        var width = ImGui.GetContentRegionAvail().X / scale;
        if (rows.Count > 0)
        {
            DrawFurnishingBar(rows, sort, down, width);
        }

        // Under the rows stands the way to the materials, when there's something to craft.
        const float Headings = 26, Under = 48;
        var shape = FurnishingShape.For(width, SmallPage, HasTallRows(rows.Count, RoomBelow() - Headings - (crafts.Final.Count > 0 ? Under : 10) - PageFootHeight));
        if (shown.Count > 0 && !shape.Narrow)
        {
            DrawFurnishingHeadings(sort, down, shape);
        }

        var foot = ImGui.GetWindowPos().Y + ImGui.GetWindowHeight() - (rows.Count > 0 ? PageFootHeight * scale : 0);
        DrawScroll("##decor-rows", foot, () =>
        {
            DrawHomeHint(project);
            DrawPlacementWarning(project, items);
            foreach (var row in shown)
            {
                DrawFurnishingRow(project, row, shape);
            }

            if (rows.Count == 0)
            {
                DrawEmptyProject(project);
            }
            else if (shown.Count == 0)
            {
                DrawNothingMatches(project);
            }

            // The materials are for everything that is crafted, so they show only under all of it.
            if (shown.Pieces(GetBy.Craft) == rows.Pieces(GetBy.Craft))
            {
                DrawCraftingFold(crafts);
            }

            ImGui.Dummy(new Vector2(0, 10 * scale));
        });
        if (rows.Count > 0)
        {
            DrawFurnishingFoot(project, rows, shown, pieces.ToShop, crafts);
        }
    }

    // A choice goes with the last furnishing it shows. Otherwise the list stays empty for a choice that isn't offered anymore.
    private void SettleFilter(List<FurnishingRow> rows)
    {
        bool Any(FurnishingFilter filter) => rows.Exists(r => r.Fits(filter));
        var (_, way, kind, floor, cheaper) = furnishingFilter;
        furnishingFilter = new FurnishingFilter(
            Way: Any(new(Way: way)) ? way : null,
            Kind: Any(new(Kind: kind)) ? kind : null,
            Floor: Any(new(Floor: floor)) ? floor : null,
            Cheaper: cheaper && Any(new(Cheaper: true)));
    }

    /// <summary>Sorts the rows. While one is open, every row stays where it was when that one opened.</summary>
    private List<FurnishingRow> InOrder(List<FurnishingRow> rows, (Guid Project, FurnishingSort Sort, bool Down) order)
    {
        if (!rows.Exists(r => r.Item.Id == decorOpenRow))
        {
            furnishingPlacesFor = null;
            return FurnishingRows.Sorted(rows, order.Sort, order.Down);
        }

        if (furnishingPlacesFor != order || !rows.TrueForAll(r => furnishingPlaces.ContainsKey(r.Item.Id)))
        {
            furnishingPlacesFor = order;
            furnishingPlaces = FurnishingRows.Sorted(rows, order.Sort, order.Down).Select((r, i) => (r.Item.Id, At: i)).ToDictionary(r => r.Id, r => r.At);
        }

        return [.. rows.OrderBy(r => furnishingPlaces[r.Item.Id])];
    }

    // A second click on the same column turns it around.
    private void SortFurnishings(FurnishingSort sort)
    {
        var config = plugin.Configuration;
        furnishingTurned = config.MissingSort == sort && !furnishingTurned;
        config.MissingSort = sort;
        plugin.SaveConfigurationSoon();
    }

    /// <summary>The search, the ways to get the pieces with how many each has, and the choices of kind and floor.</summary>
    private void DrawFurnishingBar(List<FurnishingRow> rows, FurnishingSort sort, bool down, float wide)
    {
        // With one way for all of them there's nothing to choose. The counts follow the search and the other choices.
        var ways = FurnishingWays.Where(w => w.Way is null || rows.Exists(r => r.Fits(new(Way: w.Way)))).ToList();
        var found = rows.FindAll(r => r.Fits(furnishingFilter with { Search = furnishingSearch, Way = null }));
        var tabs = ways.Count > 2
            ? new ListTabs([.. ways.Select(w => (w.Name, Figure(found.Pieces(w.Way)), w.Tip))], ways.FindIndex(w => w.Way == furnishingFilter.Way), i => furnishingFilter = furnishingFilter with { Way = ways[i].Way })
            : new ListTabs([], 0, _ => { });

        List<ListChoice> choices = [];
        List<(string Name, FurnishingFilter Filter)> kinds =
        [
            ("All kinds", default),
            .. rows.Exists(r => r.Cheaper) ? [("Cheaper now", new FurnishingFilter(Cheaper: true))] : Array.Empty<(string, FurnishingFilter)>(),
            .. FurnishingRows.Kinds(rows, last: FurnitureCatalog.DyeCategory).Select(k => (k, new FurnishingFilter(Kind: k))),
        ];
        if (kinds.Count > 2)
        {
            var chosen = kinds.FindIndex(k => k.Filter.Kind == furnishingFilter.Kind && k.Filter.Cheaper == furnishingFilter.Cheaper);
            choices.Add(new("kind", "Kind", [.. kinds.Select(k => k.Name)], Math.Max(0, chosen), i => furnishingFilter = furnishingFilter with { Kind = kinds[i].Filter.Kind, Cheaper = kinds[i].Filter.Cheaper }));
        }

        List<HouseFloor?> floors = [null, .. FurnishingRows.Floors(rows).Select(f => (HouseFloor?)f)];
        if (floors.Count > 2)
        {
            choices.Add(new("floor", "Floor", [.. floors.Select(f => f is { } one ? FurnishingRows.NameOf(one) : floors.Count > 3 ? "All floors" : "Both floors")], floors.IndexOf(furnishingFilter.Floor), i => furnishingFilter = furnishingFilter with { Floor = floors[i] }));
        }

        DrawListBar(
            "decor",
            wide,
            SmallPage,
            224,
            width => DrawFindField("decor", "Search furnishings", ref furnishingSearch, width),
            tabs,
            choices,
            new([.. FurnishingSorts.Select(s => s.Name)], Array.FindIndex(FurnishingSorts, s => s.Sort == sort), down, i => SortFurnishings(FurnishingSorts[i].Sort)));
    }

    private void DrawFurnishingHeadings(FurnishingSort sort, bool down, in FurnishingShape shape)
    {
        var tall = shape.Dense ? 22f : 26f;
        var start = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        Heading("Furnishing", shape.Name, false, FurnishingSort.Name);
        Heading("Get it by", shape.Way, false, FurnishingSort.Way);
        Heading("Amount", shape.Amount, true, FurnishingSort.Amount);
        if (shape.Each is { } each)
        {
            Heading("Each", each, true, FurnishingSort.Each);
        }

        Heading("Total", shape.Width, true, FurnishingSort.Total);
        ImGui.SetCursorScreenPos(start + new Vector2(0, tall * ImGuiHelpers.GlobalScale));

        void Heading(string text, float at, bool right, FurnishingSort by)
        {
            if (DrawSortHeading(pen, $"decor.sort.{by}", text, at, right, tall, sort == by, down))
            {
                SortFurnishings(by);
            }
        }
    }

    private void DrawFurnishingRow(DecorProject? project, FurnishingRow row, FurnishingShape shape) =>
        DrawPieceRow(project, row, new PieceShape(shape.Width, shape.Height, shape.Picture, shape.Narrow), "decor.row", string.Empty, (pen, look) =>
        {
            Widgets.PiecePicture(row.Icon, pen.At(shape.PictureAt, (shape.Height - shape.Picture) / 2), shape.Picture * ImGuiHelpers.GlobalScale);
            return shape.Narrow ? DrawFurnishingNarrow(project, row, shape, pen, look.Tips) : DrawFurnishingWide(project, row, shape, pen, look);
        });

    /// <summary>A larger window's row. Returns where its name ends: up to there the pointer brings up the larger picture.</summary>
    private float DrawFurnishingWide(DecorProject? project, FurnishingRow row, in FurnishingShape shape, Lettering pen, RowLook look)
    {
        var fonts = plugin.Fonts;
        var (open, hovered, tips) = look;
        var tall = shape.Height;
        var (name, body, strong) = shape.Dense ? (fonts.NoteStrong, fonts.Note, fonts.NoteStrong) : (open ? fonts.Strong : fonts.Medium, fonts.Body, fonts.Strong);
        pen.Icon(open ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight, 5, tall / 2, shape.Dense ? 9 : 11, open || hovered ? Theme.Text : Theme.Middle);

        // The most telling note there's room for stands after the name, or under it where the row has two lines.
        const float First = 21, Second = 18.9f;
        var room = shape.NameEnd - shape.Name;
        var (top, line) = shape.Tall ? ((tall - First - Second) / 2, First) : (0f, tall);
        var end = pen.Write(name, shape.Name, top, line, Theme.Text, pen.Fit(name, row.Item.Name, room));
        if (shape.Tall)
        {
            var under = NoteFor(row, pen, room) ?? new RowNote(pen.Fit(fonts.Note, AboutKind(row), room));
            var to = pen.Write(fonts.Note, shape.Name, top + First, Second, under.Good ? Theme.Good : Theme.Muted, under.Words);
            if (tips && under.Tip is not null && OnRow(pen.At(shape.Name, top + First), pen.At(to, tall)))
            {
                Widgets.Tooltip(under.Tip);
            }

            end = Math.Max(end, to);
        }
        else if (NoteFor(row, pen, room - (end - shape.Name) - 10) is { } note)
        {
            var to = pen.Stand(fonts.Note, end + 10, pen.Foot(name, tall), note.Good ? Theme.Good : Theme.Muted, note.Words);
            if (tips && note.Tip is not null)
            {
                Tell(pen, end + 10, to, tall, note.Tip);
            }
        }

        DrawWay(project, row, pen, shape.Way, tall / 2, shape.SmallSwitch, right: false);
        pen.Right(body, shape.Amount, 0, tall, Theme.Text, Figure(row.Amount));
        if (shape.Each is { } one && row.Each is { } price)
        {
            var from = pen.Right(body, one, 0, tall, Theme.Muted, Priced(pen, body, price, null, FurnishingShape.EachWide));
            Tell(pen, from, one, tall, tips ? AboutPrice(row) : null);
        }

        DrawFurnishingTotal(row, pen, strong, shape.Width, tall, FurnishingShape.TotalWide, tips);
        return end;
    }

    /// <summary>A small window's row: the name with how many, what there is to know under it, and what they cost.</summary>
    private float DrawFurnishingNarrow(DecorProject? project, FurnishingRow row, in FurnishingShape shape, Lettering pen, bool tips)
    {
        var fonts = plugin.Fonts;
        var tall = shape.Height;
        var twoLines = tall >= 50;
        var amount = $"×{Figure(row.Amount)}";
        DrawFurnishingTotal(row, pen, fonts.Strong, shape.Width, tall, FurnishingShape.NarrowTotal, tips);
        var end = DrawWay(project, row, pen, shape.Way, tall / 2, small: true, right: true) - 10;
        var name = twoLines ? fonts.Strong : fonts.Medium;
        var shown = pen.Fit(name, row.Item.Name, end - shape.Name - 7 - pen.Width(fonts.Body, amount));
        if (!twoLines)
        {
            return pen.Write(fonts.Body, pen.Write(name, shape.Name, 0, tall, Theme.Text, shown) + 7, 0, tall, Theme.Muted, amount);
        }

        const float First = 21, Second = 18.9f;
        var top = (tall - First - Second) / 2;
        var to = pen.Write(fonts.Body, pen.Write(name, shape.Name, top, First, Theme.Text, shown) + 7, top, First, Theme.Muted, amount);
        var note = NoteFor(row, pen, end - shape.Name) ?? (row.Each is { } each ? new RowNote($"{Figure(each)}{Lettering.Coin} each") : new RowNote(row.Kind));
        return Math.Max(to, pen.Write(fonts.Note, shape.Name, top + First, Second, note.Good ? Theme.Good : Theme.Muted, pen.Fit(fonts.Note, note.Words, end - shape.Name)));
    }

    /// <summary>Gets the most telling note about a furnishing that fits.</summary>
    private RowNote? NoteFor(FurnishingRow row, Lettering pen, float room)
    {
        foreach (var note in row.Notes(DateTimeOffset.UtcNow, TimeZoneInfo.Local))
        {
            foreach (var words in new[] { note.Words, note.Brief })
            {
                if (words is not null && pen.Width(plugin.Fonts.Note, words) <= room)
                {
                    return note with { Words = words, Tip = note.Good ? CheaperTip(row.Item) : note.Tip is { } tip ? WithGil(tip) : null };
                }
            }
        }

        return null;
    }

    /// <summary>What the missing ones cost together, or why that isn't known.</summary>
    private void DrawFurnishingTotal(FurnishingRow row, Lettering pen, Dalamud.Interface.ManagedFontAtlas.IFontHandle font, float end, float tall, float room, bool tips)
    {
        var note = plugin.Fonts.Note;
        if (row.Amount == 0)
        {
            pen.Right(note, end, 0, tall, Theme.Good, "none missing");
        }
        else if (row.Total is { } total)
        {
            var from = pen.Right(font, end, 0, tall, Theme.Text, Priced(pen, font, total, null, room));
            Tell(pen, from, end, tall, tips ? AboutPrice(row) : null);
        }
        else
        {
            var why = row.NoTotal;
            var from = pen.Right(note, end, 0, tall, Theme.Muted, pen.Fit(note, why.Words, room));
            Tell(pen, from, end, tall, tips ? why.Tip : null);
        }
    }

    /// <summary>
    /// How the pieces are got: a switch where the player can choose, else a quiet word. Both words of the switch are as wide
    /// as when they're chosen, so nothing moves.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="row">The furnishing.</param>
    /// <param name="pen">Writes on the row.</param>
    /// <param name="at">Where it starts, or where it ends.</param>
    /// <param name="middle">The row's middle.</param>
    /// <param name="small">Whether it's the smaller switch.</param>
    /// <param name="right">Whether <paramref name="at"/> is its end.</param>
    /// <returns>Where it starts.</returns>
    private float DrawWay(DecorProject? project, FurnishingRow row, Lettering pen, float at, float middle, bool small, bool right)
    {
        const float Edge = 2;
        var fonts = plugin.Fonts;
        var (tall, pad) = small ? (24.5f, 9f) : (28.5f, 11f);
        if (!row.CanChoose)
        {
            var word = FurnishingRows.NameOf(row.Way);
            var from = right ? at - pen.Width(fonts.Note, word) : at + pad;
            pen.Write(fonts.Note, from, middle - (tall / 2), tall, Theme.Muted, word);
            return from;
        }

        (string Words, bool Craft)[] ways = [("Buy", false), ("Craft", true)];
        var wide = (Edge * 2) + ways.Sum(w => pen.Width(fonts.NoteStrong, w.Words) + (pad * 2));
        var start = right ? at - wide : at;
        var (scale, draw) = (ImGuiHelpers.GlobalScale, ImGui.GetWindowDrawList());
        draw.AddRectFilled(pen.At(start, middle - (tall / 2)), pen.At(start + wide, middle + (tall / 2)), ImGui.GetColorU32(Theme.Surface), 14 * scale);
        var x = start + Edge;
        foreach (var (words, craft) in ways)
        {
            var part = pen.Width(fonts.NoteStrong, words) + (pad * 2);
            var (from, to) = (pen.At(x, middle - (tall / 2) + Edge), pen.At(x + part, middle + (tall / 2) - Edge));
            var chosen = craft == (row.Way == GetBy.Craft);
            ImGui.SetCursorScreenPos(from);
            var clicked = ImGui.InvisibleButton($"##way-{words}-{row.Item.Id}", to - from);
#if TEST_COMMANDS
            Qa.TestHook.Press($"decor.{(craft ? "craft" : "buy")}.{row.Item.Name}", ref clicked, chosen);
#endif
            var hovered = ImGui.IsItemHovered();
            Widgets.Outline(from, to, 12 * scale);
            if (chosen)
            {
                draw.AddRectFilled(from, to, ImGui.GetColorU32(Theme.Plain), 12 * scale);
            }

            var font = chosen ? fonts.NoteStrong : fonts.Note;
            pen.Write(font, x + ((part - pen.Width(font, words)) / 2), middle - (tall / 2), tall, chosen ? Theme.OnAccent : hovered ? Theme.Pale : Theme.Text, words);
            if (hovered)
            {
                Widgets.Tooltip(AboutWay(row, craft));
            }

            if (clicked && !chosen)
            {
                ChooseWay(project, [row], craft);
            }

            x += part;
        }

        return start;
    }

    // What one piece costs each way.
    private static string AboutWay(FurnishingRow row, bool craft) => craft
        ? row.ToCraft is { } made ? $"The materials for one cost {Figure(made)} gil." : "Some of its materials have no price yet."
        : row.ToBuy is { } bought ? $"One costs {Figure(bought)} gil." : "It has no price yet.";

    private string AboutPrice(FurnishingRow row)
    {
        var item = row.Item;
        if (row.Way == GetBy.Craft)
        {
            return "What the materials cost on the market board, with its 5% tax. Your bags may hold some of them already.";
        }

        List<Fulfilment> bought = [.. row.Line.Lines.Where(l => l.Kind is SourceKind.Merchant or SourceKind.Market)];
        return bought.Count > 1 || bought.Exists(l => l.Listings.Select(x => x.Unit).Distinct().Count() > 1) ? $"On average, from {string.Join(", ", bought.Select(l => l.Where).Distinct())}."
            : row.Cheaper ? CheaperTip(item)
            : bought is [{ Kind: SourceKind.Merchant } merchant] ? $"{merchant.Where} sells it."
            : item.EstimatedPrice > 0 && item.PriceWorld is { Length: > 0 } ? MarketTip(item)
            : item.EstimatedPrice > 0 ? "The price in your list."
            : "The cheapest EstateKeeper knows, with the market's 5% tax.";
    }

    /// <summary>What an empty project shows: the two ways to fill it.</summary>
    private void DrawEmptyProject(DecorProject? project)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.Dummy(new Vector2(0, 6 * scale));
        using (plugin.Fonts.Body.Push())
        {
            Widgets.WrappedText(Theme.Muted, project is null
                ? "This is the place for furnishings you'd like that aren't in a project."
                : "Nothing's in it yet. Pick furnishings from everything in the game, or import a Re:MakePlace layout.");
        }

        ImGui.Dummy(new Vector2(0, 12 * scale));
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(10, 8) * scale);
        var browse = Widgets.PrimaryButton("Browse furnishings", icon: FontAwesomeIcon.Couch);
#if TEST_COMMANDS
        Qa.TestHook.Press("decor.browse", ref browse);
#endif
        if (browse)
        {
            OpenBrowse(project);
        }

        if (project is null)
        {
            return;
        }

        ImGui.SameLine();
        var import = Widgets.Button("Import a layout");
#if TEST_COMMANDS
        Qa.TestHook.Press("decor.import-layout", ref import);
#endif
        if (import)
        {
            importAsked = true;
        }
    }

    private void DrawNothingMatches(DecorProject? project)
    {
        const string All = "Show everything";
        var scale = ImGuiHelpers.GlobalScale;
        var search = furnishingSearch.Trim();
        ImGui.Dummy(new Vector2(0, 22 * scale));
        Widgets.CentredText(Theme.Muted, "Nothing here matches.");
        ImGui.Dummy(new Vector2(0, 6 * scale));
        if (Centred(All))
        {
            ShowFurnishings(default);
        }

        // It may be a furnishing the project doesn't have yet.
        if (search.Length > 0)
        {
            ImGui.Dummy(new Vector2(0, 4 * scale));
            if (Centred($"Find \"{(search.Length > 30 ? search[..30] + "…" : search)}\" in Browse furnishings"))
            {
                OpenBrowse(project, search);
            }
        }

        static bool Centred(string words)
        {
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, (ImGui.GetContentRegionAvail().X - Widgets.LinkWidth(words)) / 2));
            return Widgets.LinkText(words);
        }
    }

    /// <summary>
    /// What the rows above come to, split into what is bought and what is crafted, with the way to Shopping: Homes says what
    /// is needed, Shopping gets it.
    /// </summary>
    private void DrawFurnishingFoot(DecorProject? project, List<FurnishingRow> rows, List<FurnishingRow> shown, int toShop, CraftPlan crafts)
    {
        // A row can have pieces to buy and others for tokens: each tab counts its own.
        var way = furnishingFilter.Way;
        var pieces = shown.Pieces(way);
        int Got(GetBy by) => way is null || way == by ? shown.Pieces(by) : 0;
        var (bought, crafted, other) = (Got(GetBy.Buy), Got(GetBy.Craft), Got(GetBy.Exchange));
        List<(string Words, string Amount)> parts = [];
        if (bought > 0)
        {
            parts.Add(($"{Figure(bought)} to buy", crafted > 0 ? Figure(shown.Gil(GetBy.Buy)) + Lettering.Coin : string.Empty));
        }

        if (crafted > 0)
        {
            parts.Add(($"{Figure(crafted)} to craft", bought > 0 ? Figure(shown.Gil(GetBy.Craft)) + Lettering.Coin : string.Empty));
        }

        if (other > 0 && parts.Count < 2)
        {
            parts.Add(($"{Figure(other)} another way", string.Empty));
        }

        // The one thing there is to know about the prices.
        var unpriced = shown.Unpriced();
        var oldest = shown.Where(r => r.Way == GetBy.Buy && r.Total is not null).Min(r => r.Item.PriceFetchedAt);
        var state = plugin.Prices.IsFetching ? "fetching prices"
            : unpriced > 0 ? $"{Figure(unpriced)} without a price"
            : oldest is { } from && DateTimeOffset.UtcNow - from > TimeSpan.FromDays(1) ? "prices over a day old"
            : null;
        var some = shown.Count > 0 && shown.Count < rows.Count;
        var label = string.Join(", ", new[] { some ? $"Total of these {Figure(pieces)}" : $"Total remaining, {Figure(pieces)} piece{(pieces == 1 ? string.Empty : "s")}", state }.OfType<string>());
        var total = new PageTotal(
            Figure(shown.Gil(way)) + Lettering.Coin,
            parts.ElementAtOrDefault(0) is { Words: not null } first ? first : (string.Empty, string.Empty),
            parts.ElementAtOrDefault(1) is { Words: not null } second ? second : (string.Empty, string.Empty),
            label,
            $"What you buy at the cheapest prices EstateKeeper knows, and the materials for what you craft, with the market's 5% tax.{(unpriced > 0 ? $"\n{Figure(unpriced)} without a price yet {(unpriced == 1 ? "isn't" : "aren't")} in it." : string.Empty)}\nShopping shows what a trip would cost.");
        var shop = new WindowFrame.Button(
            "shop",
            toShop > 0 ? $"Shop for {Figure(toShop)}" : "Shop",
            () => OpenShoppingSource(ShoppingSource.Of(project), 1),
            toShop > 0 ? "Opens the trip plan for this project in Shopping: where to go, what to buy there and what it costs." : "There's nothing here to buy for gil.",
            FontAwesomeIcon.ShoppingCart,
            Main: true,
            On: toShop > 0);
        if (crafts.Final.Count > 0 && ArtisanLoaded())
        {
            DrawPageFoot("decorate", total, new("copy-artisan", "Copy for Artisan", () => ImGui.OpenPopup("##artisan"), "Makes a crafting list that Artisan can import, with everything set to Craft."), shop);
        }
        else
        {
            DrawPageFoot("decorate", total, shop);
        }

        DrawArtisanPopup(crafts);
    }
}
