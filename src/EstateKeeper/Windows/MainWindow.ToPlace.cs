using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// The last two steps of a project (Renomaly approved the Homes mock-ups, 2026-12-23). Ready to place is what's in the
/// player's bags, in the order of a walk through the house, and Placed is what's done. Pieces tick themselves off, because
/// EstateKeeper counts what stands in a home while the player is there.
/// </summary>
internal sealed partial class MainWindow
{
    // From this many kinds of placed furnishings on there's a search.
    private const int SearchPlacedFrom = 13;

    // What nobody walks to a place to put down.
    private static readonly string[] PlacedAnywhere = [FurnitureCatalog.DyeCategory, FurnitureCatalog.FixtureCategory];

    /// <summary>
    /// Gets the first project of a shopping run that has pieces in the player's bags, and how many of its pieces that is.
    /// Null when nothing of the run's projects is ready to place.
    /// </summary>
    internal (Guid Project, int Pieces)? ReadyAfter(ShoppingRunRecord record)
    {
        var data = plugin.Store.Data;
        IEnumerable<Guid?> ids = record.Projects.Count > 1 ? record.Projects.Select(p => p.ProjectId) : [record.ProjectId];
        foreach (var id in ids)
        {
            if (data.DecorProjects.Find(p => p.Id == id && !p.IsShoppingList) is { } project
                && BreakdownOf(project, [.. DecorProjects.ItemsOf(data.Wishlist, id, data.DecorProjects)]).At(ProjectStep.Ready) is > 0 and var ready)
            {
                return (project.Id, ready);
            }
        }

        return null;
    }

    /// <summary>Opens a project on what's ready to place.</summary>
    internal void OpenReady(Guid project)
    {
        openSteps[project] = ProjectStep.Ready;
        OpenProjectPage(project);
    }

    private void DrawReadyToPlace(Estate? home, DecorProject? project, List<WishlistItem> items)
    {
        const string Layout = "Open the layout";
        var scale = ImGuiHelpers.GlobalScale;
        var pieces = PiecesOf(project, items);
        var (many, then) = PlacingRows.ReadyWords(pieces.Rows, home is not null);
        var planned = project is not null && plugin.Layouts.Of(project) is not null;
        using (var shape = new Widgets.Buttons(tall: SmallPage ? 28 : 36))
        {
            DrawStepWords(many, then, SmallPage ? 28 : 36, planned ? Widgets.IconTextButtonWidth(FontAwesomeIcon.Map, Layout) / scale : 0, () =>
            {
                var clicked = Widgets.IconTextButton(FontAwesomeIcon.Map, Layout);
#if TEST_COMMANDS
                Qa.TestHook.Press("ready.layout", ref clicked);
#endif
                if (clicked)
                {
                    OpenLayout(project!, null);
                }
            });
        }

        var rows = PlacingRows.Ready(pieces.Rows, PlacedAnywhere, decorOpenRow);
        DrawPlacingRows("ready", project, rows, rows.Count, () => DrawPlacementWarning(project, items));
    }

    private void DrawPlaced(Estate? home, DecorProject? project, List<WishlistItem> items, ProjectBreakdown breakdown)
    {
        const float Tall = 32;
        var scale = ImGuiHelpers.GlobalScale;
        var pieces = PiecesOf(project, items);
        var (many, then) = PlacingRows.PlacedWords(breakdown, home is not null, home is null ? null : PlacedSeen(home, project), items.Exists(i => !i.Outdoor), items.Exists(i => i.Outdoor));
        var searches = furnishingSearch.Length > 0 || pieces.Rows.Count(r => r.Have.At(ProjectStep.Placed) > 0) >= SearchPlacedFrom;
        var width = SmallPage ? ImGui.GetContentRegionAvail().X / scale : 224;
        DrawStepWords(many, then, Tall, searches ? width : 0, () => DrawFindField("placed", "Search furnishings", ref furnishingSearch, width * scale));
        var rows = PlacingRows.Placed(pieces.Rows, furnishingSearch, decorOpenRow);
        var all = furnishingSearch.Length > 0 ? PlacingRows.Placed(pieces.Rows, string.Empty, decorOpenRow).Count : rows.Count;
        DrawPlacingRows("placed", project, rows, all, () =>
        {
            if (rows.Count == 0 && furnishingSearch.Length > 0)
            {
                DrawNothingMatches(project);
            }
        });
    }

