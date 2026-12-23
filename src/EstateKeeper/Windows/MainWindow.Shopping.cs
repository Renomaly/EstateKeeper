using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Windows;

/// <summary>
/// The Shopping tab (general automatic shopping, step 1; Renomaly approved
/// estatekeeper/general-shopping-list-concept.png "Build it as shown", 2026-12-17): lists of any item from the market board or a merchant,
/// not tied to a house, each with its own Shopping Planner. The tab shows for everyone; only the automatic run needs the beta.
/// </summary>
internal sealed partial class MainWindow
{
    // To buy · Plan · Past runs, for lists and Decorate sources alike (approved estatekeeper/restructure/C-shopping-mixed-stable.png, 2026-12-18).
    private static readonly string[] ShoppingViews = ["To buy", "Plan", "Past runs"];
    private static readonly string[] QualityNames = ["Any", "NQ only", "HQ only"];
    private static readonly string[] ShoppingFilterNames = ["All", "To buy", "Done"];
    private static readonly Vector4 HqGold = new(0.91f, 0.81f, 0.42f, 1f);
    private static readonly Vector4 ShopGreen = new(0.19f, 0.60f, 0.40f, 1f);

    // Tomestone and scrip figures (estatekeeper/currency-shopping-concept.png, 2026-12-18).
    private static readonly Vector4 CurrencyBlue = new(0.50f, 0.78f, 0.94f, 1f);

    // The source open in the Shopping tab: a shopping list or a Decorate project by id, or the unsorted wishlist.
    private ShoppingSource? shoppingOpen;
    private bool shoppingListRestored;
    private bool previewFromShoppingTab;
    private string shoppingSearch = string.Empty;
    private bool shoppingSearchOpen;
    private bool shoppingDropHovered;
    private int shoppingFilter;
    private bool shoppingCheaper;
    private Guid? shoppingOpenRow;

    // A row to scroll to once, when another tab opened Shopping on it.
    private Guid? shoppingScrollTo;
    private string newListName = string.Empty;
    private string renameListName = string.Empty;
    private string pastedList = string.Empty;
    private string? pasteMessage;
    private Guid? editRow;
    private int editQuantity;

    /// <summary>
    /// The main tab row. Shopping shows for everyone; only the automatic run stays behind the beta (Renomaly,
    /// 2026-12-18: lists, prices, strategies, routes and combined plans are for stable players too).
    /// </summary>
    private void DrawMainTabs()
    {
        // Shopping is the last tab shown, though its number comes after the Schedule's.
        string[] labels = [.. Tabs, "Shopping"];
        // The Schedule isn't a tab: while it shows, no tab is underlined.
        var shown = tab == (int)MainTab.Shopping ? Tabs.Length : tab == (int)MainTab.Schedule ? -1 : tab;
        if (Widgets.UnderlineTabs("tabs", labels, ref shown))
        {
            tab = shown == Tabs.Length ? (int)MainTab.Shopping : shown;
        }
    }

    /// <summary>Opens a Shopping tab list, on its Shopping Planner when asked.</summary>
    private void OpenShoppingList(Guid list, bool planner) =>
        OpenShoppingSource(new ShoppingSource(ShoppingSourceKind.List, list), planner ? 1 : null);

    /// <summary>
    /// Opens the Shopping tab on a source (a list, a Decorate project or the unsorted wishlist), on a view when given
    /// (0 To buy, 1 Plan, 2 Past runs). Every way into the Shopping tab goes through here.
    /// </summary>
    private void OpenShoppingSource(ShoppingSource source, int? view = null)
    {
        tab = (int)MainTab.Shopping;
        SelectShoppingSource(source);
        shoppingListRestored = true;
        if (view is { } v && plugin.Configuration.ShoppingListView != v)
        {
            plugin.Configuration.ShoppingListView = v;
            plugin.SaveConfiguration();
        }
    }

    /// <summary>Makes a source the open one in the Shopping tab, closing the previous one's open row.</summary>
    private void SelectShoppingSource(ShoppingSource source)
    {
        if (shoppingOpen != source)
        {
            shoppingOpenRow = null;
            decorSourceOpenRow = null;
        }

        shoppingOpen = source;
    }

    /// <summary>Reads the source last open in the Shopping tab from the settings, once.</summary>
    private void RestoreShoppingSource()
    {
        if (!shoppingListRestored)
        {
            shoppingListRestored = true;
            var config = plugin.Configuration;
            shoppingOpen = ShoppingSources.Restore(config.ShoppingLastList, config.ShoppingLastUnsorted, plugin.Store.Data.DecorProjects);
        }
    }

    /// <summary>Prepares the review for the Shopping tab list last open, without drawing this window.</summary>
    private void RefreshShoppingListPreview()
    {
        var data = plugin.Store.Data;
        RestoreShoppingSource();

        // A list, a Decorate project or the unsorted wishlist: whatever the Shopping tab has open.
        if (shoppingOpen is not { } open || ShoppingSources.Find(open.ProjectId, data.DecorProjects) != open)
        {
            return;
        }

        var source = open.ProjectId is { } id ? data.DecorProjects.FirstOrDefault(p => p.Id == id) : null;
        var items = DecorProjects.ItemsOf(data.Wishlist, open.ProjectId, data.DecorProjects).ToList();
        PrepareShoppingPreview(source, items, FurnishingInventory.Totals(data.Furnishings));
    }

    private void DrawShopping()
    {
        var data = plugin.Store.Data;
        var config = plugin.Configuration;
        RestoreShoppingSource();
#if DEV_BUILD || QA_BUILD
        var sourcesStarted = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
        var lists = ShoppingSources.Lists(data.DecorProjects, data.Wishlist);
        var keep = TickedSources();
        var fromDecorate = ShoppingSources.FromDecorate(data.DecorProjects, data.Wishlist, plugin.Plans.Left, keep);
#if DEV_BUILD || QA_BUILD
        // With the tab total ([perf] tab 7), splits the first-open hitch: owned counts for every project, then the plan.
        PerfNote("shopping sources (owned counts)", sourcesStarted);
#endif

        // Keeps the open source while it shows; else your lists first, as before, then the first project with something missing.
        if (ShoppingSources.Pick(shoppingOpen, fromDecorate, lists) is { } pick)
        {
            SelectShoppingSource(pick);
        }
        else
        {
            shoppingOpen = null;
        }

        var lastList = shoppingOpen?.Id ?? Guid.Empty;
        var lastUnsorted = shoppingOpen == ShoppingSource.Unsorted;
        if (config.ShoppingLastList != lastList || config.ShoppingLastUnsorted != lastUnsorted)
        {
            config.ShoppingLastList = lastList;
            config.ShoppingLastUnsorted = lastUnsorted;
            plugin.SaveConfiguration();
        }

        // Ticked sources shop together, in rail order (approved estatekeeper/restructure/C-shopping-mixed-stable.png).
        shoppingRailOrder = [.. fromDecorate.Select(s => s.Source), .. lists.Select(l => l.Source)];
        var ticked = TickedSources();
        var scale = ImGuiHelpers.GlobalScale;
#if DEV_BUILD || QA_BUILD
        var railStarted = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
        using (var rail = ImRaii.Child("##shopping-rail", new Vector2(270 * scale, -1), true))
        {
            if (rail)
            {
                DrawDecorateRail(fromDecorate);
                DrawShoppingRail(lists);
                ImGuiHelpers.ScaledDummy(4f);
                ImGui.PushTextWrapPos();
                ImGui.TextColored(Theme.Faint, "Tick to shop for several at once. Click a name to see it alone.");
                ImGui.PopTextWrapPos();
            }
        }

#if DEV_BUILD || QA_BUILD
        PerfNote("shopping rail", railStarted);
        var mainStarted = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
        ImGui.SameLine();
        using (var main = ImRaii.Child("##shopping-main", new Vector2(-1, -1), false))
        {
            if (main)
            {
                if (ticked.Count > 1)
                {
                    DrawCombinedPanel([.. ticked.Select(t => fromDecorate.Concat(lists).FirstOrDefault(s => s.Source == t)).OfType<SourceItems>()]);
                }
                else if (lists.FirstOrDefault(l => l.Source == shoppingOpen) is { Project: { } list })
                {
                    DrawShoppingListPanel(list);
                }
                else if (fromDecorate.FirstOrDefault(s => s.Source == shoppingOpen) is { } source)
                {
                    DrawDecorSourcePanel(source.Project, source.Items);
                }
                else
                {
                    DrawShoppingEmpty();
                }
            }
        }

#if DEV_BUILD || QA_BUILD
        // Includes the planner call; "shopping plan (planner)" gives that part alone.
        PerfNote("shopping panel (To buy / Plan / Past runs)", mainStarted);
#endif
        DrawDeleteModal();
    }

