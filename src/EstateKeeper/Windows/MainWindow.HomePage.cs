using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// The page of a home with one of its projects, or of a project without a home (Renomaly approved the Daylight mock-ups,
/// 2026-12-23). Decorate has the project's five steps, and Upkeep and notes what the home itself needs. The furnishings that
/// are in no project have the same page.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>What the page shows. Neither a home nor a project stands for the furnishings that aren't in one.</summary>
    /// <param name="Home">The home, or null for a project without one.</param>
    /// <param name="Project">The project, or null for a home that has none yet.</param>
    private readonly record struct HomePage(Estate? Home, DecorProject? Project);

    private HomePage homePage;

    // What the player opened: a home, a project, or the furnishings that aren't in one.
    private Guid? openHome;
    private Guid openProject = UnsortedProject;
    private bool wishesOpen;

    // Whether the page is back where the player left it.
    private bool homeRestored;

    /// <summary>What a home's page can show of it.</summary>
    private enum HomeView
    {
        /// <summary>Its projects, step by step.</summary>
        Decorate,

        /// <summary>Its patches and flowerpots.</summary>
        Garden,

        /// <summary>Its visits, chores and notes.</summary>
        Upkeep,
    }

    // The view the player chose. It stays open from one home to the next.
    private HomeView homeView;

    // The project last open in each home, and the step last open in each project.
    private readonly Dictionary<Guid, Guid> openIn = [];
    private readonly Dictionary<Guid, ProjectStep> openSteps = [];

    // What the project's menu asked for. The page opens it, because the menu has closed by then.
    private bool newProjectAsked;
    private bool importAsked;

    /// <summary>Gets the project whose page is open, or null for the furnishings that aren't in one.</summary>
    internal Guid? OpenDecorProject => homePage.Project?.Id;

    /// <summary>Gets the projects without a home, in the player's order. Shopping's own lists aren't among them.</summary>
    private List<DecorProject> LooseProjects() => [.. plugin.Store.Data.DecorProjects.Where(p => !p.IsShoppingList && HomeOf(p) is null)];

    private List<DecorProject> ProjectsOf(Estate home) => [.. plugin.Store.Data.DecorProjects.Where(p => !p.IsShoppingList && p.EstateId == home.Id)];

    private bool HasWishes()
    {
        var data = plugin.Store.Data;
        return DecorProjects.ItemsOf(data.Wishlist, null, data.DecorProjects).Any();
    }

    /// <summary>Gets the project a home opens on: the one last open there, or its first.</summary>
    private DecorProject? ProjectIn(Estate home)
    {
        var projects = ProjectsOf(home);
        return (openIn.TryGetValue(home.Id, out var last) ? projects.Find(p => p.Id == last) : null) ?? projects.FirstOrDefault();
    }

    /// <summary>
    /// Works out what the page shows from what the player opened, because a home or project can be gone or changed by now.
    /// Starts on what was open last time (Renomaly, 2026-12-14).
    /// </summary>
    /// <returns>Whether there's anything to show.</returns>
    private bool SettleHomePage()
    {
        var data = plugin.Store.Data;
        var estates = plugin.Store.Estates;
        var config = plugin.Configuration;
        if (!homeRestored)
        {
            homeRestored = true;
            (openHome, openProject) = (config.DecorLastHome, config.DecorLastProject);
            wishesOpen = openHome is null && openProject == UnsortedProject && HasWishes();
        }

        // A project takes the page to its own home, also when the player just gave it one.
        var project = data.DecorProjects.Find(p => p.Id == openProject && !p.IsShoppingList);
        var home = project is not null ? HomeOf(project) : openHome is { } id ? estates.Find(id) : null;
        if (home is null && project is null && !wishesOpen)
        {
            home = estates.All.Concat(estates.Shared).FirstOrDefault();
            project = home is null ? LooseProjects().FirstOrDefault() : null;
        }

        project ??= home is null ? null : ProjectIn(home);
        homePage = new HomePage(home, project);
        (openHome, openProject) = (home?.Id, project?.Id ?? UnsortedProject);
        if (home is null && project is null && !wishesOpen && !HasWishes())
        {
            return false;
        }

        wishesOpen = home is null && project is null;
        if (home is not null && project is not null)
        {
            openIn[home.Id] = project.Id;
        }

        if (config.DecorLastHome != openHome || config.DecorLastProject != openProject)
        {
            (config.DecorLastHome, config.DecorLastProject) = (openHome, openProject);
            plugin.SaveConfigurationSoon();
        }

        return true;
    }

    /// <summary>Opens a home's page, on the project that was last open there.</summary>
    private void OpenHome(Guid home)
    {
        if (openHome != home)
        {
            LeaveRow();
        }

        (homeRestored, openHome, openProject, wishesOpen) = (true, home, UnsortedProject, false);
        OpenPage(MainTab.Decorate);
    }

    /// <summary>Opens a project's page, or the one of the furnishings that aren't in a project.</summary>
    private void OpenProjectPage(Guid project)
    {
        if (openProject != project || homeView != HomeView.Decorate)
        {
            LeaveRow();
        }

        (homeRestored, openHome, openProject, wishesOpen, homeView) = (true, null, project, project == UnsortedProject, HomeView.Decorate);
        OpenPage(MainTab.Decorate);
    }

    private void LeaveRow()
    {
        (decorOpenRow, decorOpenAt) = (null, string.Empty);
        ShowFurnishings(default);
    }

    private void DrawHomePage(DateTimeOffset now)
    {
        DrawProjectWindows();
        var owned = FurnishingInventory.Totals(plugin.Store.Data.Furnishings);
        DrawBeside(
            "decorate",
            DrawHomeList,
            null,
            () =>
            {
                // The list was drawn before the page, and the player may have opened something else in it.
                if (!SettleHomePage())
                {
                    return;
                }

                if (!GoesOn("home page"))
                {
                    return;
                }

                DrawImportNote((MainTab.Decorate, homePage.Project?.Id ?? homePage.Home?.Id ?? UnsortedProject));
                DrawProjectPage(homePage.Home, homePage.Project, owned, now);
                DrawMoveChoice();
                DrawVendorChoice();
                DrawUndo();
            },
            HomeLinks(),
            SideKind.Homes);

        // A furnishing let go anywhere but over a project stays where it was. The list has taken it by now.
        if (draggingItem is not null && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            draggingItem = null;
        }

        DrawDeleteModal();
        DrawCraftingModal();
    }

    /// <summary>The file dialog and the questions about a layout, on every page that can import one.</summary>
    private void DrawProjectWindows()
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
    }

    /// <summary>The page beside the list: the project's name and the two views, then the open one.</summary>
    private void DrawProjectPage(Estate? home, DecorProject? project, Dictionary<uint, int> owned, DateTimeOffset now)
    {
        var data = plugin.Store.Data;
        var items = home is not null && project is null ? [] : DecorProjects.ItemsOf(data.Wishlist, project?.Id, data.DecorProjects).ToList();
        var view = ViewOf(home);
        if (home is not null && view == HomeView.Garden)
        {
            DrawGardenLine(home, now);
            DrawPageAsks(home, project);
            DrawGarden(home, now);
            return;
        }

        if (home is not null || project is not null)
        {
            DrawProjectLine(home, project, items.Sum(i => i.Quantity));
            DrawPageAsks(home, project);
        }

        if (view == HomeView.Upkeep && home is not null)
        {
            DrawUpkeep(home, now);
            return;
        }

        if (view == HomeView.Upkeep && project is not null)
        {
            DrawProjectNotes(project, now);
            return;
        }

        if (project is null && home is not null)
        {
            DrawNoProject(home);
            return;
        }

        // Prices still load while a project is open: the planner fetches missing or old ones for the total, and the live
        // feed keeps them current. It's the selection Shopping plans for this project, with what is ticked beside it, so
        // the two never replan each other's.
        plugin.Prices.Live.Want(items.Select(i => i.ItemId));
        plugin.Planner.Get(project, items, owned, OthersOf(project));
        if (!GoesOn("project steps"))
        {
            return;
        }

        var pieces = BreakdownOf(project, items);
        var id = project?.Id ?? UnsortedProject;
        ProjectStep? last = openSteps.TryGetValue(id, out var was) ? was : null;

        // While a row is open its step stays, also when the player says that its last piece is there.
        var held = items.Exists(i => i.Id == decorOpenRow) ? last : null;
        var step = ProjectSteps.Open(pieces, home is not null, last, held);
        if (pieces.Required > 0)
        {
            step = DrawSteps(home, project, items, pieces, step, held);
            openSteps[id] = step;
            if (!GoesOn("project step"))
            {
                return;
            }
        }

        switch (step)
        {
            case ProjectStep.Review:
                DrawReview(project, items);
                break;
            case ProjectStep.Retrieve:
                DrawToRetrieve(project, items);
                break;
            case ProjectStep.Ready:
                DrawReadyToPlace(home, project, items);
                break;
            case ProjectStep.Placed:
                DrawPlaced(home, project, items, pieces);
                break;
            default:
                DrawToAcquire(project, items);
                break;
        }
    }

    /// <summary>Gets a list's breakdown standing alone: what the list, goals and the page count.</summary>
    private ProjectBreakdown BreakdownOf(DecorProject? project, List<WishlistItem> items)
    {
        var skipped = plugin.Planner.OverridesOf(project)?.SkippedItems;
        return ProjectBreakdown.Of(items.Select(i => (plugin.Plans.LineAlone(i), skipped?.Contains(i.ItemId) == true && i.ItemId != 0)));
    }

    /// <summary>
    /// The project's name with its menu, what it holds, and the two views of the page. A project without a home has its name
    /// on the picture already.
    /// </summary>
    private void DrawProjectLine(Estate? home, DecorProject? project, int pieces)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var small = SmallPage;
        var at = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X / scale;
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        var tabs = HomeViewsWidth(home, small);

        // The way to more furnishings stands after the name and what the project holds. A small window has only its plus.
        const string Add = "Add";
        using var low = new Widgets.Buttons(small ? 24 : 28);
        var add = project is null ? 0 : (small ? ImGui.GetFrameHeight() : Widgets.IconTextButtonWidth(FontAwesomeIcon.Plus, Add)) / scale;
        var addGap = small ? 9 : 14;
        float pencil = home is null || project is null ? 0 : small ? 24 : 30;
        var room = width - tabs - (small ? 14 : 24) - (project is null ? 0 : add + addGap) - pencil;

        var (font, line, gap, icon) = small ? (fonts.Stat, 22.5f, 7f, 10f) : (fonts.Heading, 26.4f, 9f, 12f);
        var name = project is null ? "No project yet" : home is null ? "Furnishings" : project.Name;
        var shown = pen.Fit(font, name, Math.Max(40, room - (project is null ? 0 : gap + icon)));
        var end = pen.Write(font, 0, 0, line, Theme.Text, shown);
        if (project is not null)
        {
            var size = new Vector2(end + gap + icon, line) * scale;
            var open = ImGui.InvisibleButton("##project-name", size);
#if TEST_COMMANDS
            Qa.TestHook.Press("project.menu", ref open);
#endif
            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (shown != name)
                {
                    Widgets.Tooltip(name);
                }
            }

            pen.Icon(FontAwesomeIcon.ChevronDown, end + gap + (icon / 2), (line / 2) + 1, icon, Theme.Text);
            Widgets.Outline(at, at + size, 4 * scale);
            if (open)
            {
                ImGui.OpenPopup(ProjectMenu);
            }

            end += gap + icon;

            // A project without a home has its name, and the pencil, on the picture.
            if (home is not null)
            {
                DrawPencil(pen, project, end + (small ? 5 : 7), 0, line, small ? 11 : 13, Theme.Text, pen.At(0, line + 6));
                end += pencil;
            }
        }

        // What it holds, where there's room beside the name.
        if (project is not null && ProjectText.Holds(project.Side, pieces) is { Length: > 0 } holds)
        {
            var note = small ? fonts.Note : fonts.Body;
            float after = small ? 9 : 12;
            if (end + after + pen.Width(note, holds) <= room + pencil)
            {
                end = pen.Stand(note, end + after, pen.Foot(font, line), Theme.Muted, holds);
            }
        }

        if (project is not null)
        {
            ImGui.SetCursorScreenPos(pen.At(end + addGap, (line - (small ? 24 : 28)) / 2));
            var clicked = small ? Widgets.IconButton("##add-furnishings", FontAwesomeIcon.Plus, filled: true) : Widgets.IconTextButton(FontAwesomeIcon.Plus, $"{Add}##furnishings");
#if TEST_COMMANDS
            Qa.TestHook.Press("project.add", ref clicked);
#endif
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip($"Pick furnishings for {project.Name}.");
            }

            if (clicked)
            {
                OpenBrowse(project);
            }
        }

        DrawHomeViews(pen, home, width, line, small);
    }

    /// <summary>Gets what the page shows of a home. Without a garden there's nothing to see of it.</summary>
    private HomeView ViewOf(Estate? home) => homeView == HomeView.Garden && home?.Garden is not { Planters.Count: > 0 } ? HomeView.Decorate : homeView;

    private static (HomeView View, string Name)[] ViewsOf(Estate? home, bool small)
    {
        (HomeView, string) upkeep = (HomeView.Upkeep, home is null ? "Notes" : small ? "Upkeep" : "Upkeep and notes");
        return home?.Garden is { Planters.Count: > 0 }
            ? [(HomeView.Decorate, "Decorate"), (HomeView.Garden, "Garden"), upkeep]
            : [(HomeView.Decorate, "Decorate"), upkeep];
    }

    private static float BetweenViews(bool small) => small ? 14 : 20;

    private static float HomeViewsWidth(Estate? home, bool small) =>
        Widgets.TabsWidth([.. ViewsOf(home, small).Select(v => v.Name)], BetweenViews(small)) / ImGuiHelpers.GlobalScale;

    /// <summary>The page's views at the end of its first line. Leaves the cursor under that line.</summary>
    private void DrawHomeViews(Lettering pen, Estate? home, float width, float line, bool small)
    {
        var views = ViewsOf(home, small);
        var open = Math.Max(0, Array.FindIndex(views, v => v.View == ViewOf(home)));
        ImGui.SetCursorScreenPos(pen.At(width - HomeViewsWidth(home, small), small ? -3 : -1));
        if (Widgets.UnderlineTabs("home-views", [.. views.Select(v => v.Name)], ref open, between: BetweenViews(small)))
        {
            homeView = views[open].View;
        }

        var full = Theme.Display == DisplayOption.Immersive;
        ImGui.SetCursorScreenPos(pen.At(0, line + (small ? 9 : full ? 10 : 8) + (ViewOf(home) == HomeView.Upkeep ? 5 : 0)));
    }

    /// <summary>What the project's menu and the header's button ask for: another home, a new project or a layout to import.</summary>
    private void DrawPageAsks(Estate? home, DecorProject? project)
    {
        if (newProjectAsked)
        {
            newProjectAsked = false;
            newProjectName = string.Empty;
            ImGui.OpenPopup(NewProjectMenu);
        }

        if (importAsked)
        {
            importAsked = false;
            AskForLayout();
        }

        if (project is not null)
        {
            DrawProjectMenu(home, project);
            DrawHomePopup(project);
        }

        DrawNewProjectPopup(home);
        DrawImportLayoutPopup(home);
    }

    /// <summary>What a home shows that has no project yet: the three ways to one.</summary>
    private void DrawNoProject(Estate home)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGuiHelpers.ScaledDummy(6f);
        using (plugin.Fonts.Body.Push())
        {
            Widgets.WrappedText(Theme.Muted, "A project lists the furnishings you want here, says where the ones you own are, and gets the rest.");
        }

        ImGuiHelpers.ScaledDummy(8f);
        var import = Widgets.PrimaryButton("Import a layout", icon: FontAwesomeIcon.FolderOpen);
