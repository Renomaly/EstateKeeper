using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// Browse furnishings (Renomaly approved the Homes mock-ups, 2026-12-23): every furnishing in the game as a tile with its
/// picture and what it costs, for players with and without a home. A piece goes into the project that's chosen at the top.
/// </summary>
internal sealed partial class MainWindow
{
    // Every yard furnishing is one kind here: the game has several for them, with names like those of the indoor ones.
    private const string OutdoorKind = "Outdoor";
    private const string BrowseMenu = "##browse-menu";

    // Kinds that come after all others. Dyes only show when they're asked for.
    private static readonly string[] LastKinds = [OutdoorKind, FurnitureCatalog.FixtureCategory, FurnitureCatalog.DyeCategory];

    private string browseSearch = string.Empty;
    private BrowseFilter browseFilter;

    // The project new furnishings go into, or null for the one that was opened last.
    private Guid? browseInto;

    // Every furnishing, for the character whose quests open some of the merchants.
    private (ulong Character, List<BrowsePiece> Pieces, List<string> Kinds)? browseAll;
    private (BrowseFilter Of, long Stock, List<BrowsePiece> Pieces)? browseShown;
    private readonly BrowsePrices browsePrices;

    // Set to go back to the first tile once.
    private bool browseToTop;

    // The furnishing whose menu is open, here or in everything the player owns, and how many of it to add.
    private (uint Item, int Count) pieceMenu;

    /// <summary>The measures of the tiles, at 100% UI scale.</summary>
    /// <param name="Width">How wide the page is.</param>
    /// <param name="Narrow">Whether the window is a small one.</param>
    /// <param name="Roomy">Whether the tiles have the large words and gaps.</param>
    /// <param name="Columns">How many stand beside each other.</param>
    /// <param name="Wide">How wide one is.</param>
    /// <param name="Band">How tall the ground behind the picture is.</param>
    private readonly record struct BrowseShape(float Width, bool Narrow, bool Roomy, int Columns, float Wide, float Band)
    {
        /// <summary>Gets the room between two tiles.</summary>
        public float Gap => GapOf(Roomy);

        /// <summary>Gets how tall a tile is.</summary>
        public float Tall => Band + (Roomy ? 61 : 53);

        /// <summary>Gets the shape for the room there is and the player's display option.</summary>
        /// <param name="width">How wide the page is.</param>
        /// <param name="narrow">Whether the window is a small one.</param>
        public static BrowseShape For(float width, bool narrow)
        {
            // A tile in a small window still has room for a price.
            const float Least = 118;
            var (band, unit, few) = (Theme.Display, narrow) switch
            {
                (DisplayOption.Immersive, false) => (104f, 210f, 3),
                (DisplayOption.Compact, false) => (84f, 168f, 3),
                (_, false) => (66f, 138f, 3),
                (DisplayOption.Immersive, true) => (84f, 0f, 3),
                (DisplayOption.Compact, true) => (76f, 0f, 4),
                _ => (62f, 0f, 5),
            };
            var roomy = !narrow && Theme.Display == DisplayOption.Immersive;
            var gap = GapOf(roomy);
            var columns = narrow ? Math.Clamp((int)((width + gap) / (Least + gap)), 1, few) : Math.Max(few, (int)((width + 14) / unit));
            return new BrowseShape(width, narrow, roomy, columns, (width - (gap * (columns - 1))) / columns, band);
        }

        private static float GapOf(bool roomy) => roomy ? 14 : 9;
    }

    /// <summary>Opens Browse furnishings, to add to a project or to the furnishings that aren't in one.</summary>
    private void OpenBrowse(DecorProject? project, string search = "")
    {
        (browseInto, browseSearch, browseFilter, browseToTop) = (project?.Id ?? UnsortedProject, search, default, true);
        OpenPage(MainTab.Browse);
    }

    // The project new furnishings go into, or null for the unsorted wishlist.
    private DecorProject? BrowseProject()
    {
        var id = browseInto ?? (homeRestored ? openProject : plugin.Configuration.DecorLastProject);
        return plugin.Store.Data.DecorProjects.Find(p => p.Id == id && !p.IsShoppingList);
    }