    private void DrawShoppingRail(List<SourceItems> lists)
    {
        var data = plugin.Store.Data;
        ImGuiHelpers.ScaledDummy(4f);
        Widgets.Eyebrow("Your lists");
        if (lists.Count == 0)
        {
            ImGui.TextColored(Theme.Muted, "None yet.");
        }

        (Guid Id, int Step)? move = null;
        foreach (var (_, project, items) in lists)
        {
            var list = project!;
            var progress = DecorProjects.Progress(items, plugin.Plans.HaveAlone, plugin.Plans.CostAlone);
            var count = items.Count == 1 ? "1 item" : $"{items.Count} items";
            var subtitle = items.Count == 0 ? "empty"
                : progress.Needed > 0 && progress.Have >= progress.Needed ? $"{count} · done"
                : progress.GilLeft > 0 ? $"{count} · about {ShortGil(progress.GilLeft)} gil left"
                : count;
            var step = DrawShoppingListRow(list, subtitle);
            if (step != 0)
            {
                move = (list.Id, step);
            }
        }

        if (move is { } m && DecorProjects.Move(data.DecorProjects, m.Id, m.Step))
        {
            ImGui.ResetMouseDragDelta();
            plugin.Store.Save();
        }

        ImGuiHelpers.ScaledDummy(4f);
        var half = (ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X) / 2;
        var newList = Widgets.PrimaryButton("+ New list", new Vector2(half, 0));
#if TEST_COMMANDS
        Qa.TestHook.Press("shopping.new-list", ref newList);
#endif
        if (newList)
        {
            newListName = string.Empty;
            ImGui.OpenPopup("##new-list-popup");
        }

        if (DrawNamePopup("##new-list-popup", "Name the list", "Crafting mats", ref newListName) is { } newName)
        {
            NewShoppingList(newName);
        }

        ImGui.SameLine();
        var paste = ImGui.Button("Paste a list", new Vector2(half, 0));
#if TEST_COMMANDS
        Qa.TestHook.Press("shopping.paste", ref paste);
#endif
        if (paste)
        {
            pastedList = string.Empty;
            ImGui.OpenPopup("##paste-list-popup");
        }

        using (var popup = ImRaii.Popup("##paste-list-popup"))
        {
            if (popup)
            {
                var into = shoppingOpen is { Kind: ShoppingSourceKind.List } open ? data.DecorProjects.FirstOrDefault(p => p.Id == open.Id) : null;
                ImGui.TextColored(Theme.Muted, into is null ? "Paste one item per line. They go into a new list." : $"Paste one item per line. They go into {into.Name}.");
                if (ImGui.IsWindowAppearing())
                {
                    ImGui.SetKeyboardFocusHere();
                }

                ImGui.InputTextMultiline("##paste-list", ref pastedList, 20_000, new Vector2(360, 180) * ImGuiHelpers.GlobalScale);
                var add = false;
#if TEST_COMMANDS
                Qa.TestHook.Text("shopping.paste.text", ref pastedList, ref add, 20_000);
#endif
                using (ImRaii.Disabled(pastedList.Trim().Length == 0))
                {
                    add |= Widgets.PrimaryButton("Add to list");
#if TEST_COMMANDS
                    Qa.TestHook.Press("shopping.paste.add", ref add);
#endif
                    if (add)
                    {
                        PasteIntoList(into);
                        ImGui.CloseCurrentPopup();
                    }
                }
            }
        }

        ImGuiHelpers.ScaledDummy(4f);
        ImGui.PushTextWrapPos();
        ImGui.TextColored(Theme.Muted, "Paste lines like \"3x Hi-Cordial\" from a crafting planner. Names EstateKeeper doesn't know are listed so you can fix them.");
        if (pasteMessage is { } message)
        {
            ImGuiHelpers.ScaledDummy(2f);
            ImGui.TextColored(Theme.Caution, message);
        }

        ImGui.PopTextWrapPos();
    }

    /// <summary>One list in the rail: its name, and its items and gil left. Returns -1 or +1 while dragged past a neighbour.</summary>
    private int DrawShoppingListRow(DecorProject list, string subtitle)
    {
        var source = ShoppingSource.Of(list);
        var ticked = TickedSources();
        var (clicked, step, toggled) = DrawRailRow($"list-{list.Id}", list.Name, subtitle, ticked.Contains(source), () => DrawListMenuItems(list), ticked.Contains(source));
        if (toggled)
        {
            ToggleShoppingTick(source);
        }
        else if (clicked)
        {
            SelectShoppingAlone(source);
            pasteMessage = null;
        }

        return step;
    }

    /// <summary>
    /// A row in the Shopping rail, for a list or a Decorate source: name and subtitle, the selected accent, a context
    /// menu when given. Returns whether it was clicked and -1 or +1 while dragged past a neighbour.
    /// </summary>
    private static (bool Clicked, int Step, bool Toggled) DrawRailRow(string key, string name, string subtitle, bool selected, Action? menu, bool? ticked = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var min = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var line = ImGui.GetTextLineHeight();
        var pad = new Vector2(12, 8) * scale;
        var height = (pad.Y * 2) + (line * 2) + (2 * scale);
        var max = min + new Vector2(width, height);

        // The tick box takes the row's left end; the rest of the row opens the source on its own.
        var box = line;
        var tickWidth = ticked is null ? 0 : pad.X + box + (4 * scale);
        var toggled = false;
        var tickHovered = false;
        if (ticked is not null)
        {
            toggled = ImGui.InvisibleButton($"##shopping-tick-{key}", new Vector2(tickWidth, height));
#if TEST_COMMANDS
            Qa.TestHook.Press($"shopping.tick.{name}", ref toggled, ticked.Value);
#endif
            tickHovered = ImGui.IsItemHovered();
            if (tickHovered)
            {
                Widgets.Tooltip(ticked.Value ? "Take this out of the combined trip." : "Shop for this in the same trip.");
            }

            ImGui.SameLine(0, 0);
        }

        var clicked = ImGui.InvisibleButton($"##shopping-{key}", new Vector2(width - tickWidth, height));
#if TEST_COMMANDS
        Qa.TestHook.Press($"shopping.open.{name}", ref clicked, selected);
#endif
        if (menu is not null)
        {
            ImGui.OpenPopupOnItemClick($"##shopping-context-{key}", ImGuiPopupFlags.MouseButtonRight);
        }

        var hovered = ImGui.IsItemHovered() || tickHovered;
        var step = 0;
        if (ImGui.IsItemActive() && !hovered)
        {
            var dy = ImGui.GetMouseDragDelta(ImGuiMouseButton.Left).Y;
            step = dy < 0 ? -1 : dy > 0 ? 1 : 0;
        }

        var draw = ImGui.GetWindowDrawList();
        if (selected || hovered)
        {
            draw.AddRectFilled(min, max, ImGui.GetColorU32(selected ? Theme.WithAlpha(Theme.Accent, 0.16f) : Theme.Surface2), 7 * scale);
        }

        if (selected)
        {
            draw.AddRectFilled(min, new Vector2(min.X + (3 * scale), max.Y), ImGui.GetColorU32(Theme.Accent), 2 * scale);
        }

        var left = min.X + pad.X;
        if (ticked is { } on)
        {
            // The font has no tick glyph, so the box and tick are drawn.
            var at = new Vector2(left, min.Y + pad.Y + (1 * scale));
            var boxMax = at + new Vector2(box, box);
            draw.AddRectFilled(at, boxMax, ImGui.GetColorU32(on ? Theme.Accent : Theme.Surface3), 3 * scale);
            if (on)
            {
                var white = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 1f));
                draw.AddLine(at + new Vector2(box * 0.20f, box * 0.52f), at + new Vector2(box * 0.42f, box * 0.74f), white, 1.6f * scale);
                draw.AddLine(at + new Vector2(box * 0.42f, box * 0.74f), at + new Vector2(box * 0.80f, box * 0.28f), white, 1.6f * scale);
            }

