using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// The rows a project's furnishings have on every step: a click opens one, a right click brings up its menu, the pointer a
/// larger picture, and it can be dragged onto another project.
/// </summary>
internal sealed partial class MainWindow
{
    // The open project's furnishings, worked out twice a second and after every change.
    private (long At, (long Plans, Guid Project, int Items) Of, ProjectPieces Pieces)? projectPieces;

    // The furnishing whose row is open, and which of its rows: a step can have one for each place it's in.
    private Guid? decorOpenRow;
    private string decorOpenAt = string.Empty;

    // Set to bring a row into view once: an alert's item, or a new one.
    private Guid? decorScrollTo;

    // The furnishing being dragged from the list toward a project beside it.
    private Guid? draggingItem;

    // The row the pointer rests on, since when, and the last frame it did.
    private (Guid Item, double Since, int Frame) resting;

    /// <summary>A project's furnishings.</summary>
    /// <param name="Rows">Every one as a row, whatever step its pieces are at.</param>
    /// <param name="ToShop">How many pieces a trip would buy.</param>
    /// <param name="Questions">What only the player can settle.</param>
    /// <param name="From">The retainers and storerooms that have some of its pieces.</param>
    /// <param name="Others">How many more other characters' retainers have, which don't count.</param>
    private sealed record ProjectPieces(List<FurnishingRow> Rows, int ToShop, IReadOnlyList<ReviewGroup> Questions, IReadOnlyList<RetrievalPlace> From, int Others)
    {
        /// <summary>Gets the row of a furnishing.</summary>
        public FurnishingRow? Of(uint itemId) => Rows.Find(r => r.Item.ItemId == itemId);
    }

    /// <summary>The measures of a row, at 100% UI scale.</summary>
    private readonly record struct PieceShape(float Width, float Height, float Picture, bool Narrow)
    {
        private const float TwoLines = 42;

        /// <summary>Gets where its words begin.</summary>
        public float Name => Picture + 12;

        /// <summary>Gets whether it's one of a few rows that have more room.</summary>
        public bool Tall => !Narrow && Height >= TallRow;

        /// <summary>Gets whether it's low enough for the small letters.</summary>
        public bool Dense => Height < 30;

        /// <summary>Gets whether its note stands under the name.</summary>
        public bool Stacked => Tall || (Narrow && Height >= TwoLines);

        /// <summary>Gets the shape for the room there is and the player's display option.</summary>
        /// <param name="width">The row's width.</param>
        /// <param name="narrow">Whether the window is a small one.</param>
        /// <param name="tall">Whether there are so few rows that each has more room (HasTallRows).</param>
        public static PieceShape For(float width, bool narrow, bool tall)
        {
            var (height, picture) = (Theme.Display, narrow) switch
            {
                _ when tall => (TallRow, TallPicture),
                (DisplayOption.Immersive, true) => (50f, 36f),
                (DisplayOption.Immersive, false) => (42f, 34f),
                (DisplayOption.Compact, true) => (42f, 28f),
                (DisplayOption.Compact, false) => (36f, 28f),
                (_, true) => (34f, 22f),
                _ => (28f, 22f),
            };
            return new PieceShape(width, height, picture, narrow);
        }
    }

    /// <summary>How a row is while it's drawn.</summary>
    /// <param name="Open">Whether its card is open.</param>
    /// <param name="Hovered">Whether the pointer is on it.</param>
    /// <param name="Tips">Whether what's in it may say more: nothing does while a row is dragged.</param>
    private readonly record struct RowLook(bool Open, bool Hovered, bool Tips);

    /// <summary>Works out the furnishings of a project.</summary>
    private ProjectPieces PiecesOf(DecorProject? project, List<WishlistItem> items)
    {
        var now = Environment.TickCount64;
        var of = (plugin.Plans.Generation, project?.Id ?? UnsortedProject, items.Count);
        if (projectPieces is { } last && last.Of == of && now - last.At < StockAgainMs)
        {
            return last.Pieces;
        }

        var rows = items.ConvertAll(i => RowOf(project, i));
        var lines = RetrievalLinesOf(project, items);
        var pieces = new ProjectPieces(
            rows,
            items.Sum(ToShopFor),
            ReviewRows.Of(rows.Where(r => r.Item.ItemId != 0).Select(r => (r.Item.ItemId, r.Item.Name, r.Have)), plugin.Store.Data.DecorReservations, project?.Id),
            Retrieval.ByPlace(lines),
            plugin.Configuration.DecorCountOtherCharacters ? 0 : Retrieval.OtherCharacters(lines));
        projectPieces = (now, of, pieces);
        return pieces;

        // What the next trip buys of it.
        int ToShopFor(WishlistItem item)
        {
            var line = plugin.Plans.LineAlone(item);
            return LeftOutOf(project, item.ItemId) ? 0 : Math.Min(PiecesToBuy(project, item, line), TripAmount.Of(item, line.Availability) ?? int.MaxValue);
        }
    }