    private void DrawBrowse()
    {
        if (!plugin.CatalogsReady)
        {
            ImGuiHelpers.ScaledDummy(22f);
            Widgets.CentredText(Theme.Muted, "Reading the game's furnishings…");
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var (all, kinds) = EveryPiece();
        var owned = CurrentStock().Counts;
        var shape = BrowseShape.For(ImGui.GetContentRegionAvail().X / scale, SmallPage);
        DrawBrowseBar(kinds, shape);
        var pieces = PiecesShown(all, owned);
        DrawScroll("##browse-tiles", ImGui.GetWindowPos().Y + ImGui.GetWindowHeight(), () =>
        {
            if (browseToTop)
            {
                ImGui.SetScrollY(0);
                browseToTop = false;
            }

            if (pieces.Count == 0)
            {
                DrawNothingToBrowse();
                return;
            }

            DrawTiles(pieces, owned, shape);
        });
        DrawUndo();
    }

    private (List<BrowsePiece> Pieces, List<string> Kinds) EveryPiece()
    {
        if (browseAll is not { } known || known.Character != LoggedInCharacter)
        {
            List<BrowsePiece> pieces = [.. plugin.Furniture.All.Select(f =>
            {
                var gil = plugin.Sources.GilPrice(f.ItemId);
                var locked = gil is not null && plugin.Sources.MerchantLockedBy(f.ItemId) is not null;
                return new BrowsePiece(
                    f.ItemId,
                    f.Name,
                    f.Icon,
                    KindOf(f),
                    f.Marketable,
                    plugin.Sources.Recipe(f.ItemId) is not null,
                    locked ? null : gil,
                    plugin.Sources.SpecialCost(f.ItemId) ?? (locked ? "sold after a quest" : null));
            })];
            browseAll = known = (LoggedInCharacter, pieces, BrowseRows.Kinds(pieces.Select(p => p.Kind), plugin.Furniture.Kinds, LastKinds));
            browseShown = null;
        }

        return (known.Pieces, known.Kinds);
    }

    private static string KindOf(FurnitureCatalog.Furnishing piece) => piece.Outdoor && piece.Category != FurnitureCatalog.FixtureCategory ? OutdoorKind : piece.Category;

    private List<BrowsePiece> PiecesShown(List<BrowsePiece> all, IReadOnlyDictionary<uint, int> owned)
    {
        var asked = browseFilter with { Search = browseSearch.Trim() };
        var seen = asked.Owned ? stock.At : 0;
        if (browseShown is not { } known || known.Of != asked || known.Stock != seen)
        {
            browseToTop |= browseShown is { } before && before.Of != asked;
            browseShown = known = (asked, seen, BrowseRows.Shown(all, asked, [FurnitureCatalog.DyeCategory], owned.ContainsKey));
        }

        return known.Pieces;
    }

    /// <summary>What a search or the ticks left nothing of.</summary>
    private void DrawNothingToBrowse()
    {
        const string All = "Show everything";
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.Dummy(new Vector2(0, 26 * scale));
        Widgets.CentredText(Theme.Muted, browseFilter.Owned ? "You own nothing that matches." : "No furnishing matches.");
        ImGui.Dummy(new Vector2(0, 6 * scale));
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, (ImGui.GetContentRegionAvail().X - Widgets.LinkWidth(All)) / 2));
        if (Widgets.LinkText(All))
        {
            (browseSearch, browseFilter) = (string.Empty, new BrowseFilter(ByName: browseFilter.ByName));
        }
    }

    /// <summary>The tiles. Only the rows in view are drawn, and only their prices are looked up.</summary>
    private void DrawTiles(List<BrowsePiece> pieces, IReadOnlyDictionary<uint, int> owned, in BrowseShape shape)
    {
        // The first row stands a little lower, for the edge around the tile that's pointed at.
        const float Above = 3, Below = 16;
        var scale = ImGuiHelpers.GlobalScale;
        var start = ImGui.GetCursorScreenPos();
        var pitch = (shape.Tall + shape.Gap) * scale;
        var rows = (pieces.Count + shape.Columns - 1) / shape.Columns;
        var top = ImGui.GetScrollY() - (Above * scale);
        var first = Math.Clamp((int)(top / pitch), 0, rows - 1);
        var last = Math.Clamp((int)((top + ImGui.GetWindowHeight()) / pitch), 0, rows - 1);
        List<uint> seen = [];
        BrowsePiece? pointedAt = null;
        var pointedAtBox = (Min: Vector2.Zero, Max: Vector2.Zero);
        for (var i = first * shape.Columns; i < Math.Min(pieces.Count, (last + 1) * shape.Columns); i++)
        {
            var (row, column) = Math.DivRem(i, shape.Columns);
            var at = start + new Vector2(column * (shape.Wide + shape.Gap) * scale, (Above * scale) + (row * pitch));
            seen.Add(pieces[i].ItemId);
            if (DrawTile(pieces[i], at, shape, owned.GetValueOrDefault(pieces[i].ItemId)))
            {
                (pointedAt, pointedAtBox) = (pieces[i], (at, at + (new Vector2(shape.Wide, shape.Tall) * scale)));
            }
        }

        browsePrices.Want(seen);
        if (pointedAt is { } piece && Rests(TileOf(piece)))
        {
            DrawPiecePreview(piece.Name, piece.Icon, piece.Kind, AboutPiece(piece), pointedAtBox);
        }

        DrawTileMenu();
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(shape.Width * scale, (rows * pitch) - (shape.Gap * scale) + ((Above + Below) * scale)));
    }

    // What tells a furnishing's tile from all other rows.
    private static Guid TileOf(BrowsePiece piece) => new((int)piece.ItemId, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1);

    /// <summary>Draws a furnishing's tile. Returns whether the pointer is on it, but not on its button.</summary>
    private bool DrawTile(BrowsePiece piece, Vector2 at, in BrowseShape shape, int owned)
    {
        const float Round = 12, Under = 3;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, at);
        var end = pen.At(shape.Wide, shape.Tall);
        ImGui.SetCursorScreenPos(at);
        var clicked = ImGui.InvisibleButton($"##tile-{piece.ItemId}", end - at);
        ImGui.SetItemAllowOverlap();
        var add = false;