            left += box + (6 * scale);
        }

        draw.PushClipRect(min, max, true);
        var text = ImGui.GetColorU32(Theme.Text);
        draw.AddText(new Vector2(left, min.Y + pad.Y), text, name);
        draw.AddText(new Vector2(left + (0.7f * scale), min.Y + pad.Y), text, name);
        draw.AddText(new Vector2(left, min.Y + pad.Y + line + (2 * scale)), ImGui.GetColorU32(Theme.Muted), subtitle);
        draw.PopClipRect();
        ImGui.SetCursorScreenPos(new Vector2(min.X, max.Y));
        ImGuiHelpers.ScaledDummy(2f);

        if (menu is not null)
        {
            using var popup = ImRaii.Popup($"##shopping-context-{key}");
            if (popup)
            {
                menu();
            }
        }

        return (clicked, step, toggled);
    }

    private void DrawListMenuItems(DecorProject list)
    {
        if (ImGui.IsWindowAppearing())
        {
            renameListName = list.Name;
        }

        DrawRenameField(list, "Rename", ref renameListName);

        ImGui.Separator();
        var delete = ImGui.Selectable("Delete list");
#if TEST_COMMANDS
        Qa.TestHook.MenuLine("shopping.list-menu.delete", ref delete);
#endif
        if (delete)
        {
            deletePending = list.Id;
        }
    }

    private DecorProject NewShoppingList(string name)
    {
        var data = plugin.Store.Data;
        var list = new DecorProject { Name = name, Kind = ListKind.Shopping, CreatedAt = DateTimeOffset.UtcNow };
        data.DecorProjects.Insert(0, list);
        SelectShoppingSource(ShoppingSource.Of(list));
        plugin.Store.Save();

        // A new list has nothing to plan yet, so it opens on its items (DalamudQA, 2026-12-18).
        if (plugin.Configuration.ShoppingListView != 0)
        {
            plugin.Configuration.ShoppingListView = 0;
            plugin.SaveConfiguration();
        }

        return list;
    }

    /// <summary>Adds the pasted lines to the open list (or a new one), and lists the names that matched no market board item.</summary>
    private void PasteIntoList(DecorProject? into)
    {
        var lines = ShoppingLists.Parse(pastedList);
        if (lines.Count == 0)
        {
            pasteMessage = "Nothing to add: paste one item per line, such as \"3x Hi-Cordial\".";
            return;
        }

        into ??= NewShoppingList("Pasted list");
        var unknown = new List<string>();
        var added = 0;
        foreach (var line in lines)
        {
            if (plugin.Market.FindByName(line.Name) is not { } item)
            {
                unknown.Add(line.Name);
                continue;
            }

            var quality = line.Hq ? ItemQuality.HqOnly : ItemQuality.Any;
            AddLine(into, item, line.Quantity, ItemQualities.For(quality, item.CanBeHq));
            added++;
        }

        // One save for the whole paste: a save writes the data file and its safety copy, so one per line froze the game
        // for about 120 ms on a list of 17 (DalamudQA on PRs 95 and 97).
        if (added > 0)
        {
            SaveListChange();
        }

        pastedList = string.Empty;
        pasteMessage = unknown.Count == 0 ? null
            : $"Added {added} of {lines.Count}. Not sold on the market board or by a merchant: {string.Join(", ", unknown.Take(12))}{(unknown.Count > 12 ? $" and {unknown.Count - 12} more" : string.Empty)}.";
    }

    private void AddToList(DecorProject list, MarketCatalog.MarketItem item, int quantity, ItemQuality quality)
    {
        AddLine(list, item, quantity, quality);
        SaveListChange();
    }

    // Adds without saving, for adding several at once; SaveListChange follows.
    private void AddLine(DecorProject list, MarketCatalog.MarketItem item, int quantity, ItemQuality quality)
    {
        var line = ShoppingLists.Add(plugin.Store.Data.Wishlist, list.Id, item.ItemId, item.Name, quantity, quality);
        if (item.Unique)
        {
            // A character can only hold one.
            line.Quantity = 1;
        }
    }

    private void SaveListChange()
    {
        plugin.Store.Save();
        plugin.Plans.Invalidate();
        plugin.Planner.Invalidate();
    }

    private void DrawShoppingListPanel(DecorProject list)
    {
        var data = plugin.Store.Data;
        var scale = ImGuiHelpers.GlobalScale;
        var items = DecorProjects.ItemsOf(data.Wishlist, list.Id, data.DecorProjects).ToList();
        previewFromShoppingTab = true;
        shoppingPreparedFrame = ImGui.GetFrameCount();
        var (view, name) = PrepareShoppingPreview(list, items, FurnishingInventory.Totals(data.Furnishings));
        var runs = ShoppingHistory.For(data.ShoppingHistory, list.Id);
        plugin.Planner.Viewed(view, name);
        var toBuy = items.Sum(i => plugin.Plans.Left(i));

        // The name row: name, "Your list · last run 2 days ago", then the view's main action and the list's menu.
        var rowStart = ImGui.GetCursorScreenPos();
        var right = rowStart.X + ImGui.GetContentRegionAvail().X;
        var menuWidth = ImGui.CalcTextSize("•••").X + (ImGui.GetStyle().FramePadding.X * 2) + (6 * scale);
        var planView = plugin.Configuration.ShoppingListView == 1;
        var buttons = menuWidth + (items.Count > 0 ? (8 * scale) + HeaderActionWidth(toBuy, planView, plugin.Shopping.Running) : 0);
        var lastRun = data.ShoppingHistory.Where(r => r.ProjectId == list.Id).Select(r => (DateTimeOffset?)r.Ended).Max();
        var (buttonsY, rowEnd) = DrawSourceTitle(list.Name, lastRun is { } at ? $"Your list · last run {Ago(DateTimeOffset.UtcNow - at)}" : "Your list", buttons);

        ImGui.SetCursorScreenPos(new Vector2(right - menuWidth, buttonsY));
        var menu = ImGui.Button("•••##list-menu", new Vector2(menuWidth, 0));
#if TEST_COMMANDS
        Qa.TestHook.Press("shopping.list-menu", ref menu);
#endif
        if (menu)
        {
            ImGui.OpenPopup("##list-menu-popup");
        }

        using (var popup = ImRaii.Popup("##list-menu-popup"))
        {
            if (popup)
            {
                DrawListMenuItems(list);
            }
        }

        var actionRight = right - menuWidth - (8 * scale);
        if (items.Count > 0)
        {
            if (planView)
            {
                DrawReviewRunButton(view, actionRight, buttonsY);
            }
            else
            {
                DrawPlanListButton(toBuy, actionRight, buttonsY);
            }
        }

        ImGui.SetCursorScreenPos(rowEnd);
        ImGuiHelpers.ScaledDummy(4f);
        var shown = DrawProjectViews(null, shoppingTab: true, counts: ShoppingViewCounts(toBuy, runs.Count));

        using var body = ImRaii.Child("##list-body", new Vector2(-1, -1), false);
        if (!body)
        {
            return;
        }

        if (shown == 2)
        {
            DrawPastRunsTab(runs);
            return;
        }

        if (shown == 1)
        {
            if (items.Count == 0)
            {
                Widgets.Hint("Add items to this list first.");
                return;
            }

            DrawShoppingPlanner(list, view, name);
            return;
        }

        DrawListStats(items, toBuy, view);
        ImGuiHelpers.ScaledDummy(4f);
        DrawListSearch(list);
        ImGuiHelpers.ScaledDummy(4f);
        if (items.Count == 0)
        {
            Widgets.Hint("Search for an item above to add it, or use Paste a list.");
            return;
        }

        DrawListChips(items);
        DrawListTable(list, items, view);
        ImGuiHelpers.ScaledDummy(6f);
        ImGui.PushTextWrapPos();
        ImGui.TextColored(Theme.Muted, "Gil prices include the 5% market tax. Tomestones and scrips are never spent past what you hold.");
        ImGui.PopTextWrapPos();
    }

    // "467k", "1.24M": the mock-up's short gil figures.
    private static string ShortGil(long gil) => gil >= 1_000_000 ? Gil.Short(gil)
        : gil >= 10_000 ? $"{Math.Round(gil / 1000d).ToString(CultureInfo.InvariantCulture)}k"
        : gil.ToString("N0", CultureInfo.InvariantCulture);

    private void DrawPlanListButton(int toBuy, float right, float y)
    {
        var label = $"Plan shopping for {toBuy.ToString("N0", CultureInfo.InvariantCulture)} piece{(toBuy == 1 ? string.Empty : "s")} ›";
        var width = ImGui.CalcTextSize(label).X + (ImGui.GetStyle().FramePadding.X * 2) + (8 * ImGuiHelpers.GlobalScale);
        ImGui.SetCursorScreenPos(new Vector2(right - width, y));
        ImGui.PushStyleColor(ImGuiCol.Button, ShopGreen);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ShopGreen * new Vector4(1.12f, 1.12f, 1.12f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, ShopGreen * new Vector4(0.92f, 0.92f, 0.92f, 1f));
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 1f, 1f, 1f));
        var clicked = ImGui.Button($"{label}##plan-list", new Vector2(width, 0));
#if TEST_COMMANDS
        Qa.TestHook.Press("shopping.plan", ref clicked);
