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
/// The Shopping tab's Decorate sources (restructure PR 2; Renomaly approved estatekeeper/restructure/C-shopping-mixed-stable.png,
/// 2026-12-18): Decorate projects and the unsorted wishlist show in the Shopping rail while they have something
/// missing, read live from Decorate (no copies), with To buy, Plan and Past runs. "Decorate tells me what I need.
/// Shopping helps me get it."
/// </summary>
internal sealed partial class MainWindow
{
    private Guid? decorSourceOpenRow;

    /// <summary>The rail's "From Decorate" group: one row per project with pieces missing.</summary>
    private void DrawDecorateRail(List<SourceItems> sources)
    {
        Widgets.Eyebrow("From Decorate");
        if (sources.Count == 0)
        {
            ImGui.PushTextWrapPos();
            ImGui.TextColored(Theme.Muted, "Projects show here while they have missing pieces.");
            ImGui.PopTextWrapPos();
            return;
        }

        foreach (var (source, project, items) in sources)
        {
            var progress = DecorProjects.Progress(items, plugin.Plans.HaveAlone, plugin.Plans.CostAlone);
            var missing = items.Sum(plugin.Plans.Left);
            var subtitle = missing == 0 ? "nothing missing"
                : progress.GilLeft > 0 ? $"{missing.ToString("N0", CultureInfo.InvariantCulture)} missing · about {ShortGil(progress.GilLeft)} gil"
                : $"{missing.ToString("N0", CultureInfo.InvariantCulture)} missing";
            var ticked = TickedSources().Contains(source);
            var (clicked, _, toggled) = DrawRailRow($"decor-{source.Id}", project?.Name ?? "Unsorted wishlist", subtitle, ticked, null, ticked);
            if (toggled)
            {
                ToggleShoppingTick(source);
            }
            else if (clicked)
            {
                SelectShoppingAlone(source);
            }
        }
    }

    /// <summary>The Shopping tab with nothing to show yet (estatekeeper/restructure/B-empty-states.png, B3).</summary>
    private void DrawShoppingEmpty()
    {
        ImGuiHelpers.ScaledDummy(40f);
        Centred("Plan a shopping trip", Theme.Text);
        ImGuiHelpers.ScaledDummy(4f);
        Centred("Pick a Decorate project on the left, or make a list of anything from the market board or a merchant.", Theme.Muted);
        Centred("EstateKeeper compares prices across worlds and plans the route.", Theme.Muted);
        ImGuiHelpers.ScaledDummy(8f);
        const string go = "Go to Decorate ›";
        var width = ImGui.CalcTextSize(go).X + (ImGui.GetStyle().FramePadding.X * 2);
        ImGui.SetCursorPosX(Math.Max(0, (ImGui.GetContentRegionAvail().X - width) / 2));
        if (ImGui.Button(go))
        {
            OpenDecorate(null);
        }

        static void Centred(string text, Vector4 colour)
        {
            ImGui.SetCursorPosX(Math.Max(0, (ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(text).X) / 2));
            ImGui.TextColored(colour, text);
        }
    }

    /// <summary>The counts beside To buy and Past runs.</summary>
    private static string?[] ShoppingViewCounts(int toBuy, int runs) =>
        [toBuy > 0 ? toBuy.ToString("N0", CultureInfo.InvariantCulture) : null, null, runs > 0 ? runs.ToString(CultureInfo.InvariantCulture) : null];

