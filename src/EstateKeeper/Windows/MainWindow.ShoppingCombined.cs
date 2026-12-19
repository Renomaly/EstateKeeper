using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Windows;

/// <summary>
/// One trip for several sources (restructure phase 3; Renomaly approved estatekeeper/restructure/C-shopping-mixed-stable.png,
/// 2026-12-18): Decorate projects, the unsorted wishlist and shopping lists ticked in the Shopping rail shop together.
/// The planner already plans several lists as one run (owned pieces counted once, in picked order, and bought pieces
/// shared out the same way); the rail ticks pick them, in rail order. Each source keeps its own quality and ownership
/// rules: an item wanted as "NQ only" and "HQ only" is bought as two needs (MixedQuality).
/// </summary>
internal sealed partial class MainWindow
{
    private List<ShoppingSource> shoppingRailOrder = [];
    private uint? combinedOpenRow;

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

    /// <summary>Ticks or unticks a source. The ticked ones shop in rail order, the first standing as the open source.</summary>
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

        // Rail order decides who gets owned and bought pieces first ("for CM05 first (rail order)" in the mock-up).
        var ordered = shoppingRailOrder.Where(ticked.Contains).ToList();
        ordered.AddRange(ticked.Where(t => !ordered.Contains(t)));
        if (shoppingOpen is { } old && old != ordered[0])
        {
            plugin.Planner.SetExtras(old.ProjectId, []);
        }

        SelectShoppingSource(ordered[0]);
        plugin.Planner.SetExtras(ordered[0].ProjectId, ordered.Skip(1).Select(s => s.Id));
        combinedOpenRow = null;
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

    /// <summary>The main area for two or more ticked sources: "3 sources", then To buy, Plan and Past runs for them together.</summary>
    private void DrawCombinedPanel(List<SourceItems> sources)
    {
        var data = plugin.Store.Data;
        var scale = ImGuiHelpers.GlobalScale;
        var first = sources[0];
        previewFromShoppingTab = true;
        shoppingPreparedFrame = ImGui.GetFrameCount();
        var (view, name) = PrepareShoppingPreview(first.Project, first.Items, FurnishingInventory.Totals(data.Furnishings));
        plugin.Planner.Viewed(view, name);

        // A combined run is one record listing every source it served (restructure PR 1), so it shows once.
        var runs = sources.SelectMany(s => ShoppingHistory.For(data.ShoppingHistory, s.Source.ProjectId))
            .DistinctBy(r => r.Id).OrderByDescending(r => r.Ended).ToList();
        var trip = sources.SelectMany(s => s.Items.Where(i => i.ItemId != 0 && !LeftOutOf(s.Project, i.ItemId)).Select(i => (s, i))).ToList();
        var toBuy = trip.Sum(t => t.s.Source.FromDecorate ? RunPieces(t.i) : plugin.Plans.Left(t.i));

        var rowStart = ImGui.GetCursorScreenPos();
        var right = rowStart.X + ImGui.GetContentRegionAvail().X;
        var planView = plugin.Configuration.ShoppingListView == 1;
        var buttons = toBuy > 0 ? HeaderActionWidth(toBuy, planView, plugin.Shopping.Running) : 0;
        var (buttonsY, rowEnd) = DrawSourceTitle($"{sources.Count} sources", string.Join(" · ", sources.Select(s => s.Name)), buttons);
        if (toBuy > 0)
        {
            if (planView)
            {
                DrawReviewRunButton(view, right, buttonsY);
            }
            else
            {
                DrawPlanListButton(toBuy, right, buttonsY);
            }
        }

        ImGui.SetCursorScreenPos(rowEnd);
        ImGuiHelpers.ScaledDummy(4f);
        var shown = DrawProjectViews(null, shoppingTab: true, counts: ShoppingViewCounts(toBuy, runs.Count));
        using var body = ImRaii.Child("##combined-body", new Vector2(-1, -1), false);
        if (!body)
        {
            return;
        }

        if (shown == 1)
        {
            DrawShoppingPlanner(first.Project, view, name);
            return;
        }

        if (shown == 2)
        {
            DrawPastRunsTab(runs);
            return;
        }

        DrawCombinedToBuy(sources, view, toBuy);
    }

