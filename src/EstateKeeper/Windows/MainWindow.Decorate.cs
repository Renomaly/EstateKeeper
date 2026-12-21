using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Money;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace EstateKeeper.Windows;

/// <summary>
/// The Decorate tab (Renomaly's approved concept estatekeeper/decorate-concept.png, 2026-12-13): Projects (furnishings grouped
/// by room or imported layout, with where to get each and a materials list), Furnishings you own, and Materials.
/// </summary>
internal sealed partial class MainWindow
{
    private static readonly Guid UnsortedProject = Guid.Empty;

    private readonly FileDialogManager fileDialog = new();
    private int decorSection;
    private int? pendingDecorSection;
    private Guid decorProject = UnsortedProject;
    // The item whose Crafting details are open, from its ••• menu.
    private Guid? craftItem;
    private bool decorProjectRestored;

    /// <summary>Gets the project open in Decorate, or null for the unsorted wishlist.</summary>
    internal Guid? OpenDecorProject => decorProject == UnsortedProject ? null : decorProject;
    private string decorSearch = string.Empty;
    private string ownedSearch = string.Empty;
    private bool decorAdding;
    private readonly HashSet<string> materialsOpen = new(StringComparer.Ordinal);
    private string decorItemSearch = string.Empty;
    private string newProjectName = string.Empty;
    private string? importMessage;
    private string renameProject = string.Empty;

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
        var data = plugin.Store.Data;
        var owned = FurnishingInventory.Totals(data.Furnishings);
        if (pendingDecorSection is { } pending)
        {
            decorSection = pending;
            pendingDecorSection = null;
        }

        // Two sections: Materials became a fold at the bottom of each project's Furnishings (Renomaly approved
        // estatekeeper/decorate-checklist-concept.png, 2026-12-16).
        // Retrieval across every project (restructure phase 4, A-decorate-project-retrieval.png): one retainer visit can serve all houses.
        decorSection = Math.Clamp(decorSection, 0, 2);
        Widgets.UnderlineTabs("decor-sections", ["Projects", "Furnishings you own", "Retrieval · all projects"], ref decorSection, [null, owned.Values.Sum().ToString("N0", System.Globalization.CultureInfo.InvariantCulture), null]);