#if TEST_COMMANDS
        Qa.TestHook.Press($"browse.tile.{piece.Name}", ref clicked);
        Qa.TestHook.Press($"browse.add.{piece.Name}", ref add);
#endif
        var hovered = RowPointedAt(TileOf(piece));
        clicked |= ImGui.IsItemClicked(ImGuiMouseButton.Right);
        Widgets.Outline(at, end, Round * scale);
        draw.AddRectFilled(at, end, ImGui.GetColorU32(Theme.Surface), Round * scale);
        Widgets.PieceBackdrop(at, pen.At(shape.Wide, shape.Band), Round * scale);
        var side = shape.Band - 6;
        Widgets.PiecePicture(piece.Icon, pen.At((shape.Wide - side) / 2, Under), side * scale);

        var (x, y, line) = shape.Roomy ? (13f, shape.Band + 9, 21f) : (9f, shape.Band + 6, 18.9f);
        var room = shape.Wide - (x * 2);
        var name = shape.Roomy ? fonts.Strong : fonts.NoteStrong;
        pen.Write(name, x, y, line, Theme.Text, pen.Fit(name, piece.Name, room));

        // A narrow tile has no room to say who sells it.
        var price = browsePrices.Of(piece.ItemId);
        var costs = BrowseRows.Words(piece, price);
        if (pen.Width(fonts.Note, costs) > room)
        {
            costs = pen.Fit(fonts.Note, BrowseRows.Words(piece, price, brief: true), room);
        }

        pen.Write(fonts.Note, x, y + line + 1, 18.9f, Theme.Muted, costs);

        // The button gives way to what the player owns, and that to the button's plus.
        const string Add = "Add";
        using var small = new Widgets.Buttons(tall: 28);
        var own = $"own {Figure(owned)}";
        var chip = owned > 0 ? pen.Width(fonts.NoteStrong, own) + 16 : 0;
        var button = Widgets.IconTextButtonWidth(FontAwesomeIcon.Plus, Add) / scale;
        var brief = chip + button + 20 > shape.Wide;
        if (chip > 0 && !(hovered && brief && chip + 28 + 20 > shape.Wide))
        {
            draw.AddRectFilled(pen.At(8, 7), pen.At(8 + chip, 29), ImGui.GetColorU32(Theme.WithAlpha(Theme.OnAccent, 0.85f)), 9 * scale);
            pen.Write(fonts.NoteStrong, 16, 7.5f, 20, Theme.Good, own);
        }

        var onButton = false;
        if (hovered || pieceMenu.Item == piece.ItemId)
        {
            draw.AddRect(at - new Vector2(scale), end + new Vector2(scale), ImGui.GetColorU32(Theme.Plain), (Round + 1) * scale, ImDrawFlags.None, 2 * scale);
        }

        if (hovered)
        {
            ImGui.SetCursorScreenPos(pen.At(shape.Wide - 8 - (brief ? 28 : button), 7));
            using (Theme.MainButton())
            {
                add |= brief ? Widgets.IconButton($"##add-{piece.ItemId}", FontAwesomeIcon.Plus, filled: true) : Widgets.IconTextButton(FontAwesomeIcon.Plus, $"{Add}##{piece.ItemId}");
            }

            HoldRow(TileOf(piece));
            onButton = ImGui.IsItemHovered();
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (onButton)
            {
                Widgets.RowTooltip($"Adds one to {BrowseProject()?.Name ?? "your unsorted wishlist"}.");
            }
        }

        if (add)
        {
            AddPiece(piece.ItemId, piece.Name, 1);
        }
        else if (clicked && !onButton)
        {
            pieceMenu = (piece.ItemId, 1);
            ImGui.OpenPopup(BrowseMenu);
        }

        return hovered && !onButton;
    }

    /// <summary>What a click on a tile opens: what the furnishing costs, and adding several at once.</summary>
    private void DrawTileMenu()
    {
        using var popup = Widgets.Popup(BrowseMenu);
        if (!popup || browseAll?.Pieces.Find(p => p.ItemId == pieceMenu.Item) is not { } piece)
        {
            pieceMenu = default;
            return;
        }

        Widgets.Name(piece.Name);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + (300 * ImGuiHelpers.GlobalScale));
        Widgets.Note(AboutPiece(piece));
        ImGui.PopTextWrapPos();
        ImGuiHelpers.ScaledDummy(2f);
        DrawAddSeveral(piece.ItemId, piece.Name);
        ImGuiHelpers.ScaledDummy(2f);
        Widgets.Divider();
        ImGuiHelpers.ScaledDummy(2f);
        var into = BrowseProject();
        DrawPieceLinks(piece.ItemId, AskedFor(into, piece.ItemId) is { } line ? [(into, line)] : []);
    }

    /// <summary>How many of a furnishing to add to the project that new ones go into, and the button that does it.</summary>
    private void DrawAddSeveral(uint itemId, string name)
    {
        var words = $"Add to {(BrowseProject() is { } into ? Widgets.Fit(into.Name, 190 * ImGuiHelpers.GlobalScale) : "your wishlist")}";
        var count = pieceMenu.Count;
        if (Widgets.Stepper("browse-count", ref count, 1, 999, inForm: true))
        {
            pieceMenu.Count = count;
        }

        ImGui.SameLine();
        var add = Widgets.PrimaryButton(words);
#if TEST_COMMANDS
        Qa.TestHook.Press("browse.add-several", ref add);
#endif
        if (add)
        {
            AddPiece(itemId, name, pieceMenu.Count);
            ImGui.CloseCurrentPopup();
        }
    }

    /// <summary>The lines of a furnishing's menu that lead elsewhere: to the projects that need it, and to its market prices.</summary>
    private void DrawPieceLinks(uint itemId, IReadOnlyList<(DecorProject? Project, WishlistItem Line)> needs)
    {
        foreach (var (project, line) in needs)
        {
            if (ImGui.Selectable($"Show it in {project?.Name ?? "your wishlist"}##{line.Id}"))
            {
                OpenFurnishings(project?.Id);
                OpenFurnishingRow(line.Id);
            }
        }

        if (plugin.Furniture.IsMarketable(itemId) && ImGui.Selectable("Open on Universalis"))
        {
            OpenOnUniversalis(itemId);
        }
    }

    // What there is to know about a furnishing, a line for each.
    private string AboutPiece(BrowsePiece piece)
    {
        var price = browsePrices.Of(piece.ItemId);
        var seller = piece.AtMerchant is null ? null : plugin.Sources.GilVendors(piece.ItemId).FirstOrDefault()?.Label;
        var into = BrowseProject();
        string?[] lines =
        [
            Capitalised(BrowseRows.AllWays(piece, price, seller) ?? BrowseRows.Words(piece, price)),
            AboutOwned(piece.ItemId),
            AskedFor(into, piece.ItemId) is { } line ? $"{Figure(line.Quantity)} in {into?.Name ?? "your unsorted wishlist"}" : null,
        ];
        return string.Join("\n", lines.OfType<string>());
    }

    private WishlistItem? AskedFor(DecorProject? project, uint itemId) =>
        DecorProjects.ItemsOf(plugin.Store.Data.Wishlist, project?.Id, plugin.Store.Data.DecorProjects).FirstOrDefault(w => w.ItemId == itemId);

    private void AddPiece(uint itemId, string name, int count)
    {
        var data = plugin.Store.Data;
        var project = BrowseProject();
        var reserved = ReservedNow(itemId);
        var (line, back) = DecorProjects.Add(
            data.Wishlist,
            data.DecorProjects,
            new WishlistItem
            {
                ItemId = itemId,
                Name = name,
                Outdoor = plugin.Furniture.Find(itemId)?.Outdoor == true,
                ProjectId = project?.Id,
                GoalId = project is null ? data.Budgets.FirstOrDefault()?.Id : project.GoalId,
            },
            count);
        KeepWhatItNeeds(project, itemId);
        SaveListChange();
        var place = project?.Name ?? "your unsorted wishlist";
        OfferUndo(line.Quantity == count ? $"{name} is in {place} now." : $"{name} is in {place}, {Figure(line.Quantity)} in all.", () =>
        {
            back();
            reserved();
        });
    }
}