#endif
        if (clicked)
        {
            plugin.Configuration.ShoppingListView = 1;
            plugin.SaveConfiguration();
        }

        ImGui.PopStyleColor(4);
    }

    /// <summary>Shortens text with an ellipsis to fit <paramref name="width"/>.</summary>
    private static string FitText(string text, float width)
    {
        if (ImGui.CalcTextSize(text).X <= width)
        {
            return text;
        }

        for (var length = text.Length - 1; length > 1; length--)
        {
            var cut = text[..length].TrimEnd() + "…";
            if (ImGui.CalcTextSize(cut).X <= width)
            {
                return cut;
            }
        }

        return "…";
    }

    // Whether the list's "Shop in" choice lets it buy on the world (true while that isn't known).
    private bool ShopsIn(DecorProject list, string world) =>
        plugin.Planner.ShopIn(list).Worlds is not { } worlds || worlds.Contains(world);

    // The full sentence behind the last short reason, for the row's tooltip, or null.
    private string? noPriceDetail;

    /// <summary>Why a line has no price: still fetching, no listings, or nothing EstateKeeper can buy it from.</summary>
    private string NoPriceReason(WishlistItem item)
    {
        noPriceDetail = null;
        if (plugin.Furniture.IsMarketable(item.ItemId))
        {
            // Listed in the region but not where the list shops: say so, rather than "No listings yet" (DalamudQA
            // recheck of PR 30: the row priced Seraph while the Aether planner had nothing).
            var list = item.ProjectId is { } pid ? plugin.Store.Data.DecorProjects.FirstOrDefault(p => p.Id == pid) : null;
            var (worlds, label) = plugin.Planner.ShopIn(list);
            if (worlds is not null && label.Length > 0 && plugin.Prices.LastRegion is { Length: > 0 } region
                && plugin.Prices.Book.Market(item.ItemId, region) is { } market
                && market.Listings.Any(l => item.Quality.Accepts(l.Hq)) && !market.Listings.Any(l => item.Quality.Accepts(l.Hq) && worlds.Contains(l.World))
                && plugin.Plans.Line(item).Unresolved is { Reason: not UnresolvedReason.Excluded })
            {
                return $"None listed in {label}";
            }

            // Listed where the list shops, but every listing is too old to plan with: say so, like the planner, rather
            // than "No listings yet", which sounds like it's still loading (DalamudQA check of PR 32, 2026-12-19).
            if (plugin.Plans.Line(item).Unresolved is { Reason: UnresolvedReason.Unpriced } && plugin.Prices.LastRegion is { Length: > 0 } oldRegion
                && plugin.Prices.Book.Market(item.ItemId, oldRegion) is { } oldMarket)
            {
                var rules = plugin.Planner.RulesFor(list);
                var now = DateTimeOffset.UtcNow;
                var old = oldMarket.Listings
                    .Where(l => item.Quality.Accepts(l.Hq) && (worlds is null || worlds.Contains(l.World)))
                    .Select(l => (Listing: l, Uploaded: oldMarket.UploadOf(l.World)))
                    .Where(x => x.Uploaded is not null && !FreshnessRules.Actionable(rules.Of(x.Uploaded, now)))
                    .OrderBy(x => x.Listing.Unit)
                    .FirstOrDefault();
                if (old.Listing is { } listing)
                {
                    // Short enough for the column (DalamudQA: "seen 35 hours ago" was cut off); the row's tooltip has it all.
                    var age = now - old.Uploaded!.Value;
                    var ago = age.TotalHours >= 48 ? $"{(int)age.TotalDays} d ago" : $"{Math.Max(1, (int)age.TotalHours)} h ago";
                    noPriceDetail = $"The only listings where this list shops are too old to plan with: {MarketRun.WithTax(listing.Unit):N0} gil on {listing.World}, seen {PriceAge.Ago(old.Uploaded.Value, now)}.";
                    return $"Old listing · {MarketRun.WithTax(listing.Unit):N0} · {ago}";
                }
            }

            // The row's tooltip says what went wrong with the last fetch.
            if (plugin.Prices.Failure is { } failure && plugin.Prices.Book.Market(item.ItemId, plugin.Prices.LastRegion) is null)
            {
                noPriceDetail = failure;
            }

            // Bait and materials are often listed only in big stacks; the run doesn't buy pieces beyond the extra
            // pieces allowed (Renomaly's Red Maggots, 2026-12-18).
            return plugin.Plans.Line(item).Unresolved?.Reason switch
            {
                UnresolvedReason.OnlyLargerStacks => "Only bigger stacks listed · allow extra pieces in the planner",
                UnresolvedReason.NotEnoughListings => "Not enough listed",
                _ => plugin.Prices.NoListings(item.ItemId),
            };
        }

        if (plugin.Sources.CurrencyOffers(item.ItemId).Count > 0)
        {
            return item.Quality == ItemQuality.HqOnly ? "Exchanges sell normal quality" : "Its exchange isn't on a map · get it by hand";
        }

        return plugin.Sources.GilPrice(item.ItemId) is not null && item.Quality == ItemQuality.HqOnly
            ? "Merchants sell normal quality"
            : plugin.Sources.MerchantLockedBy(item.ItemId) is { } needed ? needed.Short
            : plugin.Sources.GilOffers(item.ItemId).Count > 0 && plugin.Sources.GilPrice(item.ItemId) is { } price
                ? $"{price.ToString("N0", CultureInfo.InvariantCulture)} · merchant"
            : "Can't be bought · get it by hand";
    }

    /// <summary>The cheapest exchange for Poetics or scrips a merchant on a map runs for the item, or null.</summary>
    private ItemSources.CurrencyOffer? ExchangeOffer(WishlistItem item) =>
        item.ItemId == 0 ? null : plugin.Sources.ReachableCurrencyOffers(item.ItemId).FirstOrDefault();

    /// <summary>The pieces the plan pays for with a currency, and the exchange, or null when it pays gil.</summary>
    private (ItemSources.CurrencyOffer Offer, int Pieces, long Cost)? ExchangePart(WishlistItem item)
    {
        var pieces = plugin.Plans.Line(item).Lines.Where(l => l.Kind == SourceKind.SpecialCurrency).Sum(l => l.Quantity);
        return pieces > 0 && ExchangeOffer(item) is { } offer ? (offer, pieces, offer.Each * pieces) : null;
    }

    /// <summary>Whether the player picked the currency under Pay with for this line (a forced source on the list).</summary>
    private static bool PaysWithCurrency(DecorProject list, WishlistItem item) =>
        list.Overrides.Any(o => o.ItemId == item.ItemId && o.ForceSource == SourceKind.SpecialCurrency);

    /// <summary>Pay with: the cheapest gil source (null), or the item's exchange currency.</summary>
    private void SetPayWith(DecorProject list, WishlistItem item, bool currency)
    {
        var choice = list.Overrides.FirstOrDefault(o => o.ItemId == item.ItemId);
        if (currency)
        {
            if (choice is null)
            {
                list.Overrides.Add(choice = new ItemOverride { ItemId = item.ItemId });
            }

            choice.ForceSource = SourceKind.SpecialCurrency;
        }
        else if (choice is not null)
        {
            choice.ForceSource = null;
            if (!choice.Exclude && !choice.Manual && choice.ForceWorld is null)
            {
                list.Overrides.Remove(choice);
            }
        }

        plugin.Store.Save();
        plugin.Plans.Invalidate();
        plugin.Planner.Invalidate();
    }

    // "Poetics" or "scrips": short enough for the Cost to finish column.
    private static string TinyCurrency(ItemSources.CurrencyOffer offer) => offer.Short == "Poetics" ? "Poetics" : "scrips";

    /// <summary>What the list's exchanges cost in each currency, with what the player holds.</summary>
    private List<(ItemSources.CurrencyOffer Offer, long Cost, long? Held)> CurrencyTotals(IEnumerable<WishlistItem> items) =>
        [.. items.Select(ExchangePart).OfType<(ItemSources.CurrencyOffer Offer, int Pieces, long Cost)>()
            .GroupBy(p => p.Offer.Currency)
            .Select(g => (g.First().Offer, g.Sum(p => p.Cost), ShoppingWindow.CurrencyHeld(g.Key)))];

    /// <summary>"1,511 pieces to buy · 6 items", "About 467k gil with tax", "4 bag slots", "Prices 3 minutes ago · live".</summary>
    private void DrawListStats(List<WishlistItem> items, int toBuy, ShoppingPlanner.View view)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var buying = items.Count(i => plugin.Plans.Left(i) > 0);
        var gil = items.Sum(i => plugin.Plans.Cost(i));
        var slots = InventoryCapacity.SlotsNeeded(items
            .Where(i => !InventoryCapacity.IsCrystal(i.ItemId))
            .Select(i => (plugin.Plans.Left(i), plugin.Market.Find(i.ItemId)?.StackSize ?? 1, 0)));

        // Big figures in the stat font with plain words beside them, all sitting on one baseline.
        var top = ImGui.GetCursorPosY();
        float statHeight;
        using (plugin.Fonts.Stat.Push())
        {
            statHeight = ImGui.GetTextLineHeight();
        }

        var textOffset = (statHeight - ImGui.GetTextLineHeight()) * 0.75f;
        var first = true;

        void Words(string text, Vector4 colour)
        {
            if (!first)
            {
                ImGui.SameLine(0, 5 * scale);
            }

            first = false;
            ImGui.SetCursorPosY(top + textOffset);
            ImGui.TextColored(colour, text);
        }

        void Number(string text)
        {
            if (!first)
            {
                ImGui.SameLine(0, 5 * scale);
            }

            first = false;
            ImGui.SetCursorPosY(top);
            using (plugin.Fonts.Stat.Push())
            {
                ImGui.TextColored(Theme.Text, text);
            }
        }

        // The next group goes on a new line when less than about 130 px is left, so "0 bag slots" isn't cut (DalamudQA on PR 35).
        void Gap()
        {
            var left = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X - ImGui.GetItemRectMax().X - (24 * scale);
            if (left < 130 * scale)
            {
                top += statHeight + (2 * scale);
                ImGui.SetCursorPosY(top);
            }
            else
            {
                ImGui.SameLine(0, 24 * scale);
            }

            first = true;
        }

        Number(toBuy.ToString("N0", CultureInfo.InvariantCulture));
        Words($"piece{(toBuy == 1 ? string.Empty : "s")} to buy · {buying} item{(buying == 1 ? string.Empty : "s")}", Theme.Text);
        Gap();
        Words("About", Theme.Text);
        Number(ShortGil(gil));
        Words("gil with tax", Theme.Text);
        var currencies = CurrencyTotals(items);
        foreach (var (offer, cost, held) in currencies)
        {
            Gap();
            Number(cost.ToString("N0", CultureInfo.InvariantCulture));
            Words(offer.Short, Theme.Text);
            if (held is { } have)
            {
                Words($"· you have {have.ToString("N0", CultureInfo.InvariantCulture)}", Theme.Muted);
            }
        }

        Gap();
        Number(slots.ToString(CultureInfo.InvariantCulture));
        Words(slots == 1 ? "bag slot" : "bag slots", Theme.Text);
        // The prices note goes under the figures when it wouldn't fit beside them (DalamudQA on PR 35: "Prices 5 m").
        var pricesNote = PricesText(view).Replace("Prices updated ", "Prices ", StringComparison.Ordinal);
        var room = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X - ImGui.GetItemRectMax().X - (24 * scale);
        if (ImGui.CalcTextSize(pricesNote).X <= room)
        {
            Gap();
            Words(pricesNote, Theme.Muted);
            ImGui.SetCursorPosY(top + statHeight + (2 * scale));
        }
        else
        {
            ImGui.SetCursorPosY(top + statHeight + (2 * scale));
            ImGui.TextColored(Theme.Muted, pricesNote);
        }

        // Short of a currency: say what the run will do about it (it never spends past the balance).
        foreach (var (offer, cost, held) in currencies)
        {
            if (held is { } have && have < cost)
            {
                // Below the price of one piece the plan leaves the exchange out, so say that rather than "buys what 0 cover".
                Widgets.Pill(
                    have <= 0 ? $"You have no {offer.Short}, so the run skips what needs them."
                    : have < offer.Each ? $"You have {have.ToString("N0", CultureInfo.InvariantCulture)} {offer.Short}, not enough for one, so the run skips what needs them."
                    : $"You're {(cost - have).ToString("N0", CultureInfo.InvariantCulture)} {offer.Short} short. The run buys what {have.ToString("N0", CultureInfo.InvariantCulture)} {offer.Short} cover and reports the rest.",
                    Theme.Caution);
            }
        }
    }

    /// <summary>The search box and its dropdown of market board items; picking one adds it to the list.</summary>
    private void DrawListSearch(DecorProject list)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var addWidth = ImGui.CalcTextSize("Add").X + (ImGui.GetStyle().FramePadding.X * 2) + (8 * scale);
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - addWidth - ImGui.GetStyle().ItemSpacing.X);
        var enter = ImGui.InputTextWithHint("##list-search", "Add any item from the market board, a merchant or an exchange…", ref shoppingSearch, 80, ImGuiInputTextFlags.EnterReturnsTrue);
        var active = ImGui.IsItemActive();
