using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// The Shopping Planner's summary, acquisition breakdown and strategy sentences (Renomaly approved
/// estatekeeper/decorate-split-concept.png with refinements, 2026-12-16). Everything comes from the plan lines and the
/// route the planner already worked out; nothing here plans or prices again.
/// </summary>
internal sealed partial class MainWindow
{
    private const string BreakdownMaterials = "##breakdown-craft";
    private const string BreakdownSpecial = "##breakdown-special";
    private const string BreakdownManual = "##breakdown-manual";
    private const string BreakdownExcluded = "##breakdown-excluded";
    private const string BreakdownUnresolved = "##breakdown-unresolved";

    /// <summary>"Review Shopping Run", the planner's primary action in the pinned header (Stop while a run goes).</summary>
    private void DrawReviewRunButton(ShoppingPlanner.View view, float right, float y)
    {
        var run = plugin.Shopping;
        var style = ImGui.GetStyle();
        // With the beta off the review still shows the plan; only its Start waits for the beta (restructure, 2026-12-18).
        var label = run.Running ? "Stop run" : Features.AutomaticShopping ? "Review Shopping Run" : "Review plan";
        var extra = (style.FramePadding.X * 2) + (8 * ImGuiHelpers.GlobalScale);
        if (!run.Running && ImGui.CalcTextSize(label).X + extra > right - ImGui.GetWindowPos().X - ImGui.GetWindowContentRegionMin().X)
        {
            // The narrowest window has no room for the whole label (DalamudQA on PR 113).
            label = "Review";
        }

        var width = ImGui.CalcTextSize(label).X + extra;
        ImGui.SetCursorScreenPos(new Vector2(right - width, y));
        if (run.Running)
        {
            var stop = ImGui.Button($"{label}##header-stop", new Vector2(width, 0));
#if QA_BUILD
            Qa.TestHook.Press("planner.stop", ref stop);
#endif
            if (stop)
            {
                run.Stop();
            }

            return;
        }

        var plan = view.Run;
        var buys = plan.Merchants.Stops.Count > 0 || plan.Exchanges.Stops.Count > 0 || plan.Market.Count > 0
            || (plugin.Configuration.ShoppingCollectFromRetainers && view.Collect.Count > 0);
        var automatic = Features.AutomaticShopping;
        using (ImRaii.Disabled(!buys || view.Planning))
        {
            var review = Widgets.PrimaryButton($"{label}##header-review", new Vector2(width, 0));
#if QA_BUILD
            Qa.TestHook.Press("planner.review", ref review);
#endif
            if (review)
            {
                // The review stays on this selection while it's open, whatever list is opened next.
                plugin.Planner.Pin(view.ProjectId);
                plugin.ShowShoppingPlan();
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip(view.Planning ? "Still working out the route."
                : !automatic && buys ? "Shows the plan: stops, pieces and the most it would spend. Starting it needs automatic shopping (beta) in Settings › Shopping; you can also shop by hand with the stops below."
                : !buys ? "Nothing here can be bought by a run right now."
                : "Shows what the run will buy and the most it may spend. Nothing is bought until you confirm there.");
        }
    }

    /// <summary>The lines of every list in the run, each with whether its list leaves the item out.</summary>
    private List<(WishlistItem Item, AcquisitionLine Line, bool LeftOut, DecorProject? List)> RunLines(DecorProject? project, ShoppingPlanner.View view)
    {
        var data = plugin.Store.Data;
        var lists = view.Lists.Count > 0 ? view.Lists : [project?.Id];
        var result = new List<(WishlistItem, AcquisitionLine, bool, DecorProject?)>();
        foreach (var id in lists)
        {
            var list = id is { } g ? data.DecorProjects.FirstOrDefault(p => p.Id == g) : null;
            var skipped = plugin.Planner.OverridesOf(list)?.SkippedItems;
            foreach (var item in DecorProjects.ItemsOf(data.Wishlist, id, data.DecorProjects))
            {
                result.Add((item, plugin.Plans.Line(item), item.ItemId != 0 && skipped?.Contains(item.ItemId) == true, list));
            }
        }

        return result;
    }

    /// <summary>
    /// The four compact tiles (pieces, this run's gil, travel, savings) and the line that says how the project's
    /// estimate becomes this run's cost (Renomaly approved estatekeeper/planner-compact-concept.png, 2026-12-16).
    /// </summary>
    private void DrawPlannerSummary(DecorProject? project, ShoppingPlanner.View view)
    {
        var plan = view.Run;
        var scale = ImGuiHelpers.GlobalScale;
        var spacing = 8 * scale;
        var available = ImGui.GetContentRegionAvail().X;
        float figureHeight;
        using (plugin.Fonts.Stat.Push())
        {
            figureHeight = ImGui.GetTextLineHeight();
        }

        var pad = new Vector2(12, 7) * scale;
        var height = figureHeight + ImGui.GetTextLineHeight() + (pad.Y * 2) + (1 * scale);
        var merchants = plan.Merchants.Stops.Select(st => (st.Vendor.Vendor.Name, st.Vendor.Vendor.Place)).Distinct().Count();
        var transfers = view.Route?.Transfers ?? 0;
        var result = view.Comparison?.Of(view.Preferences.Strategy);
        string Plural(int n, string word) => $"{n:N0} {word}{(n == 1 ? string.Empty : "s")}";
        var travelUnder = new List<string>();
        if (plan.Market.Count > 0)
        {
            travelUnder.Add(Plural(transfers, "transfer"));
        }

        if (merchants > 0)
        {
            travelUnder.Add(Plural(merchants, "merchant"));
        }

        var exchanges = plan.Exchanges.Stops.Select(st => (st.Vendor.Vendor.Name, st.Vendor.Vendor.Place)).Distinct().Count();
        if (exchanges > 0)
        {
            travelUnder.Add(Plural(exchanges, "exchange"));
        }

        var currencies = string.Concat(plan.CurrencyCosts.Select(c => $" · {c.Value:N0} {c.Key}"));

        var savings = result is { Savings: not null, SavingsItems: > 0 } && view.Comparison is not null && plan.Market.Count > 0;
        var whole = savings && result!.SavingsItems >= view.Comparison!.Items;
        (string Figure, string Under, Vector4 Colour, string Tip)[] tiles =
        [
            (Plural(view.Pieces, "piece"), $"to buy · {Plural(view.Items, "item")}", Theme.Text,
                "What the run buys: market board, merchant and exchange pieces. Items are counted once, even when they're bought in more than one place."),
            // An exchange-only run spends no gil: the tile shows its currency instead (PR 37 QA: "5 Orange G…" was cut off).
            view.Planning ? ("Planning", "working out the route", Theme.Faint, "What this run is expected to spend, the 5% market tax included.")
            : plan.Total == 0 && plan.CurrencyCosts.Count == 1
                ? ($"{plan.CurrencyCosts.First().Value:N0}", plan.CurrencyCosts.First().Key, Theme.Text, $"This run spends {plan.CurrencyCosts.First().Value:N0} {plan.CurrencyCosts.First().Key} and no gil.")
                : ($"{plan.Total:N0} gil", plan.CurrencyCosts.Count > 0 ? $"tax included{currencies}" : "this run, tax included", Theme.Text,
                    $"What this run is expected to spend, the 5% market tax included{(plan.CurrencyCosts.Count > 0 ? $", plus{string.Join(" and", plan.CurrencyCosts.Select(c => $" {c.Value:N0} {c.Key}"))}" : string.Empty)}. The line below says how it differs from the project's estimate."),
            (plan.Market.Count > 0 ? Plural(plan.Market.Count, "world") : merchants + exchanges > 0 ? "No worlds" : "Nowhere", travelUnder.Count > 0 ? string.Join(" · ", travelUnder) : "nothing to buy", Theme.Text,
                "Worlds the route visits, data centre transfers between them, and merchants before the market boards."),
            savings
                ? ($"{result!.Savings:N0} gil", whole ? $"saved vs {view.Home}" : $"saved vs {view.Home} on {result.SavingsItems} of {view.Comparison!.Items} items", Theme.Entry,
                    whole ? "Against buying every item on your home world." : $"Counted only on the {result.SavingsItems} items your home world has fresh, complete prices for, against buying them there.")
                : plan.Market.Count == 0 && exchanges + merchants > 0
                    ? (exchanges > 0 && merchants == 0 ? "Exchange only" : "No market board", "nothing to compare", Theme.Faint,
                        "Savings compare market board prices with your home world's; this run buys nothing on the market board.")
                    : ("No saving yet", view.Home.Length > 0 ? $"not enough {view.Home} prices" : "not enough home world prices", Theme.Faint,
                        "Savings only count items your home world has fresh, complete prices for."),
        ];
        // As many tiles beside each other as show their whole figure: "No market board" was cut off in a row of four
        // (DalamudQA on PR 113).
        float widest;
        using (plugin.Fonts.Stat.Push())
        {
            widest = tiles.Max(t => ImGui.CalcTextSize(t.Figure).X);
        }

        float Width(int n) => (available - (spacing * (n - 1))) / n;
        var perRow = available < 620 * scale ? 2 : 4;
        while (perRow > 1 && Width(perRow) - (pad.X * 2) < widest)
        {
            perRow /= 2;
        }

        var width = Width(perRow);
        var draw = ImGui.GetWindowDrawList();
        var style = ImGui.GetStyle();
        for (var i = 0; i < tiles.Length; i++)
        {
            if (i % perRow != 0)
            {
                ImGui.SameLine(0, spacing);
            }

            var tile = tiles[i];
            var min = ImGui.GetCursorScreenPos();
            ImGui.Dummy(new Vector2(width, height));
            draw.AddRectFilled(min, min + new Vector2(width, height), ImGui.GetColorU32(Theme.Surface2), style.ChildRounding);
            draw.PushClipRect(min, min + new Vector2(width - (pad.X / 2), height), true);
            var inner = width - (pad.X * 2);
            if (FitText(tile.Figure, inner, plugin.Fonts.Stat) == tile.Figure)
            {
                using (plugin.Fonts.Stat.Push())
                {
                    draw.AddText(min + pad, ImGui.GetColorU32(tile.Colour), tile.Figure);
                }
            }
            else
            {
                // The plain font is smaller, so the narrowest tile still shows the whole figure.
                draw.AddText(min + pad + new Vector2(0, (figureHeight - ImGui.GetTextLineHeight()) / 2), ImGui.GetColorU32(tile.Colour), FitText(tile.Figure, inner));
            }

            // A narrow tile drops "this run," then shortens with "…" rather than cutting a word (DalamudQA on PR 46);
            // the hover keeps the whole story.
            var under = tile.Under;
            var room = width - (pad.X * 2);
            if (ImGui.CalcTextSize(under).X > room)
            {
                under = FitText(under.Replace("this run, ", string.Empty, StringComparison.Ordinal), room);
            }

            draw.AddText(min + pad + new Vector2(0, figureHeight + (1 * scale)), ImGui.GetColorU32(Theme.Muted), under);
            draw.PopClipRect();
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(tile.Tip);
            }
        }

        DrawCostLine(project, view);
        ImGuiHelpers.ScaledDummy(2f);
    }