        ImGuiHelpers.ScaledDummy(2f);
        switch (decorSection)
        {
            case 1: DrawOwnedFurnishings(owned); break;
            case 2: DrawAllRetrieval(); break;
            default: DrawProjects(owned); DrawDeleteModal(); break;
        }
    }

    /// <summary>
    /// Planner › Furnishings (Renomaly chose "make it a summary", 2026-12-13, concept estatekeeper/planner-furnishings-concept.png):
    /// the Decorate projects that count towards this goal, with progress and gil left. All editing happens in Decorate.
    /// </summary>
    private void DrawGoalFurnishings(Budget goal)
    {
        var data = plugin.Store.Data;
        var owned = FurnishingInventory.Totals(data.Furnishings);
        var projects = data.DecorProjects.Where(p => p.GoalId == goal.Id).ToList();
        var loose = DecorProjects.ItemsOf(data.Wishlist, null, data.DecorProjects).Where(w => w.GoalId == goal.Id).ToList();
        var rows = projects.Select(p => (Id: p.Id, Name: p.Name, Subtitle: string.Empty, Project: (DecorProject?)p, Items: DecorProjects.ItemsOf(data.Wishlist, p.Id, data.DecorProjects).ToList())).ToList();
        if (loose.Count > 0)
        {
            rows.Add((UnsortedProject, "Unsorted wishlist", $"{loose.Count} items for this goal", null, loose));
        }

        var total = rows.Sum(r => DecorProjects.Progress(r.Items, plugin.Plans.HaveAlone, plugin.WishCost).GilLeft);
        Widgets.Eyebrow($"Projects for this goal · {Gil.Short(total)} gil left");
        const string open = "Open Decorate →";
        Widgets.SameLineRight(ImGui.CalcTextSize(open).X);
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.Accent))
        {
            if (ImGui.Selectable(open, false, ImGuiSelectableFlags.None, ImGui.CalcTextSize(open)))
            {
                OpenDecorate(null);
            }
        }

        ImGuiHelpers.ScaledDummy(2f);
        if (rows.Count == 0)
        {
            Widgets.Hint("No decorating projects count towards this goal yet. Link one below, or make one in the Decorate tab.");
        }

        foreach (var row in rows)
        {
            var progress = DecorProjects.Progress(row.Items, plugin.Plans.HaveAlone, plugin.WishCost);
            var subtitle = row.Project is { } p ? ProjectSubtitle(p, progress) : row.Subtitle;
            using (ImRaii.Group())
            {
                ImGui.TextColored(Theme.Text, row.Name);
                ImGui.TextColored(Theme.Muted, subtitle);
                ImGui.SetNextItemWidth(Math.Min(260 * ImGuiHelpers.GlobalScale, ImGui.GetContentRegionAvail().X));
                Widgets.ProgressLine((float)progress.Fraction, Theme.Entry);
            }

            var left = progress.GilLeft > 0 ? $"{Gil.Short(progress.GilLeft)} left" : "Nothing left to buy";
            var link = "Open";
            var y = ImGui.GetItemRectMin().Y + ((ImGui.GetItemRectSize().Y - ImGui.GetTextLineHeight()) / 2);
            Widgets.SameLineRight(ImGui.CalcTextSize(left).X + ImGui.CalcTextSize(link).X + ImGui.GetStyle().ItemSpacing.X);
            ImGui.SetCursorScreenPos(new Vector2(ImGui.GetCursorScreenPos().X, y));
            ImGui.TextColored(Theme.Text, left);
            ImGui.SameLine();
            using (ImRaii.PushColor(ImGuiCol.Text, Theme.Accent))
            {
                if (ImGui.Selectable($"{link}##open-{row.Id}", false, ImGuiSelectableFlags.None, ImGui.CalcTextSize(link)))
                {
                    OpenDecorate(row.Id);
                }
            }

            ImGui.Separator();
        }

        ImGui.TextColored(Theme.Muted, "Counted in this goal's budget");
        var totalText = $"{total:N0} gil";
        Widgets.SameLineRight(ImGui.CalcTextSize(totalText).X);
        ImGui.TextColored(Theme.Text, totalText);

        var unlinked = data.DecorProjects.Where(p => p.GoalId != goal.Id && !p.IsShoppingList).ToList();
        if (unlinked.Count > 0)
        {
            ImGuiHelpers.ScaledDummy(4f);
            ImGui.SetNextItemWidth(260 * ImGuiHelpers.GlobalScale);
            using var combo = ImRaii.Combo("##link-project", "+ Link a project to this goal");
            if (combo)
            {
                foreach (var project in unlinked)
                {
                    if (ImGui.Selectable($"{project.Name}##link-{project.Id}"))
                    {
                        project.GoalId = goal.Id;
                        DecorProjects.SyncGoals(data.DecorProjects, data.Wishlist);
                        plugin.Store.Save();
                    }
                }
            }
        }
    }

    /// <summary>
    /// Opens a list's plan, which lives only in the Shopping tab now (restructure phase 4): a shopping list, a Decorate
    /// project, or the unsorted wishlist (null). A project that no longer exists opens the unsorted wishlist.
    /// </summary>
    internal void OpenShoppingPlanner(Guid? project)
    {
        var found = project is { } id ? plugin.Store.Data.DecorProjects.FirstOrDefault(p => p.Id == id) : null;
        OpenShoppingSource(ShoppingSource.Of(found), 1);
    }

    /// <summary>
    /// Reopens a past run's sources on the Shopping tab's Plan view, the way it shopped (restructure phase 5): its
    /// first source that is left open, the others ticked with it. Returns the source opened, or null when every one of
    /// them was deleted.
    /// </summary>
    internal ShoppingSource? ReopenRun(ShoppingRunRecord record)
    {
        if (ShoppingSources.Reopen(record, plugin.Store.Data.DecorProjects) is not { } reopen)
        {
            return null;
        }

        if (!plugin.Shopping.Running && shoppingOpen is { } old && old != reopen.Open)
        {
            plugin.Planner.SetExtras(old.ProjectId, []);
        }

        OpenShoppingSource(reopen.Open, 1);
        plugin.Planner.SetExtras(reopen.Open.ProjectId, reopen.Extras.Select(s => s.Id));
        combinedOpenRow = null;
        return reopen.Open;
    }

    /// <summary>
    /// "Back to planner" from the review: the Shopping tab's Plan view of the selection the review was pinned to, else
    /// of the source the Shopping tab has open, which is the one the review follows.
    /// </summary>
    internal void OpenReviewedPlan(Guid? projectId, bool pinned)
    {
        if (pinned)
        {
            OpenShoppingPlanner(projectId);
            return;
        }

        RestoreShoppingSource();
        if (shoppingOpen is { } open)
        {
            OpenShoppingSource(open, 1);
        }
        else
        {
            tab = (int)Core.Dashboard.MainTab.Shopping;
        }
    }

    /// <summary>Opens a source in the Shopping tab's To buy view with one item's row open, for its prices across the region.</summary>
    internal void OpenShoppingItem(ShoppingSource source, WishlistItem item)
    {
        OpenShoppingSource(source, 0);
        decorSourceOpenRow = item.Id;
        shoppingOpenRow = item.Id;
        combinedOpenRow = item.ItemId;
        shoppingScrollTo = item.Id;
    }

    private void OpenDecorate(Guid? project)
    {
        tab = (int)Core.Dashboard.MainTab.Decorate;
        decorSection = 0;
        pendingDecorSection = 0;
        if (project is { } id)
        {
            decorProject = id;
            decorProjectRestored = true;
        }
    }

    private void DrawProjects(Dictionary<uint, int> owned)
    {
        var data = plugin.Store.Data;
        // Opens on the project that was open last time (Renomaly, 2026-12-14).
        if (!decorProjectRestored)
        {
            decorProjectRestored = true;
            decorProject = plugin.Configuration.DecorLastProject;
        }

        if (decorProject != UnsortedProject && data.DecorProjects.All(p => p.Id != decorProject || p.IsShoppingList))
        {
            decorProject = UnsortedProject;
        }

        if (plugin.Configuration.DecorLastProject != decorProject)
        {
            plugin.Configuration.DecorLastProject = decorProject;
            plugin.SaveConfiguration();
        }

        var railWidth = 260 * ImGuiHelpers.GlobalScale;
        using (var rail = ImRaii.Child("##decor-rail", new Vector2(railWidth, -1), true))
        {
            if (rail)
            {
                // Newest first; drag a project up or down to reorder (Renomaly, 2026-12-14).
                (Guid Id, int Step)? move = null;
                // Shopping tab lists live on their own tab (general shopping, 2026-12-17).
                foreach (var project in data.DecorProjects.Where(p => !p.IsShoppingList))
                {
                    var items = DecorProjects.ItemsOf(data.Wishlist, project.Id, data.DecorProjects);
                    var goalName = project.GoalId is { } goalId ? data.Budgets.FirstOrDefault(b => b.Id == goalId)?.Name : null;
                    var source = (project.Source == DecorSource.ReMakePlace ? "Re:MakePlace layout" : "Your project") + (goalName is null ? string.Empty : $" · for {goalName}");
                    var step = DrawProjectRow(project.Id, project.Name, source, DecorProjects.Progress(items, plugin.Plans.HaveAlone, plugin.WishCost), true);
                    if (step != 0)
                    {
                        move = (project.Id, step);
                    }

                    if (ImGui.BeginPopup($"##project-context-{project.Id}"))
                    {
                        if (ImGui.Selectable("Delete project"))
                        {
                            deletePending = project.Id;
                        }

                        ImGui.EndPopup();
                    }
                }

                if (move is { } m && DecorProjects.Move(data.DecorProjects, m.Id, m.Step))
                {
                    ImGui.ResetMouseDragDelta();
                    plugin.Store.Save();
                }

                // With no projects the rail was only the Unsorted wishlist, with no hint what a project is for (open live checks).
                if (!data.DecorProjects.Any(p => !p.IsShoppingList))
                {
                    ImGui.PushTextWrapPos(0);
                    ImGui.TextColored(Theme.Faint, "No projects yet. Make one for a room or a house, or import a Re:MakePlace layout, with the buttons below.");
                    ImGui.PopTextWrapPos();
                }

                var unsorted = DecorProjects.ItemsOf(data.Wishlist, null, data.DecorProjects).ToList();
                var unsortedProgress = DecorProjects.Progress(unsorted, plugin.Plans.HaveAlone, plugin.WishCost);
                Widgets.Eyebrow("Not in a project");
                DrawProjectRow(UnsortedProject, "Unsorted wishlist", null, unsortedProgress, itemCount: unsorted.Count);

                // "+ New project" and "Import layout" side by side (Renomaly approved estatekeeper/project-list-concept.png, 2026-12-14).
                ImGuiHelpers.ScaledDummy(2f);
                var half = (ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X) / 2;
                if (Widgets.PrimaryButton("+ New project", new Vector2(half, 0)))
                {
                    newProjectName = string.Empty;
                    ImGui.OpenPopup("##new-project-popup");
                }

                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip("A list of furnishings for a room or a house, such as \"Living room\" or \"Garden\".");
                }

                if (DrawNamePopup("##new-project-popup", "Name the project", "Living room", ref newProjectName) is { } newName)
                {
                    var project = new DecorProject { Name = newName, CreatedAt = DateTimeOffset.UtcNow };
                    data.DecorProjects.Insert(0, project);
                    decorProject = project.Id;
                    plugin.Configuration.DecorProjectView = 0; // A new project starts on Furnishings, not the last view used (DalamudQA on PR 45).
                    plugin.Store.Save();
                }

                ImGui.SameLine();
                if (ImGui.Button("Import layout", new Vector2(half, 0)))
                {
                    fileDialog.OpenFileDialog("Import a Re:MakePlace layout", "Layout files{.json},.*", (ok, path) =>
                    {
                        if (ok)
                        {
                            ImportLayout(path);
                        }
                    });
                }

                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip("Pick a layout saved from Re:MakePlace (a .json file). It becomes a project listing every furnishing it uses, so you can see what you still need.");
                }

                // Fixtures too, when asked (approved mock-up, 2026-12-21). Remembered between imports.
                var fixtures = plugin.Configuration.DecorImportFixtures;
                if (ImGui.Checkbox("Include fixtures", ref fixtures))
                {
                    plugin.Configuration.DecorImportFixtures = fixtures;
                    plugin.SaveConfiguration();
                }

                ImGui.PushTextWrapPos();
                ImGui.TextColored(Theme.Faint, "Walls, floors, lights, roof, doors, windows and fences from the layout");
                ImGui.PopTextWrapPos();

                if (importMessage is { } message)
                {
                    ImGui.PushTextWrapPos();
                    ImGui.TextColored(Theme.Muted, message);
                    ImGui.PopTextWrapPos();
                }
            }
        }

        ImGui.SameLine();
        using var main = ImRaii.Child("##decor-main", new Vector2(-1, -1), false);
        if (!main)
        {
            return;
        }

        var selected = data.DecorProjects.FirstOrDefault(p => p.Id == decorProject);
        DrawProjectPanel(selected, owned);
    }

    private static string ProjectSubtitle(DecorProject project, DecorProgress progress)
    {
        var parts = new List<string>();
        if (project.Source == DecorSource.ReMakePlace)
        {
            parts.Add("Re:MakePlace");
        }

        parts.Add($"{progress.Have} of {progress.Needed}");
        if (progress.GilLeft > 0)
        {
            parts.Add($"{Gil.Short(progress.GilLeft)} left");
        }

        return string.Join(" · ", parts);
    }

    /// <summary>
    /// Draws one project in the rail as a card (Renomaly approved estatekeeper/project-list-concept.png, 2026-12-14):
    /// name, where it came from, owned on the left and gil left on the right, then the progress bar. Returns -1 or +1
    /// while it is dragged past a neighbour, else 0.
    /// </summary>
    private int DrawProjectRow(Guid id, string name, string? source, DecorProgress progress, bool draggable = false, int? itemCount = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var style = ImGui.GetStyle();
        var min = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var line = ImGui.GetTextLineHeight();
        var pad = new Vector2(10, 8) * scale;
        var gap = 4 * scale;
        var bar = itemCount is null;
        var height = (pad.Y * 2) + line + (source is null ? 0 : line + (1 * scale)) + gap + line + (bar ? gap + (6 * scale) : 0);
        var max = min + new Vector2(width, height);
        var selected = decorProject == id;
        if (ImGui.InvisibleButton($"##project-{id}", new Vector2(width, height)))
        {
            decorProject = id;
            decorAdding = false;
        }

        if (draggable)
        {
            ImGui.OpenPopupOnItemClick($"##project-context-{id}", ImGuiPopupFlags.MouseButtonRight);
        }

        var hovered = ImGui.IsItemHovered();
        var step = 0;
        if (draggable && ImGui.IsItemActive() && !hovered)
        {
            var dy = ImGui.GetMouseDragDelta(ImGuiMouseButton.Left).Y;
            step = dy < 0 ? -1 : dy > 0 ? 1 : 0;
        }

        var draw = ImGui.GetWindowDrawList();
        var rounding = 7 * scale;

        // A furnishing dragged from the list drops here (mock-up F, Renomaly 2026-12-19).
        var dropping = false;
        if (draggingItem is { } dragged && plugin.Store.Data.Wishlist.FirstOrDefault(w => w.Id == dragged) is { } item
            && (item.ProjectId ?? UnsortedProject) != id && ImGui.IsMouseHoveringRect(min, max))
        {
            dropping = true;
            if (ImGui.IsMouseReleased(ImGuiMouseButton.Left))
            {
                MoveItem(item, id == UnsortedProject ? null : id);
                draggingItem = null;
            }
        }

        draw.AddRectFilled(min, max, ImGui.GetColorU32(dropping ? Theme.WithAlpha(Theme.Accent, 0.18f) : selected ? Theme.Surface3 : hovered ? Theme.Surface2 : Theme.WithAlpha(Theme.Surface2, 0.55f)), rounding);
        draw.AddRect(min, max, ImGui.GetColorU32(selected || dropping ? Theme.Accent : Theme.Border), rounding, ImDrawFlags.None, (selected || dropping ? 1.5f : 1f) * scale);
        if (selected)
        {
            draw.AddRectFilled(min + new Vector2(0, pad.Y), new Vector2(min.X + (3 * scale), max.Y - pad.Y), ImGui.GetColorU32(Theme.Accent), 2 * scale);
        }

        var left = min.X + pad.X;
        var right = max.X - pad.X;
        var y = min.Y + pad.Y;
        var text = ImGui.GetColorU32(Theme.Text);
        var muted = ImGui.GetColorU32(Theme.Muted);
        draw.PushClipRect(new Vector2(left, min.Y), new Vector2(right, max.Y), true);

        // The name twice, a hair apart, stands in for the bold the game's font doesn't have.
        draw.AddText(new Vector2(left, y), text, name);
        draw.AddText(new Vector2(left + (0.7f * scale), y), text, name);
        y += line;
        if (source is not null)
        {
            y += 1 * scale;
            draw.AddText(new Vector2(left, y), ImGui.GetColorU32(Theme.Faint), source);
            y += line;
        }

        y += gap;
        var figure = itemCount is { } count ? $"{count}" : $"{progress.Have}";
        var after = itemCount is { } items ? (items == 1 ? " item" : " items") : $" of {progress.Needed} owned";
        draw.AddText(new Vector2(left, y), text, figure);
        draw.AddText(new Vector2(left + ImGui.CalcTextSize(figure).X, y), muted, after);
        if (progress.GilLeft > 0)
        {
            // The full figure when it fits beside "owned", the short one (7.4M) when it doesn't.
            var room = right - left - ImGui.CalcTextSize(figure + after).X - (10 * scale);
            var gil = $"{progress.GilLeft:N0}";
            if (ImGui.CalcTextSize(gil + " gil left").X > room)
            {
                gil = Gil.Short(progress.GilLeft);
            }

            var tail = ImGui.CalcTextSize(" gil left").X;
            draw.AddText(new Vector2(right - tail - ImGui.CalcTextSize(gil).X, y), text, gil);
            draw.AddText(new Vector2(right - tail, y), muted, " gil left");
        }
        else if (bar && progress.Needed > 0 && progress.Have >= progress.Needed)
        {
            draw.AddText(new Vector2(right - ImGui.CalcTextSize("Complete").X, y), ImGui.GetColorU32(Theme.Entry), "Complete");
        }

        draw.PopClipRect();
        if (bar)
        {
            y += line + gap + (1 * scale);
            var thick = 4 * scale;
            draw.AddRectFilled(new Vector2(left, y), new Vector2(right, y + thick), ImGui.GetColorU32(Theme.Surface3), thick / 2);
            var fraction = (float)progress.Fraction;
            if (fraction > 0)
            {
                draw.AddRectFilled(new Vector2(left, y), new Vector2(left + ((right - left) * fraction), y + thick), ImGui.GetColorU32(Theme.Entry), thick / 2);
            }
        }

        if (hovered && ImGui.CalcTextSize(name).X > right - left)
        {
            Widgets.Tooltip(name);
        }

        ImGui.SetCursorScreenPos(new Vector2(min.X, max.Y));
        ImGuiHelpers.ScaledDummy(3f);
        return step;
    }

    private void DrawProjectPanel(DecorProject? project, Dictionary<uint, int> owned)
    {
        var data = plugin.Store.Data;
        var items = DecorProjects.ItemsOf(data.Wishlist, project?.Id, data.DecorProjects).ToList();

        // The pinned header: name, where it came from, the actions, the two views and the view's main action. The
        // view below scrolls on its own, so the way back to the other view never scrolls away (Renomaly approved
        // estatekeeper/decorate-split-concept.png, 2026-12-16).
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(Theme.Text, project?.Name ?? "Unsorted wishlist");
        }

        var source = project?.FileName is { Length: > 0 } file
            ? $"Imported from {file}"
            : project is null ? "Furnishings not in a project" : project.Source == DecorSource.ReMakePlace ? "Re:MakePlace layout" : "Your project";
        var goalId = project?.GoalId;
        var towards = goalId is { } g && data.Budgets.FirstOrDefault(b => b.Id == g) is { } goal ? $"counts towards {goal.Name}" : null;
        if (project is null)
        {
            ImGui.TextColored(Theme.Muted, towards is null ? source : $"{source} · {towards}");
        }
        else
        {
            // "Re:MakePlace layout · for [home ▾] · counts towards …" (Renomaly approved
            // estatekeeper/project-home/project-home-concept.png, 2026-12-21).
            ImGui.TextColored(Theme.Muted, $"{source} · for");
            ImGui.SameLine();
            DrawProjectHome(project);
            if (towards is not null)
            {
                ImGui.SameLine();
                if (ImGui.GetContentRegionAvail().X < ImGui.CalcTextSize($"· {towards}").X)
                {
                    ImGui.NewLine();
                }

                ImGui.TextColored(Theme.Muted, $"· {towards}");
            }
        }
        DrawProjectActions(project, items);
        ImGuiHelpers.ScaledDummy(2f);

        // Decorate tells you what you need; the plan, its route and the run live in Shopping (restructure phase 4,
        // Renomaly approved estatekeeper/restructure/A-decorate-project-retrieval.png). Retrieval is the second view.
        var breakdown = ChecklistBreakdown(project, items);

        // Prices still load while a project is open: the planner fetches missing or old ones for "Left to pay" and the
        // estimate, and the live feed keeps them current. Nothing here goes to the review.
        plugin.Prices.Live.Want(items.Select(i => i.ItemId));
        // The same selection Shopping plans for this project (its ticked sources too), so the two never replan each other's.
        plugin.Planner.Get(project, items, owned, OthersOf(project));
        var shown = DrawProjectViews(
            items.Count == 0 || breakdown.Missing == 0 || plugin.Configuration.DecorProjectView != 0 ? null : (right, y) => DrawPlanShoppingButton(project, breakdown.Missing, right, y),
            counts: [null, breakdown.ToRetrieve.Pieces > 0 ? breakdown.ToRetrieve.Pieces.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) : null]);

        using var body = ImRaii.Child("##project-body", new Vector2(-1, -1), false);
        if (!body)
        {
            return;
        }

        if (decorAdding)
        {
            DrawDecorSearch(project);
            ImGuiHelpers.ScaledDummy(4f);
        }

        if (items.Count == 0)
        {
            Widgets.Hint(project is null
                ? "Furnishings you add here, or that aren't in a project, show in the unsorted wishlist."
                : "Click + Add item to add furnishings, or import a Re:MakePlace layout as a new project.");
            return;
        }

        if (shown == 1)
        {
            DrawRetrieval(project, items);
            return;
        }

        DrawHomeHint(project);

        // How old the prices behind the estimate are: the oldest among the pieces still to buy.
        var pricesFrom = items.Where(i => plugin.Plans.LineAlone(i).Availability.Missing > 0).Select(i => i.PriceFetchedAt).OfType<DateTimeOffset>().DefaultIfEmpty().Min();
        DrawChecklistSummary(breakdown, items.Sum(plugin.WishCost), pricesFrom == default ? null : pricesFrom);
        DrawPlacementWarning(project, items);
        DrawChecklist(project, items, owned, breakdown);

        // The project's crafting, folded at the bottom (it was the Crafting view and the Materials tab).
        ImGuiHelpers.ScaledDummy(4f);
        DrawCraftingFold(items, owned);
        DrawCraftingModal(owned);
    }

    /// <summary>
    /// Works out the open list's plan and hands the review its preview. Nothing here draws, so the shopping run
    /// window can ask for it when this window isn't showing the planner (Renomaly's report, 2026-12-15: Continue run
    /// opened an empty review).
    /// </summary>
    private (ShoppingPlanner.View View, string Name) PrepareShoppingPreview(DecorProject? project, List<WishlistItem> items, Dictionary<uint, int> owned)
    {
        var data = plugin.Store.Data;
        var name = project?.Name ?? "Unsorted wishlist";
        plugin.Prices.Live.Want(items.Select(i => i.ItemId));

        // The other lists picked in the planner's "Shopping for" row (plan Phase 7).
        var others = OthersOf(project);

        var allLists = new List<(DecorProject? Project, List<WishlistItem> Items)> { (project, items) };
        allLists.AddRange(others);
        plugin.Prices.Live.Want(others.SelectMany(o => o.Items).Select(i => i.ItemId));
#if DEV_BUILD || QA_BUILD
        var planStarted = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
        var view = plugin.Planner.Get(project, items, owned, others);
#if DEV_BUILD || QA_BUILD
        PerfNote("shopping plan (planner)", planStarted);
#endif
        var plan = view.Run;
        // Decorate projects with Shopping lists (restructure phase 3) are "sources"; otherwise as before.
        var mixed = allLists.Any(l => l.Project?.IsShoppingList == true) && allLists.Any(l => l.Project?.IsShoppingList != true);
        var runName = others.Count == 0 ? name
            : mixed ? $"{allLists.Count} sources"
            : $"{allLists.Count} {(allLists.Any(l => l.Project is null) || allLists.All(l => l.Project?.IsShoppingList == true) ? "lists" : "projects")}";
        (int Have, int Needed) CompletionOf(List<WishlistItem> list) => (list.Sum(i => Math.Min(plugin.Plans.Have(i), i.Quantity)), list.Sum(i => i.Quantity));
        // Each list's part of this run's estimate, so the lines add up to the total (Renomaly's review, 2026-12-15):
        // an item's planned cost is split by the pieces each list gets.
        var planned = plan.Market.SelectMany(m => m.Items).Select(i => (i.ItemId, i.Quantity, Cost: i.TotalWithTax))
            .Concat(plan.Merchants.Stops.SelectMany(s => s.Items).Select(i => (i.ItemId, i.Quantity, Cost: i.Total)))
            .GroupBy(i => i.ItemId)
            .ToDictionary(g => g.Key, g => (Pieces: g.Sum(i => i.Quantity), Cost: g.Sum(i => i.Cost)));
        long PartOf(Core.Decorating.RunShare share) => planned.TryGetValue(share.ItemId, out var item) && item.Pieces > 0
            ? (long)Math.Round(item.Cost * (double)Math.Min(share.Quantity, item.Pieces) / item.Pieces)
            : 0;
        var forLines = others.Count == 0
            ? null
            : allLists.Select(l => (
                Name: l.Project?.Name ?? "Unsorted wishlist",
                Pieces: view.Shares.Where(s => s.ProjectId == l.Project?.Id).Sum(s => s.Quantity),
                Gil: view.Shares.Where(s => s.ProjectId == l.Project?.Id).Sum(PartOf))).ToList();
        var collect = view.Collect;
        var collectFirst = plugin.Configuration.ShoppingCollectFromRetainers && collect.Count > 0;
        var canStart = !view.Planning && (plan.Merchants.Stops.Count > 0 || plan.Exchanges.Stops.Count > 0 || plan.Market.Count > 0 || collectFirst);
        // Only the selection the review is pinned to fills it, so another list drawn meanwhile can't swap its run.
        // Empty only when every source of the selection is: an empty open list ticked with others still has a run
        // (open live checks recheck: Review showed "No shopping run yet").
        var preview = allLists.All(l => l.Items.Count == 0)
            ? null
            : new ShoppingWindow.Preview(plan, runName, view, canStart, () =>
            {
                var chosen = view.Comparison?.Of(view.Preferences.Strategy);
                var scope = view.Preferences.Scope switch
                {
                    TravelScope.HomeWorld => "Home world",
                    TravelScope.DataCentre => "Home data centre",
                    _ => view.Region.Length > 0 ? view.Region.Replace('-', ' ') : "Whole region",
                };
                var about = new ShoppingRun.RunContext(
                    project?.Id,
                    StrategyResult.Label(view.Preferences.Strategy),
                    scope,
                    chosen?.Savings,
                    chosen?.SavingsItems ?? 0,
                    () => CompletionOf([.. allLists.SelectMany(l => l.Items)]))
                {
                    Lists = others.Count == 0 ? [] : [.. allLists.Select(l => new ShoppingRun.RunList(l.Project?.Id, l.Project?.Name ?? "Unsorted wishlist", () => CompletionOf(l.Items)))],
                    Shares = view.Shares,
                };
                // A continued run leaves out the pieces whose higher price wasn't accepted in the review.
                var carry = plugin.Planner.CarryFor(view);
                var runPlan = plan;
                if (carry is { Declined.Count: > 0 })
                {
                    var declined = carry.Declined.Select(d => d.ItemId).ToHashSet();
                    runPlan = plan with
                    {
                        Merchants = plan.Merchants with
                        {
                            Stops = [.. plan.Merchants.Stops.Select(s => s with { Items = [.. s.Items.Where(i => !declined.Contains(i.ItemId))] }).Where(s => s.Items.Count > 0)],
                        },
                        Exchanges = plan.Exchanges with
                        {
                            Stops = [.. plan.Exchanges.Stops.Select(s => s with { Items = [.. s.Items.Where(i => !declined.Contains(i.ItemId))] }).Where(s => s.Items.Count > 0)],
                        },
                        Market = [.. plan.Market.Select(m => m with { Items = [.. m.Items.Where(i => !declined.Contains(i.ItemId))] }).Where(m => m.Items.Count > 0)],
                        MarketCost = Math.Max(0, plan.MarketCost - plan.Market.SelectMany(m => m.Items).Where(i => declined.Contains(i.ItemId)).Sum(i => i.TotalWithTax)),
                    };
                }

                plugin.Shopping.Start(runPlan, view.Preferences.TolerancePercent, view.Preferences.ReturnHome, runName, view.Preferences.KeepGil, about, collectFirst ? collect : null, carry);
                if (plugin.Shopping.Running)
                {
                    plugin.Planner.Continued();
                }

                plugin.Planner.ClearRetry();
            })
            {
                For = forLines,
                Collect = collectFirst ? collect : [],

                // "Collect now": the same trip to the retainers with nothing to buy (Renomaly, 2026-12-15).
                CollectNow = () =>
                {
                    var nothing = plan with { Merchants = plan.Merchants with { Stops = [], Unreachable = [] }, Exchanges = new([], []), Market = [], MarketCost = 0 };
                    var about = new ShoppingRun.RunContext(project?.Id, "Collect only", string.Empty, null, 0, () => CompletionOf([.. allLists.SelectMany(l => l.Items)]));
                    plugin.Shopping.Start(nothing, 0, false, runName, 0, about, collect);
                },
            };
        if (plugin.Planner.ShowsInReview(view))
        {
            plugin.ShoppingPreview = preview;
        }

        return (view, name);
    }