#if TEST_COMMANDS
        Qa.TestHook.Text("shopping.search", ref shoppingSearch, ref enter, 80, ref active);
#endif
        var below = new Vector2(ImGui.GetItemRectMin().X, ImGui.GetItemRectMax().Y + (4 * scale));
        var boxWidth = ImGui.GetItemRectSize().X;
        ImGui.SameLine();
        var results = shoppingSearch.Trim().Length >= 2 ? plugin.Market.Search(shoppingSearch) : [];
        using (ImRaii.Disabled(results.Count == 0))
        {
            enter |= ImGui.Button("Add", new Vector2(addWidth, 0));
#if TEST_COMMANDS
            Qa.TestHook.Press("shopping.search.add", ref enter);
#endif
        }

        if (enter && results.Count > 0)
        {
            AddToList(list, results[0], 1, ItemQuality.Any);
            shoppingSearch = string.Empty;
            shoppingSearchOpen = false;
            return;
        }

        if (active)
        {
            shoppingSearchOpen = true;
        }
        else if (ImGui.IsMouseClicked(ImGuiMouseButton.Left) && !shoppingDropHovered)
        {
            shoppingSearchOpen = false;
        }

        if (!shoppingSearchOpen || shoppingSearch.Trim().Length < 2)
        {
            shoppingDropHovered = false;
            return;
        }

        // The dropdown floats over the list below, as its own window.
        var width = Math.Min(boxWidth, 640 * scale);
        ImGui.SetNextWindowPos(below);
        ImGui.SetNextWindowSizeConstraints(new Vector2(width, 0), new Vector2(width, 420 * scale));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, Theme.Surface2);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 8 * scale);
        var flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoDocking;
        if (ImGui.Begin("##list-search-drop", flags))
        {
            ImGuiP.BringWindowToDisplayFront(ImGuiP.GetCurrentWindow());
            shoppingDropHovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows);
            if (results.Count == 0)
            {
                ImGui.TextColored(Theme.Muted, "No item sold on the market board, by a merchant or at an exchange matches.");
            }

            var book = plugin.Prices.Book;
            foreach (var item in results.Take(12))
            {
                var from = book.Aggregated(item.ItemId)?.Cheapest?.Price;
                var note = from is { } price ? $"{item.Category} · from {price.ToString("N0", CultureInfo.InvariantCulture)} gil"
                    : !item.Marketable && plugin.Sources.GilPrice(item.ItemId) is { } gil ? $"{item.Category} · merchant {gil.ToString("N0", CultureInfo.InvariantCulture)} gil"
                    : item.Category;
                if (plugin.Sources.ReachableCurrencyOffers(item.ItemId).FirstOrDefault() is { } trade)
                {
                    note += $" · {trade.Each.ToString("N0", CultureInfo.InvariantCulture)} {trade.Short}";
                }
                if (DrawItemPickRow($"drop-{item.ItemId}", item.Icon, item.Name, null, note, Theme.Muted, width - (16 * scale)))
                {
                    AddToList(list, item, 1, ItemQuality.Any);
                    shoppingSearch = string.Empty;
                    shoppingSearchOpen = false;
                }
            }

            ImGui.Separator();
            ImGui.PushTextWrapPos(width - (12 * scale));
            ImGui.TextColored(Theme.Muted, "Items sold on the market board, by a merchant for gil, or at an exchange for Poetics and scrips. Merchants and exchanges sell normal quality.");
            ImGui.PopTextWrapPos();
        }

        ImGui.End();
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
    }

    private void DrawListChips(List<WishlistItem> items)
    {
        var done = items.Count(i => plugin.Plans.Left(i) == 0);
        int[] counts = [items.Count, items.Count - done, done];
        ImGui.Dummy(Vector2.Zero);
        for (var i = 0; i < ShoppingFilterNames.Length; i++)
        {
            if (i == 0)
            {
                // FilterChip starts on the line before it; pull the first chip back to the row's start.
                ImGui.SameLine(0, 0);
            }

            if (FilterChip($"##list-filter-{i}", ShoppingFilterNames[i], counts[i], shoppingFilter == i))
            {
                shoppingFilter = i;
            }
        }

        // Price drop alerts' "Show them" (Renomaly, 2026-12-18).
        var cheaper = items.Count(IsCheaperNow);
        if (cheaper > 0 || shoppingCheaper)
        {
            if (FilterChip("##list-cheaper", "Cheaper now", cheaper, shoppingCheaper, Theme.Good))
            {
                shoppingCheaper = !shoppingCheaper;
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Show only items that are cheaper on the market board than the price in your list.");
            }
        }

        ImGuiHelpers.ScaledDummy(2f);
    }

    private const ImGuiTableFlags ListTableFlags = ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.PadOuterX;

    private void DrawListTable(DecorProject list, List<WishlistItem> items, ShoppingPlanner.View view)
    {
        // The region only means something for market board prices: a list paid for at exchanges says just "Cheapest".
        var marketLines = items.Any(i => plugin.Plans.Left(i) > 0 && ExchangePart(i) is null);
        // The column names where the list shops ("Cheapest in Aether"), now that rows only price those worlds (PR 30 QA).
        var shopIn = plugin.Planner.ShopIn(list);
        var place = shopIn.Worlds is not null && shopIn.Label.Length > 0 ? shopIn.Label : view.Region.Replace('-', ' ');
        var region = marketLines && place.Length > 0 ? place : null;
        var shown = items.Where(i => shoppingFilter switch
        {
            1 => plugin.Plans.Left(i) > 0,
            2 => plugin.Plans.Left(i) == 0,
            _ => true,
        } && (!shoppingCheaper || IsCheaperNow(i))).ToList();

        WishlistItem? remove = null;
        var header = true;
        var open = BeginListTable(header, region);
        foreach (var item in shown)
        {
            if (!open)
            {
                break;
            }

            if (DrawListRow(list, item, view.Home, view.Region) is { } gone)
            {
                remove = gone;
            }

            if (shoppingOpenRow == item.Id)
            {
                // The details span the whole width: the table pauses under the row and carries on after them
                // (tables with one id share their columns).
                ImGui.EndTable();
                DrawListRowDetails(list, item, view);
                open = BeginListTable(false, region);
            }
        }

        if (open)
        {
            ImGui.EndTable();
        }

        DrawEditQuantityPopup(items);
        if (remove is not null)
        {
            plugin.Store.Data.Wishlist.Remove(remove);
            plugin.Store.Save();
            plugin.Plans.Invalidate();
            plugin.Planner.Invalidate();
        }
    }

    private static bool BeginListTable(bool header, string? region)
    {
        var scale = ImGuiHelpers.GlobalScale;
        // Narrow windows drop Want and Have, then Quality, so the item names keep room (DalamudQA on PR 35).
        var avail = ImGui.GetContentRegionAvail().X;
        if (!ImGui.BeginTable("##list-items", 8, ListTableFlags | ImGuiTableFlags.Hideable))
        {
            return false;
        }

        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 3.2f);
        ImGui.TableSetupColumn("Quality", ImGuiTableColumnFlags.WidthFixed, 90 * scale);
        ImGui.TableSetupColumn("Want", ImGuiTableColumnFlags.WidthFixed, 60 * scale);
        ImGui.TableSetupColumn("Have", ImGuiTableColumnFlags.WidthFixed, 60 * scale);
        ImGui.TableSetupColumn("To buy", ImGuiTableColumnFlags.WidthFixed, 64 * scale);
        ImGui.TableSetupColumn(region is null ? "Cheapest" : $"Cheapest in {region}", ImGuiTableColumnFlags.WidthStretch, 2.1f);
        ImGui.TableSetupColumn("Cost to finish", ImGuiTableColumnFlags.WidthFixed, 110 * scale);
        ImGui.TableSetupColumn(string.Empty, ImGuiTableColumnFlags.WidthFixed, 34 * scale);
        ImGui.TableSetColumnEnabled(1, avail >= 620 * scale);
        ImGui.TableSetColumnEnabled(2, avail >= 680 * scale);
        ImGui.TableSetColumnEnabled(3, avail >= 680 * scale);

        // Beside the rail a narrow window leaves the table only ~250 px: the price columns go too, so names stay
        // (Phase 7 regression: names vanished at ~450 px). The row details still show prices.
        ImGui.TableSetColumnEnabled(5, avail >= 440 * scale);
        ImGui.TableSetColumnEnabled(6, avail >= 340 * scale);
        if (header)
        {
            ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
            string[] names = ["Item", "Quality", "Want", "Have", "To buy", region is null ? "Cheapest" : $"Cheapest in {region}", "Cost to finish", string.Empty];
            for (var c = 0; c < names.Length; c++)
            {
                ImGui.TableSetColumnIndex(c);
                if (c is 2 or 3 or 4 or 6)
                {
                    RightAligned(names[c], Theme.Muted);
                }
                else
                {
                    ImGui.TextColored(Theme.Muted, c == 5 ? CheapestHeader(names[c]) : names[c]);
                }
            }
        }

        return true;
    }

    // "Cheapest in North America", or just "Cheapest" when the column is too narrow for it (DalamudQA recheck of PR 35).
    private static string CheapestHeader(string full) =>
        ImGui.CalcTextSize(full).X <= ImGui.GetContentRegionAvail().X ? full : "Cheapest";

    private static void RightAligned(string text, Vector4 colour)
    {
        var width = ImGui.CalcTextSize(text).X;
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - width));
        ImGui.TextColored(colour, text);
    }

    /// <summary>One item's row. Returns the item when its menu removed it.</summary>
    private WishlistItem? DrawListRow(DecorProject list, WishlistItem item, string home, string region)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var market = plugin.Market.Find(item.ItemId);
        var left = plugin.Plans.Left(item);
        WishlistItem? removed = null;
        ImGui.TableNextRow(ImGuiTableRowFlags.None, ImGui.GetFrameHeight() + (8 * scale));

        // Item: the whole row opens its details.
        ImGui.TableSetColumnIndex(0);
        var rowTop = ImGui.GetCursorPosY();
        ImGui.SetCursorPosY(rowTop + (4 * scale));
        var open = ImGui.Selectable($"##list-row-{item.Id}", shoppingOpenRow == item.Id, ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowItemOverlap, new Vector2(0, ImGui.GetFrameHeight()));