    /// <summary>
    /// A Decorate project (or the unsorted wishlist) open in the Shopping tab. Its items are edited in Decorate; here
    /// the player sees what to buy, where it's cheapest, and plans and reviews the trip.
    /// </summary>
    private void DrawDecorSourcePanel(DecorProject? project, List<WishlistItem> items)
    {
        var data = plugin.Store.Data;
        var scale = ImGuiHelpers.GlobalScale;
        previewFromShoppingTab = true;
        shoppingPreparedFrame = ImGui.GetFrameCount();
        var (view, name) = PrepareShoppingPreview(project, items, FurnishingInventory.Totals(data.Furnishings));
        plugin.Planner.Viewed(view, name);
        var runs = ShoppingHistory.For(data.ShoppingHistory, project?.Id);
        var toBuy = items.Sum(plugin.Plans.Left);

        // Pieces this trip buys: items left out of it don't count (DalamudQA on PR 35).
        var leftOut = plugin.Planner.OverridesOf(project)?.SkippedItems.ToHashSet() ?? [];
        var inTrip = items.Where(i => !leftOut.Contains(i.ItemId)).Sum(RunPieces);

        // The name row: name, "From Decorate · last run 2 days ago", then the view's main action and Open in Decorate.
        var rowStart = ImGui.GetCursorScreenPos();
        var right = rowStart.X + ImGui.GetContentRegionAvail().X;
        const string edit = "Open in Decorate";
        var editWidth = ImGui.CalcTextSize(edit).X + (ImGui.GetStyle().FramePadding.X * 2) + (6 * scale);
        var planView = plugin.Configuration.ShoppingListView == 1;
        var buttons = editWidth + (inTrip > 0 ? (8 * scale) + HeaderActionWidth(inTrip, planView, plugin.Shopping.Running) : 0);
        var lastRun = runs.Count > 0 ? runs[0].Ended : (DateTimeOffset?)null;
        var (buttonsY, rowEnd) = DrawSourceTitle(name, lastRun is { } at ? $"From Decorate · last run {Ago(DateTimeOffset.UtcNow - at)}" : "From Decorate", buttons);

        ImGui.SetCursorScreenPos(new Vector2(right - editWidth, buttonsY));
        if (ImGui.Button($"{edit}##decor-source-edit", new Vector2(editWidth, 0)))
        {
            OpenFurnishings(project?.Id);
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Items and quantities are edited in Decorate. Shopping reads them from there, so nothing is copied.");
        }

        var actionRight = right - editWidth - (8 * scale);
        if (inTrip > 0 && buttons > right - rowStart.X)
        {
            // Both don't fit beside each other, so the main action gets its own line (DalamudQA on PR 115: no usable
            // Review button at 460 px).
            actionRight = right;
            buttonsY += ImGui.GetFrameHeight() + (4 * scale);
            rowEnd.Y = Math.Max(rowEnd.Y, buttonsY + ImGui.GetFrameHeight());
        }

        if (inTrip > 0)
        {
            if (planView)
            {
                DrawReviewRunButton(view, actionRight, buttonsY);
            }
            else
            {
                DrawPlanListButton(inTrip, actionRight, buttonsY);
            }
        }

        ImGui.SetCursorScreenPos(rowEnd);
        ImGuiHelpers.ScaledDummy(4f);
        var shown = DrawProjectViews(null, shoppingTab: true, counts: ShoppingViewCounts(inTrip, runs.Count));

        using var body = ImRaii.Child("##decor-source-body", new Vector2(-1, -1), false);
        if (!body)
        {
            return;
        }

        if (shown == 2)
        {
            DrawPastRunsTab(runs);
            return;
        }

        if (toBuy == 0)
        {
            ImGuiHelpers.ScaledDummy(20f);
            Widgets.Hint("Nothing left to buy: everything for this project is owned. Raise a quantity in Decorate to shop again.");
            return;
        }

        if (shown == 1)
        {
            DrawShoppingPlanner(project, view, name);
            return;
        }

        DrawDecorToBuy(project, items, view);
    }

    /// <summary>
    /// To buy for a Decorate source: how many of each to buy, where it's cheapest, what it costs, and whether this
    /// trip includes it. Read-only apart from the trip choice; owned and needed counts stay in Decorate.
    /// </summary>
    private void DrawDecorToBuy(DecorProject? project, List<WishlistItem> items, ShoppingPlanner.View view)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var rows = items.Where(i => i.ItemId != 0 && plugin.Plans.Left(i) > 0).OrderBy(i => ItemSources.Name(i.ItemId), StringComparer.CurrentCultureIgnoreCase).ToList();
        var lines = rows.ToDictionary(i => i.Id, plugin.Plans.Line);
        var skipped = plugin.Planner.OverridesOf(project)?.SkippedItems.ToHashSet() ?? [];
        var trip = rows.Where(i => !skipped.Contains(i.ItemId)).ToList();
        var pieces = trip.Sum(RunPieces);
        var old = trip.Where(i => OnlyOldListing(project, i, plugin.Plans.Line(i)) is not null).Sum(plugin.Plans.Left);
        var byHand = trip.Sum(plugin.Plans.Left) - pieces - old;
        var gil = trip.Sum(i => plugin.Plans.CostToFinish(i) ?? 0);
        var leftOut = rows.Count - trip.Count;
        var retrieve = items.Sum(i => plugin.Plans.Line(i).Availability.ToRetrieve);