#if DEV_BUILD || QA_BUILD
    // Dev and QA builds only: logs a part of a frame that took 20 ms or more, to trace first-open hitches.
    private static void PerfNote(string what, long started)
    {
        var ms = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (ms >= 20)
        {
            Plugin.Log.Information($"[perf] {what} took {ms:F0} ms");
        }
    }

#endif
    /// <summary>The sources ticked with a project or list in Shopping, with their items: the rest of its selection.</summary>
    private List<(DecorProject? Project, List<WishlistItem> Items)> OthersOf(DecorProject? project)
    {
        var data = plugin.Store.Data;
        var others = new List<(DecorProject? Project, List<WishlistItem> Items)>();
        foreach (var extra in plugin.Planner.ExtrasOf(project?.Id))
        {
            var other = extra == Guid.Empty ? null : data.DecorProjects.FirstOrDefault(p => p.Id == extra);
            if (extra != Guid.Empty && other is null)
            {
                continue;
            }

            var theirs = DecorProjects.ItemsOf(data.Wishlist, other?.Id, data.DecorProjects).ToList();
            if (theirs.Count > 0)
            {
                others.Add((other, theirs));
            }
        }

        return others;
    }

    // The frame the Shopping tab last prepared the review in; other tabs leave the review to prepare its own.
    private int shoppingPreparedFrame = -10;

    /// <summary>Gets a value indicating whether the Shopping tab prepared the review in the last frame or so.</summary>
    internal bool ShoppingTabPrepared => ImGui.GetFrameCount() - shoppingPreparedFrame <= 2;

    /// <summary>Prepares the review for the source open in the Shopping tab, without drawing this window.</summary>
    internal void RefreshShoppingPreview()
    {
        var data = plugin.Store.Data;
        if (plugin.Planner.Pinned is { } pin)
        {
            // The review's own selection, whichever tab or list is open.
            var pinned = pin.ProjectId is { } id ? data.DecorProjects.FirstOrDefault(p => p.Id == id) : null;
            if (pin.ProjectId is null || pinned is not null)
            {
                var pinnedItems = DecorProjects.ItemsOf(data.Wishlist, pinned?.Id, data.DecorProjects).ToList();
                PrepareShoppingPreview(pinned, pinnedItems, FurnishingInventory.Totals(data.Furnishings));
                return;
            }

            // Its list was deleted: the review follows the open list again.
            plugin.Planner.ClearRetry();
        }

        // The plan lives only in the Shopping tab (restructure phase 4): the review follows what it has open.
        RefreshShoppingListPreview();
    }

    private const string CraftedMaterials = "Materials for crafted items";

    /// <summary>The folded "Materials for crafted items" section under a project's furnishings.</summary>
    private void DrawCraftingFold(List<WishlistItem> items, Dictionary<uint, int> owned)
    {
        if (CraftPlanFor(items, owned).Final.Count == 0)
        {
            return;
        }

        DrawMaterials(items, owned, CraftedMaterials);
        if (materialsOpen.Contains(CraftedMaterials) && ArtisanLoaded())
        {
            ImGuiHelpers.ScaledDummy(2f);
            if (ImGui.Button("Copy for Artisan"))
            {
                ImGui.OpenPopup("##artisan");
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Makes a crafting list of this project's crafts that Artisan can import.");
            }

            DrawArtisanPopup(items);
        }
    }

    /// <summary>One crafted item's recipe and materials, opened from its ••• menu.</summary>
    private void DrawCraftingModal(Dictionary<uint, int> owned)
    {
        const string popupId = "Crafting details##decor-craft";
        var item = craftItem is { } id ? plugin.Store.Data.Wishlist.FirstOrDefault(w => w.Id == id) : null;
        var recipe = item is null ? null : plugin.Sources.Recipe(item.ItemId);
        if (item is null || recipe is null)
        {
            craftItem = null;
            return;
        }

        if (!ImGui.IsPopupOpen(popupId))
        {
            ImGui.OpenPopup(popupId);
        }

        var open = true;
        ImGui.SetNextWindowSizeConstraints(new Vector2(420, 0) * ImGuiHelpers.GlobalScale, new Vector2(700, 600) * ImGuiHelpers.GlobalScale);
        using var modal = ImRaii.PopupModal(popupId, ref open, ImGuiWindowFlags.AlwaysAutoResize);
        if (!modal)
        {
            if (!open)
            {
                craftItem = null;
            }

            return;
        }

        DrawItemIcon(plugin.Furniture.Find(item.ItemId)?.Icon ?? 0);
        ImGui.SameLine();
        using (ImRaii.Group())
        {
            ImGui.TextColored(Theme.Text, item.Name);
            var left = plugin.Plans.Left(item);
            var crafts = left == 0 ? 0 : (left + recipe.Yield - 1) / Math.Max(1, recipe.Yield);
            var line = $"{recipe.Job} level {recipe.Level}";
            if (recipe.Yield > 1)
            {
                line += $" · makes {recipe.Yield} a craft";
            }

            line += left == 0 ? " · you have all you need" : $" · {crafts} {(crafts == 1 ? "craft" : "crafts")} for the {left} still to get";
            ImGui.TextColored(Theme.Muted, line);
        }

        ImGuiHelpers.ScaledDummy(4f);
        Widgets.Eyebrow("One craft uses");
        foreach (var (ingredient, amount) in recipe.Ingredients)
        {
            ImGui.TextColored(Theme.Text, $"{amount}× {ItemSources.Name(ingredient)}");
        }

        ImGuiHelpers.ScaledDummy(4f);
        if (plugin.Plans.Left(item) > 0)
        {
            DrawMaterials([item], owned, $"Raw materials for {item.Name}", alwaysOpen: true);
        }

        ImGuiHelpers.ScaledDummy(4f);
        if (ImGui.Button("Close"))
        {
            craftItem = null;
            ImGui.CloseCurrentPopup();
        }
    }

    private void DrawShoppingExport(DecorProject? project, ShoppingRun.RunPlan plan)
    {
        using var popup = ImRaii.Popup("##shopping-export");
        if (!popup)
        {
            return;
        }

        if (ImGui.Selectable("Copy as text"))
        {
            ImGui.SetClipboardText(MarketRun.ToText(plan.ExportLines()));
            Plugin.ChatGui.Print("Shopping list copied.", "EstateKeeper");
        }

        if (ImGui.Selectable("Save as spreadsheet (CSV)"))
        {
            try
            {
                var name = string.Concat((project?.Name ?? "Unsorted wishlist").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
                var path = Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), $"shopping-list-{name}-{DateTime.Now:yyyy-MM-dd-HHmm}.csv");
                File.WriteAllText(path, MarketRun.ToCsv(plan.ExportLines()));
                ImGui.SetClipboardText(path);
                Plugin.ChatGui.Print($"Shopping list saved as {Path.GetFileName(path)} in EstateKeeper's folder. Its full path is copied.", "EstateKeeper");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Plugin.Log.Warning(ex, "Couldn't save the shopping list.");
                Plugin.ChatGui.PrintError("Couldn't save the shopping list.", "EstateKeeper");
            }
        }

        ImGui.TextColored(Theme.Faint, "Item, quantity, where to buy, price each, total");
    }

    private void DrawProjectActions(DecorProject? project, List<WishlistItem> items)
    {
        var style = ImGui.GetStyle();
        // Prices moved to the views' own Refresh control and Copy for Artisan to Crafting (Renomaly approved
        // estatekeeper/shopping-planner-concept.png, 2026-12-14).
        var addLabel = decorAdding ? "Done adding" : "+ Add item";
        var width = ImGui.CalcTextSize(addLabel).X + (style.FramePadding.X * 2)
            + (project is null ? 0 : ImGui.GetFrameHeight() + style.ItemSpacing.X);
        var inline = width <= ImGui.GetContentRegionAvail().X * 0.6f;
        if (inline)
        {
            Widgets.SameLineRight(width);
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() - ImGui.GetTextLineHeightWithSpacing());
        }

        void Next(float buttonWidth)
        {
            ImGui.SameLine();
            if (!inline && ImGui.GetContentRegionAvail().X < buttonWidth)
            {
                ImGui.NewLine();
            }
        }

        if (Widgets.PrimaryButton(decorAdding ? "Done adding" : "+ Add item"))
        {
            decorAdding = !decorAdding;
            decorSearch = string.Empty;
        }

        if (project is not null)
        {
            // Beside + Add item, on its line (the raised line dropped it one row, Renomaly's screenshot 2026-12-14).
            var addMin = ImGui.GetItemRectMin();
            var addMax = ImGui.GetItemRectMax();
            Next(ImGui.GetFrameHeight());
            if (inline)
            {
                ImGui.SetCursorScreenPos(new Vector2(addMax.X + style.ItemSpacing.X, addMin.Y));
            }

            if (Widgets.IconButton("##project-menu-button", FontAwesomeIcon.EllipsisH))
            {
                renameProject = project.Name;
                ImGui.OpenPopup("##project-menu");
            }

            DrawProjectMenu(project);
        }
    }

    private void DrawProjectMenu(DecorProject project)
    {
        using var menu = ImRaii.Popup("##project-menu");
        if (!menu)
        {
            return;
        }

        var data = plugin.Store.Data;
        if (project.Source == DecorSource.ReMakePlace)
        {
            DrawUpdateFromFileItems(project);
            ImGui.Separator();
            ImGuiHelpers.ScaledDummy(2f);
        }

        DrawRenameField(project, "Name", ref renameProject);

        ImGuiHelpers.ScaledDummy(2f);
        ImGui.TextColored(Theme.Muted, "Counts towards housing goal");
        var current = project.GoalId is { } id ? data.Budgets.FirstOrDefault(b => b.Id == id)?.Name ?? "None" : "None";
        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
        using (var combo = ImRaii.Combo("##project-goal", current))
        {
            if (combo)
            {
                if (ImGui.Selectable("None", project.GoalId is null))
                {
                    project.GoalId = null;
                    DecorProjects.SyncGoals(data.DecorProjects, data.Wishlist);
                    plugin.Store.Save();
                }

                foreach (var goal in data.Budgets)
                {
                    if (ImGui.Selectable($"{goal.Name}##goal-{goal.Id}", project.GoalId == goal.Id))
                    {
                        project.GoalId = goal.Id;
                        DecorProjects.SyncGoals(data.DecorProjects, data.Wishlist);
                        plugin.Store.Save();
                    }
                }
            }
        }

        ImGuiHelpers.ScaledDummy(4f);
        ImGui.Separator();
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.Danger))
        {
            if (ImGui.Selectable("Delete project"))
            {
                deletePending = project.Id;
                ImGui.CloseCurrentPopup();
            }
        }
    }

    private void DrawDecorSearch(DecorProject? project)
    {
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##decor-search", "Search furnishings, e.g. \"round table\"", ref decorSearch, 60);
        if (decorSearch.Trim().Length < 2)
        {
            return;
        }

        var results = plugin.Furniture.Search(decorSearch);
        if (results.Count == 0)
        {
            Widgets.Hint("No furnishings match.");
            return;
        }

        var data = plugin.Store.Data;
        var height = (Math.Min(results.Count, 6) * (ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.Y)) + ImGui.GetStyle().WindowPadding.Y;
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Theme.Surface);
        using var list = ImRaii.Child("##decor-results", new Vector2(-1, height), false);
        ImGui.PopStyleColor();
        if (!list)
        {
            return;
        }

        foreach (var f in results)
        {
            var existing = data.Wishlist.FirstOrDefault(w => w.ItemId == f.ItemId && w.ProjectId == project?.Id);
            var note = existing is null ? null : $"in this project × {existing.Quantity}";
            if (DrawItemPickRow($"decor-add-{f.ItemId}", f.Icon, f.Name, f.Outdoor ? "outdoor" : "indoor", note, Theme.Entry))
            {
                if (existing is not null)
                {
                    existing.Quantity++;
                }
                else
                {
                    data.Wishlist.Add(new WishlistItem
                    {
                        ItemId = f.ItemId,
                        Name = f.Name,
                        Outdoor = f.Outdoor,
                        ProjectId = project?.Id,
                        GoalId = project is null ? data.Budgets.FirstOrDefault()?.Id : project.GoalId,
                    });
                }

                plugin.Store.Save();
            }
        }
    }

    private void DrawSources(WishlistItem item, int have, int left, IReadOnlyList<StockLocation> where)
    {
        var sources = plugin.Sources;
        var any = false;
        void Chip(string text, Vector4 colour)
        {
            if (any)
            {
                ImGui.SameLine(0, 4 * ImGuiHelpers.GlobalScale);
            }

            Widgets.Pill(text, colour);
            any = true;
        }

        if (left == 0 && have > 0)
        {
            Chip("You own it", Theme.Entry);
        }
        else
        {
            if (sources.Recipe(item.ItemId) is { } recipe)
            {
                Chip($"Crafted · {recipe.Job} {recipe.Level}", Theme.Accent);
            }

            if (sources.GilPrice(item.ItemId) is { } gil)
            {
                var vendors = sources.GilVendors(item.ItemId);
                Chip(vendors.Count > 0 ? $"Gil shop · {gil:N0} · {vendors[0].Label}" : $"Gil shop · {gil:N0}", Theme.Shop);
                VendorTooltip(vendors, $"item{item.ItemId}gil");
            }

            if (sources.SpecialCost(item.ItemId) is { } cost)
            {
                var vendors = sources.SpecialVendors(item.ItemId);
                Chip(vendors.Count > 0 ? $"{cost} · {vendors[0].Label}" : $"Special shop · {cost}", Theme.Shop);
                VendorTooltip(vendors, $"item{item.ItemId}special");
            }

            if (plugin.Furniture.IsMarketable(item.ItemId) && item.EstimatedPrice > 0 && item.PriceWorld is not null)
            {
                Chip($"Market {Gil.Short(MarketRun.WithTax(item.EstimatedPrice))}", Theme.Caution);
                UniversalisLink(item);
            }

            if (!any)
            {
                Chip(plugin.Furniture.IsMarketable(item.ItemId) ? "Market board" : "Other source", Theme.Muted);
                UniversalisLink(item);
            }
        }

        if (where.Count > 0)
        {
            ImGui.PushTextWrapPos();
            ImGui.TextColored(Theme.Muted, FurnishingInventory.Describe(where));
            ImGui.PopTextWrapPos();
        }
    }

    /// <summary>
    /// Hover lists every merchant with map coordinates; a click flags the first one on the map,
    /// or opens a list to pick from when several sell it.
    /// </summary>
    private static void VendorTooltip(IReadOnlyList<ItemSources.Vendor> vendors, string id)
    {
        if (vendors.Count == 0)
        {
            return;
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            ImGui.BeginTooltip();
            ImGui.TextColored(Theme.Muted, vendors.Count == 1 ? "Sold by" : $"Sold by {vendors.Count} merchants");
            foreach (var vendor in vendors.Take(8))
            {
                ImGui.TextUnformatted(vendor.Coords.Length > 0 ? $"{vendor.Label} ({vendor.Coords})" : vendor.Label);
            }

            if (vendors.Count > 8)
            {
                ImGui.TextColored(Theme.Muted, $"and {vendors.Count - 8} more");
            }

            ImGui.TextColored(Theme.Muted, "Click to flag on the map");
            ImGui.EndTooltip();
        }

        if (ImGui.IsItemClicked())
        {
            if (vendors.Count(v => v.Map != 0) > 1)
            {
                ImGui.OpenPopup($"##vendors{id}");
            }
            else if (vendors.FirstOrDefault(v => v.Map != 0) is { } only)
            {
                FlagVendor(only);
            }
        }

        if (ImGui.BeginPopup($"##vendors{id}"))
        {
            foreach (var vendor in vendors.Where(v => v.Map != 0))
            {
                if (ImGui.Selectable($"{vendor.Label} ({vendor.Coords})##{vendor.Territory}{vendor.X}{vendor.Name}"))
                {
                    FlagVendor(vendor);
                }
            }

            ImGui.EndPopup();
        }
    }

    /// <summary>Makes the item just drawn open its Universalis page on click (Renomaly, 2026-12-13: the link was missed).</summary>
    private void UniversalisLink(WishlistItem item)
    {
        if (item.ItemId == 0 || !plugin.Furniture.IsMarketable(item.ItemId))
        {
            return;
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip("Open on Universalis");
        }

        if (ImGui.IsItemClicked())
        {
            Dalamud.Utility.Util.OpenLink($"https://universalis.app/market/{item.ItemId}");
        }
    }

    private static void FlagVendor(ItemSources.Vendor vendor)
    {
        try
        {
            Plugin.GameGui.OpenMapWithMapLink(new MapLinkPayload(vendor.Territory, vendor.Map, (int)(vendor.X * 1000), (int)(vendor.Z * 1000)));
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Couldn't flag the merchant on the map.");
        }
    }

    // Counts being typed in an item's menu, by item and field, with the frame the field was last drawn.
    private readonly Dictionary<(Guid Item, int Field), (int Value, int Frame)> typingCount = [];

    /// <summary>
    /// A count field that saves when the player presses Enter or leaves it, not on every key: saving each digit
    /// re-sorted the list under the open menu, so rows bounced while typing (Renomaly, 2026-12-19). Returns the new
    /// count once, or null. Field 0 is how many you want, 1 how many you have.
    /// </summary>
    private int? DrawCountField(string id, Guid item, int field, int current, int min, float width = 120)
    {
        var key = (item, field);
        var value = typingCount.TryGetValue(key, out var typed) ? typed.Value : current;
        ImGui.SetNextItemWidth(width * ImGuiHelpers.GlobalScale);
        ImGui.InputInt(id, ref value, 0, 0);
        if (ImGui.IsItemActive())
        {
            typingCount[key] = (value, ImGui.GetFrameCount());
            return null;
        }

        typingCount.Remove(key);
        var cancelled = ImGui.IsKeyPressed(ImGuiKey.Escape);
        return !cancelled && ImGui.IsItemDeactivatedAfterEdit() && value >= min && value != current ? value : null;
    }

    // The count being edited in place (mock-up F, Renomaly 2026-12-19): item, field, and the frame the click came in.
    private (Guid Item, int Field, int Since)? editingCount;

    // The item whose count the mouse is over, and when: its row keeps its own tooltip quiet (DalamudQA on PR 55).
    private (Guid Item, int Frame)? countHovered;

    // The furnishing being dragged from the list toward a project in the rail.
    private Guid? draggingItem;

    // The item whose ••• menu shows its Move list, and the Move list's filter.
    private Guid? moveOpenFor;
    private string moveFilter = string.Empty;

    // The last move, for the Undo line above the list: the item, where it came from, and until when.
    private (Guid Item, Guid? FromProject, Guid? FromGoal, string To, DateTimeOffset Until)? lastMove;

    /// <summary>
    /// A count shown as text that turns into a field when clicked: a dashed underline on hover, Enter or clicking away
    /// saves, Esc cancels. Right-aligned to <paramref name="right"/> on the current line. Returns the new count once.
    /// Fields: 1 how many you have, 2 how many you want.
    /// </summary>
    private int? DrawEditableCount(WishlistItem item, int field, int current, int min, float right, Vector4 colour, string hint)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var frame = ImGui.GetFrameCount();
        var y = ImGui.GetCursorScreenPos().Y;
        if (editingCount is { } editing && editing.Item == item.Id && editing.Field == field)
        {
            const float width = 64f;
            ImGui.SetCursorScreenPos(new Vector2(right - (width * scale), y));
            if (frame - editing.Since <= 1)
            {
                ImGui.SetKeyboardFocusHere();
            }

            var result = DrawCountField($"##count-{field}-{item.Id}", item.Id, field, current, min, width);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Enter to save · Esc to cancel");
            }

            if (!ImGui.IsItemActive() && frame - editing.Since > 2)
            {
                editingCount = null;
            }

            return result;
        }

        var text = current.ToString("N0", CultureInfo.InvariantCulture);
        var size = ImGui.CalcTextSize(text);
        var at = new Vector2(right - size.X, y);
        ImGui.SetCursorScreenPos(at);
        if (ImGui.InvisibleButton($"##count-edit-{field}-{item.Id}", new Vector2(Math.Max(size.X, 1), ImGui.GetFrameHeight())))
        {
            editingCount = (item.Id, field, frame);
        }

        var hovered = ImGui.IsItemHovered();
        if (hovered)
        {
            countHovered = (item.Id, frame);
        }

        var top = at.Y + ((ImGui.GetFrameHeight() - size.Y) / 2);
        var draw = ImGui.GetWindowDrawList();
        draw.AddText(new Vector2(at.X, top), ImGui.GetColorU32(hovered ? Theme.Text : colour), text);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.TextInput);
            Widgets.Tooltip(hint);
            var underline = top + size.Y + (1 * scale);
            var dash = 3 * scale;
            for (var x = at.X; x < at.X + size.X; x += dash * 2)
            {
                draw.AddLine(new Vector2(x, underline), new Vector2(Math.Min(x + dash, at.X + size.X), underline), ImGui.GetColorU32(Theme.Accent), 1 * scale);
            }
        }

        return null;
    }

    /// <summary>
    /// Where an item can move, as one plain list (mock-up F, Renomaly 2026-12-19): a filter when there are many, then
    /// each Decorate project with what it's missing, then the unsorted wishlist. Returns true when the item moved.
    /// </summary>
    private bool DrawMoveList(WishlistItem item)
    {
        var data = plugin.Store.Data;
        var scale = ImGuiHelpers.GlobalScale;
        var targets = data.DecorProjects.Where(p => p.Id != item.ProjectId && !p.IsShoppingList).ToList();
        if (targets.Count > 6)
        {
            ImGui.SetNextItemWidth(230 * scale);
            ImGui.InputTextWithHint("##move-filter", "Filter projects…", ref moveFilter, 60);
        }

        Widgets.Eyebrow($"Move {item.Name} to");
        var filter = moveFilter.Trim();
        foreach (var project in targets.Where(p => filter.Length == 0 || p.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)))
        {
            var items = DecorProjects.ItemsOf(data.Wishlist, project.Id, data.DecorProjects).ToList();
            var missing = items.Sum(plugin.Plans.LeftAlone);
            var note = missing > 0 ? $" · {missing:N0} missing" : items.Count > 0 ? " · done" : " · empty";
            if (ImGui.Selectable($"{project.Name}##move-{project.Id}"))
            {
                MoveItem(item, project.Id);
                return true;
            }

            ImGui.SameLine(0, 0);
            ImGui.TextColored(Theme.Faint, note);
        }

        if (item.ProjectId is not null && (filter.Length == 0 || "Unsorted wishlist".Contains(filter, StringComparison.OrdinalIgnoreCase)) && ImGui.Selectable("Unsorted wishlist##move-unsorted"))
        {
            MoveItem(item, null);
            return true;
        }

        return false;
    }

    /// <summary>Moves an item to a project, or to the unsorted wishlist with null, and offers Undo for 5 s.</summary>
    private void MoveItem(WishlistItem item, Guid? project)
    {
        var data = plugin.Store.Data;
        var target = project is { } id ? data.DecorProjects.FirstOrDefault(p => p.Id == id) : null;
        lastMove = (item.Id, item.ProjectId, item.GoalId, target?.Name ?? "Unsorted wishlist", DateTimeOffset.UtcNow.AddSeconds(5));
        item.ProjectId = project;
        if (target is not null)
        {
            item.GoalId = target.GoalId;
        }

        moveFilter = string.Empty;
        plugin.Store.Save();
        plugin.Planner.Invalidate();
    }

    /// <summary>
    /// "Moved X to Y. Undo" for 5 s after a move, floating at the bottom of the window so the list doesn't shift when it
    /// comes and goes (DalamudQA on PR 55: a row moved under the pointer mid-drag).
    /// </summary>
    private void DrawMoveUndo()
    {
        if (lastMove is not { } move)
        {
            return;
        }

        if (DateTimeOffset.UtcNow > move.Until || plugin.Store.Data.Wishlist.FirstOrDefault(w => w.Id == move.Item) is not { } item)
        {
            lastMove = null;
            return;
        }

        // A child drawn over the bottom of the visible list, not a window of its own: a separate window opened behind
        // the main window after a drag (DalamudQA recheck on PR 55). The cursor goes back, so the list keeps its place.
        var scale = ImGuiHelpers.GlobalScale;
        var text = $"Moved {item.Name} to {move.To}.";
        var pad = new Vector2(10, 6) * scale;
        var size = new Vector2(ImGui.CalcTextSize(text + " Undo").X + ImGui.GetStyle().ItemSpacing.X + (pad.X * 2), ImGui.GetFrameHeight() + (pad.Y * 2));
        var back = ImGui.GetCursorPos();
        var top = ImGui.GetScrollY() + ImGui.GetWindowHeight() - size.Y - (12 * scale);
        // A long list gets the toast over its visible bottom; a short one gets it in line after the list, taking its own
        // room, so what follows (the Materials fold) isn't drawn under it (DalamudQA recheck on PR 55).
        var overlay = top < back.Y;
        ImGui.SetCursorPos(new Vector2(12 * scale, overlay ? top : back.Y));
        using (ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Surface3))
        using (ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, 6 * scale))
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, pad))
        using (var toast = ImRaii.Child("##decor-move-undo", size, true, ImGuiWindowFlags.NoScrollbar))
        {
            if (toast)
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(Theme.Text, text);
                ImGui.SameLine();
                if (Widgets.LinkText("Undo"))
                {
                    item.ProjectId = move.FromProject;
                    item.GoalId = move.FromGoal;
                    lastMove = null;
                    plugin.Store.Save();
                    plugin.Planner.Invalidate();
                }
            }
        }

        if (overlay)
        {
            ImGui.SetCursorPos(back);
        }
    }

    /// <summary>
    /// Keeps a count typed into a menu that closed before the field was left (a click outside it): the field isn't
    /// drawn again, so it never reports the edit itself.
    /// </summary>
    private void SaveTypedCounts()
    {
        if (typingCount.Count == 0)
        {
            return;
        }

        var frame = ImGui.GetFrameCount();
        foreach (var (key, typed) in typingCount.Where(p => frame - p.Value.Frame > 1).ToList())
        {
            typingCount.Remove(key);
            if (plugin.Store.Data.Wishlist.FirstOrDefault(w => w.Id == key.Item) is not { } item)
            {
                continue;
            }

            if (key.Field is 0 or 2 && typed.Value >= 1 && typed.Value != item.Quantity)
            {
                item.Quantity = typed.Value;
            }
            else if (key.Field == 1 && typed.Value >= 0 && typed.Value != item.Acquired)
            {
                item.Acquired = typed.Value;
            }
            else
            {
                continue;
            }

            plugin.Store.Save();
            plugin.Planner.Invalidate();
        }
    }

    /// <summary>Draws a project item's menu. Returns true when the player removed it.</summary>
    private bool DrawItemMenu(WishlistItem item)
    {
        var data = plugin.Store.Data;
        ImGui.TextColored(Theme.Muted, "How many you want");
        if (DrawCountField("##want", item.Id, 0, item.Quantity, 1) is { } quantity)
        {
            item.Quantity = quantity;
            plugin.Store.Save();
            plugin.Planner.Invalidate();
        }

        ImGui.TextColored(Theme.Muted, "How many you have (if EstateKeeper hasn't seen them)");
        if (DrawCountField("##have", item.Id, 1, item.Acquired, 0) is { } acquired)
        {
            item.Acquired = acquired;
            plugin.Store.Save();
            plugin.Planner.Invalidate();
        }

        ImGuiHelpers.ScaledDummy(2f);
        if (item.ItemId != 0 && plugin.Sources.Recipe(item.ItemId) is { } recipe)
        {
            // The Crafting view moved here (Renomaly approved estatekeeper/decorate-checklist-concept.png, 2026-12-16).
            if (ImGui.MenuItem("Crafting details"))
            {
                craftItem = item.Id;
            }

            if (ImGui.MenuItem($"Materials for this item · {recipe.Ingredients.Count}"))
            {
                craftItem = item.Id;
            }

            ImGui.Separator();
        }

        // One level: the list opens in place instead of a submenu (mock-up F, Renomaly 2026-12-19).
        var showMove = moveOpenFor == item.Id;
        // Plain text: the game font has no ▾ (DalamudQA on PR 55).
        if (ImGui.Selectable(showMove ? "Move to (hide list)" : "Move to ›", false, ImGuiSelectableFlags.DontClosePopups))
        {
            moveOpenFor = showMove ? null : item.Id;
        }

        if (moveOpenFor == item.Id && DrawMoveList(item))
        {
            moveOpenFor = null;
            ImGui.CloseCurrentPopup();
        }

        ImGui.Separator();
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.Danger))
        {
            if (ImGui.MenuItem("Remove (Shift+click)") && ImGui.GetIO().KeyShift)
            {
                return true;
            }
        }

        return false;
    }

    private void DrawMaterials(IEnumerable<WishlistItem> items, Dictionary<uint, int> owned, string title, bool alwaysOpen = false)
    {
        var plan = CraftPlanFor(items, owned);
        if (plan.Final.Count == 0)
        {
            return;
        }

        // Folded by default to keep the page short (Renomaly approved shopping-card-concept.png, 2026-12-13); an
        // item's Crafting details show it open.
        var open = alwaysOpen || materialsOpen.Contains(title);
        if (alwaysOpen)
        {
            ImGui.TextColored(Theme.Text, title);
        }
        else if (FoldLabel($"materials-toggle-{title}", title, open))
        {
            if (!materialsOpen.Remove(title))
            {
                materialsOpen.Add(title);
            }
        }

        ImGui.SameLine();
        ImGui.TextColored(Theme.Faint, $"· {plan.Final.Count} recipes · raw materials, minus what's in this character's inventory");
        if (!open)
        {
            return;
        }

        if (plan.Precrafts.Count > 0)
        {
            ImGui.TextColored(Theme.Muted, "Craft first: " + string.Join(", ", plan.Precrafts.Select(p => $"{p.Crafts * p.Recipe.Yield}× {ItemSources.Name(p.Recipe.ItemId)}")));
        }

        var flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp;
        using var table = ImRaii.Table($"##materials-{title}", 4, flags);
        if (!table)
        {
            return;
        }

        var font = ImGui.GetFontSize();
        ImGui.TableSetupColumn("Material", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Need", ImGuiTableColumnFlags.WidthFixed, font * 4f);
        ImGui.TableSetupColumn("Have", ImGuiTableColumnFlags.WidthFixed, font * 4f);
        ImGui.TableSetupColumn("Get", ImGuiTableColumnFlags.WidthFixed, font * 4f);
        ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
        foreach (var title2 in new[] { "Material", "Need", "Have", "Get" })
        {
            ImGui.TableNextColumn();
            if (title2 == "Material")
            {
                ImGui.TextColored(Theme.Faint, title2);
            }
            else
            {
                RightAlign(title2, Theme.Faint);
            }
        }

        foreach (var m in plan.Raw)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            DrawItemIcon(ItemSources.Icon(m.ItemId));
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Text, ItemSources.Name(m.ItemId));
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            RightAlign($"{m.Need:N0}", Theme.Text);
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            RightAlign($"{m.Have:N0}", Theme.Muted);
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            RightAlign(m.ToGet == 0 ? "✓" : $"{m.ToGet:N0}", m.ToGet == 0 ? Theme.Entry : Theme.Caution);
        }
    }

    private CraftPlan CraftPlanFor(IEnumerable<WishlistItem> items, Dictionary<uint, int> owned)
    {
        var wanted = items.Where(i => i.ItemId != 0).Select(i => (i.ItemId, plugin.Plans.Left(i)));
        var bags = new Dictionary<uint, int>();
        return CraftingMaterials.Plan(wanted, plugin.Sources.Recipe, id =>
        {
            if (!bags.TryGetValue(id, out var n))
            {
                n = plugin.MaterialHave(id, BagCount(id));
                bags[id] = n;
            }

            return n;
        });
    }

    private static unsafe int BagCount(uint itemId)
    {
        var inventory = InventoryManager.Instance();
        return inventory == null ? 0 : inventory->GetInventoryItemCount(itemId) + inventory->GetInventoryItemCount(itemId, true);
    }

    private void DrawArtisanPopup(List<WishlistItem> items)
    {
        using var popup = ImRaii.Popup("##artisan");
        if (!popup)
        {
            return;
        }

        var owned = FurnishingInventory.Totals(plugin.Store.Data.Furnishings);
        var plan = CraftPlanFor(items, owned);
        if (plan.Final.Count == 0)
        {
            ImGui.TextColored(Theme.Muted, "Nothing left in this project can be crafted.");
            return;
        }

        var (final, precrafts) = CraftingMaterials.ToTeamcraftText(plan, ItemSources.Name);
        ImGui.TextColored(Theme.Text, $"{plan.Final.Count} furnishings to craft, {plan.Precrafts.Count} materials to craft first");
        ImGui.TextColored(Theme.Muted, "In Artisan, open Crafting Lists and choose Teamcraft Import,\nthen paste each list into its box.");
        ImGuiHelpers.ScaledDummy(4f);
        if (ImGui.Button("Copy final items"))
        {
            ImGui.SetClipboardText(final);
            Plugin.ChatGui.Print("Copied the final items for Artisan's Teamcraft Import.", "EstateKeeper");
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(precrafts.Length == 0))
        {
            if (ImGui.Button("Copy precrafts"))
            {
                ImGui.SetClipboardText(precrafts);
                Plugin.ChatGui.Print("Copied the precrafts for Artisan's Teamcraft Import.", "EstateKeeper");
            }
        }
    }

    private static bool ArtisanLoaded() => Integrations.IsLoaded(Integrations.Artisan);

    private void DrawOwnedFurnishings(Dictionary<uint, int> owned)
    {
        var stocks = plugin.Store.Data.Furnishings;
        if (stocks.Count == 0)
        {
            Widgets.Hint("EstateKeeper remembers your furnishings as it sees them: go inside your house (open the storeroom too), open your inventory, or call a retainer. Nothing is read from other players.");
            return;
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##owned-search", "Search what you own", ref ownedSearch, 60);
        var places = stocks.OrderByDescending(s => s.SeenAt).Select(s => $"{PlaceName(s)} {Core.Planning.OddsFormat.Short(DateTimeOffset.UtcNow - s.SeenAt)} ago");
        ImGui.PushTextWrapPos();
        ImGui.TextColored(Theme.Faint, "Last seen: " + string.Join(" · ", places));
        ImGui.PopTextWrapPos();
        ImGuiHelpers.ScaledDummy(4f);

        var words = ownedSearch.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var rows = owned
            .Select(kv => (Id: kv.Key, Count: kv.Value, Item: plugin.Furniture.Find(kv.Key)))
            .Where(r => r.Item is not null && words.All(w => r.Item.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(r => r.Item!.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var wanted = plugin.Store.Data.Wishlist.GroupBy(w => w.ItemId).ToDictionary(g => g.Key, g => g.Sum(w => w.Quantity));

        var flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp;
        using var table = ImRaii.Table("##owned", 3, flags);
        if (!table)
        {
            return;
        }

        var font = ImGui.GetFontSize();
        ImGui.TableSetupColumn("Furnishing", ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("Owned", ImGuiTableColumnFlags.WidthFixed, font * 3.6f);
        ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthStretch, 1.4f);
        foreach (var (id, count, item) in rows)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            DrawItemIcon(item!.Icon);
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Text, item.Name);
            if (wanted.TryGetValue(id, out var want) && count > want)
            {
                ImGui.SameLine();
                ImGui.TextColored(Theme.Caution, $"{count - want} spare");
            }

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            RightAlign($"{count}", Theme.Text);
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Muted, FurnishingInventory.Describe(FurnishingInventory.Where(stocks, id)));
        }
    }

    private static string PlaceName(FurnishingStock stock) => stock.Place switch
    {
        StockPlace.Storeroom => $"{stock.Label}'s storeroom",
        StockPlace.Bags => $"{stock.Label}'s inventory",
        _ => stock.Label,
    };

    private static string DyeNote(int dyes) => dyes > 0 ? $", including {dyes} {(dyes == 1 ? "dye" : "dyes")}" : string.Empty;

    /// <summary>
    /// Reads a Re:MakePlace file into lines matched to items, dyes included: shared by Import and Update from file.
    /// Throws <see cref="FormatException"/> or an I/O exception when the file can't be read.
    /// </summary>
    private (List<LayoutLine> Lines, List<string> LeftOut, int DyeCount, List<DyedPiece> Dyed) ReadLayout(string path, bool includeFixtures)
    {
        var json = File.ReadAllText(path);
        var layout = ReMakePlaceLayout.Parse(json, includeFixtures).ToList();
        var colours = new List<string>();
        var dyeCount = 0;
        var pieces = ReMakePlaceLayout.DyedPieces(json);
        foreach (var dye in pieces.GroupBy(p => p.Rgb).Select(g => new LayoutDye(g.Key, g.Sum(p => p.Count))).OrderByDescending(d => d.Count))
        {
            if (plugin.Furniture.DyeFor(dye.Rgb) is { } dyeId)
            {
                layout.Add(new LayoutItem(dyeId, string.Empty, false, dye.Count));
                dyeCount += dye.Count;
            }
            else
            {
                colours.Add($"#{dye.Rgb:X6}");
            }
        }

        // Which pieces take which colour, so owned pieces already that colour need no dye (Renomaly, 2026-12-21).
        var dyed = new List<DyedPiece>();
        foreach (var piece in pieces.Where(p => p.ItemId != 0))
        {
            if (plugin.Furniture.StainFor(piece.Rgb) is { } stain && plugin.Furniture.DyeFor(piece.Rgb) is { } dyeItem)
            {
                dyed.Add(new DyedPiece { ItemId = piece.ItemId, Stain = stain, DyeItemId = dyeItem, Count = piece.Count });
            }
        }

        var lines = new List<LayoutLine>();
        var unknown = new List<string>();
        foreach (var entry in layout)
        {
            var furnishing = entry.ItemId != 0 ? plugin.Furniture.Find(entry.ItemId) : plugin.Furniture.FindByName(entry.Name);
            if (furnishing is null)
            {
                // Default fixtures (such as a chamber door) aren't items: they're skipped quietly.
                if (!entry.Fixture)
                {
                    unknown.Add(entry.Name.Length > 0 ? entry.Name : $"item {entry.ItemId}");
                }

                continue;
            }

            lines.Add(new LayoutLine(furnishing.ItemId, furnishing.Name, furnishing.Outdoor, entry.Count));
        }

        var leftOut = unknown.Distinct(StringComparer.OrdinalIgnoreCase).Concat(colours.Select(c => $"dye colour {c}")).ToList();
        return (lines, leftOut, dyeCount, dyed);
    }

    private static string LeftOutNote(List<string> names) => names.Count == 0
        ? string.Empty
        : $" Left out, not recognised: {string.Join(", ", names.Take(5))}{(names.Count > 5 ? $" and {names.Count - 5} more" : string.Empty)}.";

    private void ImportLayout(string path)
    {
        try
        {
            var withFixtures = plugin.Configuration.DecorImportFixtures;
            var (lines, leftOut, dyeCount, dyed) = ReadLayout(path, withFixtures);
            var data = plugin.Store.Data;
            var project = new DecorProject
            {
                Name = Path.GetFileNameWithoutExtension(path),
                Source = DecorSource.ReMakePlace,
                FileName = Path.GetFileName(path),
                FilePath = path,
                IncludeFixtures = withFixtures,
                DyedPieces = dyed.Count > 0 ? dyed : null,
                CreatedAt = DateTimeOffset.UtcNow,
            };

            // A new project no longer joins the first housing goal by itself: the player links it from the Planner.
            // Adding is an update of an empty project, so both paths fold repeated items the same way.
            var update = LayoutUpdate.Compare(data.Wishlist, project.Id, lines);
            if (update.Added.Count == 0)
            {
                importMessage = "That layout has no furnishings EstateKeeper recognises.";
                return;
            }

            update.Apply(data.Wishlist, project, data.DecorReservations);

            // Imported while standing in one of your homes: the design is for it (approved mock-up, 2026-12-21).
            var linked = HomeStandingIn();
            project.EstateId = linked?.Id;
            data.DecorProjects.Insert(0, project);
            decorProject = project.Id;
            plugin.Configuration.DecorProjectView = 0;
            plugin.Store.Save();
            var linkNote = linked is null ? string.Empty : $" Linked to {HomeKind(linked)} because you're inside it; change it beside the project's name.";
            importMessage = $"Imported {update.Added.Count} items{DyeNote(dyeCount)}.{linkNote}{LeftOutNote(leftOut)}";
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException)
        {
            importMessage = e is FormatException ? e.Message : "Couldn't read that file.";
        }
    }

    private static void RightAlign(string text, Vector4 colour)
    {
        var width = ImGui.CalcTextSize(text).X;
        var available = ImGui.GetContentRegionAvail().X;
        if (available > width)
        {
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + available - width);
        }

        ImGui.TextColored(colour, text);
    }
}
