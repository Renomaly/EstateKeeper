using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Windows;

/// <summary>
/// What the Shopping page can shop for: Decorate's projects while they have something missing, read live from Decorate (no
/// copies), and the player's own lists. "Decorate tells me what I need. Shopping helps me get it." (Renomaly, 2026-12-18.)
/// Ticked ones shop in one trip, in the order they stand in the list: pieces the player owns count once, and pieces bought
/// are shared out the same way. Each keeps its own quality and ownership rules (MixedQuality).
/// </summary>
internal sealed partial class MainWindow
{
    // How long the figures beside a list stand before they're worked out again, and how long that may take a frame.
    private const long SourceFiguresMs = 2_000;
    private const double SourceFiguresBudgetMs = 1;

    private readonly Dictionary<ShoppingSource, (int Pieces, long Gil, long Plans, long At)> sourceFigures = [];
    private List<ShoppingSource> shoppingOrder = [];
    private (int Frame, double Spent) sourceFiguresSpent;

    /// <summary>The list beside the Shopping page: projects for a home, projects without one, and the player's own lists.</summary>
    private void DrawShoppingSources(List<SourceItems> homes, List<SourceItems> future, List<SourceItems> own)
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (homes.Count + future.Count + own.Count > 0)
        {
            ImGui.Dummy(new Vector2(0, 2 * scale));
            if (DrawQuickBuy(ImGui.GetContentRegionAvail().X))
            {
                return;
            }
        }

        if (homes.Count > 0)
        {
            DrawSideGroup("For your homes");
            homes.ForEach(s => DrawSourceRow(s));
        }

        if (future.Count > 0)
        {
            DrawSideGroup("Projects", ruled: homes.Count > 0);
            future.ForEach(s => DrawSourceRow(s));
        }

        if (homes.Count + future.Count > 0)
        {
            ImGui.Dummy(new Vector2(0, (Theme.Display == DisplayOption.Immersive ? 6 : 5) * scale));
        }

        DrawSideGroup("Your lists");
        (Guid Id, int Step)? move = null;
        foreach (var source in own)
        {
            if (DrawSourceRow(source) is var step && step != 0)
            {
                move = (source.Source.Id, step);
            }
        }

        if (move is { } m && DecorProjects.Move(plugin.Store.Data.DecorProjects, m.Id, m.Step))
        {
            ImGui.ResetMouseDragDelta();
            plugin.Store.Save();
        }

