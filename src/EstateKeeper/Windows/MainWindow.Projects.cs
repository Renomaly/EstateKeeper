using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// Decorate's pages (Renomaly approved the Daylight mock-ups, 2026-12-23): a project's furnishings and what it has to
/// retrieve, everything the player owns, and what every project has to retrieve. The projects stand in a list beside them:
/// the ones for a home first, then the ones without a home yet.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>What Decorate shows beside the list.</summary>
    private enum DecorSection
    {
        /// <summary>The open project, or the furnishings that aren't in one.</summary>
        Project,

        /// <summary>Everything the player owns.</summary>
        Everything,

        /// <summary>What every project has to retrieve.</summary>
        ToRetrieve,
    }

    private static readonly string[] ProjectViews = ["Furnishings", "To retrieve"];

    private DecorSection decorSection;

    private void DrawDecorate()
    {
        // Dalamud's file dialog lays out its bottom row for ImGui's normal padding; with EstateKeeper's roomier padding
        // the Cancel button was cut off (Renomaly, 2026-12-16), so it draws with the normal spacing.
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(4, 3) * ImGuiHelpers.GlobalScale)
            .Push(ImGuiStyleVar.ItemSpacing, new Vector2(8, 4) * ImGuiHelpers.GlobalScale)
            .Push(ImGuiStyleVar.WindowPadding, new Vector2(8, 8) * ImGuiHelpers.GlobalScale))
        {
            fileDialog.Draw();
        }

        DrawLayoutUpdateModal();
        DrawImportModal();
        var data = plugin.Store.Data;
        var owned = FurnishingInventory.Totals(data.Furnishings);
        var have = CurrentStock();
        DrawBeside(
            "decorate",
            DrawProjectList,
            null,
            () =>
            {
                DrawImportNote();
                switch (decorSection)
                {
                    case DecorSection.Everything:
                        DrawEverythingOwned();
                        break;
                    case DecorSection.ToRetrieve:
                        DrawAllRetrieval();
                        break;
                    default:
                        DrawProjectPage(data.DecorProjects.FirstOrDefault(p => p.Id == decorProject), owned);
                        break;
                }

                DrawMoveChoice();
                DrawVendorChoice();
                DrawUndo();
            },
            [
                new("Everything you own", Figure(have.Pieces), decorSection == DecorSection.Everything, () => decorSection = DecorSection.Everything),
                new("To retrieve for all projects", Figure(have.ToRetrieve), decorSection == DecorSection.ToRetrieve, () => decorSection = DecorSection.ToRetrieve),
            ]);

        // A furnishing let go anywhere but over a project stays where it was. The list, drawn first, has taken it by now.
        if (draggingItem is not null && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            draggingItem = null;
        }

        DrawDeleteModal();
        DrawCraftingModal();
    }

    /// <summary>Opens on the project that was open last time (Renomaly, 2026-12-14), and leaves one that was deleted.</summary>
    private void RestoreDecorProject()
    {
        var data = plugin.Store.Data;
        var config = plugin.Configuration;
        if (!decorProjectRestored)
        {
            decorProjectRestored = true;
            decorProject = config.DecorLastProject;
        }

        if (decorProject != UnsortedProject && data.DecorProjects.All(p => p.Id != decorProject || p.IsShoppingList))
        {
            decorProject = UnsortedProject;
        }

        if (config.DecorLastProject != decorProject)
        {
            config.DecorLastProject = decorProject;
            plugin.SaveConfiguration();
        }
    }

    private void OpenProjectPage(Guid project)
    {
        if (decorProject != project)
        {
            decorOpenRow = null;
            furnishingSearch = string.Empty;
        }

        decorSection = DecorSection.Project;
        decorProject = project;
    }

    /// <summary>The list beside Decorate. A project can be dragged up and down (Renomaly, 2026-12-14).</summary>
    private void DrawProjectList()
    {
        var data = plugin.Store.Data;
        var scale = ImGuiHelpers.GlobalScale;

        // The Shopping page's own lists live there (general shopping, 2026-12-17).
        var projects = data.DecorProjects.Where(p => !p.IsShoppingList).ToList();
        var homes = projects.Where(p => HomeOf(p) is not null).ToList();
        var future = projects.Except(homes).ToList();
        Guid[]? moved = null;
        Group("For your homes", homes);
        Group("For future projects", future);
        if (projects.Count == 0)
        {
            DrawSideGroup("Projects");
            DrawSideNote("Make a project for a room or a house, or import a Re:MakePlace layout.");
        }

        DrawSideGroup("Not in a project", ruled: true);
        DrawProjectListRow(null);
        ImGui.Dummy(new Vector2(0, 7 * scale));
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (10 * scale));
        DrawProjectLinks();

        if (moved is [var one, var other] && DecorProjects.Swap(data.DecorProjects, one, other))
        {
            ImGui.ResetMouseDragDelta();
            plugin.Store.Save();
        }

        void Group(string name, List<DecorProject> group)
        {
            if (group.Count == 0)
            {
                return;
            }

            DrawSideGroup(name, ruled: group == future && homes.Count > 0);
            for (var i = 0; i < group.Count; i++)
            {
                if (DrawProjectListRow(group[i]) is var step && step != 0 && i + step >= 0 && i + step < group.Count)
                {
                    moved = [group[i].Id, group[i + step].Id];
                }
            }
        }
    }

    /// <summary>One project of the list, or the furnishings that aren't in one. Returns the way it was dragged.</summary>
    private int DrawProjectListRow(DecorProject? project)
    {
        var data = plugin.Store.Data;
        var id = project?.Id ?? UnsortedProject;
        var items = DecorProjects.ItemsOf(data.Wishlist, project?.Id, data.DecorProjects).ToList();
        var progress = DecorProjects.Progress(items, plugin.Plans.HaveAlone, plugin.WishCost);
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var row = new SideRow(
            $"project-{id}",
            project?.Name ?? "Unsorted wishlist",
            items.Count == 0 ? "Empty" : progress.Have >= progress.Needed ? $"All {Figure(progress.Needed)} owned" : $"{Figure(progress.Have)} of {Figure(progress.Needed)} owned",
            items.Count == 0 ? null : $"{Figure(progress.Have)} of {Figure(progress.Needed)}",
            items.Count == 0 ? string.Empty : $"{Math.Floor(progress.Fraction * 100):0}%",
            progress.GilLeft > 0 ? ShortGil(progress.GilLeft) + Lettering.Coin : null,
            Chosen: decorSection == DecorSection.Project && decorProject == id,
            Moves: project is not null);
        var (opened, _, step) = DrawSideRow(
            row,
            (at, side) => DrawProjectPicture(project, at, side),
            project is null ? null : () =>
            {
                if (ImGui.Selectable("Delete project"))
                {
                    deletePending = project.Id;
                }
            });
        if (opened)
        {
            OpenProjectPage(id);
        }

        TakeDropped(project, id, start, new Vector2(start.X + width, ImGui.GetCursorScreenPos().Y));
        return step;
    }

    // A furnishing dragged from the page drops on a project here (mock-up F, Renomaly 2026-12-19).
    private void TakeDropped(DecorProject? project, Guid id, Vector2 min, Vector2 max)
    {
        if (draggingItem is not { } dragged || !ImGui.IsMouseHoveringRect(min, max)
            || plugin.Store.Data.Wishlist.FirstOrDefault(w => w.Id == dragged) is not { } item || (item.ProjectId ?? UnsortedProject) == id)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        ImGui.GetWindowDrawList().AddRect(min, max, ImGui.GetColorU32(Theme.Accent), 10 * scale, ImDrawFlags.None, 1.5f * scale);
        if (ImGui.IsMouseReleased(ImGuiMouseButton.Left))
        {
            MoveItem(item, project?.Id);
            draggingItem = null;
        }
    }

    /// <summary>"New project" and "Import a layout", with what they open.</summary>
    private void DrawProjectLinks()
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (Widgets.LinkText("New project"))
        {
            newProjectName = string.Empty;
            ImGui.OpenPopup("##new-project-popup");
        }