#if TEST_COMMANDS
        Qa.TestHook.Press($"shopping.row.{item.ItemId}", ref open, shoppingOpenRow == item.Id);
#endif
        if (open)
        {
            shoppingOpenRow = shoppingOpenRow == item.Id ? null : item.Id;
        }

        // Arriving from Decorate's "Compare prices in Shopping": bring the item's row into view once.
        if (shoppingScrollTo == item.Id)
        {
            ImGui.SetScrollHereY(0.3f);
            shoppingScrollTo = null;
        }

        ImGui.SameLine(0, 0);
        DrawItemIcon(market?.Icon ?? ItemSources.Icon(item.ItemId));
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();

        // The pill says where else it's sold; Tomestones and scrips (step 3): only an exchange sells it, or it can be
        // paid for that way too.
        (string Text, Vector4 Colour)? pill = InventoryCapacity.IsCrystal(item.ItemId) ? ("crystal bag", Theme.Muted)
            : item.Quality != ItemQuality.HqOnly && ExchangeOffer(item) is { } offer
                ? (market is not { Marketable: false } || plugin.Sources.GilPrice(item.ItemId) is not null ? $"{TinyCurrency(offer)} too" : "exchange only", CurrencyBlue)
            : market is { Marketable: false } ? ("merchant only", Theme.Muted)
            : plugin.Sources.GilPrice(item.ItemId) is not null && item.Quality != ItemQuality.HqOnly ? ("merchant too", Theme.Muted)
            : null;

        // The name comes first: the pill shows only when the whole name fits beside it, else it moves to the name's
        // hover (DalamudQA recheck of PR 35: names cut to "Win…" next to "merchant too").
        var fullName = market?.Name ?? ItemSources.Name(item.ItemId);
        var hidden = (string?)null;
        if (pill is { } room
            && ImGui.CalcTextSize(fullName).X > ImGui.GetContentRegionAvail().X - Widgets.PillWidth(room.Text) - (ImGui.GetStyle().ItemSpacing.X * 2))
        {
            hidden = room.Text;
            pill = null;
        }

        var itemName = FitText(fullName, ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X);
        ImGui.TextColored(Theme.Text, itemName);
        if (ImGui.IsItemHovered() && (itemName != fullName || hidden is not null))
        {
            Widgets.Tooltip(hidden is null ? fullName : $"{fullName} · {hidden}");
        }

        if (pill is { } shown)
        {
            ImGui.SameLine();
            Widgets.Pill(shown.Text, shown.Colour);
            // The currency pill points at Pay with, which lives in the row's details: clicking the pill opens the row
            // like any click on it (DalamudQA recheck of PR 58: Pay with was easy to miss).
            if (shown.Text.EndsWith(" too", StringComparison.Ordinal) && shown.Colour == CurrencyBlue && ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.Tooltip(shoppingOpenRow == item.Id ? "Choose how to pay under Pay with below." : "Click to choose how to pay (Pay with).");
            }
        }

        // No "N% cheaper" pill here: the price column shows the cheaper price in green, and the pill was clipped
        // beside the other tags (DalamudQA recheck, 2026-12-19).

        // Quality.
        ImGui.TableSetColumnIndex(1);
        ImGui.SetCursorPosY(rowTop + (4 * scale));
        var canBeHq = market?.CanBeHq ?? false;
        var quality = ItemQualities.For(item.Quality, canBeHq);
        var index = (int)quality;
        ImGui.SetNextItemWidth(-1);
        ImGui.PushStyleColor(ImGuiCol.Text, quality == ItemQuality.HqOnly ? HqGold : Theme.Text);
        using (ImRaii.Disabled(!canBeHq))
        {
            using var combo = ImRaii.Combo($"##quality-{item.Id}", QualityNames[index], ImGuiComboFlags.HeightSmall);
            if (combo)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, Theme.Text);
                for (var q = 0; q < QualityNames.Length; q++)
                {
                    if (ImGui.Selectable(QualityNames[q], q == index) && q != index)
                    {
                        item.Quality = (ItemQuality)q;
                        plugin.Store.Save();
                        plugin.Plans.Invalidate();
                        plugin.Planner.Invalidate();
                        if (region.Length > 0)
                        {
                            plugin.Prices.SaveRegionPrice(item.ItemId, region);
                        }
                    }
                }

                ImGui.PopStyleColor();
            }
        }

        ImGui.PopStyleColor();

        // Want, Have, To buy.
        string N(int n) => n.ToString("N0", CultureInfo.InvariantCulture);
        ImGui.TableSetColumnIndex(2);
        ImGui.SetCursorPosY(rowTop + (4 * scale));
        ImGui.AlignTextToFramePadding();
        RightAligned(N(item.Quantity), Theme.Text);
        ImGui.TableSetColumnIndex(3);
        ImGui.SetCursorPosY(rowTop + (4 * scale));
        ImGui.AlignTextToFramePadding();
        RightAligned(N(plugin.Plans.Have(item)), Theme.Text);
        ImGui.TableSetColumnIndex(4);
        ImGui.SetCursorPosY(rowTop + (4 * scale));
        ImGui.AlignTextToFramePadding();
        RightAligned(N(left), Theme.Text);

        // Cheapest, with tax.
        ImGui.TableSetColumnIndex(5);
        ImGui.SetCursorPosY(rowTop + (4 * scale));
        ImGui.AlignTextToFramePadding();
        var exchange = left > 0 ? ExchangePart(item) : null;
        if (left == 0)
        {
            Widgets.Pill("Done", Theme.Good);
        }
        else if (exchange is { } paid)
        {
            ImGui.TextColored(CurrencyBlue, $"{N((int)Math.Min(int.MaxValue, paid.Offer.Each))} {paid.Offer.Short}");
            if (plugin.Shopping.NearestExchange(paid.Offer.ShopId) is { Place.Length: > 0 } at)
            {
                ImGui.SameLine(0, 5 * scale);
                ImGui.TextColored(Theme.Text, $"· {at.Place}");
            }

            if (PaysWithCurrency(list, item))
            {
                ImGui.SameLine(0, 5 * scale);
                ImGui.TextColored(Theme.Muted, "(you chose)");
            }
        }
        else if (IsCheaperNow(item) && item.PriceDrop is { } drop)
        {
            // The confirmed cheaper price, so the row agrees with its "N% cheaper" tag (Renomaly's QA check, 2026-12-18).
            var dropText = $"{N((int)Math.Min(int.MaxValue, MarketRun.WithTax(drop.Price)))}{(drop.World is { } dropWorld ? $" · {dropWorld}" : string.Empty)}";
            ImGui.TextColored(Theme.Good, dropText);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(item.EstimatedPrice > 0
                    ? $"{CheaperTag(item)[..1].ToUpperInvariant()}{CheaperTag(item)[1..]}, seen {AlertToasts.Ago(DateTimeOffset.UtcNow - drop.SeenAt)}. The price in your list is {N((int)Math.Min(int.MaxValue, MarketRun.WithTax(item.EstimatedPrice)))}{(item.PriceWorld is { } listed ? $" on {listed}" : string.Empty)}. Click the row, then Use it, to use the new price."
                    : $"Cheaper now, seen {AlertToasts.Ago(DateTimeOffset.UtcNow - drop.SeenAt)}.");
            }
        }
        else if (item.EstimatedPrice > 0 && item.PriceWorld is { Length: > 0 } world && ShopsIn(list, world))
        {
            ImGui.TextColored(Theme.Text, $"{N((int)Math.Min(int.MaxValue, MarketRun.WithTax(item.EstimatedPrice)))} · {world}");
            if (world.Equals(home, StringComparison.OrdinalIgnoreCase))
            {
                ImGui.SameLine(0, 5 * scale);
                ImGui.TextColored(Theme.Muted, "home");
            }
        }
        else if (plugin.Plans.Line(item).Lines.Where(l => l.Kind == SourceKind.Market && l.Quantity > 0 && l.Cost is not null).MinBy(l => l.Cost!.Value / l.Quantity) is { } bought)
        {
            // Priced by the plan but not saved: only stacks bigger than the need are listed and the list allows the
            // extra pieces (DalamudQA recheck of PR 30: "No listings yet" sat beside a cost).
            ImGui.TextColored(Theme.Text, $"{N((int)Math.Min(int.MaxValue, bought.Cost!.Value / bought.Quantity))} · {bought.Where}");
            if (bought.Listings.Count == 1)
            {
                ImGui.SameLine(0, 5 * scale);
                ImGui.TextColored(Theme.Muted, $"stack of {bought.Quantity:N0}");
            }
        }
        else
        {
            var reason = NoPriceReason(item);
            ImGui.TextColored(Theme.Muted, reason);
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(noPriceDetail ?? reason);
            }
        }

        // Cost to finish.
        ImGui.TableSetColumnIndex(6);
        ImGui.SetCursorPosY(rowTop + (4 * scale));
        ImGui.AlignTextToFramePadding();
        var cost = plugin.Plans.CostToFinish(item);
        if (exchange is { } spend && cost is null or 0)
        {
            RightAligned($"{spend.Cost.ToString("N0", CultureInfo.InvariantCulture)} {TinyCurrency(spend.Offer)}", CurrencyBlue);
        }
        else if (left > 0 && exchange is null && IsCheaperNow(item) && item.PriceDrop is { } cheaper)
        {
            // The cost at the cheaper price, in green like the price beside it, so a row doesn't show two figures
            // (DalamudQA recheck, 2026-12-19). The plan's own figure is in the hover until Use it.
            RightAligned((left * MarketRun.WithTax(cheaper.Price)).ToString("N0", CultureInfo.InvariantCulture), Theme.Good);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(cost is { } planned
                    ? $"At the cheaper price. At the price in your list it's {planned.ToString("N0", CultureInfo.InvariantCulture)}. Click the row, then Use it, to plan with the new price."
                    : "At the cheaper price.");
            }
        }
        else
        {
            RightAligned(left == 0 ? "0" : cost is { } c ? c.ToString("N0", CultureInfo.InvariantCulture) : "–", left == 0 || cost is null ? Theme.Muted : Theme.Text);
        }

        // Menu.
        ImGui.TableSetColumnIndex(7);
        ImGui.SetCursorPosY(rowTop + (4 * scale));
        ImGui.PushStyleColor(ImGuiCol.Button, Vector4.Zero);
        var menu = ImGui.Button($"•••##row-menu-{item.Id}");