    private bool LeftOutOf(DecorProject? project, uint itemId) => plugin.Planner.OverridesOf(project)?.SkippedItems.Contains(itemId) == true;

    /// <summary>
    /// To buy for several sources: one row per item, with who it's for. Owned pieces count once, for the source ticked
    /// first; each source's quality rule still holds.
    /// </summary>
    private void DrawCombinedToBuy(List<SourceItems> sources, ShoppingPlanner.View view, int pieces)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var tags = SourceTags(sources);
        var rows = sources.SelectMany(s => s.Items.Where(i => i.ItemId != 0 && plugin.Plans.Left(i) > 0).Select(i => (Source: s, Item: i)))
            .GroupBy(r => r.Item.ItemId)
            .OrderBy(g => ItemSources.Name(g.Key), StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var gil = rows.Sum(g => g.Where(r => !LeftOutOf(r.Source.Project, r.Item.ItemId)).Sum(r => plugin.Plans.CostToFinish(r.Item) ?? 0));

        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(Theme.Text, pieces.ToString("N0", CultureInfo.InvariantCulture));
        }

        ImGui.SameLine(0, 4 * scale);
        ImGui.TextColored(Theme.Muted, $"piece{(pieces == 1 ? string.Empty : "s")} · {rows.Count} item{(rows.Count == 1 ? string.Empty : "s")}");
        ImGui.SameLine(0, 22 * scale);
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(Theme.Text, ShortGil(gil));
        }

        ImGui.SameLine(0, 4 * scale);
        ImGui.TextColored(Theme.Muted, "gil with tax");
        ImGui.TextColored(Theme.Faint, PricesText(view));
        ImGuiHelpers.ScaledDummy(4f);

        var region = view.Region.Length > 0 ? view.Region.Replace('-', ' ') : null;
        var open = BeginCombinedTable(true, region);
        foreach (var group in rows)
        {
            if (!open)
            {
                break;
            }

            DrawCombinedRow(group.Key, [.. group], tags, view);
            if (combinedOpenRow == group.Key)
            {
                ImGui.EndTable();
                DrawCombinedDetails(group.Key, [.. group], view);
                open = BeginCombinedTable(false, region);
            }
        }

        if (open)
        {
            ImGui.EndTable();
        }

        ImGuiHelpers.ScaledDummy(6f);
        ImGui.PushTextWrapPos();
        ImGui.TextColored(Theme.Muted, "Gil prices include the 5% market tax. What you own counts once. Pieces bought go to NQ only and HQ only lines of their quality first, then to the others in rail order. Untick an item to leave it out of this trip only.");
        ImGui.PopTextWrapPos();
    }

    // A short tag per source: the first word of its name when that tells them apart, else the name ("CM05").
    private static Dictionary<ShoppingSource, string> SourceTags(List<SourceItems> sources)
    {
        var firsts = sources.Select(s => s.Name.Split(' ', 2)[0]).ToList();
        var distinct = firsts.Distinct(StringComparer.OrdinalIgnoreCase).Count() == firsts.Count;
        return sources.Select((s, i) => (s.Source, Tag: s.Project is null ? "Unsorted" : distinct ? firsts[i] : s.Name)).ToDictionary(t => t.Source, t => t.Tag);
    }

    private static bool BeginCombinedTable(bool header, string? region)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var avail = ImGui.GetContentRegionAvail().X;
        if (!ImGui.BeginTable("##combined-to-buy", 7, ListTableFlags | ImGuiTableFlags.Hideable))
        {
            return false;
        }

        var cheapest = region is null ? "Cheapest" : $"Cheapest in {region}";
        ImGui.TableSetupColumn("In trip", ImGuiTableColumnFlags.WidthFixed, 52 * scale);
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 3f);
        ImGui.TableSetupColumn("For", ImGuiTableColumnFlags.WidthStretch, 1.4f);
        ImGui.TableSetupColumn("To buy", ImGuiTableColumnFlags.WidthFixed, 64 * scale);
        ImGui.TableSetupColumn("Quality", ImGuiTableColumnFlags.WidthFixed, 70 * scale);
        ImGui.TableSetupColumn(cheapest, ImGuiTableColumnFlags.WidthStretch, 2.4f);
        ImGui.TableSetupColumn("Cost to finish", ImGuiTableColumnFlags.WidthFixed, 110 * scale);
        ImGui.TableSetColumnEnabled(4, avail >= 640 * scale);
        ImGui.TableSetColumnEnabled(2, avail >= 540 * scale);

        // Price columns go last, so item names keep room beside the rail (Phase 7 regression).
        ImGui.TableSetColumnEnabled(5, avail >= 460 * scale);
        ImGui.TableSetColumnEnabled(6, avail >= 360 * scale);
        if (header)
        {
            ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
            string[] names = ["In trip", "Item", "For", "To buy", "Quality", cheapest, "Cost to finish"];
            for (var c = 0; c < names.Length; c++)
            {
                ImGui.TableSetColumnIndex(c);
                if (c is 3 or 6)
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

    private void DrawCombinedRow(uint itemId, List<(SourceItems Source, WishlistItem Item)> lines, Dictionary<ShoppingSource, string> tags, ShoppingPlanner.View view)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var inRun = lines;
        var skipped = inRun.All(l => LeftOutOf(l.Source.Project, itemId));
        var first = lines[0];
        var line = plugin.Plans.Line(first.Item);
        ImGui.TableNextRow(ImGuiTableRowFlags.None, ImGui.GetFrameHeight() + (8 * scale));

        ImGui.TableSetColumnIndex(0);
        var rowTop = ImGui.GetCursorPosY();
        ImGui.SetCursorPosY(rowTop + (4 * scale));
        var inTrip = !skipped;
        if (ImGui.Checkbox($"##combined-in-trip-{itemId}", ref inTrip))
        {
            foreach (var (source, _) in inRun)
            {
                SetLeftOut(source.Project, itemId, !inTrip);
            }
        }

        ImGui.TableSetColumnIndex(1);
        ImGui.SetCursorPosY(rowTop + (4 * scale));
        if (ImGui.Selectable($"##combined-row-{itemId}", combinedOpenRow == itemId, ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowItemOverlap, new Vector2(0, ImGui.GetFrameHeight())))
        {
            combinedOpenRow = combinedOpenRow == itemId ? null : itemId;
        }

        ImGui.SameLine(0, 0);
        DrawItemIcon(plugin.Furniture.Find(itemId)?.Icon ?? plugin.Market.Find(itemId)?.Icon ?? ItemSources.Icon(itemId));
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        var shownName = FitText(line.Name, ImGui.GetContentRegionAvail().X);
        ImGui.TextColored(skipped ? Theme.Muted : Theme.Text, shownName);
        if (shownName != line.Name && ImGui.IsItemHovered())
        {
            Widgets.Tooltip(line.Name);
        }

        // Who it's for: a tag per source.
        ImGui.TableSetColumnIndex(2);
        ImGui.SetCursorPosY(rowTop + (6 * scale));
        var firstTag = true;
        foreach (var (source, item) in lines)
        {
            if (!firstTag)
            {
                ImGui.SameLine(0, 4 * scale);
            }

            firstTag = false;
            Widgets.Pill(tags.GetValueOrDefault(source.Source, source.Name), Theme.Muted);
        }

        var pieces = inRun.Sum(l => l.Source.Source.FromDecorate ? RunPieces(l.Item) : plugin.Plans.Left(l.Item));
        ImGui.TableSetColumnIndex(3);
        ImGui.SetCursorPosY(rowTop + (4 * scale));
        ImGui.AlignTextToFramePadding();
        RightAligned(pieces.ToString("N0", CultureInfo.InvariantCulture), skipped ? Theme.Muted : Theme.Text);

        // Quality: what the run buys. An item wanted as NQ only and HQ only shows both counts ("NQ 3 · HQ 2").
        ImGui.TableSetColumnIndex(4);
        ImGui.SetCursorPosY(rowTop + (4 * scale));
        ImGui.AlignTextToFramePadding();
        // What the row buys: the qualities of the lines still missing pieces; a split item takes both.
        var wanting = inRun.Where(l => plugin.Plans.Left(l.Item) > 0).ToList();
        var rowQualities = (wanting.Count > 0 ? wanting : inRun).Select(l => plugin.ShoppingQuality(l.Item)).OfType<ItemQuality>().ToList();
        var rowQuality = rowQualities.Count > 0 ? ShoppingLists.Combine(rowQualities) : ItemQuality.Any;
        var split = QualitySplit(itemId, inRun, view);
        if (split is { } parts)
        {
            DrawSplitPart("NQ", parts.Nq, parts.NqShort, skipped ? Theme.Muted : Theme.Text);
            ImGui.SameLine(0, 4 * scale);
            DrawSplitPart("HQ", parts.Hq, parts.HqShort, skipped ? Theme.Muted : HqGold);
        }
        else
        {
            ImGui.TextColored(rowQuality == ItemQuality.HqOnly ? HqGold : Theme.Muted, QualityNames[(int)rowQuality]);
        }

        ImGui.TableSetColumnIndex(5);
        ImGui.SetCursorPosY(rowTop + (4 * scale));
        ImGui.AlignTextToFramePadding();
        var (text, colour) = skipped ? ("Left out of this trip", Theme.Muted) : CheapestText(first.Item, line, view, split is null && rowQualities.Count > 0 ? rowQuality : ItemQuality.Any);
        var shownText = FitText(text, ImGui.GetContentRegionAvail().X);
        ImGui.TextColored(colour, shownText);
        if (shownText != text && ImGui.IsItemHovered())
        {
            Widgets.Tooltip(text);
        }

        ImGui.TableSetColumnIndex(6);
        ImGui.SetCursorPosY(rowTop + (4 * scale));
        ImGui.AlignTextToFramePadding();
        var costs = skipped ? [] : inRun.Select(l => plugin.Plans.CostToFinish(l.Item)).OfType<long>().ToList();
        RightAligned(costs.Sum() is var c && c > 0 ? c.ToString("N0", CultureInfo.InvariantCulture) : "–", costs.Count == 0 ? Theme.Muted : Theme.Text);
    }

    /// <summary>
    /// Gets an item's NQ and HQ pieces when its lines ask for both "NQ only" and "HQ only": what the plan buys of each
    /// plus what no listing covers yet, or, when the item is left out of the trip, what each quality's lines want.
    /// Null for an item wanted in one quality.
    /// </summary>
    private (int Nq, int Hq, int NqShort, int HqShort)? QualitySplit(uint itemId, List<(SourceItems Source, WishlistItem Item)> lines, ShoppingPlanner.View view)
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

    /// <summary>One side of "NQ 2 · HQ 1"; a side with pieces no listing covers shows in amber, with why on hover.</summary>
    private static void DrawSplitPart(string label, int pieces, int unlisted, Vector4 colour)
    {
        ImGui.TextColored(unlisted > 0 ? Theme.Caution : colour, $"{label} {pieces:N0}");
        if (unlisted > 0 && ImGui.IsItemHovered())
        {
            Widgets.Tooltip($"{unlisted:N0} {label} {(unlisted == 1 ? "piece has" : "pieces have")} no {label} listings yet, so this trip can't buy {(unlisted == 1 ? "it" : "them")}.");
        }
    }

    /// <summary>Under an opened row: who needs it and how many, the region's prices, and the trip choice.</summary>
    private void DrawCombinedDetails(uint itemId, List<(SourceItems Source, WishlistItem Item)> lines, ShoppingPlanner.View view)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var pad = new Vector2(10, 8) * scale;
        var frameStart = ImGui.GetCursorScreenPos();
        var frameWidth = ImGui.GetContentRegionAvail().X;
        ImGui.SetCursorScreenPos(frameStart + pad);
        var width = frameWidth - (pad.X * 2);
        var stacked = width < 520 * scale;
        var column = stacked ? width : (width - (24 * scale)) / 3;

        ImGui.BeginGroup();
        ImGui.BeginGroup();
        Widgets.Eyebrow("Who needs it");
        foreach (var (source, item) in lines)
        {
            var quality = plugin.ShoppingQuality(item) is { } q ? $" · {QualityNames[(int)q]}" : string.Empty;
            DetailLine($"{source.Name}{quality}", $"{plugin.Plans.Left(item).ToString("N0", CultureInfo.InvariantCulture)} missing", Theme.Text, column);
        }

        if (lines.Count > 1)
        {
            DetailLine("What you own counts once: NQ only and HQ only lines first, then the others in rail order.", null, Theme.Muted, column);
        }

        if (QualitySplit(itemId, lines, view) is { } parts)
        {
            DetailLine("Wanted as", $"NQ {parts.Nq:N0} · HQ {parts.Hq:N0}", Theme.Text, column);
            if (parts.NqShort + parts.HqShort > 0)
            {
                var gaps = string.Join(" and ", new[] { (parts.NqShort, "NQ"), (parts.HqShort, "HQ") }.Where(g => g.Item1 > 0).Select(g => $"{g.Item1:N0} {g.Item2}"));
                DetailLine($"No listings yet for {gaps}, so this trip can't buy {(parts.NqShort + parts.HqShort == 1 ? "it" : "them")}.", null, Theme.Caution, column);
            }
        }

        ImGui.Dummy(new Vector2(column, 0));
        ImGui.EndGroup();
        NextPart();

        ImGui.BeginGroup();
        var region = view.Region.Length > 0 ? view.Region.Replace('-', ' ') : "your region";
        Widgets.Eyebrow($"Prices across {region}");
        var worlds = view.Region.Length > 0 && plugin.Prices.Book.Market(itemId, view.Region) is { } market
            ? market.Listings.GroupBy(l => l.World, StringComparer.OrdinalIgnoreCase).Select(g => (World: g.Key, Unit: g.Min(l => l.Unit))).OrderBy(w => w.Unit).Take(4).ToList()
            : [];
        if (worlds.Count == 0)
        {
            DetailLine(plugin.Prices.IsFetching ? "Fetching prices" : "No listings yet", null, Theme.Muted, column);
        }

        for (var i = 0; i < worlds.Count; i++)
        {
            var home = worlds[i].World.Equals(view.Home, StringComparison.OrdinalIgnoreCase) ? " (home)" : string.Empty;
            DetailLine($"{worlds[i].World}{home}", MarketRun.WithTax(worlds[i].Unit).ToString("N0", CultureInfo.InvariantCulture), Theme.Text, column, i == 0 ? Theme.Good : null);
        }

        ImGui.Dummy(new Vector2(column, 0));
        ImGui.EndGroup();
        NextPart();

        ImGui.BeginGroup();
        Widgets.Eyebrow("This trip");
        var inRun = lines;
        var skipped = inRun.All(l => LeftOutOf(l.Source.Project, itemId));
        if (ImGui.Button(skipped ? $"Include it##combined-trip-{itemId}" : $"Leave out##combined-trip-{itemId}"))
        {
            foreach (var (source, _) in inRun)
            {
                SetLeftOut(source.Project, itemId, !skipped);
            }
        }

        // Decorate quantities are edited in Decorate; a list's in the list itself (DalamudQA on PR 39).
        if (lines.Select(l => l.Source).FirstOrDefault(l => l.Source.FromDecorate) is { } decor)
        {
            if (Widgets.LinkText("Edit quantities in Decorate ›"))
            {
                OpenFurnishings(decor.Project?.Id);
            }
        }
        else if (lines.Select(l => l.Source).FirstOrDefault() is { } list && Widgets.LinkText($"Edit how many in {list.Name} ›"))
        {
            SelectShoppingAlone(list.Source);
        }

        ImGui.Dummy(new Vector2(column, 0));
        ImGui.EndGroup();
        ImGui.EndGroup();

        var frameEnd = new Vector2(frameStart.X + frameWidth, ImGui.GetItemRectMax().Y + pad.Y);
        ImGui.GetWindowDrawList().AddRect(frameStart, frameEnd, ImGui.GetColorU32(Theme.Border), 6 * scale);
        ImGui.SetCursorScreenPos(new Vector2(frameStart.X, frameEnd.Y));
        ImGuiHelpers.ScaledDummy(2f);

        void NextPart()
        {
            if (stacked)
            {
                ImGuiHelpers.ScaledDummy(4f);
            }
            else
            {
                ImGui.SameLine(0, 12 * scale);
            }
        }
    }
}