#if QA_BUILD
        Qa.QaProbe.MarkItem("side-list.new-project");
#endif
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("A list of furnishings for a room or a house, such as \"Living room\" or \"Garden\".");
        }

        ImGui.SameLine(0, 18 * scale);
        if (Widgets.LinkText("Import a layout"))
        {
            ImGui.OpenPopup("##import-layout-popup");
        }

#if QA_BUILD
        Qa.QaProbe.MarkItem("side-list.import-layout");
#endif

        // The list draws its rows without gaps; what opens from it keeps the usual ones.
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(10, 8) * scale);
        if (DrawNamePopup("##new-project-popup", "Name the project", "Living room", ref newProjectName) is { } name)
        {
            var project = new DecorProject { Name = name, CreatedAt = DateTimeOffset.UtcNow };
            plugin.Store.Data.DecorProjects.Insert(0, project);
            plugin.Store.Save();
            OpenProjectPage(project.Id);
            plugin.Configuration.DecorProjectView = 0; // A new project starts on Furnishings, not the last view used (DalamudQA on PR 45).
            sidePicked = true;
        }

        DrawImportLayoutPopup();
    }

    /// <summary>How the last import went, over the page until it's closed.</summary>
    private void DrawImportNote()
    {
        if (importMessage is not { } message)
        {
            return;
        }

        const float Side = 14, Line = 21;
        var scale = ImGuiHelpers.GlobalScale;
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X / scale;
        var close = ImGui.GetFrameHeight() / scale;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, start);
        var lines = pen.Wrap(plugin.Fonts.Body, message, width - (Side * 2) - close - 8).ToList();
        var tall = Math.Max(close, lines.Count * Line) + 16;
        draw.AddRectFilled(start, pen.At(width, tall), ImGui.GetColorU32(Theme.Surface), 12 * scale);
        for (var i = 0; i < lines.Count; i++)
        {
            pen.Write(plugin.Fonts.Body, Side, ((tall - (lines.Count * Line)) / 2) + (i * Line), Line, Theme.Text, lines[i]);
        }

        ImGui.SetCursorScreenPos(pen.At(width - close - 6, 8));
        if (Widgets.IconButton("##import-note-close", FontAwesomeIcon.Times))
        {
            importMessage = null;
        }

        ImGui.SetCursorScreenPos(start + new Vector2(0, (tall + 12) * scale));
    }

    private void DrawImportLayoutPopup()
    {
        using var popup = Widgets.Popup("##import-layout-popup");
        if (!popup)
        {
            return;
        }

        using var panel = Theme.OnPanel();
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + (300 * scale));
        ImGui.TextColored(Theme.Text, "Pick a layout saved from Re:MakePlace, a .json file. It becomes a project with every furnishing it uses.");
        ImGui.PopTextWrapPos();

        // Exterior fixtures too, when asked (approved mock-up, 2026-12-21; interior ones never, 2026-12-22). Remembered between imports.
        var fixtures = plugin.Configuration.DecorImportFixtures;
        if (Widgets.Checkbox("Include exterior fixtures", ref fixtures))
        {
            plugin.Configuration.DecorImportFixtures = fixtures;
            plugin.SaveConfiguration();
        }

        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + (300 * scale));
        Widgets.Note("Roof, outside walls, doors, windows and fences from the layout.");
        ImGui.PopTextWrapPos();
        if (Widgets.PrimaryButton("Choose a file", icon: FontAwesomeIcon.FolderOpen))
        {
            fileDialog.OpenFileDialog("Import a Re:MakePlace layout", "Layout files{.json},.*", (ok, path) =>
            {
                if (ok)
                {
                    StartImport(path);
                }
            });
            sidePicked = true;
            ImGui.CloseCurrentPopup();
        }