#if TEST_COMMANDS
        Qa.TestHook.Press("home.import-layout", ref import);
#endif
        if (import)
        {
            importAsked = true;
        }

        ImGui.SameLine(0, 10 * scale);
        var start = Widgets.Button("Start an empty project");
#if TEST_COMMANDS
        Qa.TestHook.Press("home.new-project", ref start);
#endif
        if (start)
        {
            newProjectAsked = true;
        }

        var loose = LooseProjects();
        if (loose.Count == 0)
        {
            return;
        }

        ImGuiHelpers.ScaledDummy(14f);
        Widgets.GroupName("Or use one of your projects here");
        DrawScroll("##loose-projects", ImGui.GetWindowPos().Y + ImGui.GetWindowHeight(), () =>
        {
            foreach (var project in loose)
            {
                DrawLooseProject(home, project);
            }
        });
    }

    private void DrawLooseProject(Estate home, DecorProject project)
    {
        const float Tall = 46, Side = 32;
        const string Use = "Use it here";
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X / scale;
        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        Widgets.Rule(start, width * scale);
        DrawProjectPicture(project, pen.At(0, (Tall - Side) / 2), Side * scale);
        var end = width - (Widgets.LinkWidth(Use) / scale);
        var room = end - 16 - Side - 12;
        pen.Write(fonts.Strong, Side + 12, 4, 21, Theme.Text, pen.Fit(fonts.Strong, project.Name, room));
        pen.Write(fonts.Note, Side + 12, 24, 18, Theme.Muted, pen.Fit(fonts.Note, ProjectText.About(project, ProgressOf(project)), room));
        ImGui.SetCursorScreenPos(pen.At(end, (Tall - 21) / 2));
        var use = Widgets.LinkText($"{Use}##use-{project.Id}");
#if TEST_COMMANDS
        Qa.TestHook.Press($"home.use.{project.Name}", ref use);
#endif
        if (use)
        {
            LinkHome(project, home);
            OpenProjectPage(project.Id);
        }

        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(width, Tall) * scale);
    }
}
