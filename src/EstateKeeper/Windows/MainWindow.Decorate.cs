using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// What Decorate shares with other pages: a goal's projects, the ways into Decorate and Shopping, what the shopping run's
/// review shows, a project's menu, and reading a Re:MakePlace layout.
/// </summary>
internal sealed partial class MainWindow
{
    private static readonly Guid UnsortedProject = Guid.Empty;
    private readonly FileDialogManager fileDialog = new();
    private Guid decorProject = UnsortedProject;
    private bool decorProjectRestored;

    /// <summary>Gets the project open in Decorate, or null for the unsorted wishlist.</summary>
    internal Guid? OpenDecorProject => decorProject == UnsortedProject ? null : decorProject;
    private string newProjectName = string.Empty;
    private string? importMessage;
    private string renameProject = string.Empty;

    /// <summary>
    /// The projects that count towards a goal of the Plan page, with how far each is and what it still costs (Renomaly,
    /// 2026-12-13: "make it a summary"). All editing happens in Decorate.
    /// </summary>
    private void DrawGoalFurnishings(Budget goal)
    {
        var data = plugin.Store.Data;
        var scale = ImGuiHelpers.GlobalScale;
        List<(DecorProject? Project, List<WishlistItem> Items)> rows =
            [.. data.DecorProjects.Where(p => p.GoalId == goal.Id).Select(p => ((DecorProject?)p, DecorProjects.ItemsOf(data.Wishlist, p.Id, data.DecorProjects).ToList()))];
        if (DecorProjects.ItemsOf(data.Wishlist, null, data.DecorProjects).Where(w => w.GoalId == goal.Id).ToList() is { Count: > 0 } loose)
        {
            rows.Add((null, loose));
        }

        const string open = "Open Decorate";
        Widgets.GroupName("Projects for this goal");
        Widgets.SameLineRight(Widgets.LinkWidth(open));
        if (Widgets.LinkText(open))
        {
            OpenDecorate(null);
        }

        var total = 0L;
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero))
        {
            foreach (var (project, items) in rows)
            {
                var progress = DecorProjects.Progress(items, plugin.Plans.HaveAlone, plugin.WishCost);
                total += progress.GilLeft;
                DrawGoalProject(project, progress);
            }
        }

        if (rows.Count == 0)
        {
            Widgets.Hint("No project counts towards this goal yet. Add one below, or make one in Decorate.");
        }
        else
        {
            Widgets.Rule(ImGui.GetCursorScreenPos(), ImGui.GetContentRegionAvail().X);
            ImGuiHelpers.ScaledDummy(5f);
            var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
            var counts = goal.IncludeWishlist;
            var tall = ImGui.GetFrameHeight() / scale;
            pen.Right(plugin.Fonts.Strong, ImGui.GetContentRegionAvail().X / scale, 0, tall, counts ? Theme.Text : Theme.Muted, Figure(total) + Lettering.Coin);
            if (Widgets.Checkbox("Count this in what the goal costs", ref counts))
            {
                goal.IncludeWishlist = counts;
                GoalsChanged();
            }
        }

        var others = data.DecorProjects.Where(p => p.GoalId != goal.Id && !p.IsShoppingList).ToList();
        if (others.Count == 0)
        {
            return;
        }

        ImGuiHelpers.ScaledDummy(4f);
        using var combo = Widgets.PlainCombo("##link-project", "Add a project to this goal");
        if (combo)
        {
            foreach (var project in others)
            {
                if (ImGui.Selectable($"{project.Name}##link-{project.Id}"))
                {
                    project.GoalId = goal.Id;
                    DecorProjects.SyncGoals(data.DecorProjects, data.Wishlist);
                    GoalsChanged();
                }
            }
        }
    }

    /// <summary>One of a goal's projects: a click opens it in Decorate.</summary>
    private void DrawGoalProject(DecorProject? project, DecorProgress progress)
    {
        const float Tall = 46, Side = 32;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, Tall * scale);
        var width = size.X / scale;
        if (ImGui.InvisibleButton($"##goal-project-{project?.Id}", size))
        {
            OpenDecorate(project?.Id ?? UnsortedProject);
        }

        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        Widgets.Rule(start, size.X);
        Widgets.Outline(start, start + size, 10 * scale);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        var pen = new Lettering(draw, start);
        DrawProjectPicture(project, pen.At(0, (Tall - Side) / 2), Side * scale);
        var end = pen.Right(fonts.Strong, width, 0, Tall, Theme.Text, progress.GilLeft > 0 ? Figure(progress.GilLeft) + Lettering.Coin : "Nothing left to buy") - 16;
        pen.Write(fonts.Strong, Side + 12, 4, 21, Theme.Text, pen.Fit(fonts.Strong, project?.Name ?? "Unsorted wishlist", end - Side - 12));
        var about = progress.Needed == 0 ? "Empty" : $"{Figure(progress.Have)} of {Figure(progress.Needed)} owned";
        pen.Write(fonts.Note, Side + 12, 24, 18, Theme.Muted, pen.Fit(fonts.Note, about, end - Side - 12));
        ImGui.SetCursorScreenPos(start + new Vector2(0, size.Y));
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
            OpenPage(Core.Dashboard.MainTab.Shopping);
        }
    }

    /// <summary>Opens a source in the Shopping tab's To buy view with one item's row open, for its prices across the region.</summary>
    internal void OpenShoppingItem(ShoppingSource source, WishlistItem item)
    {
        OpenShoppingSource(source, 0);
        OpenBuyRow(item.Id);
    }

    private void OpenDecorate(Guid? project)
    {
        OpenPage(Core.Dashboard.MainTab.Decorate);
        decorSection = DecorSection.Project;
        if (project is { } id)
        {
            OpenProjectPage(id);
            decorProjectRestored = true;
        }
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

    private void DrawShoppingExport(DecorProject? project, ShoppingRun.RunPlan plan)
    {
        using var popup = Widgets.Popup("##shopping-export");
        if (popup)
        {
            DrawExportItems(project, plan);
            Widgets.Note("Item, quantity, where to buy, price each, total");
        }
    }

    /// <summary>The menu's two ways to take a plan elsewhere.</summary>
    private static void DrawExportItems(DecorProject? project, ShoppingRun.RunPlan plan)
    {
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
    }

    private void DrawProjectMenu(DecorProject project)
    {
        using var menu = Widgets.Popup("##project-menu");
        if (!menu)
        {
            return;
        }

        var data = plugin.Store.Data;
        var scale = ImGuiHelpers.GlobalScale;
        DrawRenameField(project, "Name", ref renameProject);
        ImGui.TextColored(Theme.Muted, "Counts towards the goal");
        ImGui.SetNextItemWidth(220 * scale);
        using (var combo = Widgets.Combo("##project-goal", data.Budgets.FirstOrDefault(b => b.Id == project.GoalId)?.Name ?? "None"))
        {
            if (combo)
            {
                foreach (var goal in data.Budgets.Select(b => ((Guid?)b.Id, b.Name)).Prepend((null, "None")))
                {
                    if (ImGui.Selectable($"{goal.Name}##goal-{goal.Item1}", project.GoalId == goal.Item1))
                    {
                        project.GoalId = goal.Item1;
                        DecorProjects.SyncGoals(data.DecorProjects, data.Wishlist);
                        plugin.Store.Save();
                    }
                }
            }
        }

        ImGuiHelpers.ScaledDummy(2f);
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(10, 7) * scale);
        if (ImGui.Selectable("Choose its home"))
        {
            homeAsked = true;
        }

        if (project.Source == DecorSource.ReMakePlace)
        {
            DrawUpdateFromFileItems(project);
        }

        DrawSplitItem(project);
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.Bad))
        {
            if (ImGui.Selectable("Delete project"))
            {
                deletePending = project.Id;
            }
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

    private static string DyeNote(int dyes) => dyes > 0 ? $", including {dyes} {(dyes == 1 ? "dye" : "dyes")}" : string.Empty;

    /// <summary>
    /// Reads a Re:MakePlace file into lines matched to items, dyes included: shared by Import and Update from file.
    /// One side leaves out the other's furnishings, fixtures and dyes.
    /// Throws <see cref="FormatException"/> or an I/O exception when the file can't be read.
    /// </summary>
    private (List<LayoutLine> Lines, List<string> LeftOut, int DyeCount, List<DyedPiece> Dyed) ReadLayout(string path, bool includeFixtures, LayoutSide side = LayoutSide.Both)
    {
        var json = File.ReadAllText(path);
        var layout = ReMakePlaceLayout.Parse(json, includeFixtures).ToList();
        var colours = new List<string>();
        var dyeCount = 0;
        var pieces = ReMakePlaceLayout.DyedPieces(json, side);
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
                // Default fixtures aren't items: they're skipped quietly.
                if (!entry.Fixture && side.Includes(entry.Outdoor))
                {
                    unknown.Add(entry.Name.Length > 0 ? entry.Name : $"item {entry.ItemId}");
                }

                continue;
            }

            // The game's side, not the file's. Dyes are already
            // counted for this side only.
            if (furnishing.Category == FurnitureCatalog.DyeCategory || side.Includes(furnishing.Outdoor))
            {
                lines.Add(new LayoutLine(furnishing.ItemId, furnishing.Name, furnishing.Outdoor, entry.Count));
            }
        }

        var leftOut = unknown.Distinct(StringComparer.OrdinalIgnoreCase).Concat(colours.Select(c => $"dye colour {c}")).ToList();
        return (lines, leftOut, dyeCount, dyed);
    }

    private static string LeftOutNote(List<string> names) => names.Count == 0
        ? string.Empty
        : $" Left out, not recognised: {string.Join(", ", names.Take(5))}{(names.Count > 5 ? $" and {names.Count - 5} more" : string.Empty)}.";
}