        ImGui.Dummy(new Vector2(0, 7 * scale));
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (10 * scale));
        DrawListLinks();
    }

    /// <summary>One of them: a tick to shop for it too, and a click to open it alone. Returns the way it was dragged.</summary>
    private int DrawSourceRow(SourceItems source)
    {
        var (key, project, items) = source;
        var list = key.Kind == ShoppingSourceKind.List;
        var home = project is null ? null : HomeOf(project);
        var (pieces, gil) = FiguresOf(source);

        // Past runs are everyone's, so nothing is open or ticked there.
        var past = plugin.Configuration.ShoppingListView == 2;
        var row = new SideRow(
            $"{key.Kind}-{key.Id}",
            source.Name,
            project?.PlanId is not null ? pieces == 0 ? "Growing plan, nothing to buy" : "Growing plan" : items.Count == 0 ? "Empty" : pieces == 0 ? "Nothing left to buy" : list ? "Your own list" : project is null ? "Not in a project" : home?.Label ?? "No home yet",
            pieces > 0 && home is not null ? InWard(home) : null,
            pieces.ToString("N0", CultureInfo.InvariantCulture),
            gil > 0 ? ShortGil(gil) + Lettering.Coin : null,
            Chosen: !past && shoppingOpen == key,
            Ticked: !past && TickedSources().Contains(key),
            Moves: list,
            Wide: true);
        var (opened, toggled, step) = DrawSideRow(
            row,
            (at, size) =>
            {
                if (list && items.Count > 0)
                {
                    DrawPiecePicture(IconOf(items[0].ItemId), at, size);
                }
                else if (list)
                {
                    DrawPaperPicture(FontAwesomeIcon.ListUl, at, size);
                }
                else
                {
                    DrawProjectPicture(project, at, size);
                }
            },
            () => DrawSourceMenu(source));
        if (opened || (toggled && past))
        {
            SelectShoppingAlone(key);
            if (past)
            {
                ShowShoppingView(0);
            }
        }
        else if (toggled)
        {
            ToggleShoppingTick(key);
        }

        return step;
    }

    // Where a home is, without its district: the picture beside it shows that.
    private static string InWard(Estate home) => home.Kind switch
    {
        EstateKind.Apartment => $"Ward {home.Ward}, Apt {home.Room}",
        EstateKind.PrivateChamber => $"W{home.Ward} P{home.Plot}, Room {home.Room}",
        _ => $"Ward {home.Ward}, Plot {home.Plot}",
    };

    private void DrawSourceMenu(SourceItems source)
    {
        if (source.Source.Kind != ShoppingSourceKind.List)
        {
            if (ImGui.Selectable("Open in Homes"))
            {
                OpenFurnishings(source.Project?.Id);
                sidePicked = true;
            }

            return;
        }

        if (!DrawPlanItem(source.Project!))
        {
            DrawRenameItem(source.Project!);
            DrawDeleteItem(source.Project!);
        }
    }

    /// <summary>A growing plan writes its list, names it and lets go of it. So its menu only leads to the plan. Returns whether it's one of those.</summary>
    private bool DrawPlanItem(DecorProject list)
    {
        if (list.PlanId is null)
        {
            return false;
        }

        var open = ImGui.Selectable("Open the plan");
#if TEST_COMMANDS
        Qa.TestHook.MenuLine("list-menu.plan", ref open);
#endif
        if (open && plugin.Supplies.PlanOf(list.Id) is { } use)
        {
            OpenPlan(use);
            sidePicked = true;
        }

        return true;
    }

    private void DrawRenameItem(DecorProject list)
    {
        if (ImGui.IsWindowAppearing())
        {
            renameListName = list.Name;
        }

        DrawRenameField(list, "Rename", ref renameListName);
    }

    private void DrawDeleteItem(DecorProject list)
    {
        using var red = ImRaii.PushColor(ImGuiCol.Text, Theme.Lost);
        var delete = ImGui.Selectable("Delete list");
#if TEST_COMMANDS
        Qa.TestHook.MenuLine("list-menu.delete", ref delete);
#endif
        if (delete)
        {
            deletePending = list.Id;
            sidePicked = true;
        }
    }

    // How wide the two links under the lists are together.
    private static float ListLinksWidth => Widgets.LinkWidth("New list") + (18 * ImGuiHelpers.GlobalScale) + Widgets.LinkWidth("Paste a list");

    /// <summary>"New list" and "Paste a list", with the pop-ups they open.</summary>
    private void DrawListLinks()
    {
        ImGui.BeginGroup();
        var add = Widgets.LinkText("New list");
        LightAct("new-list");
#if TEST_COMMANDS
        Qa.TestHook.Press("side-list.new-list", ref add);
#endif
        if (add)
        {
            newListName = string.Empty;
            ImGui.OpenPopup("##new-list-popup");
        }

        ImGui.SameLine(0, 18 * ImGuiHelpers.GlobalScale);
        var paste = Widgets.LinkText("Paste a list");
        LightAct("paste-list");
#if TEST_COMMANDS
        Qa.TestHook.Press("side-list.paste-list", ref paste);
#endif
        if (paste)
        {
            pastedList = string.Empty;
            ImGui.OpenPopup("##paste-list-popup");
        }

        ImGui.EndGroup();

        // The list itself draws its rows without gaps; these pop-ups keep the usual ones.
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(10, 8) * ImGuiHelpers.GlobalScale);
        if (DrawNamePopup("##new-list-popup", "Name the list", "Crafting mats", ref newListName) is { } name)
        {
            NewShoppingList(name);
            sidePicked = true;
        }

        DrawPasteListPopup();
    }

    private void DrawPasteListPopup()
    {
        using var popup = Widgets.Popup("##paste-list-popup");
        if (!popup)
        {
            return;
        }

        var into = shoppingOpen is { Kind: ShoppingSourceKind.List } open ? plugin.Store.Data.DecorProjects.FirstOrDefault(p => p.Id == open.Id) : null;
        ImGui.TextColored(Theme.Text, into is null ? "Paste one item per line. They go into a new list." : $"Paste one item per line. They go into {into.Name}.");
        Widgets.Note("Lines like \"3x Hi-Cordial\", as crafting planners copy them.");
        if (ImGui.IsWindowAppearing())
        {
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.InputTextMultiline("##paste-list", ref pastedList, 20_000, new Vector2(360, 180) * ImGuiHelpers.GlobalScale);
        using (ImRaii.Disabled(pastedList.Trim().Length == 0))
        {
            if (Widgets.PrimaryButton("Add to list"))
            {
                PasteIntoList(into);
                sidePicked = true;
                ImGui.CloseCurrentPopup();
            }
        }
    }

    /// <summary>What a trip for one of them alone buys, and about what it costs.</summary>
    private (int Pieces, long Gil) FiguresOf(SourceItems source)
    {
        var now = Environment.TickCount64;
        var frame = ImGui.GetFrameCount();
        if (sourceFiguresSpent.Frame != frame)
        {
            sourceFiguresSpent = (frame, 0);
        }

        // After an edit they're worked out at once. Otherwise that takes its turn, a little each frame.
        var plans = plugin.Plans.Generation;
        if (sourceFigures.TryGetValue(source.Source, out var kept) && kept.Plans == plans
            && (now - kept.At < SourceFiguresMs || sourceFiguresSpent.Spent >= SourceFiguresBudgetMs))
        {
            return (kept.Pieces, kept.Gil);
        }

        var started = Stopwatch.GetTimestamp();
        var (pieces, gil) = (0, 0L);
        foreach (var item in source.Items.Where(i => i.ItemId != 0))
        {
            var line = plugin.Plans.LineAlone(item);
            pieces += SplitOf(source.Project, line).Buy;
            gil += line.Cost;
        }

        sourceFigures[source.Source] = (pieces, gil, plans, now);
        sourceFiguresSpent.Spent += Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        return (pieces, gil);
    }

    /// <summary>The ticked sources: the open one first, then the ones picked to shop with it.</summary>
    private List<ShoppingSource> TickedSources()
    {
        if (shoppingOpen is not { } open)
        {
            return [];
        }

        var data = plugin.Store.Data;
        var ticked = new List<ShoppingSource> { open };
        foreach (var extra in plugin.Planner.ExtrasOf(open.ProjectId))
        {
            if (ShoppingSources.Find(extra == Guid.Empty ? null : extra, data.DecorProjects) is { } source && !ticked.Contains(source))
            {
                ticked.Add(source);
            }
        }

        return ticked;
    }

    /// <summary>Ticks or unticks a source. The ticked ones shop in the list's order, the first standing as the open source.</summary>
    private void ToggleShoppingTick(ShoppingSource source)
    {
        if (plugin.Shopping.Running)
        {
            return;
        }

        var ticked = TickedSources();
        if (ticked.Contains(source))
        {
            if (ticked.Count == 1)
            {
                return;
            }

            ticked.Remove(source);
        }
        else
        {
            ticked.Add(source);
        }

        // The list's order decides who gets owned and bought pieces first.
        var ordered = shoppingOrder.Where(ticked.Contains).ToList();
        ordered.AddRange(ticked.Where(t => !ordered.Contains(t)));
        if (shoppingOpen is { } old && old != ordered[0])
        {
            plugin.Planner.SetExtras(old.ProjectId, []);
        }

        SelectShoppingSource(ordered[0]);
        plugin.Planner.SetExtras(ordered[0].ProjectId, ordered.Skip(1).Select(s => s.Id));
    }

    /// <summary>Opens a source on its own: a click on its name.</summary>
    private void SelectShoppingAlone(ShoppingSource source)
    {
        if (!plugin.Shopping.Running && shoppingOpen is { } old)
        {
            plugin.Planner.SetExtras(old.ProjectId, []);
        }

        SelectShoppingSource(source);
        if (!plugin.Shopping.Running)
        {
            plugin.Planner.SetExtras(source.ProjectId, []);
        }
    }

    private bool LeftOutOf(DecorProject? project, uint itemId) => plugin.Planner.OverridesOf(project)?.SkippedItems.Contains(itemId) == true;

    /// <summary>Counts an item's missing pieces by how they're got. Trips for the player's own lists also pay in scrips and Poetics.</summary>
    private static MissingPieces SplitOf(DecorProject? project, AcquisitionLine line) => line.Split(exchanges: project is { IsShoppingList: true });

    /// <summary>Gets how many pieces of an item a trip can buy: none while every price is too old to plan with.</summary>
    private int PiecesToBuy(DecorProject? project, WishlistItem item, AcquisitionLine line) =>
        OnlyOldListing(project, item, line) is null ? SplitOf(project, line).Buy : 0;

    private static bool IsByHand(Fulfilment line) => line.Kind is SourceKind.Craft or SourceKind.SpecialCurrency or SourceKind.Manual;

    // The project an item belongs to, or null for the unsorted wishlist.
    private DecorProject? DecorProjectOf(WishlistItem item) =>
        item.ProjectId is { } id ? plugin.Store.Data.DecorProjects.FirstOrDefault(p => p.Id == id) : null;

    /// <summary>
    /// The cheapest market listing for a line the plan would buy on the market, when every listing in the region is
    /// too old for the planner to use (it leaves such items out), else null.
    /// </summary>
    private (long Price, string World, DateTimeOffset Seen)? OnlyOldListing(DecorProject? project, WishlistItem item, AcquisitionLine line)
    {
        if (!line.Lines.Any(l => l.Kind == SourceKind.Market && l.Quantity > 0) || plugin.Prices.LastRegion is not { Length: > 0 } region
            || plugin.Prices.Book.Market(item.ItemId, region) is not { Listings.Count: > 0 } market)
        {
            return null;
        }

        var rules = plugin.Planner.RulesFor(project);
        var now = DateTimeOffset.UtcNow;
        var seen = market.Listings.Select(l => (Listing: l, Uploaded: market.UploadOf(l.World))).ToList();
        if (seen.Any(x => x.Uploaded is null || FreshnessRules.Actionable(rules.Of(x.Uploaded, now))))
        {
            return null;
        }

        var cheapest = seen.MinBy(x => x.Listing.Unit);
        return (MarketRun.WithTax(cheapest.Listing.Unit), cheapest.Listing.World, cheapest.Uploaded!.Value);
    }

    /// <summary>Leaves items out of their lists' trips, or takes them in again: the planner's own choice, saved with each list.</summary>
    private void LeaveOut(IEnumerable<(DecorProject? Project, uint ItemId)> items, bool leaveOut)
    {
        foreach (var list in items.GroupBy(i => i.Project))
        {
            SetRun(list.Key, (overrides, _) =>
            {
                foreach (var (_, itemId) in list)
                {
                    overrides.SkippedItems.Remove(itemId);
                    if (leaveOut)
                    {
                        overrides.SkippedItems.Add(itemId);
                    }
                }
            });
        }

        plugin.Store.Save();
        plugin.Planner.Invalidate();
    }

    // The game's picture of an item.
    private uint IconOf(uint itemId) => plugin.Furniture.Find(itemId)?.Icon ?? plugin.Market.Find(itemId)?.Icon ?? ItemSources.Icon(itemId);

    /// <summary>
    /// Gets an item's NQ and HQ pieces when its lines ask for both "NQ only" and "HQ only": what the plan buys of each
    /// plus what no listing covers yet, or, when the item is left out of the trip, what each quality's lines want.
    /// Null for an item wanted in one quality.
    /// </summary>
    private (int Nq, int Hq, int NqShort, int HqShort)? QualitySplit(uint itemId, IReadOnlyList<(SourceItems Source, WishlistItem Item)> lines, ShoppingPlanner.View view)
    {
        if (view.Split.TryGetValue(itemId, out var planned))
        {
            var gap = view.SplitShort.GetValueOrDefault(itemId);
            var shown = (planned.Nq + gap.Nq, planned.Hq + gap.Hq, gap.Nq, gap.Hq);

            // A side with nothing to buy isn't shown, so a met HQ need never reads "HQ 0" (DalamudQA recheck on PR 39).
            return shown.Item1 > 0 && shown.Item2 > 0 ? shown : null;
        }

        var qualities = lines.Select(l => plugin.ShoppingQuality(l.Item)).ToList();
        if (!qualities.Contains(ItemQuality.NqOnly) || !qualities.Contains(ItemQuality.HqOnly))
        {
            return null;
        }

        var hq = lines.Where(l => plugin.ShoppingQuality(l.Item) == ItemQuality.HqOnly).Sum(l => plugin.Plans.Left(l.Item));
        var nq = lines.Where(l => plugin.ShoppingQuality(l.Item) == ItemQuality.NqOnly).Sum(l => plugin.Plans.Left(l.Item));
        return nq > 0 && hq > 0 ? (nq, hq, 0, 0) : null;
    }
}