#if TEST_COMMANDS
        Qa.TestHook.Press($"shopping.row-menu.{item.ItemId}", ref menu);
#endif
        if (menu)
        {
            ImGui.OpenPopup($"##row-menu-popup-{item.Id}");
        }

        ImGui.PopStyleColor();
        using (var popup = ImRaii.Popup($"##row-menu-popup-{item.Id}"))
        {
            if (popup)
            {
                var edit = ImGui.Selectable("Edit how many");
#if TEST_COMMANDS
                Qa.TestHook.MenuLine("shopping.row-menu.edit", ref edit);
#endif
                if (edit)
                {
                    editRow = item.Id;
                    editQuantity = item.Quantity;
                }

                var remove = ImGui.Selectable("Remove");
#if TEST_COMMANDS
                Qa.TestHook.MenuLine("shopping.row-menu.remove", ref remove);
#endif
                if (remove)
                {
                    removed = item;
                }
            }
        }

        return removed;
    }

    /// <summary>Under an opened row: where the player's pieces are, how buying it works, and the line's actions.</summary>
    private void DrawListRowDetails(DecorProject list, WishlistItem item, ShoppingPlanner.View view)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var market = plugin.Market.Find(item.ItemId);
        var quality = ItemQualities.For(item.Quality, market?.CanBeHq ?? false);
        var suffix = quality switch { ItemQuality.HqOnly => " HQ", ItemQuality.NqOnly => " NQ", _ => string.Empty };
        var line = plugin.Plans.Line(item);
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var draw = ImGui.GetWindowDrawList();
        draw.ChannelsSplit(2);
        draw.ChannelsSetCurrent(1);
        var pad = new Vector2(18, 12) * scale;
        ImGui.SetCursorScreenPos(start + pad);
        var column = (width - (pad.X * 2)) / 3;
        var rowWidth = column - (40 * scale);

        void Row(string label, string value, Vector4? colour = null)
        {
            // SameLine's offset counts from the group's start inside BeginGroup, so SameLine(x + ...) pushed the
            // Buying column's values into the Change column (DalamudQA check, 2026-12-18). SetCursorPosX is
            // window-relative, like x.
            var x = ImGui.GetCursorPosX();
            ImGui.TextColored(colour ?? Theme.Text, label);
            ImGui.SameLine();
            ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(), x + rowWidth - ImGui.CalcTextSize(value).X));
            ImGui.TextColored(colour ?? Theme.Text, value);
        }

        // Where yours are.
        var top = ImGui.GetCursorPosY();
        var x0 = ImGui.GetCursorPosX();
        ImGui.BeginGroup();
        Widgets.Eyebrow("Where yours are");
        var places = line.Availability.Places
            .Where(p => p.State is OwnershipState.AvailableNow or OwnershipState.NeedsRetrieval or OwnershipState.OtherCharacter)
            .GroupBy(p => p.State)
            .ToList();
        if (places.Count == 0)
        {
            Row("None yet", string.Empty, Theme.Muted);
        }

        foreach (var group in places)
        {
            var count = group.Sum(p => p.Location.Count);
            var label = group.Key switch
            {
                OwnershipState.NeedsRetrieval => $"Retainers (last seen {Ago(DateTimeOffset.UtcNow - group.Max(p => p.Location.Stock.SeenAt))})",
                OwnershipState.OtherCharacter => "Other characters",
                _ => "Bags",
            };
            Row(label, $"{count.ToString("N0", CultureInfo.InvariantCulture)}{suffix}");
        }

        if (quality != ItemQuality.Any)
        {
            // The other quality, which this line doesn't count.
            var me = Plugin.PlayerState.IsLoaded ? Plugin.PlayerState.ContentId : 0;
            var other = plugin.Store.Data.Furnishings
                .Where(s => s.CharacterId == me && s.Place is StockPlace.Bags or StockPlace.Retainer)
                .Sum(s => HeldQuality.Of(s, item.ItemId) is var (nq, hq) ? (quality == ItemQuality.HqOnly ? nq : hq) : 0);
            if (other > 0)
            {
                Row(quality == ItemQuality.HqOnly ? "NQ, not counted because you want HQ" : "HQ, not counted because you want NQ", other.ToString("N0", CultureInfo.InvariantCulture), Theme.Muted);
            }
        }

        ImGui.EndGroup();
        var bottom = ImGui.GetCursorPosY();

        // Buying.
        ImGui.SetCursorPos(new Vector2(x0 + column, top));
        ImGui.BeginGroup();
        Widgets.Eyebrow("Buying");
        var listings = view.Region.Length > 0 && plugin.Prices.Book.Market(item.ItemId, view.Region) is { } book
            ? book.Listings.Where(l => quality.Accepts(l.Hq)).ToList()
            : [];
        if (market is not { Marketable: false })
        {
            Row("Stacks for sale", listings.Count == 0 ? "no listings yet" : $"{listings.Min(l => l.Quantity)} to {listings.Max(l => l.Quantity)}");
        }

        if (quality != ItemQuality.HqOnly && ExchangeOffer(item) is { } exchange)
        {
            // Pay with (step 3): gil by default; the currency when the player picks it. Exchange-only items always
            // use the currency, so there's nothing to choose.
            var gilSource = market is not { Marketable: false } || plugin.Sources.GilPrice(item.ItemId) is not null;
            if (gilSource)
            {
                var x = ImGui.GetCursorPosX();
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(Theme.Text, "Pay with");
                ImGui.SameLine();
                var chosen = PaysWithCurrency(list, item);
                // "Cheapest gil" can still end up at the exchange when no gil price fits (only bigger stacks listed).
                var label = chosen ? exchange.Short : ExchangePart(item) is not null ? $"{exchange.Short} (no gil price fits)" : "Cheapest gil";
                var comboWidth = Math.Max(ImGui.CalcTextSize("Purple Gatherers' Scrips").X, ImGui.CalcTextSize(label).X) + (30 * scale);
                ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(), x + rowWidth - comboWidth));
                ImGui.SetNextItemWidth(comboWidth);
                using var combo = ImRaii.Combo($"##pay-with-{item.Id}", label);
                if (combo)
                {
                    if (ImGui.Selectable("Cheapest gil", !chosen) && chosen)
                    {
                        SetPayWith(list, item, false);
                    }

                    var held = ShoppingWindow.CurrencyHeld(exchange.Currency);
                    ImGui.PushStyleColor(ImGuiCol.Text, CurrencyBlue);
                    if (ImGui.Selectable($"{exchange.Short}{(held is { } h ? $" · you have {h.ToString("N0", CultureInfo.InvariantCulture)}" : string.Empty)}", chosen) && !chosen)
                    {
                        SetPayWith(list, item, true);
                    }

                    ImGui.PopStyleColor();
                }
            }

            var at = plugin.Shopping.NearestExchange(exchange.ShopId);
            Row(at is null ? "Exchange" : at.Label, $"{exchange.Each.ToString("N0", CultureInfo.InvariantCulture)} {exchange.Short} each", CurrencyBlue);
        }

        if (plugin.Sources.GilPrice(item.ItemId) is { } merchantPrice)
        {
            // Merchants sell normal quality only, so a high-quality-only line never buys from them.
            // Name a merchant only when there's just one: with several, the run picks the one nearest its route, so
            // naming the first one here disagreed with the planner (DalamudQA check, 2026-12-18).
            var vendors = plugin.Sources.GilOffers(item.ItemId).Select(o => o.Vendor.Name).Distinct(StringComparer.Ordinal).ToList();
            var who = vendors.Count switch
            {
                0 => plugin.Sources.MerchantLockedBy(item.ItemId) is { } needed ? $"Merchant, only {needed.When}" : "Merchant",
                1 => vendors[0],
                _ => $"{vendors.Count} merchants",
            };
            Row(
                quality == ItemQuality.HqOnly ? "Merchant (normal quality only)" : who,
                vendors.Count > 1 && quality != ItemQuality.HqOnly
                    ? $"{merchantPrice.ToString("N0", CultureInfo.InvariantCulture)} gil each · the run picks the nearest"
                    : $"{merchantPrice.ToString("N0", CultureInfo.InvariantCulture)} gil each",
                quality == ItemQuality.HqOnly ? Theme.Muted : null);
        }
        var stack = market?.StackSize ?? 1;
        if (InventoryCapacity.IsCrystal(item.ItemId))
        {
            Row("Bag slots", "none (crystal bag)");
        }
        else
        {
            var slots = InventoryCapacity.SlotsNeeded([(plugin.Plans.Left(item), stack, 0)]);
            Row("Bag slots", $"{slots} (stacks to {stack.ToString("N0", CultureInfo.InvariantCulture)})");
        }

        var excess = plugin.Planner.For(list).MaxExcess;
        Row("Extra pieces allowed", excess == 0 ? "none" : $"up to {excess}");
        DrawCheaperNowLine(item);
        DrawPriceAlertTarget(item, rowWidth);
        ImGui.EndGroup();
        bottom = Math.Max(bottom, ImGui.GetCursorPosY());

        // Change.
        ImGui.SetCursorPos(new Vector2(x0 + (column * 2), top));
        ImGui.BeginGroup();
        Widgets.Eyebrow("Change");
        var edit = ImGui.Button($"Edit how many##details-edit-{item.Id}");
