using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// Everything the player owns (Renomaly approved the Homes mock-ups, 2026-12-23): each furnishing EstateKeeper has seen in
/// bags, storerooms, homes and with retainers, how many there are, where, for which project, and when they were last seen.
/// </summary>
internal sealed partial class MainWindow
{
    // How long the figures of what is owned and what is to retrieve are kept.
    private const int StockAgainMs = 500;

    // In the order of OwnedSort.
    private static readonly string[] OwnedSorts = ["Furnishing", "Own", "Where", "Reserved", "Last seen"];

    private string ownedSearch = string.Empty;
    private OwnedFilter ownedFilter;
    private OwnedView ownedView;
    private OwnedSort ownedSort = OwnedSort.Count;
    private bool ownedDown = true;
    private OwnedList? ownedList;
    private Stock stock = new(0, 0, 0, HeaderWords.Owned(0, 0, 0, 0), [], new Dictionary<uint, int>(), [], 0, []);

    /// <summary>What is owned and what every project has to retrieve, for the lists, the links and the headers.</summary>
    /// <param name="At">When it was worked out, in the system's ticks.</param>
    /// <param name="Plans">The plans it was worked out for.</param>
    /// <param name="Pieces">Every piece.</param>
    /// <param name="Words">The header's words for them.</param>
    /// <param name="Rows">Every furnishing, and those a shopping run may have bought.</param>
    /// <param name="Counts">How many there are of each.</param>
    /// <param name="Needs">What every project counts as owned.</param>
    /// <param name="ToRetrieve">How many of those pieces have to be retrieved. One that two projects count is one piece.</param>
    /// <param name="From">Where they are.</param>
    private sealed record Stock(long At, long Plans, int Pieces, HeaderWords Words, List<OwnedRow> Rows, IReadOnlyDictionary<uint, int> Counts, List<RetrievalLine> Needs, int ToRetrieve, IReadOnlyList<RetrievalPlace> From);

    /// <summary>What the page shows of it. It's kept until that or a choice on the page changes.</summary>
    /// <param name="Of">Every furnishing it was made from.</param>
    /// <param name="Asked">The choices it was made for.</param>
    /// <param name="Kinds">The kinds there are.</param>
    /// <param name="Reviews">Whether any piece, whatever was asked, needs a review.</param>
    /// <param name="Pieces">How many of the pieces that were asked for each view has.</param>
    /// <param name="Rows">The open view's rows.</param>
    private sealed record OwnedList(List<OwnedRow> Of, (OwnedFilter, OwnedView, OwnedSort, bool, ulong) Asked, List<string> Kinds, bool Reviews, IReadOnlyDictionary<OwnedView, int> Pieces, List<OwnedRow> Rows);

    /// <summary>Works out what is owned and what is to retrieve, twice a second and after every change to a list.</summary>
    private Stock CurrentStock()
    {
        var (now, plans) = (Environment.TickCount64, plugin.Plans.Generation);
        if (!plugin.CatalogsReady || (stock.At > 0 && now - stock.At < StockAgainMs && stock.Plans == plans))
        {
            return stock;
        }

        var data = plugin.Store.Data;
        var rows = OwnedRows.Of(
            data.Furnishings,
            id => plugin.Furniture.Find(id) is { } known ? (known.Name, known.Icon, KindOf(known)) : null,
            LoggedInCharacter,
            DateTimeOffset.UtcNow - FurnishingInventory.SeenLately,
            data.Wishlist,
            data.DecorReservations,
            plugin.Shopping.AllUnresolved);
        var counts = rows.Where(r => r.Count > 0).ToDictionary(r => r.ItemId, r => r.Count);
        var pieces = counts.Values.Sum();
        var holders = rows.SelectMany(r => r.Places).Select(p => p.Location.Stock).Distinct().ToList();
        var words = HeaderWords.Owned(
            pieces,
            counts.Count,
            holders.Where(s => s.Place == StockPlace.Bags).Select(s => s.CharacterId).Distinct().Count(),
            holders.Count(s => s.Place == StockPlace.Retainer));

        var lines = data.DecorProjects.Where(p => !p.IsShoppingList).Append(null).SelectMany(p => RetrievalLinesOf(p, DecorProjects.ItemsOf(data.Wishlist, p?.Id, data.DecorProjects))).ToList();
        var from = Retrieval.ByPlace(lines);
        return stock = new Stock(now, plans, pieces, words, rows, counts, lines, from.Sum(p => p.Total), from);
    }