    private FurnishingRow RowOf(DecorProject? project, WishlistItem item)
    {
        var known = plugin.Furniture.Find(item.ItemId);
        var kind = known?.Category is { Length: > 0 } category ? category : item.Outdoor ? "Outdoor furnishings" : "Indoor furnishings";
        var sold = known?.Marketable == true || (plugin.Sources.GilPrice(item.ItemId) is not null && plugin.Sources.MerchantLockedBy(item.ItemId) is null);
        return new FurnishingRow(
            item,
            plugin.Plans.LineAlone(item),
            kind,
            known?.Icon ?? 0,
            plugin.Plans.PriceToBuy(item) ?? UnitPrice(item),
            plugin.Prices.CraftPrice(item.ItemId),
            Sold: sold,
            HasRecipe: plugin.Sources.Recipe(item.ItemId) is not null,
            Cheaper: IsCheaperNow(item),
            LeftOut: item.ItemId != 0 && LeftOutOf(project, item.ItemId));
    }

    /// <summary>The price in the list for one piece: the known market price with tax, else the merchant's price.</summary>
    private long? UnitPrice(WishlistItem item) =>
        item.EstimatedPrice > 0 ? (item.PriceWorld is null ? item.EstimatedPrice : MarketRun.WithTax(item.EstimatedPrice))
        : item.ItemId != 0 ? plugin.Sources.GilPrice(item.ItemId)
        : null;

    /// <summary>Draws a furnishing's row, and its card under it while it's open.</summary>
    /// <param name="project">The project, or null for the furnishings that aren't in one.</param>
    /// <param name="row">The furnishing.</param>
    /// <param name="shape">The row's measures.</param>
    /// <param name="mark">What DalamudQA calls it, before the furnishing's name.</param>
    /// <param name="at">Which of the furnishing's rows it is, where a step can have several.</param>
    /// <param name="draw">
    /// Draws what is in it, and returns where the name ends: up to there the pointer brings up the picture, unless the card is
    /// open and shows it already.
    /// </param>
    private void DrawPieceRow(DecorProject? project, FurnishingRow row, in PieceShape shape, string mark, string at, Func<Lettering, RowLook, float> draw)
    {
        DrawPieceLine(project, row, shape, mark, at, draw);
        if (RowIsOpen(row.Item, at))
        {
            DrawFurnishingDetails(project, row, shape.Width, shape.Height, shape.Narrow);
        }
    }

    private bool RowIsOpen(WishlistItem item, string at) => decorOpenRow == item.Id && decorOpenAt == at;

    private void DrawPieceLine(DecorProject? project, FurnishingRow row, in PieceShape shape, string mark, string at, Func<Lettering, RowLook, float> draw)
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