#if TEST_COMMANDS
        Qa.TestHook.Press("shopping.details.edit", ref edit);
#endif
        if (edit)
        {
            editRow = item.Id;
            editQuantity = item.Quantity;
        }

        ImGui.SameLine(0, 40 * scale);
        var remove = ImGui.Button($"Remove##details-remove-{item.Id}");
#if TEST_COMMANDS
        Qa.TestHook.Press("shopping.details.remove", ref remove);
#endif
        if (remove)
        {
            plugin.Store.Data.Wishlist.Remove(item);
            shoppingOpenRow = null;
            plugin.Store.Save();
            plugin.Plans.Invalidate();
            plugin.Planner.Invalidate();
        }

        ImGui.EndGroup();
        bottom = Math.Max(bottom, ImGui.GetCursorPosY());
        ImGui.SetCursorPosY(bottom);
        var end = new Vector2(start.X + width, ImGui.GetCursorScreenPos().Y + (pad.Y * 0.5f));
        draw.ChannelsSetCurrent(0);
        draw.AddRectFilled(start, end, ImGui.GetColorU32(Theme.Surface2));
        draw.ChannelsMerge();
        ImGui.SetCursorScreenPos(new Vector2(start.X, end.Y));
        ImGui.Dummy(new Vector2(width, 1));
    }

    private void DrawEditQuantityPopup(List<WishlistItem> items)
    {
        if (editRow is not { } id)
        {
            return;
        }

        if (!ImGui.IsPopupOpen("##edit-quantity"))
        {
            ImGui.OpenPopup("##edit-quantity");
        }

        // Keep the popup inside this window, so it doesn't spill past the right edge into a viewport of its own when
        // opened from the "..." menu.
        var scale = ImGuiHelpers.GlobalScale;
        var size = new Vector2(340 * scale, 70 * scale);
        var inside = ImGui.GetWindowPos();
        var room = ImGui.GetWindowSize();
        var at = ImGui.GetMousePos();
        at.X = Math.Clamp(at.X, inside.X, Math.Max(inside.X, inside.X + room.X - size.X));
        at.Y = Math.Clamp(at.Y, inside.Y, Math.Max(inside.Y, inside.Y + room.Y - size.Y));
        ImGui.SetNextWindowPos(at, ImGuiCond.Appearing);

        using var popup = ImRaii.Popup("##edit-quantity");
        if (!popup)
        {
            editRow = null;
            return;
        }

        var item = items.FirstOrDefault(i => i.Id == id);
        if (item is null)
        {
            editRow = null;
            ImGui.CloseCurrentPopup();
            return;
        }

        ImGui.TextColored(Theme.Muted, $"How many {ItemSources.Name(item.ItemId)} do you want?");
        if (ImGui.IsWindowAppearing())
        {
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(120 * ImGuiHelpers.GlobalScale);
        // No EnterReturnsTrue here: on InputInt it keeps the typed number out of editQuantity until Enter is pressed, so a
        // click on Save saved the old number (DalamudQA finding F9, seen live after the popup was moved inside the window).
        ImGui.InputInt("##edit-quantity-value", ref editQuantity, 0, 0);
#if TEST_COMMANDS
        Qa.TestHook.Number("shopping.quantity", ref editQuantity);
#endif
        var enter = ImGui.IsItemDeactivated() && (ImGui.IsKeyPressed(ImGuiKey.Enter) || ImGui.IsKeyPressed(ImGuiKey.KeypadEnter));
        ImGui.SameLine();
        enter |= Widgets.PrimaryButton("Save");
#if TEST_COMMANDS
        Qa.TestHook.Press("shopping.quantity.save", ref enter);
#endif
        if (enter)
        {
            var max = plugin.Market.Find(item.ItemId)?.Unique == true ? 1 : ShoppingLists.MaxQuantity;
            item.Quantity = Math.Clamp(editQuantity, 1, max);
            plugin.Store.Save();
            plugin.Plans.Invalidate();
            plugin.Planner.Invalidate();
            editRow = null;
            ImGui.CloseCurrentPopup();
        }
    }
}