    /// <summary>Gets what the page shows, without the choices that have nothing left to show.</summary>
    private OwnedList OwnedNow()
    {
        var all = CurrentStock().Rows;
        var fresh = ownedList is null || !ReferenceEquals(ownedList.Of, all);
        var kinds = fresh ? BrowseRows.Kinds(all.Select(r => r.Kind), plugin.Furniture.Kinds, LastKinds) : ownedList!.Kinds;
        var reviews = fresh ? all.Any(r => OwnedRows.Review.Any(v => r.In(v) > 0)) : ownedList!.Reviews;
        if (fresh)
        {
            // The last answer in a review leaves nothing to look at there.
            ownedView = OwnedRows.Review.Contains(ownedView) && all.TrueForAll(r => r.In(ownedView) == 0) ? OwnedView.Everywhere : ownedView;
            ownedFilter = new OwnedFilter(
                Kind: ownedFilter.Kind is { } kind && kinds.Contains(kind) ? kind : null,
                Character: plugin.Store.Characters.Find(ownedFilter.Character) is { } who ? who.ContentId : 0);
        }

        var filter = ownedFilter with { Search = ownedSearch.Trim() };
        var asked = (filter, ownedView, ownedSort, ownedDown, LoggedInCharacter);
        if (!fresh && ownedList!.Asked == asked)
        {
            return ownedList;
        }

        List<OwnedRow> found = OwnedRows.Found(all, filter, [.. plugin.Store.Estates.All, .. plugin.Store.Estates.Shared]);
        return ownedList = new OwnedList(
            all,
            asked,
            kinds,
            reviews,
            OwnedRows.Places.Concat(OwnedRows.Review).ToDictionary(v => v, v => found.Sum(r => r.In(v))),
            OwnedRows.Shown(found, ownedView, ownedSort, ownedDown, LoggedInCharacter));
    }

    private void DrawEverythingOwned()
    {
        if (CurrentStock().Rows.Count == 0)
        {
            ImGuiHelpers.ScaledDummy(22f);
            Widgets.CentredText(Theme.Muted, plugin.CatalogsReady
                ? "Nothing seen yet. EstateKeeper counts your furnishings as it sees them: go into your house and open its storeroom, stand in its yard, open your bags, or call a retainer. It reads nothing from other players."
                : "Reading the game's furnishings…");
            DrawFootView();
            return;
        }

        DrawBeside("owned", DrawOwnedViews, "Counted as you open bags, retainers and storerooms.", DrawOwnedPage, kind: SideKind.Places);
    }

    private void DrawOwnedPage()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var narrow = SmallPage;
        var width = ImGui.GetContentRegionAvail().X / scale;
        DrawOwnedBar(width, narrow);
        var shape = OwnedShape.For(width, narrow);
        if (!narrow)
        {
            DrawOwnedHeadings(shape);
        }

