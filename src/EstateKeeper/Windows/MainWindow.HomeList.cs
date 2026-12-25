using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>
/// The list beside a home's page (Renomaly approved the Daylight mock-ups, 2026-12-23): the player's own homes, the ones
/// shared with them, and the projects that have no home yet. A smaller window has it under the name on the picture.
/// </summary>
internal sealed partial class MainWindow
{
    private const string NewProjectMenu = "##new-project-popup";
    private const string ImportMenu = "##import-layout-popup";

    private readonly LayoutFinder layoutFinder = new();

    // The import menu that opens as soon as the layouts are looked through: the list's or the page's.
    private (uint Menu, long At)? importMenuAsked;

    // How long a project's figures stand before they're added up again. An edit does that at once.
    private const long ProgressMs = 1_000;
    private readonly Dictionary<Guid, (DecorProgress Progress, int Placed, long Plans, long At)> projectProgress = [];

    /// <summary>Gets how far a project is, or the furnishings that aren't in one.</summary>
    private DecorProgress ProgressOf(DecorProject? project) => FiguresOf(project).Progress;

    /// <summary>Gets how many of a project's pieces are placed.</summary>
    private int PlacedIn(DecorProject project) => FiguresOf(project).Placed;

    private (DecorProgress Progress, int Placed) FiguresOf(DecorProject? project)
    {
        var id = project?.Id ?? UnsortedProject;
        var (ticks, plans) = (Environment.TickCount64, plugin.Plans.Generation);
        if (projectProgress.TryGetValue(id, out var known) && known.Plans == plans && ticks - known.At < ProgressMs)
        {
            return (known.Progress, known.Placed);
        }

        var data = plugin.Store.Data;
        var items = DecorProjects.ItemsOf(data.Wishlist, project?.Id, data.DecorProjects).ToList();
        var progress = DecorProjects.Progress(items, plugin.Plans.HaveAlone, plugin.WishCost);
        var placed = items.Sum(i => plugin.Plans.LineAlone(i).Availability.At(ProjectStep.Placed));
        projectProgress[id] = (progress, placed, plans, ticks);
        return (progress, placed);
    }

    private string? NameOf(ulong character) => plugin.Store.Characters.Find(character)?.Name;