    /// <summary>
    /// "Project estimate 8.70M − 0.92M for 23 excluded pieces + 0.12M because Balanced visits fewer worlds than the
    /// cheapest listings = 7.90M this run." All figures come from the plan lines and the route already worked out.
    /// </summary>
    private void DrawCostLine(DecorProject? project, ShoppingPlanner.View view)
    {
        if (view.Planning || view.Pieces == 0)
        {
            return;
        }

        var lines = RunLines(project, view);
        var estimate = lines.Sum(l => l.Line.Cost);
        var excluded = lines.Where(l => l.LeftOut).ToList();
        var excludedCost = excluded.Sum(l => l.Line.Cost);
        var excludedPieces = excluded.Sum(l => l.Line.Availability.Missing);
        var run = view.Run.Total;
        var route = run - (estimate - excludedCost);
        if (estimate == run)
        {
            return;
        }

        var parts = new List<(string Text, bool Figure)> { ("Project estimate ", false), (Gil.Short(estimate), true) };
        if (excludedCost > 0)
        {
            parts.Add((" - ", false));
            parts.Add((Gil.Short(excludedCost), true));
            parts.Add(($" for {excludedPieces:N0} excluded piece{(excludedPieces == 1 ? string.Empty : "s")}", false));
        }

        if (route != 0)
        {
            var strategy = view.Preferences.Strategy;
            var why = route > 0
                ? strategy == RouteStrategy.MaximumSavings
                    ? " from the route and live listings"
                    : $" because {StrategyResult.Label(strategy)} visits fewer worlds than the cheapest listings"
                : " where live listings are cheaper than the estimate";
            parts.Add((route > 0 ? " + " : " - ", false));
            parts.Add((Gil.Short(Math.Abs(route)), true));
            parts.Add((why, false));
        }

        parts.Add((" = ", false));
        parts.Add((Gil.Short(run), true));
        parts.Add((" this run.", false));

        // Drawn piece by piece so the figures stand out, wrapping at word gaps when narrow.
        var scale = ImGuiHelpers.GlobalScale;
        var first = true;
        foreach (var (text, figure) in parts)
        {
            foreach (var word in figure ? [text] : text.Split(' ').Select((w, i) => i == 0 ? w : " " + w).Where(w => w.Length > 0))
            {
                if (!first)
                {
                    ImGui.SameLine(0, 0);
                    if (ImGui.GetContentRegionAvail().X < ImGui.CalcTextSize(word).X)
                    {
                        ImGui.NewLine();
                    }
                }

                ImGui.TextColored(figure ? Theme.Text : Theme.Faint, word);
                first = false;
            }
        }

        ImGui.SameLine(0, 6 * scale);
        // The game font has no ⓘ, so it drew as a stray glyph (DalamudQA on PR 46): the icon font's info circle instead.
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.TextColored(Theme.Faint, FontAwesomeIcon.InfoCircle.ToIconString());
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("The project estimate (also on its card and in Furnishings) prices every missing piece at the cheapest price EstateKeeper knows for it. "
                + "This run leaves out the pieces you excluded, and its route can cost more: Balanced and Fastest visit fewer worlds, and Shop in and the price age limit can rule out the cheapest listings. "
                + "The route also prices from live listings, so some pieces with no price in the estimate may be in the run. Unresolved pieces have no price and are in neither figure.");
        }
    }

    /// <summary>
    /// Where the missing pieces come from: what the run buys, then what it doesn't (each piece in exactly one row),
    /// with retrieval apart because those pieces already count as owned. Folds to a one-line summary.
    /// </summary>
    private void DrawAcquisitionBreakdown(DecorProject? project, ShoppingPlanner.View view)
    {
        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;
        var lines = RunLines(project, view);
        var b = ProjectBreakdown.Of(lines.Select(l => (l.Line, l.LeftOut)));
        if (b.Missing == 0 && b.ToRetrieve.Pieces == 0)
        {
            return;
        }

        var plan = view.Run;
        var marketPieces = plan.Market.Sum(m => m.Items.Sum(i => i.Quantity));
        var merchantPieces = plan.Merchants.Stops.Sum(st => st.Items.Sum(i => i.Quantity));
        var exchangePieces = plan.Exchanges.Stops.Sum(st => st.Items.Sum(i => i.Quantity));

        // Exchange pieces sit in the lines' special currency part: the run buys them, so they move to Included.
        var specialLeft = Math.Max(0, b.SpecialCurrency.Pieces - exchangePieces);

        // The route can buy pieces the item lines left unpriced (it looks at live listings) or leave some out. Those
        // come off Unresolved, or show as their own row, so the rows still add up to what's missing.
        // Pieces whose merchant the run can't travel to are counted apart, so they're named (DalamudQA on PR 112).
        var cantReach = plan.Merchants.Unreachable.Sum(i => i.Quantity);
        var difference = view.Pieces + cantReach - b.Buyable - (b.SpecialCurrency.Pieces - specialLeft);
        var unresolved = b.Unresolved.Pieces;
        var notPlaced = 0;
        var extra = 0;
        if (difference > 0)
        {
            var taken = Math.Min(difference, unresolved);
            unresolved -= taken;
            extra = difference - taken;
        }
        else
        {
            notPlaced = -difference;
        }

        var notIncluded = b.Craft.Pieces + specialLeft + b.Manual.Pieces + b.LeftOut.Pieces + unresolved + notPlaced + cantReach;
        var open = config.ShoppingBreakdownExpanded;
        var title = $"Where the {b.Missing:N0} missing pieces come from";
        if (FoldLabel("acquisition-breakdown", title, open))
        {
            open = config.ShoppingBreakdownExpanded = !open;
            plugin.SaveConfiguration();
        }

        ImGui.SameLine(0, 10 * scale);
        var compact = $"{view.Pieces:N0} in the run · {notIncluded:N0} not";
        ImGui.TextColored(Theme.Faint, compact);
        if (b.ToRetrieve.Pieces > 0)
        {
            ImGui.SameLine(0, 0);
            ImGui.TextColored(Theme.Caution, $" · {b.ToRetrieve.Pieces:N0} owned to retrieve");
        }

        if (!open)
        {
            ImGuiHelpers.ScaledDummy(2f);
            return;
        }

        var font = ImGui.GetFontSize();
        const ImGuiTableFlags Flags = ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.PadOuterX | ImGuiTableFlags.NoSavedSettings;
        // Too narrow for a details column: the details and the link go under each row (DalamudQA on PR 113).
        var stacked = ImGui.GetContentRegionAvail().X < font * 32f;
        void Section(string id, string heading, Action rows)
        {
            ImGuiHelpers.ScaledDummy(2f);
            Widgets.WrappedText(Theme.Faint, heading.ToUpperInvariant());
            if (stacked)
            {
                using (ImRaii.PushId(id))
                {
                    rows();
                }

                return;
            }

            using var table = ImRaii.Table(id, 3, Flags);
            if (!table)
            {
                return;
            }

            ImGui.TableSetupColumn("What", ImGuiTableColumnFlags.WidthFixed, font * 9.5f);
            ImGui.TableSetupColumn("Pieces", ImGuiTableColumnFlags.WidthFixed, font * 4f);
            ImGui.TableSetupColumn("Detail", ImGuiTableColumnFlags.WidthStretch);
            rows();
        }

        string? toOpen = null;
        void Row(string what, int pieces, string detail, Vector4 colour, string? action = null, string? popup = null, bool strong = false)
        {
            if (stacked)
            {
                ImGui.Separator();
            }
            else
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
            }

            ImGui.TextColored(strong ? Theme.Text : colour, what);
            if (stacked)
            {
                ImGui.SameLine();
            }
            else
            {
                ImGui.TableNextColumn();
            }

            RightAlign($"{pieces:N0}", strong ? Theme.Text : colour == Theme.Caution ? Theme.Caution : Theme.Text);
            if (!stacked)
            {
                ImGui.TableNextColumn();
            }

            ImGui.PushTextWrapPos(0);
            ImGui.TextColored(Theme.Faint, detail);
            ImGui.PopTextWrapPos();
            if (action is not null && popup is not null)
            {
                if (!stacked)
                {
                    var width = ImGui.CalcTextSize(action).X;
                    ImGui.SameLine();
                    var room = ImGui.GetContentRegionAvail().X;
                    if (room > width)
                    {
                        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + room - width);
                    }
                    else
                    {
                        // Under a long detail, rather than cut off at the edge.
                        ImGui.NewLine();
                    }
                }

                if (Widgets.LinkText(action))
                {
                    if (popup == BreakdownMaterials)
                    {
                        // Materials live at the bottom of Furnishings: switch there with the fold open.
                        materialsOpen.Add(CraftedMaterials);
                        config.DecorProjectView = 0;
                        plugin.SaveConfiguration();
                    }
                    else
                    {
                        // Opened after the table, where the popups are drawn (a table scopes ids).
                        toOpen = popup;
                    }
                }
            }
        }

        static string Items(int n) => $"{n:N0} item{(n == 1 ? string.Empty : "s")}";
        var marketItems = plan.Market.SelectMany(m => m.Items).Select(i => i.ItemId).Distinct().Count();
        var merchantItems = plan.Merchants.Stops.SelectMany(st => st.Items).Select(i => i.ItemId).Distinct().Count();
        var merchants = plan.Merchants.Stops.Select(st => (st.Vendor.Vendor.Name, st.Vendor.Vendor.Place)).Distinct().Count();
        Section("##breakdown-in", Features.AutomaticShopping ? "Included in the shopping run · bought for you" : "Included in the shopping run", () =>
        {
            Row("Market board", marketPieces, $"{Items(marketItems)} · {plan.Market.Count} world{(plan.Market.Count == 1 ? string.Empty : "s")}", Theme.Text);
            Row("Merchants", merchantPieces, $"{Items(merchantItems)} · {merchants} merchant{(merchants == 1 ? string.Empty : "s")}", Theme.Text);
            if (exchangePieces > 0)
            {
                var exchangeItems = plan.Exchanges.Stops.SelectMany(st => st.Items).Select(i => i.ItemId).Distinct().Count();
                Row("Exchanges", exchangePieces, $"{Items(exchangeItems)} · {string.Join(", ", plan.CurrencyCosts.Select(c => $"{c.Value:N0} {c.Key}"))}", Theme.Text);
            }

            Row("In the run", view.Pieces, extra > 0 ? $"{Items(view.Items)} · {extra:N0} extra from listing sizes" : Items(view.Items), Theme.Text, strong: true);
        });

        if (notIncluded > 0)
        {
            Section("##breakdown-out", "Not included in the shopping run · get these yourself", () =>
            {
                if (b.Craft.Pieces > 0)
                {
                    Row("Crafting", b.Craft.Pieces, $"{Items(b.Craft.Items)}, not sold on the market", Theme.Muted, "View materials", BreakdownMaterials);
                }

                if (specialLeft > 0)
                {
                    Row("Special currency", specialLeft, $"{Items(b.SpecialCurrency.Items)} · scrips, tokens and the like", Theme.Muted, "View sources", BreakdownSpecial);
                }

                if (b.Manual.Pieces > 0)
                {
                    Row("By hand", b.Manual.Pieces, $"{Items(b.Manual.Items)} you chose to get yourself", Theme.Muted, "View items", BreakdownManual);
                }

                if (b.LeftOut.Pieces > 0)
                {
                    Row("Excluded", b.LeftOut.Pieces, $"{Items(b.LeftOut.Items)} left out of shopping", Theme.Muted, "Manage exclusions", BreakdownExcluded);
                }

                // A retry plans only what the last run missed, so the rest isn't unresolved: it's out of this retry on
                // purpose (DalamudQA on PR 31: "Unresolved 2" with one item being retried).
                // Items outside the retry aren't priced either, so they can sit in Unresolved too (DalamudQA on PR 46).
                var notRetried = Math.Min(view.NotRetried, notPlaced + unresolved);
                if (notRetried > 0)
                {
                    Row("Not in this retry", notRetried, "items the last run didn't miss", Theme.Muted);
                    var fromPlaced = Math.Min(notRetried, notPlaced);
                    notPlaced -= fromPlaced;
                    unresolved -= notRetried - fromPlaced;
                }

                // One Unresolved row: items with no usable price or source, plus pieces this route couldn't place or reach.
                if (unresolved + notPlaced + cantReach > 0)
                {
                    // Pieces whose only prices are too old say so, in the same words as the popup and the stops
                    // (open live checks recheck: one item had three wordings).
                    var oldLines = Math.Min(unresolved, lines
                        .Where(l => !l.LeftOut && l.Line.Unresolved is { Reason: UnresolvedReason.Unpriced } && view.SkippedOld.ContainsKey(l.Item.ItemId))
                        .Sum(l => l.Line.Unresolved!.Quantity));
                    var oldGaps = Math.Min(notPlaced, (view.Route?.Gaps ?? []).Where(g => view.SkippedOld.ContainsKey(g.ItemId)).Sum(g => g.Short));
                    var why = new List<string>();
                    if (oldLines + oldGaps > 0)
                    {
                        why.Add($"{oldLines + oldGaps:N0} with only prices too old to use");
                    }

                    // Merchants who won't sell to this character yet (DalamudQA on PR 109).
                    var locked = Math.Min(unresolved - oldLines, lines
                        .Where(l => !l.LeftOut && l.Line.Unresolved is { Reason: UnresolvedReason.NoSource } && plugin.Sources.MerchantLockedBy(l.Item.ItemId) is not null)
                        .Sum(l => l.Line.Unresolved!.Quantity));
                    if (locked > 0)
                    {
                        why.Add($"{locked:N0} whose merchant won't sell to you yet");
                    }

                    if (cantReach > 0)
                    {
                        why.Add($"{cantReach:N0} at a merchant out of reach");
                    }

                    if (unresolved - oldLines - locked > 0)
                    {
                        why.Add($"{unresolved - oldLines - locked:N0} with no usable price or source");
                    }

                    if (notPlaced - oldGaps > 0)
                    {
                        why.Add($"{notPlaced - oldGaps:N0} with no usable listings");
                    }

                    Row("Unresolved", unresolved + notPlaced + cantReach, string.Join(" · ", why), Theme.Caution, "Review items", BreakdownUnresolved);
                }
            });
        }

        if (b.ToRetrieve.Pieces > 0)
        {
            var retainers = view.CollectAll.Select(c => c.RetainerId).Distinct().Count();
            var where = retainers > 0 ? $" · {retainers} retainer{(retainers == 1 ? string.Empty : "s")}" : string.Empty;
            ImGui.TextColored(Theme.Caution, $"{b.ToRetrieve.Pieces:N0} owned pieces to retrieve · {b.ToRetrieve.Items:N0} item{(b.ToRetrieve.Items == 1 ? string.Empty : "s")}{where}");
            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, plugin.Configuration.ShoppingCollectFromRetainers && Features.AutomaticShopping
                ? "They already count as owned. The run collects them first; see Retrieve before shopping below."
                : "They already count as owned. Use Collect now under Retrieve before shopping below.");
        }

        if (toOpen is not null)
        {
            ImGui.OpenPopup(toOpen);
        }

        DrawBreakdownPopups(lines, view);
        ImGuiHelpers.ScaledDummy(2f);
    }

    /// <summary>The breakdown's lists: special currency sources, by-hand items, exclusions to manage, unresolved items.</summary>
    private void DrawBreakdownPopups(List<(WishlistItem Item, AcquisitionLine Line, bool LeftOut, DecorProject? List)> lines, ShoppingPlanner.View view)
    {
        static int Of(AcquisitionLine line, SourceKind kind) => line.Lines.Where(l => l.Kind == kind).Sum(l => l.Quantity);
        void List(string id, string heading, IEnumerable<(string Name, int Pieces, string Note)> rows)
        {
            ImGui.SetNextWindowSizeConstraints(new Vector2(320, 0) * ImGuiHelpers.GlobalScale, new Vector2(620, 420) * ImGuiHelpers.GlobalScale);
            using var popup = ImRaii.Popup(id);
            if (!popup)
            {
                return;
            }

            // Wrapped inside the popup's own width, so a long heading or note can't run off the window (Phase 7 recheck).
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + (420 * ImGuiHelpers.GlobalScale));
            ImGui.TextColored(Theme.Muted, heading);
            ImGuiHelpers.ScaledDummy(2f);
            foreach (var (name, pieces, note) in rows)
            {
                ImGui.TextColored(Theme.Text, $"{pieces:N0}× {name}");
                if (note.Length > 0)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(Theme.Faint, note);
                }
            }

            ImGui.PopTextWrapPos();
        }

        List(BreakdownSpecial, "Sold for scrips, tokens or other currencies. Runs don't buy these.", lines
            .Where(l => !l.LeftOut && Of(l.Line, SourceKind.SpecialCurrency) > 0)
            .Select(l => (l.Item.Name, Of(l.Line, SourceKind.SpecialCurrency), plugin.Sources.SpecialCost(l.Item.ItemId) is { } cost
                ? $"{cost}{(plugin.Sources.SpecialVendors(l.Item.ItemId) is { Count: > 0 } v ? $" · {v[0].Label}" : string.Empty)}"
                : string.Empty)));

        List(BreakdownManual, "You chose to get these yourself.", lines
            .Where(l => !l.LeftOut && Of(l.Line, SourceKind.Manual) > 0)
            .Select(l => (l.Item.Name, Of(l.Line, SourceKind.Manual), string.Empty)));

        // Every piece the Unresolved row counts: the lines with no usable price, then the pieces the route couldn't
        // place (Phase 7 recheck: the row said 2, the list showed 1). An old price says so, as the stops do.
        var unresolvedRows = lines
            .Where(l => !l.LeftOut && l.Line.Unresolved is { Reason: not UnresolvedReason.Excluded })
            .Select(l => (Name: l.Item.Name, Pieces: l.Line.Unresolved!.Quantity, Note: l.Line.Unresolved.Reason switch
            {
                UnresolvedReason.Unpriced => view.SkippedOld.ContainsKey(l.Item.ItemId) ? "only prices too old to use" : plugin.Prices.CouldntFetch(l.Item.ItemId) ? "couldn't fetch prices" : "no price yet",
                UnresolvedReason.OnlyLargerStacks => "only larger stacks listed",
                UnresolvedReason.NotEnoughListings => "not enough listings",
                UnresolvedReason.SourceOff => "only crafted or bought with special currency, which is turned off",
                _ => plugin.Sources.MerchantLockedBy(l.Item.ItemId) is { } needed ? $"its merchant needs {needed.Needs}" : "not sold anywhere",
            }))
            .ToList();
        var listed = unresolvedRows.Select(r => r.Name).ToHashSet(StringComparer.Ordinal);
        unresolvedRows.AddRange((view.Route?.Gaps ?? [])
            .Where(g => g.Short > 0 && !listed.Contains(g.Name))
            .Select(g => (g.Name, g.Short, g.OnlyLargerStacks ? "only larger stacks listed" : view.SkippedOld.ContainsKey(g.ItemId) ? "only prices too old to use" : "no usable listings")));
        var unreachable = view.Run.Merchants.Unreachable;
        var waiting = unresolvedRows.Count(r => r.Note.StartsWith("its merchant needs ", StringComparison.Ordinal));

        // Only advice that helps something in the list: neither prices nor worlds help a piece that waits on a quest or
        // an achievement (DalamudQA on PR 110 and PR 112).
        var advice = new List<string> { "Why these pieces aren't in the plan." };
        if (unresolvedRows.Count > waiting)
        {
            advice.Add(waiting + unreachable.Count == 0
                ? "Refresh prices, widen Shop in, or allow larger stacks in More preferences."
                : "If a price or listing is the problem, refresh prices, widen Shop in, or allow larger stacks in More preferences.");
        }

        if (waiting > 0)
        {
            advice.Add("If a merchant needs something, do that first, or get the piece another way.");
        }

        if (unreachable.Count > 0)
        {
            advice.Add("If EstateKeeper can't travel to a merchant, go there yourself.");
        }

        unresolvedRows.AddRange(unreachable.Select(i => (i.Name, i.Quantity, "EstateKeeper can't travel to its merchant")));
        List(BreakdownUnresolved, string.Join(" ", advice), unresolvedRows);

        // Exclusions: untick to shop for it again, as the tick boxes in the stops do.
        ImGui.SetNextWindowSizeConstraints(new Vector2(320, 0) * ImGuiHelpers.GlobalScale, new Vector2(620, 420) * ImGuiHelpers.GlobalScale);
        using var exclusions = ImRaii.Popup(BreakdownExcluded);
        if (!exclusions)
        {
            return;
        }

        ImGui.TextColored(Theme.Muted, "Left out of shopping. Tick an item to shop for it again.");
        ImGuiHelpers.ScaledDummy(2f);
        foreach (var l in lines.Where(l => l.LeftOut && l.Line.Availability.Missing > 0))
        {
            var included = false;
            if (ImGui.Checkbox($"{l.Line.Availability.Missing:N0}× {l.Item.Name}##exclude-{l.Item.Id}", ref included) && included)
            {
                ChangeRun(l.List, (o, _) => o.SkippedItems.Remove(l.Item.ItemId));
            }
        }

        foreach (var l in lines.Where(l => !l.LeftOut && l.Line.Unresolved is { Reason: UnresolvedReason.Excluded }))
        {
            ImGui.TextColored(Theme.Faint, $"{l.Line.Unresolved!.Quantity:N0}× {l.Item.Name} · excluded in its item choices");
        }
    }

    /// <summary>One or two sentences on what each lighter strategy trades, from the three plans.</summary>
    private void DrawStrategyTradeoffs(ShoppingPlanner.View view)
    {
        if (view.Comparison is not { } comparison || comparison.Results.Count < 3)
        {
            return;
        }

        var max = comparison.Of(RouteStrategy.MaximumSavings);
        var balanced = comparison.Of(RouteStrategy.Balanced);
        var fastest = comparison.Of(RouteStrategy.Fastest);
        ImGui.PushTextWrapPos();
        ImGui.TextColored(Theme.Muted, StrategyTradeoff.Describe(balanced, max));
        ImGui.TextColored(Theme.Muted, StrategyTradeoff.Describe(fastest, balanced));
        ImGui.PopTextWrapPos();
    }
}
