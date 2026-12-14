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

    /// <summary>Gets the project open in Decorate, or null for the unsorted wishlist.</summary>
    internal Guid? OpenDecorProject => decorProject == UnsortedProject ? null : decorProject;
    private string decorSearch = string.Empty;
    private string ownedSearch = string.Empty;
    private bool decorAdding;
    private Guid? deleteProject;
    private ShoppingRun.RunPlan? shoppingRoute;
    private bool shoppingStartPending;
    private float shoppingCardHeight;
    private readonly HashSet<string> materialsOpen = new(StringComparer.Ordinal);
    private string decorItemSearch = string.Empty;
    private Guid? shoppingRouteFor;
    private long shoppingRouteAt;
    private string newProjectName = string.Empty;
    private string? importMessage;
    private string renameProject = string.Empty;

    private void DrawDecorate()
    {
        fileDialog.Draw();
        var data = plugin.Store.Data;
        var owned = FurnishingInventory.Totals(data.Furnishings);
        using (var bar = ImRaii.TabBar("##decor-sections"))
        {
            if (bar)
            {
                string[] labels = ["Projects###decor-projects", $"Furnishings you own · {owned.Values.Sum()}###decor-owned", "Materials###decor-materials"];
                for (var i = 0; i < labels.Length; i++)
                {
                    var flags = pendingDecorSection == i ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
                    if (ImGui.BeginTabItem(labels[i], flags))
                    {
                        decorSection = i;
                        ImGui.EndTabItem();
                    }
                }

                pendingDecorSection = null;
            }
        }

        ImGuiHelpers.ScaledDummy(2f);
        switch (decorSection)
        {
            case 1: DrawOwnedFurnishings(owned); break;
            case 2: DrawAllMaterials(owned); break;
            default: DrawProjects(owned); DrawDeleteProjectModal(); break;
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

        var total = rows.Sum(r => DecorProjects.Progress(r.Items, plugin.Plans.Have, plugin.WishCost).GilLeft);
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
            var progress = DecorProjects.Progress(row.Items, plugin.Plans.Have, plugin.WishCost);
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

        var unlinked = data.DecorProjects.Where(p => p.GoalId != goal.Id).ToList();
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

    private void OpenDecorate(Guid? project)
    {
        tab = (int)Core.Dashboard.MainTab.Decorate;
        decorSection = 0;
        pendingDecorSection = 0;
        if (project is { } id)
        {
            decorProject = id;
        }
    }

    private void DrawProjects(Dictionary<uint, int> owned)
    {
        var data = plugin.Store.Data;
        if (decorProject != UnsortedProject && data.DecorProjects.All(p => p.Id != decorProject))
        {
            decorProject = UnsortedProject;
        }

        var railWidth = 230 * ImGuiHelpers.GlobalScale;
        using (var rail = ImRaii.Child("##decor-rail", new Vector2(railWidth, -1), true))
        {
            if (rail)
            {
                // Newest first; drag a project up or down to reorder (Renomaly, 2026-12-14).
                (Guid Id, int Step)? move = null;
                foreach (var project in data.DecorProjects)
                {
                    var items = DecorProjects.ItemsOf(data.Wishlist, project.Id, data.DecorProjects);
                    var step = DrawProjectRow(project.Id, project.Name, ProjectSubtitle(project, DecorProjects.Progress(items, plugin.Plans.Have, plugin.WishCost)), DecorProjects.Progress(items, plugin.Plans.Have, plugin.WishCost), true);
                    if (step != 0)
                    {
                        move = (project.Id, step);
                    }

                    if (ImGui.BeginPopupContextItem($"##project-context-{project.Id}"))
                    {
                        if (ImGui.Selectable("Delete project"))
                        {
                            deleteProject = project.Id;
                        }

                        ImGui.EndPopup();
                    }
                }

                if (move is { } m && DecorProjects.Move(data.DecorProjects, m.Id, m.Step))
                {
                    ImGui.ResetMouseDragDelta();
                    plugin.Store.Save();
                }

                var unsorted = DecorProjects.ItemsOf(data.Wishlist, null, data.DecorProjects).ToList();
                var unsortedProgress = DecorProjects.Progress(unsorted, plugin.Plans.Have, plugin.WishCost);
                DrawProjectRow(UnsortedProject, "Unsorted wishlist", $"{unsorted.Count} items", unsortedProgress);

                ImGuiHelpers.ScaledDummy(4f);
                ImGui.SetNextItemWidth(-1);
                if (ImGui.InputTextWithHint("##new-project", "+ New project", ref newProjectName, 60, ImGuiInputTextFlags.EnterReturnsTrue)
                    && newProjectName.Trim().Length > 0)
                {
                    var project = new DecorProject { Name = newProjectName.Trim(), CreatedAt = DateTimeOffset.UtcNow };
                    data.DecorProjects.Insert(0, project);
                    decorProject = project.Id;
                    newProjectName = string.Empty;
                    plugin.Store.Save();
                }

                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip("Type a name, such as \"Living room\" or \"Garden\", and press Enter.");
                }

                ImGuiHelpers.ScaledDummy(2f);
                ImGui.PushStyleColor(ImGuiCol.Text, Theme.Accent);
                if (ImGui.Selectable("Import Re:MakePlace file##import"))
                {
                    fileDialog.OpenFileDialog("Import a Re:MakePlace layout", "Layout files{.json},.*", (ok, path) =>
                    {
                        if (ok)
                        {
                            ImportLayout(path);
                        }
                    });
                }

                ImGui.PopStyleColor();

                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip("Pick a layout saved from Re:MakePlace (a .json file). It becomes a project listing every furnishing it uses, so you can see what you still need.");
                }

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

    /// <summary>Asks before deleting a project (Renomaly couldn't find how to delete one, 2026-12-13).</summary>
    private void DrawDeleteProjectModal()
    {
        const string popupId = "Delete project?##decor-delete";
        var data = plugin.Store.Data;
        if (deleteProject is { } pending && !ImGui.IsPopupOpen(popupId))
        {
            if (data.DecorProjects.Any(p => p.Id == pending))
            {
                ImGui.OpenPopup(popupId);
            }
            else
            {
                deleteProject = null;
            }
        }

        var open = true;
        using var modal = ImRaii.PopupModal(popupId, ref open, ImGuiWindowFlags.AlwaysAutoResize);
        if (!modal)
        {
            if (!open)
            {
                deleteProject = null;
            }

            return;
        }

        var project = data.DecorProjects.FirstOrDefault(p => p.Id == deleteProject);
        if (project is null)
        {
            deleteProject = null;
            ImGui.CloseCurrentPopup();
            return;
        }

        var items = data.Wishlist.Where(w => w.ProjectId == project.Id).ToList();
        ImGui.TextColored(Theme.Text, $"Delete \"{project.Name}\"?");
        ImGui.TextColored(Theme.Muted, items.Count == 0 ? "It has no furnishings." : $"It has {items.Count} furnishing{(items.Count == 1 ? string.Empty : "s")} on its list.");
        ImGuiHelpers.ScaledDummy(4f);

        void Finish(bool removeItems)
        {
            DecorProjects.Delete(data.DecorProjects, data.Wishlist, project, keepItems: !removeItems);
            if (decorProject == project.Id)
            {
                decorProject = UnsortedProject;
            }

            deleteProject = null;
            plugin.Store.Save();
            ImGui.CloseCurrentPopup();
        }

        using (ImRaii.PushColor(ImGuiCol.Button, Theme.Danger))
        {
            if (ImGui.Button(items.Count == 0 ? "Delete project" : "Delete project and its list"))
            {
                Finish(true);
            }
        }

        if (items.Count > 0)
        {
            ImGui.SameLine();
            if (ImGui.Button("Delete, keep items in the unsorted wishlist"))
            {
                Finish(false);
            }
        }

        ImGui.SameLine();
        if (ImGui.Button("Cancel"))
        {
            deleteProject = null;
            ImGui.CloseCurrentPopup();
        }
    }

    /// <summary>Draws one project in the rail; returns -1 or +1 while it is dragged past a neighbour, else 0.</summary>
    private int DrawProjectRow(Guid id, string name, string subtitle, DecorProgress progress, bool draggable = false)
    {
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var height = (ImGui.GetTextLineHeightWithSpacing() * 2) + (12 * ImGuiHelpers.GlobalScale);
        ImGui.PushStyleColor(ImGuiCol.Header, Theme.Surface3);
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, Theme.Surface2);
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, Theme.Surface3);
        if (ImGui.Selectable($"##project-{id}", decorProject == id, ImGuiSelectableFlags.None, new Vector2(width, height)))
        {
            decorProject = id;
            decorAdding = false;
        }

        var step = 0;
        if (draggable && ImGui.IsItemActive() && !ImGui.IsItemHovered())
        {
            var dy = ImGui.GetMouseDragDelta(ImGuiMouseButton.Left).Y;
            step = dy < 0 ? -1 : dy > 0 ? 1 : 0;
        }

        ImGui.PopStyleColor(3);
        var end = ImGui.GetCursorScreenPos();
        var pad = 6 * ImGuiHelpers.GlobalScale;
        ImGui.SetCursorScreenPos(start + new Vector2(pad, pad / 2));
        using (ImRaii.Group())
        {
            ImGui.TextColored(Theme.Text, name);
            ImGui.TextColored(Theme.Muted, subtitle);
            ImGui.SetNextItemWidth(width - (pad * 2));
            Widgets.ProgressLine((float)progress.Fraction, Theme.Entry);
        }

        ImGui.SetCursorScreenPos(end);
        return step;
    }

    private void DrawProjectPanel(DecorProject? project, Dictionary<uint, int> owned)
    {
        var data = plugin.Store.Data;
        var items = DecorProjects.ItemsOf(data.Wishlist, project?.Id, data.DecorProjects).ToList();
        var progress = DecorProjects.Progress(items, plugin.Plans.Have, plugin.WishCost);

        // Header: name, where it came from, its goal and progress, then the actions on the right.
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(Theme.Text, project?.Name ?? "Unsorted wishlist");
        }

        var meta = new List<string>();
        if (project?.FileName is { Length: > 0 } file)
        {
            meta.Add($"Imported from {file}");
        }

        var goalId = project?.GoalId;
        if (goalId is { } g && data.Budgets.FirstOrDefault(b => b.Id == g) is { } goal)
        {
            meta.Add($"for {goal.Name}");
        }

        meta.Add($"{progress.Have} of {progress.Needed} owned");
        if (progress.GilLeft > 0)
        {
            meta.Add($"{Gil.Short(progress.GilLeft)} gil left");
        }

        ImGui.TextColored(Theme.Muted, string.Join(" · ", meta));
        DrawProjectActions(project, items);
        ImGuiHelpers.ScaledDummy(4f);

        if (decorAdding)
        {
            DrawDecorSearch(project);
            ImGuiHelpers.ScaledDummy(4f);
        }

        if (plugin.Prices.Status is { } priceStatus)
        {
            ImGui.TextColored(Theme.Faint, priceStatus);
        }

        if (items.Count == 0)
        {
            Widgets.Hint(project is null
                ? "Furnishings you add here, or that aren't in a project, show in the unsorted wishlist."
                : "Click + Add item to add furnishings, or import a Re:MakePlace layout as a new project.");
            plugin.ShoppingPreview = null;
            return;
        }

        DrawShoppingRun(project, items, owned);
        DrawProjectItems(items, owned);
        ImGuiHelpers.ScaledDummy(6f);
        DrawMaterials(items, owned, "Materials for the crafts in this project");
    }

    /// <summary>
    /// The shopping run as one summary card under the project's buttons (Renomaly approved
    /// estatekeeper/shopping-card-concept.png, 2026-12-13): counts and total, the settings, Export list, View plan and
    /// Start. The full plan (merchants and worlds) and the report live in the run window.
    /// </summary>
    private void DrawShoppingRun(DecorProject? project, List<WishlistItem> items, Dictionary<uint, int> owned)
    {
        var run = plugin.Shopping;
        var config = plugin.Configuration;
        plugin.Prices.Live.Want(items.Select(i => i.ItemId));
        if (shoppingRoute is null || shoppingRouteFor != project?.Id || Environment.TickCount64 >= shoppingRouteAt)
        {
            shoppingRoute = run.Plan(items, owned);
            shoppingRouteFor = project?.Id;
            shoppingRouteAt = Environment.TickCount64 + 2_000;
        }

        var plan = shoppingRoute;
        var name = project?.Name ?? "Unsorted wishlist";
        var region = plugin.Worlds.RegionOf(PriceWorld()) ?? string.Empty;
        if (shoppingStartPending && !plugin.Prices.IsFetching)
        {
            shoppingStartPending = false;
            plan = shoppingRoute = run.Plan(items, owned);
            run.Start(plan, config.ShoppingPriceCap, config.ShoppingReturnHome, name);
        }

        var nothing = plan.Merchants.Stops.Count == 0 && plan.Market.Count == 0 && plan.Unpriced.Count == 0 && plan.Unreachable.Count == 0 && plan.Merchants.Unreachable.Count == 0 && plan.NotBuyable.Count == 0;
        var canStart = plan.Merchants.Stops.Count > 0 || plan.Market.Count > 0 || (plan.Unpriced.Count > 0 && region.Length > 0);
        var current = plan;
        void Start()
        {
            if ((current.PricesStale || current.Unpriced.Count > 0) && region.Length > 0)
            {
                plugin.Prices.RefreshDataCentre(region);
                shoppingStartPending = true;
            }
            else
            {
                run.Start(current, config.ShoppingPriceCap, config.ShoppingReturnHome, name);
            }
        }

        plugin.ShoppingPreview = nothing ? null : new ShoppingWindow.Preview(plan, name, region, canStart, shoppingStartPending, Start);
        if (nothing && !run.Running && run.Report is null)
        {
            return;
        }

        var height = shoppingCardHeight > 0 ? shoppingCardHeight : ImGui.GetFrameHeightWithSpacing() * 2;
        Widgets.Card("##shopping-card", Widgets.CardHeightFor(height), () =>
        {
            var top = ImGui.GetCursorPosY();
            DrawShoppingCard(project, plan, region, canStart, nothing, Start);
            shoppingCardHeight = ImGui.GetCursorPosY() - top - ImGui.GetStyle().ItemSpacing.Y;
        }, Theme.WithAlpha(Theme.Entry, 0.07f), scroll: false);
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        ImGui.GetWindowDrawList().AddRect(min, max, ImGui.GetColorU32(Theme.WithAlpha(Theme.Entry, 0.8f)), ImGui.GetStyle().ChildRounding, ImDrawFlags.None, 1.5f * ImGuiHelpers.GlobalScale);
        ImGuiHelpers.ScaledDummy(2f);
    }

    private void DrawShoppingCard(DecorProject? project, ShoppingRun.RunPlan plan, string region, bool canStart, bool nothing, Action start)
    {
        var run = plugin.Shopping;
        var config = plugin.Configuration;
        var style = ImGui.GetStyle();
        var merchantCount = plan.Merchants.Stops.Select(st => (st.Vendor.Vendor.Name, st.Vendor.Vendor.Place)).Distinct().Count();
        var pieces = plan.Merchants.Stops.Sum(st => st.Items.Sum(i => i.Quantity)) + plan.Market.Sum(m => m.Items.Sum(i => i.Quantity));
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Text, "Shopping run");
        ImGui.SameLine(0, 0);
        var summary = $" · {merchantCount} merchant{(merchantCount == 1 ? string.Empty : "s")}, {plan.Market.Count} world{(plan.Market.Count == 1 ? string.Empty : "s")} · {pieces} piece{(pieces == 1 ? string.Empty : "s")} · about {Gil.Short(plan.Total)} gil";
        ImGui.TextColored(Theme.Muted, summary);

        var startLabel = run.Running ? "Stop" : shoppingStartPending ? "Fetching prices" : "Start";
        var viewLabel = run.Running ? "Run window" : "View plan";
        var exportLabel = "Export list";
        var buttons = ImGui.CalcTextSize(startLabel).X + ImGui.CalcTextSize(viewLabel).X + ImGui.CalcTextSize(exportLabel).X + (style.FramePadding.X * 6) + (style.ItemSpacing.X * 2);
        if (ImGui.GetContentRegionAvail().X - style.ItemSpacing.X < buttons)
        {
            ImGui.NewLine();
        }
        else
        {
            Widgets.SameLineRight(buttons);
        }

        using (ImRaii.Disabled(nothing))
        {
            if (ImGui.Button(exportLabel))
            {
                ImGui.OpenPopup("##shopping-export");
            }
        }

        DrawShoppingExport(project, plan);
        ImGui.SameLine();
        if (ImGui.Button(viewLabel))
        {
            if (run.Running)
            {
                plugin.ShowShoppingWindow();
            }
            else
            {
                plugin.ShowShoppingPlan();
            }
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(run.Running ? "Shows the run's progress window." : "Opens the run window with every merchant and world on the route, before you start.");
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(!run.Running && (!canStart || shoppingStartPending)))
        {
            if (run.Running ? ImGui.Button(startLabel) : Widgets.PrimaryButton(startLabel))
            {
                if (run.Running)
                {
                    run.Stop();
                }
                else
                {
                    start();
                }
            }
        }

        if (!run.Running && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip("Buys from merchants first, then travels to each world and buys from its market board. Stops on combat, low gil, a full inventory or Stop.");
        }

        // Settings, where they're seen (Renomaly, 2026-12-13).
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Pay up to");
        ImGui.SameLine();
        // Any percentage the player types, not only the presets (Renomaly, 2026-12-14).
        ImGui.SetNextItemWidth(90 * ImGuiHelpers.GlobalScale);
        var capPercent = config.ShoppingPriceCap;
        if (ImGui.InputInt("##shopping-cap", ref capPercent, 5, 10))
        {
            config.ShoppingPriceCap = Math.Clamp(capPercent, 0, 500);
            plugin.SaveConfiguration();
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("The most the run pays for one, as a percentage above the cheapest price it found. 0 = only that price.");
        }

        ImGui.SameLine(0, 2 * ImGuiHelpers.GlobalScale);
        ImGui.TextColored(Theme.Muted, "%");
        ImGui.SameLine();
        ImGui.TextColored(Theme.Muted, "above the price shown");
        const string HomeLabel = "Return home when done";
        var box = ImGui.GetFrameHeight() + style.ItemInnerSpacing.X;
        var gap = 22 * ImGuiHelpers.GlobalScale;
        if (ImGui.GetContentRegionAvail().X - gap > box + ImGui.CalcTextSize(HomeLabel).X + style.ItemSpacing.X)
        {
            ImGui.SameLine(0, gap);
        }

        var goHome = config.ShoppingReturnHome;
        if (ImGui.Checkbox(HomeLabel, ref goHome))
        {
            config.ShoppingReturnHome = goHome;
            plugin.SaveConfiguration();
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Goes back to your home world after the last market board.");
        }

        // How much gil the run always leaves you (Renomaly, 2026-12-14).
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Keep at least");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(130 * ImGuiHelpers.GlobalScale);
        var keepGil = (int)Math.Clamp(config.ShoppingMinGil, 0, int.MaxValue);
        if (ImGui.InputInt("##shopping-keep", ref keepGil, 10_000, 100_000))
        {
            config.ShoppingMinGil = Math.Max(0, keepGil);
            plugin.SaveConfiguration();
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("The run won't start, and stops buying, if it would leave you with less gil than this. 0 = spend it all.");
        }

        ImGui.SameLine();
        ImGui.TextColored(Theme.Muted, "gil on hand");

        if (run.Status is { } status)
        {
            ImGui.TextColored(run.Running ? Theme.Entry : Theme.Faint, status);
        }

        if (!run.Running && run.Report is { Count: > 0 } report)
        {
            ImGui.TextColored(Theme.Faint, $"Last run · bought {report.Sum(r => r.Bought)} of {report.Sum(r => r.Wanted)} · {report.Sum(r => r.Spent):N0} gil ·");
            ImGui.SameLine();
            ImGui.TextColored(Theme.Accent, "See report");
            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }

            if (ImGui.IsItemClicked())
            {
                plugin.ShowShoppingWindow();
            }
        }

        if (plan.Merchants.Unreachable.Count > 0)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Results);
            ImGui.TextWrapped($"Get these yourself: {string.Join(", ", plan.Merchants.Unreachable.Select(i => i.Name))} (EstateKeeper can't travel to {(plan.Merchants.Unreachable.Count == 1 ? "its merchant" : "their merchants")}{(LifestreamTravel.IsAvailable ? string.Empty : " without Lifestream")}).");
            ImGui.PopStyleColor();
        }

        if (plan.NotBuyable.Count > 0)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Results);
            ImGui.TextWrapped($"Not in this run, no gil merchant or market board sells {(plan.NotBuyable.Count == 1 ? "it" : "them")}: {string.Join(", ", plan.NotBuyable.Take(5).Select(i => i.Name))}{(plan.NotBuyable.Count > 5 ? $" and {plan.NotBuyable.Count - 5} more" : string.Empty)}.");
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(string.Join("\n", plan.NotBuyable.Select(i => $"{i.Name} ×{i.Quantity}: {i.How}")));
            }
        }

        if (plan.Unpriced.Count > 0)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Results);
            ImGui.TextWrapped(region.Length > 0
                ? $"No price yet for {plan.Unpriced.Count} item{(plan.Unpriced.Count == 1 ? string.Empty : "s")}. The run looks them up before it starts."
                : $"No price yet for {plan.Unpriced.Count} item{(plan.Unpriced.Count == 1 ? string.Empty : "s")}. Pick a price world and fetch prices.");
            ImGui.PopStyleColor();
        }
        else if (plan.PricesStale)
        {
            ImGui.TextColored(Theme.Results, "Prices are over an hour old. The run refreshes them before it starts.");
        }

        if (plan.Unreachable.Count > 0)
        {
            Widgets.Hint($"Install Lifestream to buy on other worlds: {string.Join(", ", plan.Unreachable.Select(i => $"{i.Name} ({i.World})"))}.");
        }

        if (!ShoppingRun.CanWalk && (plan.Merchants.Stops.Count > 0 || plan.Market.Count > 0))
        {
            Widgets.Hint("Install vnavmesh and EstateKeeper walks to each merchant and market board too. Without it, you walk there and it carries on.");
        }
    }

    /// <summary>The run's route before it starts: merchants, then market boards grouped by world (worlds fold up).</summary>
    internal static void DrawShoppingPlanTables(ShoppingRun.RunPlan plan, string region, int cap, HashSet<string> toggled)
    {
        var style = ImGui.GetStyle();
        // Merchants: one row per merchant, however many of their shops the run uses.
        var merchants = plan.Merchants.Stops
            .GroupBy(st => (st.Vendor.Vendor.Name, st.Vendor.Vendor.Place, st.Vendor.Vendor.Territory))
            .Select(g => (Vendor: g.First().Vendor.Vendor, Items: g.SelectMany(st => st.Items).ToList(), Total: g.Sum(st => st.Total)))
            .ToList();
        if (merchants.Count > 0)
        {
            Widgets.Eyebrow($"Merchants · {merchants.Count} stop{(merchants.Count == 1 ? string.Empty : "s")} · {plan.Merchants.Total:N0} gil");
            using var table = ImRaii.Table("##shopping-merchants", 4, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg);
            if (table)
            {
                var font = ImGui.GetFontSize();
                ImGui.TableSetupColumn("Merchant", ImGuiTableColumnFlags.WidthStretch, 0.9f);
                ImGui.TableSetupColumn("Items", ImGuiTableColumnFlags.WidthStretch, 2f);
                ImGui.TableSetupColumn("Gil", ImGuiTableColumnFlags.WidthFixed, font * 5f);
                ImGui.TableSetupColumn(string.Empty, ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("Map flag").X + (style.FramePadding.X * 2));
                ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
                ImGui.TableNextColumn();
                ImGui.TextColored(Theme.Faint, "Merchant");
                ImGui.TableNextColumn();
                ImGui.TextColored(Theme.Faint, "Items");
                ImGui.TableNextColumn();
                RightAlign("Gil", Theme.Faint);
                ImGui.TableNextColumn();
                var index = 0;
                foreach (var merchant in merchants)
                {
                    index++;
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextColored(Theme.Text, merchant.Vendor.Name);
                    ImGui.TextColored(Theme.Faint, merchant.Vendor.Coords.Length > 0 ? $"{merchant.Vendor.Place} ({merchant.Vendor.Coords})" : merchant.Vendor.Place);
                    ImGui.TableNextColumn();
                    var shown = merchant.Items.Take(3).Select(i => $"{i.Name} ×{i.Quantity}");
                    ImGui.PushStyleColor(ImGuiCol.Text, Theme.Text);
                    ImGui.TextWrapped(string.Join(", ", shown) + (merchant.Items.Count > 3 ? $" and {merchant.Items.Count - 3} more" : string.Empty));
                    ImGui.PopStyleColor();
                    if (merchant.Items.Count > 3 && ImGui.IsItemHovered())
                    {
                        Widgets.Tooltip(string.Join("\n", merchant.Items.Select(i => $"{i.Name} ×{i.Quantity} · {i.Total:N0} gil")));
                    }

                    ImGui.TableNextColumn();
                    RightAlign($"{merchant.Total:N0}", Theme.Text);
                    ImGui.TableNextColumn();
                    if (merchant.Vendor.Map != 0 && ImGui.Button($"Map flag##shopflag{index}"))
                    {
                        FlagVendor(merchant.Vendor);
                    }
                }
            }
        }

        // Market board: a table grouped by world, worlds fold up.
        if (plan.Market.Count > 0)
        {
            var place = region.Replace('-', ' ');
            Widgets.Eyebrow($"Market board · cheapest in {place} · {plan.Market.Count} world{(plan.Market.Count == 1 ? string.Empty : "s")} · {plan.Market.Sum(m => m.TotalWithTax):N0} gil with tax");
            var home = Plugin.ObjectTable.LocalPlayer is { } me && me.HomeWorld.IsValid ? me.HomeWorld.Value.Name.ToString() : string.Empty;
            using var table = ImRaii.Table("##shopping-market", 5, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.BordersInnerH);
            if (table)
            {
                var font = ImGui.GetFontSize();
                ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableSetupColumn("Qty", ImGuiTableColumnFlags.WidthFixed, font * 3f);
                ImGui.TableSetupColumn("Pays up to", ImGuiTableColumnFlags.WidthFixed, font * 6f);
                ImGui.TableSetupColumn("Total", ImGuiTableColumnFlags.WidthFixed, font * 6f);
                ImGui.TableSetupColumn(string.Empty, ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("Universalis").X);
                ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
                ImGui.TableNextColumn();
                ImGui.TextColored(Theme.Faint, "Item");
                ImGui.TableNextColumn();
                RightAlign("Qty", Theme.Faint);
                ImGui.TableNextColumn();
                RightAlign("Pays up to", Theme.Faint);
                ImGui.TableNextColumn();
                RightAlign("Total", Theme.Faint);
                ImGui.TableNextColumn();
                var worldIndex = 0;
                foreach (var stop in plan.Market)
                {
                    var open = (worldIndex < 3) != toggled.Contains(stop.World);
                    worldIndex++;
                    ImGui.TableNextRow();
                    ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(Theme.Surface2));
                    ImGui.TableNextColumn();
                    var where = stop.World.Equals(home, StringComparison.OrdinalIgnoreCase) ? "your world" : stop.DataCentre;
                    if (ImGui.Selectable($"{(open ? "▾" : "▸")} {stop.World}##shopworld-{stop.World}", false, ImGuiSelectableFlags.SpanAllColumns))
                    {
                        if (!toggled.Remove(stop.World))
                        {
                            toggled.Add(stop.World);
                        }
                    }

                    ImGui.SameLine(0, 0);
                    ImGui.TextColored(Theme.Muted, $" · {where} · {stop.Items.Count} item{(stop.Items.Count == 1 ? string.Empty : "s")} · {stop.TotalWithTax:N0} gil");
                    if (!open)
                    {
                        continue;
                    }

                    foreach (var line in stop.Items)
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        ImGui.TextUnformatted(line.Name);
                        ImGui.TableNextColumn();
                        RightAlign($"{line.Quantity}", Theme.Text);
                        ImGui.TableNextColumn();
                        RightAlign($"{MarketRun.CapWithTax(line.Price, cap):N0}", Theme.Text);
                        ImGui.TableNextColumn();
                        RightAlign($"{line.TotalWithTax:N0}", Theme.Text);
                        ImGui.TableNextColumn();
                        ImGui.TextColored(Theme.Muted, "Universalis");
                        if (ImGui.IsItemHovered())
                        {
                            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                        }

                        if (ImGui.IsItemClicked())
                        {
                            Dalamud.Utility.Util.OpenLink($"https://universalis.app/market/{line.ItemId}");
                        }
                    }
                }
            }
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
        var scale = ImGuiHelpers.GlobalScale;
        var style = ImGui.GetStyle();
        var artisan = ArtisanLoaded();
        var priceWorld = PriceWorld();
        // Only the button that was clicked says it's busy (Renomaly, 2026-12-13); the ### keeps each button's id.
        var pricesText = plugin.Prices.IsFetching && !plugin.Prices.FetchingRegion ? "Fetching prices" : $"{priceWorld} prices";
        var pricesLabel = pricesText + "###world-prices";
        var dataCentre = priceWorld.Length > 0 ? plugin.Worlds.RegionOf(priceWorld) ?? string.Empty : string.Empty;
        var dcText = plugin.Prices.IsFetching && plugin.Prices.FetchingRegion ? "Fetching cheapest prices" : $"Cheapest in {dataCentre.Replace('-', ' ')}";
        var dcLabel = dcText + "###region-prices";
        var width = (150 * scale) + style.ItemSpacing.X + ImGui.CalcTextSize(pricesText).X
            + (dataCentre.Length > 0 ? ImGui.CalcTextSize(dcText).X + (style.FramePadding.X * 2) + style.ItemSpacing.X : 0) + ImGui.CalcTextSize("+ Add item").X + (style.FramePadding.X * 4) + style.ItemSpacing.X
            + (artisan ? ImGui.CalcTextSize("Copy for Artisan").X + (style.FramePadding.X * 2) + style.ItemSpacing.X : 0)
            + (project is null ? 0 : ImGui.GetFrameHeight() + style.ItemSpacing.X);
        // Beside the title when there's room; on narrow windows, on their own lines below it so none fall off the edge
        // (the ••• menu with Delete was hidden that way, Renomaly 2026-12-13).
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

        float ButtonWidth(string label) => ImGui.CalcTextSize(label).X + (style.FramePadding.X * 2);

        DrawPriceWorldPicker(priceWorld);
        Next(ButtonWidth(pricesText));
        using (ImRaii.Disabled(plugin.Prices.IsFetching || items.Count == 0 || priceWorld.Length == 0))
        {
            if (ImGui.Button(pricesLabel))
            {
                plugin.Prices.Refresh(priceWorld, plugin.Worlds.RegionOf(priceWorld));
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip(priceWorld.Length == 0
                ? "Pick a price world first."
                : $"Looks up the lowest market board price on {priceWorld} for every wishlist item, from Universalis. Only when you click.");
        }

        if (dataCentre.Length > 0)
        {
            Next(ButtonWidth(dcText));
            using (ImRaii.Disabled(plugin.Prices.IsFetching || items.Count == 0))
            {
                if (ImGui.Button(dcLabel))
                {
                    plugin.Prices.RefreshDataCentre(dataCentre);
                }
            }

            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                Widgets.Tooltip($"Finds the cheapest listing for every wishlist item on any world of the {dataCentre.Replace('-', ' ')} data centres, from Universalis. {priceWorld} is only used when it's the cheapest.");
            }
        }

        if (artisan)
        {
            Next(ButtonWidth("Copy for Artisan"));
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

        Next(ButtonWidth(decorAdding ? "Done adding" : "+ Add item"));
        if (Widgets.PrimaryButton(decorAdding ? "Done adding" : "+ Add item"))
        {
            decorAdding = !decorAdding;
            decorSearch = string.Empty;
        }

        if (project is not null)
        {
            Next(ImGui.GetFrameHeight());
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
        ImGui.TextColored(Theme.Muted, "Name");
        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputText("##rename-project", ref renameProject, 60, ImGuiInputTextFlags.EnterReturnsTrue) && renameProject.Trim().Length > 0)
        {
            project.Name = renameProject.Trim();
            plugin.Store.Save();
            ImGui.CloseCurrentPopup();
        }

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
                deleteProject = project.Id;
                ImGui.CloseCurrentPopup();
            }
        }
    }

    private void DrawDecorSearch(DecorProject? project)
    {
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##decor-search", "Search furnishings, e.g. \"oak table\"", ref decorSearch, 60);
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
            var start = ImGui.GetCursorScreenPos();
            var clicked = ImGui.Selectable($"##decor-add-{f.ItemId}", false, ImGuiSelectableFlags.None, new Vector2(0, ImGui.GetFrameHeight()));
            var end = ImGui.GetCursorScreenPos();
            ImGui.SetCursorScreenPos(start);
            DrawItemIcon(f.Icon);
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Text, f.Name);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, f.Outdoor ? "outdoor" : "indoor");
            if (existing is not null)
            {
                var note = $"in this project × {existing.Quantity}";
                Widgets.SameLineRight(ImGui.CalcTextSize(note).X + (8 * ImGuiHelpers.GlobalScale));
                ImGui.TextColored(Theme.Entry, note);
            }

            ImGui.SetCursorScreenPos(end);
            if (clicked)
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

    private static readonly string[] DecorGroupNames = ["None", "Cheapest world", "Data centre", "Where to get it"];
    private static readonly string[] DecorSortNames = ["Name", "Price", "Cost to finish"];

    /// <summary>Gets what's left to spend on an item: market price, else merchant price, times how many are still needed; null with no gil price.</summary>
    private long? CostToFinish(WishlistItem item, int left) => left > 0 ? plugin.Plans.CostToFinish(item) : null;

    /// <summary>Gets an item's group and the group's order (Renomaly approved decorate-group-concept.png, 2026-12-13).</summary>
    private (string Key, string Title, int Order) DecorGroup(WishlistItem item, int left, int groupBy)
    {
        if (left == 0)
        {
            return ("done", "Done", 3);
        }

        var market = item.EstimatedPrice > 0 && item.PriceWorld is { Length: > 0 } && plugin.Furniture.IsMarketable(item.ItemId);
        switch (groupBy)
        {
            case 1 when market:
                return ($"w:{item.PriceWorld}", item.PriceWorld!, 0);
            case 2 when market:
                var dc = plugin.Worlds.DataCenterOf(item.PriceWorld!);
                return ($"d:{dc}", dc.Length > 0 ? dc : "Unknown data centre", 0);
            case 1:
            case 2:
                return ("other", "Merchants and other sources", 2);
            case 3:
                if (item.ItemId != 0 && plugin.Sources.GilPrice(item.ItemId) is not null)
                {
                    return ("merchant", "Merchants", 0);
                }

                if (market)
                {
                    return ("market", "Market board", 0);
                }

                if (item.ItemId != 0 && plugin.Sources.Recipe(item.ItemId) is not null)
                {
                    return ("craft", "Crafted", 1);
                }

                return ("other", "Other sources", 2);
            default:
                return ("all", string.Empty, 0);
        }
    }

    private void DrawProjectItems(List<WishlistItem> items, Dictionary<uint, int> owned)
    {
        var font = ImGui.GetFontSize();
        var config = plugin.Configuration;

        // Group by and Sort by, remembered.
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Group by");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(150 * ImGuiHelpers.GlobalScale);
        var groupBy = Math.Clamp(config.DecorGroupBy, 0, DecorGroupNames.Length - 1);
        using (var combo = ImRaii.Combo("##decor-group", DecorGroupNames[groupBy]))
        {
            if (combo)
            {
                for (var i = 0; i < DecorGroupNames.Length; i++)
                {
                    if (ImGui.Selectable(DecorGroupNames[i], i == groupBy))
                    {
                        groupBy = config.DecorGroupBy = i;
                        plugin.SaveConfiguration();
                    }
                }
            }
        }

        ImGui.SameLine(0, 18 * ImGuiHelpers.GlobalScale);
        ImGui.TextColored(Theme.Muted, "Sort by");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(140 * ImGuiHelpers.GlobalScale);
        var sortBy = Math.Clamp(config.DecorSortBy, 0, DecorSortNames.Length - 1);
        using (var combo = ImRaii.Combo("##decor-sort", DecorSortNames[sortBy]))
        {
            if (combo)
            {
                for (var i = 0; i < DecorSortNames.Length; i++)
                {
                    if (ImGui.Selectable(DecorSortNames[i], i == sortBy))
                    {
                        sortBy = config.DecorSortBy = i;
                        plugin.SaveConfiguration();
                    }
                }
            }
        }

        // Search the list (Renomaly, 2026-12-13: imported layouts can have hundreds of items).
        ImGui.SameLine(0, 18 * ImGuiHelpers.GlobalScale);
        ImGui.SetNextItemWidth(Math.Max(120 * ImGuiHelpers.GlobalScale, ImGui.GetContentRegionAvail().X));
        ImGui.InputTextWithHint("##decor-item-search", "Search items", ref decorItemSearch, 60);
        var query = decorItemSearch.Trim();
        if (query.Length > 0)
        {
            items = items.Where(i => i.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
            if (items.Count == 0)
            {
                ImGui.TextColored(Theme.Faint, $"No items match \"{query}\".");
                return;
            }
        }

        var rows = items.Select(i =>
        {
            var left = plugin.Plans.Left(i);
            return (Item: i, Left: left, Cost: CostToFinish(i, left), Group: DecorGroup(i, left, groupBy));
        }).ToList();
        var groups = rows
            .GroupBy(r => r.Group.Key)
            .Select(g => (Title: g.First().Group.Title, Order: g.First().Group.Order, Total: g.Sum(r => r.Cost ?? 0), Rows: g.ToList()))
            .OrderBy(g => g.Order)
            .ThenByDescending(g => g.Total)
            .ThenBy(g => g.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
        WishlistItem? remove = null;
        using (var table = ImRaii.Table("##decor-items", 6, flags))
        {
            if (!table)
            {
                return;
            }

            ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 1.1f);
            ImGui.TableSetupColumn("Have", ImGuiTableColumnFlags.WidthFixed, font * 3.4f);
            ImGui.TableSetupColumn("Where to get it", ImGuiTableColumnFlags.WidthStretch, 1.5f);
            ImGui.TableSetupColumn("Price each", ImGuiTableColumnFlags.WidthFixed, font * 5.2f);
            ImGui.TableSetupColumn("Cost to finish", ImGuiTableColumnFlags.WidthFixed, font * 6f);
            ImGui.TableSetupColumn(string.Empty, ImGuiTableColumnFlags.WidthFixed, ImGui.GetFrameHeight());
            ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
            string[] titles = ["Item", "Have", "Where to get it", "Price each", "Cost to finish", string.Empty];
            for (var i = 0; i < titles.Length; i++)
            {
                ImGui.TableNextColumn();
                if (i is 1 or 3 or 4)
                {
                    RightAlign(titles[i], Theme.Faint);
                }
                else
                {
                    ImGui.TextColored(Theme.Faint, titles[i]);
                }
            }

            foreach (var group in groups)
            {
                if (group.Title.Length > 0)
                {
                    ImGui.TableNextRow();
                    ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(Theme.Surface2));
                    ImGui.TableNextColumn();
                    ImGui.TextColored(Theme.Text, group.Title);
                    var parts = new List<string>();
                    if (groupBy == 1 && group.Rows[0].Group.Key.StartsWith("w:", StringComparison.Ordinal))
                    {
                        parts.Add(plugin.Worlds.DataCenterOf(group.Title));
                    }

                    parts.Add($"{group.Rows.Count} item{(group.Rows.Count == 1 ? string.Empty : "s")}");
                    if (group.Total > 0)
                    {
                        parts.Add($"{group.Total:N0} gil");
                    }

                    ImGui.SameLine(0, 0);
                    ImGui.TextColored(Theme.Muted, " · " + string.Join(" · ", parts.Where(p => p.Length > 0)));
                }

                IEnumerable<(WishlistItem Item, int Left, long? Cost, (string Key, string Title, int Order) Group)> sorted = sortBy switch
                {
                    1 => group.Rows.OrderByDescending(r => r.Item.EstimatedPrice > 0 ? r.Item.EstimatedPrice : r.Item.ItemId != 0 ? plugin.Sources.GilPrice(r.Item.ItemId) ?? 0 : 0),
                    2 => group.Rows.OrderByDescending(r => r.Cost ?? 0),
                    _ => group.Rows.OrderBy(r => r.Item.Name, StringComparer.OrdinalIgnoreCase),
                };
                foreach (var row in sorted.OrderBy(r => r.Left == 0))
                {
                    ImGui.TableNextRow();
                    if (DrawProjectItem(row.Item, owned))
                    {
                        remove = row.Item;
                    }
                }
            }
        }

        ImGui.TextColored(Theme.Faint, "Have counts what EstateKeeper has seen in your houses, storerooms, inventory and retainers, or what you typed in.");
        if (remove is not null)
        {
            plugin.Store.Data.Wishlist.Remove(remove);
            plugin.Store.Save();
        }
    }

    /// <summary>Draws one project row. Returns true when the player removed it.</summary>
    private bool DrawProjectItem(WishlistItem item, Dictionary<uint, int> owned)
    {
        var have = plugin.Plans.Have(item);
        var left = plugin.Plans.Left(item);
        var surplus = DecorProjects.Surplus(item, owned);
        var stocks = plugin.Store.Data.Furnishings;

        ImGui.TableNextColumn();
        DrawItemIcon(plugin.Furniture.Find(item.ItemId)?.Icon ?? 0);
        ImGui.SameLine();
        using (ImRaii.Group())
        {
            ImGui.TextColored(left == 0 ? Theme.Muted : Theme.Text, item.Name);
            ImGui.TextColored(Theme.Faint, item.Outdoor ? "Outdoor" : "Indoor");
            if (surplus > 0)
            {
                ImGui.TextColored(Theme.Caution, $"⚠ You already own {surplus} more than this needs");
            }
        }

        ImGui.TableNextColumn();
        RightAlign($"{have} / {item.Quantity}", left == 0 ? Theme.Entry : Theme.Text);

        ImGui.TableNextColumn();
        DrawSources(item, have, left, FurnishingInventory.Where(stocks, item.ItemId));

        ImGui.TableNextColumn();
        if (item.EstimatedPrice > 0)
        {
            // Market prices include the 5% tax, as the player pays them (Renomaly, 2026-12-14).
            RightAlign($"{(item.PriceWorld is not null ? MarketRun.WithTax(item.EstimatedPrice) : item.EstimatedPrice):N0}", Theme.Text);
            if (item.PriceWorld is not null && ImGui.IsItemHovered())
            {
                Widgets.Tooltip($"{item.EstimatedPrice:N0} listed + {EstateKeeper.Core.Money.MarketListing.TaxOn(item.EstimatedPrice):N0} tax");
            }

            UniversalisLink(item);
            if (item.PriceWorld is { Length: > 0 } world)
            {
                if (item.PriceDataCentre is { Length: > 0 } dc)
                {
                    var home = string.Equals(world, PriceWorld(), StringComparison.OrdinalIgnoreCase);
                    RightAlign(world, home ? Theme.Faint : Theme.Entry);
                    if (ImGui.IsItemHovered())
                    {
                        Widgets.Tooltip(home ? $"Your price world is the cheapest in {dc}." : $"The cheapest in {dc}.");
                    }
                }
                else
                {
                    RightAlign(world, Theme.Faint);
                }
            }
        }
        else
        {
            RightAlign("—", Theme.Faint);
        }

        // Cost to finish: always gil, with the count underneath (Renomaly approved the mock-up, 2026-12-13).
        ImGui.TableNextColumn();
        if (left == 0)
        {
            RightAlign("Done", Theme.Entry);
        }
        else
        {
            var cost = CostToFinish(item, left);
            RightAlign(cost is { } gil ? $"{gil:N0}" : "No gil price", cost is null ? Theme.Results : Theme.Text);
            RightAlign($"{left} to get", Theme.Faint);
        }

        ImGui.TableNextColumn();
        var removed = false;
        if (Widgets.IconButton($"##item-menu-{item.Id}", FontAwesomeIcon.EllipsisH))
        {
            ImGui.OpenPopup($"##item-menu-popup-{item.Id}");
        }

        using (var menu = ImRaii.Popup($"##item-menu-popup-{item.Id}"))
        {
            if (menu)
            {
                removed = DrawItemMenu(item);
            }
        }

        return removed;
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

    /// <summary>Draws a project item's menu. Returns true when the player removed it.</summary>
    private bool DrawItemMenu(WishlistItem item)
    {
        var data = plugin.Store.Data;
        ImGui.TextColored(Theme.Muted, "How many you want");
        var quantity = item.Quantity;
        ImGui.SetNextItemWidth(120 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputInt("##want", ref quantity) && quantity >= 1)
        {
            item.Quantity = quantity;
            plugin.Store.Save();
        }

        ImGui.TextColored(Theme.Muted, "How many you have (if EstateKeeper hasn't seen them)");
        var acquired = item.Acquired;
        ImGui.SetNextItemWidth(120 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputInt("##have", ref acquired) && acquired >= 0)
        {
            item.Acquired = acquired;
            plugin.Store.Save();
        }

        ImGuiHelpers.ScaledDummy(2f);
        using (var move = ImRaii.Menu("Move to project"))
        {
            if (move)
            {
                foreach (var project in data.DecorProjects.Where(p => p.Id != item.ProjectId))
                {
                    if (ImGui.MenuItem($"{project.Name}##move-{project.Id}"))
                    {
                        item.ProjectId = project.Id;
                        item.GoalId = project.GoalId;

                        plugin.Store.Save();
                    }
                }

                if (item.ProjectId is not null && ImGui.MenuItem("Unsorted wishlist"))
                {
                    item.ProjectId = null;
                    plugin.Store.Save();
                }
            }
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

    private void DrawMaterials(IEnumerable<WishlistItem> items, Dictionary<uint, int> owned, string title)
    {
        var plan = CraftPlanFor(items, owned);
        if (plan.Final.Count == 0)
        {
            return;
        }

        // Folded by default to keep the page short (Renomaly approved shopping-card-concept.png, 2026-12-13).
        var open = materialsOpen.Contains(title);
        if (ImGui.Selectable($"{(open ? "▾" : "▸")} {title}##materials-toggle-{title}", false, ImGuiSelectableFlags.None, new Vector2(ImGui.CalcTextSize($"▸ {title}").X, 0)))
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

    private void DrawAllMaterials(Dictionary<uint, int> owned)
    {
        var items = plugin.Store.Data.Wishlist;
        if (CraftPlanFor(items, owned).Final.Count == 0)
        {
            Widgets.Hint("Nothing on your projects or wishlist still needs crafting.");
            return;
        }

        DrawMaterials(items, owned, "Materials for every project");
    }

    private static string DyeNote(int dyes) => dyes > 0 ? $", including {dyes} {(dyes == 1 ? "dye" : "dyes")}" : string.Empty;

    private void ImportLayout(string path)
    {
        try
        {
            var json = File.ReadAllText(path);
            var layout = ReMakePlaceLayout.Parse(json).ToList();
            var colours = new List<string>();
            var dyeCount = 0;
            foreach (var dye in ReMakePlaceLayout.Dyes(json))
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

            var data = plugin.Store.Data;
            var project = new DecorProject
            {
                Name = Path.GetFileNameWithoutExtension(path),
                Source = DecorSource.ReMakePlace,
                FileName = Path.GetFileName(path),
                CreatedAt = DateTimeOffset.UtcNow,
            };
            // A new project no longer joins the first housing goal by itself: the player links it from the Planner.
            var unknown = new List<string>();
            var added = 0;
            foreach (var entry in layout)
            {
                var furnishing = entry.ItemId != 0 ? plugin.Furniture.Find(entry.ItemId) : plugin.Furniture.FindByName(entry.Name);
                if (furnishing is null)
                {
                    unknown.Add(entry.Name.Length > 0 ? entry.Name : $"item {entry.ItemId}");
                    continue;
                }

                var existing = data.Wishlist.FirstOrDefault(w => w.ProjectId == project.Id && w.ItemId == furnishing.ItemId);
                if (existing is not null)
                {
                    existing.Quantity += entry.Count;
                    continue;
                }

                data.Wishlist.Add(new WishlistItem
                {
                    ItemId = furnishing.ItemId,
                    Name = furnishing.Name,
                    Outdoor = furnishing.Outdoor,
                    Quantity = entry.Count,
                    ProjectId = project.Id,
                    GoalId = project.GoalId,
                });
                added++;
            }

            if (added == 0)
            {
                importMessage = "That layout has no furnishings EstateKeeper recognises.";
                return;
            }

            data.DecorProjects.Insert(0, project);
            decorProject = project.Id;
            plugin.Store.Save();
            var names = unknown.Distinct(StringComparer.OrdinalIgnoreCase).Concat(colours.Select(c => $"dye colour {c}")).ToList();
            importMessage = names.Count == 0
                ? $"Imported {added} items{DyeNote(dyeCount)}."
                : $"Imported {added} items{DyeNote(dyeCount)}. Left out, not recognised: {string.Join(", ", names.Take(5))}{(names.Count > 5 ? $" and {names.Count - 5} more" : string.Empty)}.";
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