        // The summary: pieces and gil for the trip, retrieval, and how old the prices are.
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(Theme.Text, pieces.ToString("N0", CultureInfo.InvariantCulture));
        }

        ImGui.SameLine(0, 4 * scale);
        ImGui.TextColored(Theme.Muted, $"piece{(pieces == 1 ? string.Empty : "s")} · {trip.Count} item{(trip.Count == 1 ? string.Empty : "s")}" + (byHand > 0 ? $" · {byHand.ToString("N0", CultureInfo.InvariantCulture)} by hand" : string.Empty)
            + (old > 0 ? $" · {old.ToString("N0", CultureInfo.InvariantCulture)} with only old listings" : string.Empty) + (leftOut > 0 ? $" · {leftOut} left out" : string.Empty));
        ImGui.SameLine(0, 22 * scale);
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(Theme.Text, ShortGil(gil));
        }

        ImGui.SameLine(0, 4 * scale);
        ImGui.TextColored(Theme.Muted, "gil with tax");
        if (retrieve > 0)
        {
            ImGui.SameLine(0, 22 * scale);
            ImGui.TextColored(Theme.Caution, $"{retrieve.ToString("N0", CultureInfo.InvariantCulture)} to retrieve first");
        }

        ImGui.TextColored(Theme.Faint, PricesText(view));
        ImGuiHelpers.ScaledDummy(4f);

        var region = view.Region.Length > 0 ? view.Region.Replace('-', ' ') : null;
        var open = BeginDecorToBuyTable(true, region);
        foreach (var item in rows)
        {
            if (!open)
            {
                break;
            }

            DrawDecorToBuyRow(project, item, lines[item.Id], skipped.Contains(item.ItemId), view);
            if (decorSourceOpenRow == item.Id)
            {
                // The details span the whole width: the table pauses under the row and carries on after them.
                ImGui.EndTable();
                DrawDecorToBuyDetails(project, item, lines[item.Id], skipped.Contains(item.ItemId), view);
                open = BeginDecorToBuyTable(false, region);
            }
        }

        if (open)
        {
            ImGui.EndTable();
        }

        ImGuiHelpers.ScaledDummy(6f);
        ImGui.PushTextWrapPos();
        ImGui.TextColored(Theme.Muted, "Gil prices include the 5% market tax. Quantities come from Decorate; untick an item to leave it out of this trip only.");
        ImGui.PopTextWrapPos();
    }

    private static bool BeginDecorToBuyTable(bool header, string? region)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var avail = ImGui.GetContentRegionAvail().X;
        if (!ImGui.BeginTable("##decor-to-buy", 5, ListTableFlags | ImGuiTableFlags.Hideable))
        {
            return false;
        }

        var cheapest = region is null ? "Cheapest" : $"Cheapest in {region}";
        ImGui.TableSetupColumn("In trip", ImGuiTableColumnFlags.WidthFixed, 52 * scale);
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 3f);
        ImGui.TableSetupColumn("To buy", ImGuiTableColumnFlags.WidthFixed, 64 * scale);
        ImGui.TableSetupColumn(cheapest, ImGuiTableColumnFlags.WidthStretch, 2.4f);
        ImGui.TableSetupColumn("Cost to finish", ImGuiTableColumnFlags.WidthFixed, 110 * scale);

        // Price columns go first in a narrow window, so item names keep room beside the rail (Phase 7 regression).
        ImGui.TableSetColumnEnabled(3, avail >= 440 * scale);
        ImGui.TableSetColumnEnabled(4, avail >= 340 * scale);
        if (header)
        {
            ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
            string[] names = ["In trip", "Item", "To buy", cheapest, "Cost to finish"];
            for (var c = 0; c < names.Length; c++)
            {
                ImGui.TableSetColumnIndex(c);
                if (c is 2 or 4)
                {
                    RightAligned(names[c], Theme.Muted);
                }
                else
                {
                    ImGui.TextColored(Theme.Muted, c == 3 ? CheapestHeader(names[c]) : names[c]);
                }
            }
        }

        return true;
    }

    private void DrawDecorToBuyRow(DecorProject? project, WishlistItem item, AcquisitionLine line, bool skipped, ShoppingPlanner.View view)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var left = line.Availability.Missing;
        ImGui.TableNextRow(ImGuiTableRowFlags.None, ImGui.GetFrameHeight() + (8 * scale));

        // In this trip: the planner's existing "left out" choice for this list.
        ImGui.TableSetColumnIndex(0);
        var rowTop = ImGui.GetCursorPosY();
        ImGui.SetCursorPosY(rowTop + (4 * scale));
        var inTrip = !skipped;
        if (ImGui.Checkbox($"##in-trip-{item.Id}", ref inTrip))
        {
            SetLeftOut(project, item.ItemId, !inTrip);
        }

        // Item: the rest of the row opens its details.
        ImGui.TableSetColumnIndex(1);
        ImGui.SetCursorPosY(rowTop + (4 * scale));
        if (ImGui.Selectable($"##decor-row-{item.Id}", decorSourceOpenRow == item.Id, ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowItemOverlap, new Vector2(0, ImGui.GetFrameHeight())))
        {
            decorSourceOpenRow = decorSourceOpenRow == item.Id ? null : item.Id;
        }

        // Arriving from Decorate's "Compare prices in Shopping": bring the item's row into view once.
        if (shoppingScrollTo == item.Id)
        {
            ImGui.SetScrollHereY(0.3f);
            shoppingScrollTo = null;
        }

        ImGui.SameLine(0, 0);
        DrawItemIcon(plugin.Furniture.Find(item.ItemId)?.Icon ?? ItemSources.Icon(item.ItemId));
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        // Narrow windows cut names with "…", and the full name shows on hover (DalamudQA recheck 2 of PR 35).
        var shownName = FitText(line.Name, ImGui.GetContentRegionAvail().X);
        ImGui.TextColored(skipped ? Theme.Muted : Theme.Text, shownName);
        if (shownName != line.Name && ImGui.IsItemHovered())
        {
            Widgets.Tooltip(line.Name);
        }

        ImGui.TableSetColumnIndex(2);
        ImGui.SetCursorPosY(rowTop + (4 * scale));
        ImGui.AlignTextToFramePadding();
        RightAligned(left.ToString("N0", CultureInfo.InvariantCulture), skipped ? Theme.Muted : Theme.Text);

        // Where it's cheapest, or why the run doesn't buy it.
        ImGui.TableSetColumnIndex(3);
        ImGui.SetCursorPosY(rowTop + (4 * scale));
        ImGui.AlignTextToFramePadding();
        var (text, colour) = skipped ? ("Left out of this trip", Theme.Muted) : CheapestText(item, line, view);
        var shownText = FitText(text, ImGui.GetContentRegionAvail().X);
        ImGui.TextColored(colour, shownText);
        if (shownText != text && ImGui.IsItemHovered())
        {
            Widgets.Tooltip(text);
        }

        ImGui.TableSetColumnIndex(4);
        ImGui.SetCursorPosY(rowTop + (4 * scale));
        ImGui.AlignTextToFramePadding();
        // A left-out row shows a dash, like the summary that leaves its gil out (DalamudQA recheck of PR 35).
        var cost = skipped ? null : plugin.Plans.CostToFinish(item);
        RightAligned(cost is { } c && c > 0 ? c.ToString("N0", CultureInfo.InvariantCulture) : "–", cost is null ? Theme.Muted : Theme.Text);
    }

    // "8,600 · Faerie", "36,800 · Mist merchant", or why it isn't in the run.
    // The price per piece the plan pays, so it agrees with Cost to finish (DalamudQA on PR 35: "241 · Diabolos" beside 528).
    private (string Text, Vector4 Colour) CheapestText(WishlistItem item, AcquisitionLine line, ShoppingPlanner.View view, ItemQuality? quality = null)
    {
        // A list line's quality picks the listings shown: an HQ only line never shows an NQ price (DalamudQA recheck on PR 39).
        quality ??= plugin.ShoppingQuality(item);
        // Every listing is too old for the planner to use: say so, as list rows do (DalamudQA recheck 2 of PR 35).
        if (OnlyOldListing(DecorProjectOf(item), item, line) is { } old)
        {
            var age = DateTimeOffset.UtcNow - old.Seen;
            var ago = age.TotalHours >= 48 ? $"{(int)age.TotalDays} d ago" : $"{Math.Max(1, (int)age.TotalHours)} h ago";
            return ($"Old listing · {old.Price:N0} · {ago}", Theme.Muted);
        }

        if (PlanBuys(line) is { } bought)
        {
            var where = bought.Where.Length > 0 ? bought.Where : bought.Kind == SourceKind.Merchant ? "merchant" : "market board";
            var home = where.Equals(view.Home, StringComparison.OrdinalIgnoreCase) ? " (home)" : string.Empty;
            return ($"{bought.Cost!.Value / bought.Quantity:N0} · {where}{home}", Theme.Text);
        }

        if (view.Region.Length > 0 && plugin.Prices.Book.Market(item.ItemId, view.Region) is { Listings.Count: > 0 } market)
        {
            if (market.Listings.Where(l => quality is not { } q || ItemQualities.Accepts(q, l.Hq)).MinBy(l => l.Unit) is { } cheapest)
            {
                var home = cheapest.World.Equals(view.Home, StringComparison.OrdinalIgnoreCase) ? " (home)" : string.Empty;
                return ($"{MarketRun.WithTax(cheapest.Unit):N0} · {cheapest.World}{home}", Theme.Text);
            }

            return ($"No {(quality == ItemQuality.HqOnly ? "HQ" : "NQ")} listings yet", Theme.Caution);
        }

        return line.Lines.FirstOrDefault(l => l.Kind is SourceKind.Craft or SourceKind.SpecialCurrency or SourceKind.Manual) switch
        {
            { Kind: SourceKind.Craft } => ("Not in the run: crafted", Theme.Muted),
            { Kind: SourceKind.SpecialCurrency } => ("Not in the run: special currency, by hand", Theme.Muted),
            { } => ("Not in the run: you'll get it yourself", Theme.Muted),
            null => (plugin.Prices.NoListings(item.ItemId), Theme.Muted),
        };
    }

    // Pieces of an item the run buys: what's missing, less what you craft, buy with special currency or get yourself
    // (DalamudQA recheck of PR 35: "Plan shopping for 3 pieces" when two were by hand).
    private int RunPieces(WishlistItem item)
    {
        var line = plugin.Plans.Line(item);
        if (OnlyOldListing(DecorProjectOf(item), item, line) is not null)
        {
            return 0;
        }

        var byHand = line.Lines.Where(l => l.Kind is SourceKind.Craft or SourceKind.SpecialCurrency or SourceKind.Manual).Sum(l => l.Quantity);
        return Math.Max(0, plugin.Plans.Left(item) - byHand);
    }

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

    // The cheapest gil source the plan uses for a line: market board or merchant.
    private static Fulfilment? PlanBuys(AcquisitionLine line) =>
        line.Lines.Where(l => l.Kind is SourceKind.Market or SourceKind.Merchant && l.Quantity > 0 && l.Cost is not null).MinBy(l => l.Cost!.Value / l.Quantity);

    /// <summary>Under an opened row: who needs it, prices across the region, and the trip choice.</summary>
    private void DrawDecorToBuyDetails(DecorProject? project, WishlistItem item, AcquisitionLine line, bool skipped, ShoppingPlanner.View view)
    {
        var scale = ImGuiHelpers.GlobalScale;
        // A framed panel as tall as what's in it: a child window sized 0 filled the rest of the page and pushed the
        // next rows off screen (DalamudQA recheck on PR 35).
        var pad = new Vector2(10, 8) * scale;
        var frameStart = ImGui.GetCursorScreenPos();
        var frameWidth = ImGui.GetContentRegionAvail().X;
        ImGui.SetCursorScreenPos(frameStart + pad);

        // The outer group holds all three parts, so the frame fits the tallest and stacked parts line up inside it.
        ImGui.BeginGroup();

        // Each part keeps its column's width, so the right-aligned prices can't spill into the next part
        // (DalamudQA on PR 35); narrow windows stack the parts.
        var width = frameWidth - (pad.X * 2);
        var stacked = width < 520 * scale;
        var column = stacked ? width : (width - (24 * scale)) / 3;
        var a = line.Availability;

        void Next()
        {
            ImGui.Dummy(new Vector2(column, 0));
            ImGui.EndGroup();
            if (stacked)
            {
                ImGuiHelpers.ScaledDummy(4f);
            }
            else
            {
                ImGui.SameLine(0, 12 * scale);
            }

            ImGui.BeginGroup();
        }

        ImGui.BeginGroup();
        {
            Widgets.Eyebrow("For this project");
            DetailLine("Missing", a.Missing.ToString("N0", CultureInfo.InvariantCulture), Theme.Text, column);
            if (a.ToRetrieve > 0)
            {
                DetailLine("To retrieve first", a.ToRetrieve.ToString("N0", CultureInfo.InvariantCulture), Theme.Caution, column);
            }

            if (a.InFlight > 0)
            {
                DetailLine("Being bought by the run", a.InFlight.ToString("N0", CultureInfo.InvariantCulture), Theme.Entry, column);
            }
        }

        Next();
        {
            var region = view.Region.Length > 0 ? view.Region.Replace('-', ' ') : "your region";
            Widgets.Eyebrow($"Prices across {region}");
            var worlds = view.Region.Length > 0 && plugin.Prices.Book.Market(item.ItemId, view.Region) is { } market
                ? market.Listings.GroupBy(l => l.World, StringComparer.OrdinalIgnoreCase).Select(g => (World: g.Key, Unit: g.Min(l => l.Unit))).OrderBy(w => w.Unit).Take(4).ToList()
                : [];
            if (worlds.Count == 0)
            {
                DetailLine(plugin.Prices.NoListings(item.ItemId), null, Theme.Muted, column);
            }

            for (var i = 0; i < worlds.Count; i++)
            {
                var home = worlds[i].World.Equals(view.Home, StringComparison.OrdinalIgnoreCase) ? " (home)" : string.Empty;
                DetailLine($"{worlds[i].World}{home}", MarketRun.WithTax(worlds[i].Unit).ToString("N0", CultureInfo.InvariantCulture), Theme.Text, column, i == 0 ? Theme.Good : null);
            }

            // When the plan pays more than the cheapest listing, say why.
            if (worlds.Count > 0 && PlanBuys(line) is { Kind: SourceKind.Market } plan && plan.Cost!.Value / plan.Quantity > MarketRun.WithTax(worlds[0].Unit))
            {
                DetailLine("The plan pays more: the cheaper listings are bigger stacks than you need, too old, or on worlds this trip skips.", null, Theme.Muted, column);
            }
        }

        Next();
        {
            Widgets.Eyebrow("This trip");
            if (ImGui.Button(skipped ? $"Include it##trip-{item.Id}" : $"Leave out##trip-{item.Id}"))
            {
                SetLeftOut(project, item.ItemId, !skipped);
            }

            if (Widgets.LinkText("Edit quantities in Decorate ›"))
            {
                OpenFurnishings(project?.Id);
            }
        }

        ImGui.Dummy(new Vector2(column, 0));
        ImGui.EndGroup();
        ImGui.EndGroup();
        var frameEnd = new Vector2(frameStart.X + frameWidth, ImGui.GetItemRectMax().Y + pad.Y);
        ImGui.GetWindowDrawList().AddRect(frameStart, frameEnd, ImGui.GetColorU32(Theme.Border), 6 * scale);
        ImGui.SetCursorScreenPos(new Vector2(frameStart.X, frameEnd.Y));
        ImGuiHelpers.ScaledDummy(2f);
    }

    // A Decorate item left out of the trip: the planner's existing per-list choice, saved with the list.
    private void SetLeftOut(DecorProject? project, uint itemId, bool leftOut) => ChangeRun(project, (overrides, _) =>
    {
        overrides.SkippedItems.Remove(itemId);
        if (leftOut)
        {
            overrides.SkippedItems.Add(itemId);
        }
    });
}