        // Asked for here, so that a choice made in the bar or the list beside the page shows at once.
        var rows = OwnedNow().Rows;
        DrawScroll("##owned-rows", ImGui.GetWindowPos().Y + ImGui.GetWindowHeight(), () =>
        {
            if (rows.Count == 0)
            {
                DrawNothingOwned();
                return;
            }

            // Only the rows in view are drawn, and one more at each end for the arrow keys.
            var start = ImGui.GetCursorScreenPos();
            var pitch = shape.Height * scale;
            var first = Math.Clamp((int)(ImGui.GetScrollY() / pitch) - 1, 0, rows.Count - 1);
            var last = Math.Clamp((int)((ImGui.GetScrollY() + ImGui.GetWindowHeight()) / pitch) + 1, 0, rows.Count - 1);
            for (var i = first; i <= last; i++)
            {
                DrawOwnedRow(rows[i], start + new Vector2(0, i * pitch), shape);
            }

            DrawOwnedMenu();
            var end = start + new Vector2(0, rows.Count * pitch);
            Widgets.Rule(end, width * scale);
            ImGui.SetCursorScreenPos(end);
            ImGui.Dummy(new Vector2(width, 16) * scale);
        });
        DrawUndo();
    }

    private void DrawNothingOwned()
    {
        const string All = "Show everything you own";
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.Dummy(new Vector2(0, 26 * scale));
        Widgets.CentredText(Theme.Muted, "Nothing here matches.");
        ImGui.Dummy(new Vector2(0, 6 * scale));
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, (ImGui.GetContentRegionAvail().X - Widgets.LinkWidth(All)) / 2));
        if (Widgets.LinkText(All))
        {
            (ownedSearch, ownedFilter, ownedView) = (string.Empty, default, OwnedView.Everywhere);
        }
    }

    private void SortOwned(OwnedSort by) => (ownedSort, ownedDown) = (by, by == ownedSort ? !ownedDown : OwnedRows.StartsDown(by));

    /// <summary>Where a row's parts go, at 100% UI scale and counted from the row's left.</summary>
    /// <param name="Narrow">Whether the window is a small one, which has no columns.</param>
    /// <param name="Width">How wide the row is.</param>
    /// <param name="Height">How tall it is.</param>
    /// <param name="Picture">How large the picture is.</param>
    /// <param name="Name">Where the name starts.</param>
    /// <param name="Own">Where the number ends.</param>
    /// <param name="Reserved">Where the projects that keep some start.</param>
    /// <param name="Seen">Where the date's column starts.</param>
    private readonly record struct OwnedShape(bool Narrow, float Width, float Height, float Picture, float Name, float Own, float Reserved, float Seen)
    {
        private const float Gap = 14, Figure = 56;

        /// <summary>Gets where the places start.</summary>
        public float Where => Own + Gap;

        /// <summary>Gets whether there's no room to say which project keeps them.</summary>
        public bool Brief => Seen - Reserved < 130;

        /// <summary>Gets the shape for the room there is and the player's display option.</summary>
        /// <param name="width">How wide the page is.</param>
        /// <param name="narrow">Whether the window is a small one.</param>
        public static OwnedShape For(float width, bool narrow)
        {
            var (row, side) = (Theme.Display, narrow) switch
            {
                (DisplayOption.Immersive, false) => (42f, 34f),
                (DisplayOption.Compact, false) => (36f, 28f),
                (_, false) => (28f, 22f),
                (DisplayOption.Immersive, true) => (50f, 36f),
                (DisplayOption.Compact, true) => (42f, 28f),
                _ => (34f, 22f),
            };

            // The furnishing and its places share what the other columns leave.
            var name = side + (narrow ? 11 : Gap);
            var (kept, seen) = width < 820 ? (88f, 100f) : (146f, 112f);
            var share = width - name - Figure - kept - seen - (Gap * 4);
            var own = MathF.Round(name + (share * 12 / 23) + Gap + Figure);
            return new OwnedShape(narrow, width, row, side, name, own, width - seen - Gap - kept, width - seen);
        }
    }

    private void DrawOwnedHeadings(in OwnedShape shape)
    {
        var tall = shape.Height < 40 ? 28f : 34f;
        var start = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        Heading(OwnedSort.Name, shape.Name, false);
        Heading(OwnedSort.Count, shape.Own, true);
        Heading(OwnedSort.Where, shape.Where, false);
        Heading(OwnedSort.Reserved, shape.Reserved, false);
        Heading(OwnedSort.Seen, shape.Width, true);
        ImGui.SetCursorScreenPos(start + new Vector2(0, tall * ImGuiHelpers.GlobalScale));

        void Heading(OwnedSort by, float at, bool right)
        {
            var name = OwnedSorts[(int)by];
            if (DrawSortHeading(pen, $"owned.sort.{name}", name, at, right, tall, ownedSort == by, ownedDown, by switch
                {
                    OwnedSort.Reserved => "How many are kept for one of your projects.",
                    OwnedSort.Seen => "When EstateKeeper last saw them: it counts as you open your bags, retainers and storerooms.",
                    _ => null,
                }))
            {
                SortOwned(by);
            }
        }
    }

    private void DrawOwnedRow(OwnedRow row, Vector2 at, in OwnedShape shape)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var size = new Vector2(shape.Width, shape.Height) * scale;
        ImGui.SetCursorScreenPos(at);
        var clicked = ImGui.InvisibleButton($"##owned-{row.ItemId}", size);