        using var id = ImRaii.PushId($"{item.Id}-{at}");
        var open = RowIsOpen(item, at);
        var clicked = ImGui.InvisibleButton("##row", size);
        ImGui.SetItemAllowOverlap();
#if TEST_COMMANDS
        Qa.TestHook.Press($"{mark}.{item.Name}", ref clicked, open ? "open" : null);
#endif
        var hovered = ImGui.IsItemHovered();
        if (listBeside && ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 6 * scale))
        {
            draggingItem = item.Id;
        }

        ImGui.OpenPopupOnItemClick("##menu", ImGuiPopupFlags.MouseButtonRight);
        if (hovered)
        {
            Widgets.LightRow(start, start + size);
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        // The open row and its card are one piece, and the row after them has a line again.
        if (!open)
        {
            Widgets.Rule(start, size.X);
        }

        Widgets.Outline(start - new Vector2(8 * scale, 0), start + size, 10 * scale);
        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        var tips = hovered && draggingItem is null;
        var named = draw(pen, new RowLook(open, hovered, tips));
        if (tips && !open && OnRow(pen.At(0, 0), pen.At(named, shape.Height)) && Rests(item.Id))
        {
            DrawPiecePreview(item.Name, row.Icon, AboutKind(row), AboutOwned(item.ItemId));
        }

        if (draggingItem == item.Id)
        {
            DrawDragged(item.Name);
        }
        else if (clicked)
        {
            (decorOpenRow, decorOpenAt, rowRevealed) = (open ? null : item.Id, at, null);
        }

        DrawFurnishingMenu(project, row);
        ImGui.SetCursorScreenPos(start + new Vector2(0, size.Y));
    }

    /// <summary>What most steps say about a furnishing: its name, how many pieces, and a few words after them.</summary>
    /// <param name="pen">Writes on the row.</param>
    /// <param name="shape">The row's measures.</param>
    /// <param name="row">The furnishing.</param>
    /// <param name="amount">How many pieces of it are at this step.</param>
    /// <param name="note">The words after them. Without any, a row with more room says what kind of furnishing it is.</param>
    /// <param name="tips">Whether to say more while the pointer is on it.</param>
    /// <returns>Where the name ends.</returns>
    private float DrawPiece(Lettering pen, in PieceShape shape, FurnishingRow row, string amount, string note, bool tips) =>
        DrawPiece(pen, shape, row.Icon, row.Item.Name, amount, shape.Tall && note.Length == 0 ? AboutKind(row) : note, null, tips);

    private float DrawPiece(Lettering pen, in PieceShape shape, uint icon, string name, string amount, string note, string? tip, bool tips)
    {
        const float After = 12;
        var fonts = plugin.Fonts;
        var (strong, body) = shape.Dense ? (fonts.NoteStrong, fonts.Note) : (fonts.Medium, fonts.Body);
        Widgets.PiecePicture(icon, pen.At(0, (shape.Height - shape.Picture) / 2), shape.Picture * ImGuiHelpers.GlobalScale);

        // The note stands after them, or under them where the row has two lines.
        var under = shape.Stacked && note.Length > 0;
        var (top, line) = under ? ((shape.Height - 39.9f) / 2, 21f) : (0f, shape.Height);
        var room = shape.Width - shape.Name - After - pen.Width(body, amount);
        var beside = under || note.Length == 0 ? string.Empty : pen.Fit(fonts.Note, note, Math.Max(room * 0.35f, room - After - pen.Width(strong, name)));
        var shown = pen.Fit(strong, name, room - (beside.Length > 0 ? After + pen.Width(fonts.Note, beside) : 0));
        var end = pen.Write(body, pen.Write(strong, shape.Name, top, line, Theme.Text, shown) + After, top, line, Theme.Muted, amount);
        if (under)
        {
            beside = pen.Fit(fonts.Note, note, shape.Width - shape.Name);
            pen.Write(fonts.Note, shape.Name, top + line, 18.9f, Theme.Muted, beside);
        }
        else if (beside.Length > 0)
        {
            var to = pen.Stand(fonts.Note, end + After, pen.Foot(body, line), Theme.Muted, beside);
            Tell(pen, end + After, to, shape.Height, tips && (tip is not null || beside != note) ? string.Join('\n', new[] { beside == note ? null : note, tip }.OfType<string>()) : null);
        }

        return end;
    }

    // Whether the pointer has rested on a row for a moment, so pictures don't flash by while it only passes.
    private bool Rests(Guid item)
    {
        var (frame, now) = (ImGui.GetFrameCount(), ImGui.GetTime());
        resting = (item, resting.Item == item && resting.Frame >= frame - 1 ? resting.Since : now, frame);
        return now - resting.Since >= 0.35;
    }

    private static string AboutKind(FurnishingRow row) =>
        row.Kind is FurnitureCatalog.DyeCategory or FurnitureCatalog.FixtureCategory || row.Kind.EndsWith(" furnishings", StringComparison.Ordinal) ? row.Kind
        : $"{row.Kind}, {(row.Item.Outdoor ? "outdoor" : "indoor")}";

    /// <summary>Says how many of an item the player owns, and how many of those they carry, or null when they have none.</summary>
    private string? AboutOwned(uint itemId)
    {
        var places = FurnishingInventory.Where(plugin.Store.Data.Furnishings, itemId);
        var owned = places.Sum(p => p.Count);
        var bags = places.Where(p => p.Stock.Place == StockPlace.Bags && p.Stock.CharacterId == LoggedInCharacter).Sum(p => p.Count);
        return owned == 0 ? null : $"You own {Figure(owned)}{(bags == 0 ? string.Empty : bags < owned ? $", {Figure(bags)} in your bags" : ", in your bags")}";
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

    private void DrawFurnishingMenu(DecorProject? project, FurnishingRow row)
    {
        using var popup = Widgets.Popup("##menu");
        if (!popup)
        {
            return;
        }

        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(10, 7) * ImGuiHelpers.GlobalScale);
        foreach (var action in ActionsOf(project, row, menu: true))
        {
            using var red = ImRaii.PushColor(ImGuiCol.Text, Theme.Lost, action.Deletes);
            if (ImGui.Selectable(action.Words))
            {
                action.Do();
            }
        }
    }
}