    /// <summary>Says when the pieces that stand in a project's home were counted, or null when they never were.</summary>
    private string? PlacedSeen(Estate home, DecorProject? project)
    {
        var data = plugin.Store.Data;
        var side = project?.Side ?? LayoutSide.Both;
        var seen = data.Furnishings.Concat(data.SharedFurnishings ?? [])
            .Where(s => s.EstateId == home.Id && s.Place is StockPlace.PlacedIndoors or StockPlace.PlacedOutdoors && side.Includes(s.Place == StockPlace.PlacedOutdoors))
            .Select(s => (DateTimeOffset?)s.SeenAt).Min();
        return seen is { } at ? SeenAgo(at) : null;
    }

    /// <summary>Says how a step stands, with what can be done there beside the words, or under them where both don't fit.</summary>
    /// <param name="many">How many pieces there are.</param>
    /// <param name="then">What happens to them, left out where there's no room for it.</param>
    /// <param name="tall">How tall what stands beside the words is, at 100% UI scale.</param>
    /// <param name="wide">How wide it is, or 0 for nothing.</param>
    /// <param name="beside">Draws it at the cursor.</param>
    private void DrawStepWords(string many, string then, float tall, float wide, Action beside)
    {
        const float Between = 14, Below = 10;
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        var width = ImGui.GetContentRegionAvail().X / scale;
        var font = SmallPage ? plugin.Fonts.Note : plugin.Fonts.Body;
        var whole = then.Length > 0 ? $"{many} {then}" : many;
        var room = wide > 0 ? width - wide - Between : 0;
        var words = Array.Find([whole, many], w => pen.Width(font, w) <= room);
        if (words is not null)
        {
            Tell(pen, 0, pen.Write(font, 0, 0, tall, Theme.Text, words), tall, words == whole ? null : whole);
            ImGui.SetCursorScreenPos(pen.At(width - wide, 0));
            beside();
            ImGui.SetCursorScreenPos(pen.At(0, tall + Below));
            return;
        }

        using (font.Push())
        {
            Widgets.WrappedText(Theme.Text, whole);
        }

        var y = (ImGui.GetItemRectMax().Y - at.Y) / scale;
        if (wide > 0)
        {
            ImGui.SetCursorScreenPos(pen.At(0, y + 8));
            beside();
            y += 8 + tall;
        }

        ImGui.SetCursorScreenPos(pen.At(0, y + Below));
    }

    /// <summary>The furnishings at one of these steps.</summary>
    /// <param name="mark">The step's name for DalamudQA.</param>
    /// <param name="project">The project, or null for the furnishings that aren't in one.</param>
    /// <param name="rows">Those that show.</param>
    /// <param name="all">How many there are without a search.</param>
    /// <param name="first">Draws what comes before them.</param>
    private void DrawPlacingRows(string mark, DecorProject? project, IReadOnlyList<PlacingRow> rows, int all, Action first)
    {
        const float After = 12;
        DrawScroll($"##{mark}-rows", ImGui.GetWindowPos().Y + ImGui.GetWindowHeight(), () =>
        {
            first();
            var shape = PieceShape.For(ImGui.GetContentRegionAvail().X / ImGuiHelpers.GlobalScale, SmallPage, HasTallRows(all, RoomBelow() - After));
            foreach (var row in rows)
            {
                var needed = row.Row.Have.Required;
                var amount = row.Pieces < needed && mark == "placed" ? $"×{Figure(row.Pieces)} of {Figure(needed)}" : $"×{Figure(row.Pieces)}";
                DrawPieceRow(project, row.Row, shape, $"{mark}.row", string.Empty, (pen, look) => DrawPiece(pen, shape, row.Row, amount, row.Note, look.Tips));
            }

            ImGuiHelpers.ScaledDummy(After);
        });
    }
}