#if QA_BUILD
        Qa.QaProbe.MarkItem("side-list.choose-file");
#endif
    }

    /// <summary>
    /// A project's page: its name and its home with the two views on one line, how far it is, then the open view. What it
    /// costs to finish stands at the foot beside the way to Shopping: Decorate tells the player what they need, Shopping
    /// helps them get it.
    /// </summary>
    private void DrawProjectPage(DecorProject? project, Dictionary<uint, int> owned)
    {
        var data = plugin.Store.Data;
        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;
        var small = SmallPage;
        var full = Theme.Display == DisplayOption.Immersive;
        var items = DecorProjects.ItemsOf(data.Wishlist, project?.Id, data.DecorProjects).ToList();
        var breakdown = BreakdownOf(project, items);

        // Prices still load while a project is open: the planner fetches missing or old ones for the total, and the live
        // feed keeps them current. It's the selection Shopping plans for this project, with what is ticked beside it, so
        // the two never replan each other's.
        plugin.Prices.Live.Want(items.Select(i => i.ItemId));
        plugin.Planner.Get(project, items, owned, OthersOf(project));

        var at = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var view = Math.Clamp(config.DecorProjectView, 0, ProjectViews.Length - 1);
        string?[] counts = [items.Count > 0 ? Figure(items.Count) : null, breakdown.ToRetrieve.Pieces > 0 ? Figure(breakdown.ToRetrieve.Pieces) : null];
        float gap = small ? 14 : 20;
        var tabs = Widgets.TabsWidth(ProjectViews, gap, counts);

        // The home goes beside the name where there's room for both.
        var home = project is null ? 0 : ProjectHomeWidth(project) / scale;
        var room = ((width - tabs) / scale) - (small ? 14 : 24) - (project is null ? 0 : 34);
        var beside = !small && project is not null && room - home - 16 >= 150;
        var tall = DrawOpenName(project?.Name ?? "Unsorted wishlist", beside ? room - home - 16 : room);
        var next = ImGui.GetCursorScreenPos();
        if (project is not null)
        {
            ImGui.SetCursorScreenPos(next + new Vector2(0, ((tall * scale) - ImGui.GetFrameHeight()) / 2));
            DrawProjectMenuButton(project);
            next.X += 34 * scale;
        }

        var y = small ? 25.25f + 6 : tall + (full ? 9 : 6);
        if (beside)
        {
            ImGui.SetCursorScreenPos(new Vector2(next.X + (8 * scale), at.Y + (((tall * scale) - ImGui.GetFrameHeight()) / 2) + scale));
            DrawProjectHome(project!);
        }

        ImGui.SetCursorScreenPos(at + new Vector2(width - tabs, (small ? -3 : -1) * scale));
        if (Widgets.UnderlineTabs("project-views", ProjectViews, ref view, counts, between: gap))
        {
            config.DecorProjectView = view;
            plugin.SaveConfiguration();
        }

        if (project is not null)
        {
            DrawHomePopup(project);
        }

        ImGui.SetCursorScreenPos(at + new Vector2(0, y * scale));
        if (breakdown.Required > 0)
        {
            DrawProjectProgress(breakdown);
        }

        if (view == 1)
        {
            DrawRetrieval(project, items);
        }
        else
        {
            DrawFurnishings(project, items, owned, breakdown);
        }
    }

    /// <summary>Gets a list's breakdown standing alone: what the list, goals and the page count.</summary>
    private ProjectBreakdown BreakdownOf(DecorProject? project, List<WishlistItem> items)
    {
        var skipped = plugin.Planner.OverridesOf(project)?.SkippedItems;
        return ProjectBreakdown.Of(items.Select(i => (plugin.Plans.LineAlone(i), skipped?.Contains(i.ItemId) == true && i.ItemId != 0)));
    }

    /// <summary>
    /// How far a project is: a bar with what's missing, to retrieve, with the player and placed, and the same in words
    /// under it.
    /// </summary>
    private void DrawProjectProgress(ProjectBreakdown b)
    {
        const float Bar = 6, Gap = 2, Line = 18.9f;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var at = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X / scale;
        var pen = new Lettering(draw, at);
        var ready = Math.Max(0, b.Owned - b.PlacedHere - b.ToRetrieve.Pieces);
        (int Pieces, string Words, Vector4 Ink, string Tip)[] parts =
        [
            (b.Missing, "missing", Theme.Text, "Still to get."),
            (b.InFlight, "being bought", Theme.Of(Meanings.Next), "Bought or being bought by the shopping run."),
            (b.ToRetrieve.Pieces, "to retrieve", Theme.Of(Meanings.Away), "With your retainers or in a storeroom. They count as yours, and need fetching before you place them."),
            (ready, "with you", Theme.Of(Meanings.Here), "They count as yours and aren't placed in this home yet."),
            (b.PlacedHere, "placed", Theme.Of(Meanings.Done), "Placed in this project's home."),
        ];
        var shown = parts.Where(p => p.Pieces > 0).ToList();
        var whole = shown.Sum(p => p.Pieces);
        var room = width - (Gap * (shown.Count - 1));
        var least = Math.Min(Bar, room / shown.Count);

        // A sliver still shows as a dot, and the widest part gives it the room.
        var wide = shown.Select(p => Math.Max(least, room * p.Pieces / whole)).ToArray();
        wide[Array.IndexOf(wide, wide.Max())] -= wide.Sum() - room;
        var x = 0f;
        for (var i = 0; i < shown.Count; i++)
        {
            var corners = (i == 0, i == shown.Count - 1) switch
            {
                (true, true) => ImDrawFlags.RoundCornersAll,
                (true, _) => ImDrawFlags.RoundCornersLeft,
                (_, true) => ImDrawFlags.RoundCornersRight,
                _ => ImDrawFlags.RoundCornersNone,
            };
            draw.AddRectFilled(pen.At(x, 0), pen.At(x + wide[i], Bar), ImGui.GetColorU32(shown[i].Ink), Bar / 2 * scale, corners);
            x += wide[i] + Gap;
        }

        x = 0;
        foreach (var (pieces, words, ink, tip) in shown)
        {
            var end = pen.Write(fonts.NoteStrong, x, Bar + 5, Line, ink, Figure(pieces));
            end = pen.Write(fonts.Note, end + 4, Bar + 5, Line, Theme.Muted, words);
            if (OnRow(pen.At(x, Bar + 3), pen.At(end, Bar + 5 + Line)))
            {
                Widgets.Tooltip(tip);
            }

            x = end + 16;
        }

        var full = $"{Figure(b.Required)} in all";
        if (x + pen.Width(fonts.Note, full) <= width)
        {
            pen.Right(fonts.Note, width, Bar + 5, Line, Theme.Muted, full);
        }

        var under = Theme.Display == DisplayOption.Immersive && !SmallPage ? 11 : 8;
        ImGui.SetCursorScreenPos(pen.At(0, Bar + 5 + Line + under));
    }

    private void DrawProjectMenuButton(DecorProject project)
    {
        if (Widgets.IconButton("##project-menu-button", FontAwesomeIcon.EllipsisH))
        {
            renameProject = project.Name;
            ImGui.OpenPopup("##project-menu");
        }

#if QA_BUILD
        Qa.QaProbe.MarkItem("project.more");
#endif
        DrawProjectMenu(project);
    }
}