    private void DrawHomeList()
    {
        var estates = plugin.Store.Estates;
        var now = DateTimeOffset.UtcNow;
        if (!listBeside && DrawSideAction("all-homes", "All your homes", FontAwesomeIcon.Home))
        {
            // Beside the page, "Homes" over the picture leads there.
            OpenPage(MainTab.Estates);
            sidePicked = true;
        }

        DrawSideGroup("Your properties", count: estates.All.Count, above: listBeside ? 0 : 3);
        if (estates.All.Count == 0)
        {
            DrawSideNote("Log in on a character that owns a home, and it shows here.");
        }

        foreach (var home in estates.All)
        {
            DrawHomeRow(home, now);
        }

        if (estates.Shared.Count > 0)
        {
            DrawSideGroup("Shared with you", count: estates.Shared.Count, above: 3);
            foreach (var home in estates.Shared)
            {
                DrawHomeRow(home, now);
            }
        }

        var loose = LooseProjects();
        DrawSideGroup("Projects", ruled: true, count: loose.Count);
        (Guid One, Guid Other)? moved = null;
        for (var i = 0; i < loose.Count; i++)
        {
            // Dragged past a neighbour, they change places (Renomaly, 2026-12-14).
            if (DrawLooseRow(loose[i]) is var step && step != 0 && i + step >= 0 && i + step < loose.Count)
            {
                moved = (loose[i].Id, loose[i + step].Id);
            }
        }

        if (HasWishes() || homePage is { Home: null, Project: null })
        {
            DrawLooseRow(null);
        }

        if (DrawSideAction("new-project", "New project", FontAwesomeIcon.Plus))
        {
            newProjectName = string.Empty;
            ImGui.OpenPopup(NewProjectMenu);
        }

        if (DrawSideAction("import-layout", "Import a layout", FontAwesomeIcon.FolderOpen))
        {
            AskForLayout();
        }

        // The list draws its rows without gaps; what opens from it keeps the usual ones.
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(10, 8) * ImGuiHelpers.GlobalScale))
        {
            DrawNewProjectPopup(null);
            DrawImportLayoutPopup(null);
        }

        if (moved is { } swap && DecorProjects.Swap(plugin.Store.Data.DecorProjects, swap.One, swap.Other))
        {
            ImGui.ResetMouseDragDelta();
            plugin.Store.Save();
        }
    }

    /// <summary>The pages at the list's end.</summary>
    private IReadOnlyList<SideLink> HomeLinks() =>
    [
        new("Browse furnishings", null, false, () => OpenPage(MainTab.Browse)),
        new("Everything you own", Figure(CurrentStock().Pieces), false, () => OpenPage(MainTab.Owned)),
        new("Address Book", SavedHouses.Count > 0 ? Figure(SavedHouses.Count) : null, false, () => OpenPage(MainTab.AddressBook)),
    ];

    /// <summary>One of the homes: its name, where it is and whether somebody has to visit it.</summary>
    private void DrawHomeRow(Estate home, DateTimeOffset now)
    {
        var status = plugin.Store.Estates.Status(home, now);
        var visit = HomeText.Visit(status, now, TimeZoneInfo.Local);
        var gone = status.State == DemolitionState.NoMembers;
        var size = HouseSize(home);
        var named = home.Nickname is { Length: > 0 };
        var company = home is { Kind: EstateKind.FreeCompanyHouse, Shared: false };
        var where = HomeText.ShortAddress(home);
        var card = HomeText.Card(home, size);
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var row = new SideRow(
            $"home-{home.Id}",
            card.Name,
            !named ? HomeText.About(home, size, NameOf) : company ? $"{where}, FC" : where,
            card.About,
            string.Empty,
            null,
            Chosen: homePage.Home?.Id == home.Id,
            Aside: gone ? null : visit.Left.Length > 0 ? visit.Left : company ? "FC" : named ? HousingInfo.ShortName(home.District) : HomeText.Brief(home, size),
            Due: visit.Left.Length > 0,
            Tip: string.Join('\n', new[] { gone ? $"{visit.Line}." : null, named ? card.Name : null, HomeText.Address(home), HomeText.About(home, size, NameOf) }.OfType<string>()),
            Wide: true,
            Mark: gone ? FontAwesomeIcon.UsersSlash : null);
        var (opened, _, _) = DrawSideRow(row, (at, size) => DrawHomePicture(home, at, size), () => DrawHomeRowMenu(home));
        if (opened)
        {
            OpenHome(home.Id);
        }

        // A furnishing dropped on a home goes to the project that was last open there.
        if (ProjectIn(home) is { } project)
        {
            TakeDropped(project, project.Id, start, new Vector2(start.X + width, ImGui.GetCursorScreenPos().Y));
        }
    }

    private void DrawHomeRowMenu(Estate home)
    {
        if (Trip.For(home) is { } trip)
        {
            TravelMenuItem(trip.Place, "Travel there");
        }

        if (ImGui.MenuItem("Upkeep and notes"))
        {
            OpenHome(home.Id);
            upkeepOpen = true;
            sidePicked = true;
        }

        Widgets.Divider();
        ImGui.TextColored(Theme.Muted, "Name");
        DrawHomeName(home, 220);
    }

    /// <summary>One of the projects without a home, or the furnishings that are in none. Returns the way it was dragged.</summary>
    private int DrawLooseRow(DecorProject? project)
    {
        var id = project?.Id ?? UnsortedProject;
        var progress = ProgressOf(project);
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var row = new SideRow(
            $"project-{id}",
            project?.Name ?? "Unsorted wishlist",
            ProjectText.Row(project, progress),
            null,
            string.Empty,
            null,
            Chosen: homePage.Home is null && (homePage.Project?.Id ?? UnsortedProject) == id,
            Moves: project is not null,
            Aside: progress.Needed > 0 ? ProjectText.Percent(progress) : "Empty",
            Wide: true);
        var (opened, _, step) = DrawSideRow(
            row,
            (at, picture) => DrawProjectPicture(project, at, picture),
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

    /// <summary>Asks for a new project's name.</summary>
    /// <param name="home">The home it's for, or null for a project without one.</param>
    private void DrawNewProjectPopup(Estate? home)
    {
        if (DrawNamePopup(NewProjectMenu, "Name the project", "Living room", ref newProjectName) is not { } name)
        {
            return;
        }

        OpenProjectPage(AddProject(name, home).Id);
        sidePicked = true;
    }

    private DecorProject AddProject(string name, Estate? home)
    {
        var project = new DecorProject { Name = name, EstateId = home?.Id, CreatedAt = DateTimeOffset.UtcNow };
        plugin.Store.Data.DecorProjects.Insert(0, project);
        plugin.Store.Save();
        return project;
    }

    /// <summary>Opens the import menu of the list or page that is drawn, once it's known which layouts are new.</summary>
    private void AskForLayout()
    {
        importMenuAsked = (ImGui.GetID(ImportMenu), Environment.TickCount64);
        layoutFinder.Look(plugin.Store.Data.DecorProjects);
    }

    /// <summary>The newest layouts in the folders the player has imported from: a click is all one of them takes.</summary>
    /// <param name="home">The home it's for, or null for a project without one.</param>
    /// <returns>Whether there are any.</returns>
    private bool DrawNewestLayouts(Estate? home)
    {
        var rows = SavedLayouts.Rows(layoutFinder.Found, plugin.Store.Data.DecorProjects);
        if (rows.Count == 0)
        {
            return false;
        }

        var scale = ImGuiHelpers.GlobalScale;
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero))
        {
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() - (10 * scale));
            ImGui.BeginGroup();
            DrawSideGroup("Your newest layouts", above: 4);
            foreach (var (layout, use, project) in rows)
            {
                var saved = $"saved {Core.Lottery.AlertMessages.Ago(DateTimeOffset.UtcNow - layout.SavedAt)}";
                var renamed = project is not null && project.Name != layout.Name;
                var about = use switch
                {
                    SavedLayoutUse.Update => renamed ? $"{saved}, updates {project!.Name}" : $"{saved}, updates the project",
                    SavedLayoutUse.Open => renamed ? $"already in {project!.Name}" : "already imported",
                    _ => saved,
                };
                var row = new SideRow($"layout-{layout.Path}", layout.Name, about, null, string.Empty, null, false);
                if (!DrawSideRow(row, (at, picture) => DrawLayoutPicture(project, at, picture.Y * ImGuiHelpers.GlobalScale)).Opened)
                {
                    continue;
                }

                ImGui.CloseCurrentPopup();
                switch (use)
                {
                    case SavedLayoutUse.Update:
                        OpenProjectPage(project!.Id);
                        StartLayoutUpdate(project, layout.Path);
                        break;
                    case SavedLayoutUse.Open:
                        OpenProjectPage(project!.Id);
                        break;
                    default:
                        StartImport(layout.Path, home?.Id);
                        break;
                }
            }

            ImGui.Dummy(new Vector2(320, 8) * scale);
            ImGui.EndGroup();
        }

        return true;

        void DrawLayoutPicture(DecorProject? project, Vector2 at, float side)
        {
            if (project is not null)
            {
                DrawProjectPicture(project, at, side);
            }
            else
            {
                DrawPaperPicture(FontAwesomeIcon.DraftingCompass, at, side);
            }
        }
    }

    /// <summary>Says which files can be imported, and asks for one.</summary>
    /// <param name="home">The home it's for, or null for a project without one.</param>
    private void DrawImportLayoutPopup(Estate? home)
    {
        if (importMenuAsked is { } asked && asked.Menu == ImGui.GetID(ImportMenu) && !layoutFinder.Looking)
        {
            // When the player went to another page meanwhile, it doesn't open by itself once they're back.
            importMenuAsked = null;
            if (Environment.TickCount64 - asked.At < 2000)
            {
                ImGui.OpenPopup(ImportMenu);
            }
        }

        using var popup = Widgets.Popup(ImportMenu);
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
        var newest = DrawNewestLayouts(home);
        if (newest ? Widgets.IconTextButton(FontAwesomeIcon.FolderOpen, "Another file") : Widgets.PrimaryButton("Choose a file", icon: FontAwesomeIcon.FolderOpen))
        {
            var into = home?.Id;
            fileDialog.OpenFileDialog("Import a Re:MakePlace layout", "Layout files{.json},.*", (ok, path) =>
            {
                if (ok)
                {
                    StartImport(path, into);
                }
            });
            sidePicked = true;
            ImGui.CloseCurrentPopup();
        }

#if QA_BUILD
        Qa.QaProbe.MarkItem("side-list.choose-file");
#endif
    }
}