#if TEST_COMMANDS
        Qa.TestHook.Press($"owned.row.{row.Name}", ref clicked);
#endif
        clicked |= ImGui.IsItemClicked(ImGuiMouseButton.Right);
        var hovered = ImGui.IsItemHovered();
        if (hovered || pieceMenu.Item == row.ItemId)
        {
            Widgets.LightRow(at, at + size);
        }

        Widgets.Rule(at, size.X);
        Widgets.Outline(at - new Vector2(8 * scale, 0), at + size, 10 * scale);
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        Widgets.PiecePicture(row.Icon, pen.At(0, (shape.Height - shape.Picture) / 2), shape.Picture * scale);
        var named = shape.Narrow ? DrawOwnedLine(pen, row, shape) : DrawOwnedCells(pen, row, shape);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (OnRow(pen.At(0, 0), pen.At(named, shape.Height)) && Rests(new Guid((int)row.ItemId, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2)))
            {
                var spare = row.Spare > 0 ? $"{Figure(row.Spare)} more than your projects need" : null;
                DrawPiecePreview(row.Name, row.Icon, row.Kind, spare);
            }
        }

        if (clicked)
        {
            pieceMenu = (row.ItemId, 1);
            ImGui.OpenPopup(OwnedMenu);
        }
    }

    /// <summary>A row in a larger window: a column for each thing there is to know.</summary>
    /// <returns>Where the name ends.</returns>
    private float DrawOwnedCells(Lettering pen, OwnedRow row, in OwnedShape shape)
    {
        var fonts = plugin.Fonts;
        var tall = shape.Height;
        var strong = tall < 30 ? fonts.NoteStrong : fonts.Strong;
        var named = pen.Write(strong, shape.Name, 0, tall, Theme.Text, pen.Fit(strong, row.Name, shape.Own - 70 - shape.Name));
        pen.Right(strong, shape.Own, 0, tall, Theme.Text, Figure(OwnedRows.Figure(row, ownedView)));
        var places = InPlaces(row);

        // The places may use the next column where nothing stands in it.
        var where = pen.Fit(fonts.Note, row.Where(LoggedInCharacter), (row.Reserved > 0 ? shape.Reserved : shape.Seen) - 14 - shape.Where);
        Tell(pen, shape.Where, pen.Write(fonts.Note, shape.Where, 0, tall, Theme.Muted, where), tall, places);
        if (row.Reserved > 0)
        {
            var kept = pen.Fit(fonts.Note, shape.Brief ? $"{Figure(row.Reserved)} reserved" : ReservedFor(row), shape.Seen - 14 - shape.Reserved);
            var end = pen.Write(fonts.Note, shape.Reserved, 0, tall, Theme.Pending, kept);
            Tell(pen, shape.Reserved, end, tall, row.Holders.Count > 1 || kept != ReservedFor(row) ? string.Join('\n', row.Holders.Select(HeldFor)) : null);
        }

        var seen = SeenWords(row);
        Tell(pen, pen.Right(fonts.Note, shape.Width, 0, tall, Theme.Quiet(seen.Tone), seen.Words), shape.Width, tall, places);
        return named;
    }

    /// <summary>A row in a small window: the places under the name, and only what needs attention beside the number.</summary>
    /// <returns>Where the name ends.</returns>
    private float DrawOwnedLine(Lettering pen, OwnedRow row, in OwnedShape shape)
    {
        var fonts = plugin.Fonts;
        var tall = shape.Height;
        var figure = Figure(OwnedRows.Figure(row, ownedView));
        pen.Right(fonts.Stat, shape.Width, 0, tall, Theme.Text, figure);
        var end = shape.Width - Math.Max(20, pen.Width(fonts.Stat, figure)) - 9;
        var seen = SeenWords(row);
        var review = seen.Tone == Tone.Attention;
        if (review || row.Reserved > 0)
        {
            end = pen.Right(fonts.Note, end, 0, tall, review ? Theme.Of(seen.Tone) : Theme.Pending, review ? seen.Words : $"{Figure(row.Reserved)} reserved") - 9;
        }

        var under = tall >= 50;
        var (top, line) = under ? ((tall - 39.9f) / 2, 21f) : (0, tall);
        var named = pen.Write(fonts.Strong, shape.Name, top, line, Theme.Text, pen.Fit(fonts.Strong, row.Name, end - shape.Name));
        var where = row.Where(LoggedInCharacter);
        if (under)
        {
            pen.Write(fonts.Note, shape.Name, top + line, 18.9f, Theme.Muted, pen.Fit(fonts.Note, where, end - shape.Name));
        }
        else if (end - named - 9 > 40)
        {
            pen.Write(fonts.Note, named + 9, 0, tall, Theme.Muted, pen.Fit(fonts.Note, where, end - named - 9));
        }

        Tell(pen, named, shape.Width, tall, string.Join('\n', row.Holders.Select(h => $"Reserved: {HeldFor(h)}").Prepend(InPlaces(row))));
        return named;
    }

    // Which project keeps them, or how many projects do.
    private string ReservedFor(OwnedRow row) => row.Holders.Count == 1 ? HeldFor(row.Holders[0]) : $"{Figure(row.Reserved)} for {HeaderWords.Spelled(row.Holders.Count)} projects";

    private string HeldFor((Guid ProjectId, int Pieces) holder) =>
        $"{Figure(holder.Pieces)} for {(holder.ProjectId == UnsortedProject ? "your unsorted wishlist" : plugin.Store.Data.DecorProjects.Find(p => p.Id == holder.ProjectId)?.Name ?? "another project")}";

    // When a furnishing was last seen, and whether the player should look at it.
    private static (string Words, Tone Tone) SeenWords(OwnedRow row) =>
        row.InDoubt > 0 ? ("needs review", Tone.Attention) : (row.Seen is { } seen ? SeenAgo(seen) : string.Empty, Tone.Plain);

    /// <summary>Says how many are in each place and when that was last seen, a line for each.</summary>
    private static string InPlaces(OwnedRow row)
    {
        var places = row.Places.Select(p => $"{Figure(p.Location.Count)} {LowerFirst(p.Words())}, {(p.Location.Stock.Place == StockPlace.Retainer ? "last opened" : "seen")} {SeenAgo(p.Location.Stock.SeenAt)}");
        return string.Join('\n', row.InDoubt > 0 ? places.Append($"{Figure(row.InDoubt)} that a shopping run may have bought") : places);
    }

    private static string SeenAgo(DateTimeOffset at)
    {
        var age = DateTimeOffset.UtcNow - at;
        return age.TotalHours < 20 ? "today" : age.TotalDays < 1.5 ? "yesterday" : $"{age.TotalDays:0} days ago";
    }
}
