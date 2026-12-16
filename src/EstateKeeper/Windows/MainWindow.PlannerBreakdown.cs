using System.Numerics;
using Dalamud.Bindings.ImGui;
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
        var label = run.Running ? "Stop run" : "Review Shopping Run";
        var width = ImGui.CalcTextSize(label).X + (style.FramePadding.X * 2) + (8 * ImGuiHelpers.GlobalScale);
        ImGui.SetCursorScreenPos(new Vector2(right - width, y));
        if (run.Running)
        {
            if (ImGui.Button($"{label}##header-stop", new Vector2(width, 0)))
            {
                run.Stop();
            }

            return;
        }

        var plan = view.Run;
        var buys = plan.Merchants.Stops.Count > 0 || plan.Market.Count > 0
            || (plugin.Configuration.ShoppingCollectFromRetainers && view.Collect.Count > 0);
        var automatic = Features.AutomaticShopping;
        using (ImRaii.Disabled(!automatic || !buys || view.Planning))
        {
            if (Widgets.PrimaryButton($"{label}##header-review", new Vector2(width, 0)))
            {
                plugin.ShowShoppingPlan();
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip(!automatic ? "Automatic shopping (beta) is off. Turn it on in Settings > Decorate, or shop by hand with the stops below."
                : view.Planning ? "Still working out the route."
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

    /// <summary>"305 pieces to buy · 118 items   6.94M gil with tax   1.10M saved against Adamantoise   11 worlds · 2 transfers".</summary>
    private void DrawPlannerSummary(DecorProject? project, ShoppingPlanner.View view)
    {
        var plan = view.Run;
        var scale = ImGuiHelpers.GlobalScale;
        var gap = 18 * scale;
        void Next(string text)
        {
            ImGui.SameLine(0, gap);
            if (ImGui.GetContentRegionAvail().X < ImGui.CalcTextSize(text).X)
            {
                ImGui.NewLine();
            }
        }

        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(Theme.Text, $"{view.Pieces:N0}");
        }

        var baseline = ImGui.GetItemRectMax().Y - ImGui.GetTextLineHeight() - (2 * scale);
        ImGui.SameLine(0, 5 * scale);
        ImGui.SetCursorScreenPos(new Vector2(ImGui.GetCursorScreenPos().X, baseline));
        ImGui.TextColored(Theme.Muted, $"piece{(view.Pieces == 1 ? string.Empty : "s")} to buy · {view.Items:N0} item{(view.Items == 1 ? string.Empty : "s")}");
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("What the run buys: market board and merchant pieces. Items are counted once, even when they're bought in more than one place.");
        }

        var gil = view.Planning ? "Working out the route" : $"{Gil.Short(plan.Total)} gil with tax";
        Next(gil);
        ImGui.TextColored(view.Planning ? Theme.Faint : Theme.Text, gil);
        if (!view.Planning && ImGui.IsItemHovered())
        {
            Widgets.Tooltip($"{plan.Total:N0} gil: what the run is expected to spend, the 5% market tax included. The project's own estimate also counts pieces this run doesn't buy.");
        }

        var result = view.Comparison?.Of(view.Preferences.Strategy);
        if (result is { Savings: { } saved, SavingsItems: > 0 } && view.Comparison is { } comparison)
        {
            var whole = result.SavingsItems >= comparison.Items;
            var text = $"{Gil.Short(saved)} saved against {view.Home}" + (whole ? string.Empty : $" on {result.SavingsItems} of {comparison.Items} items");
            Next(text);
            ImGui.TextColored(Theme.Entry, text);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip((whole ? "Counted on every item in the run. " : $"Counted only on the {result.SavingsItems} items your home world has fresh, complete prices for. ")
                    + "Savings compare buying the same pieces on your home world.");
            }
        }

        var merchants = plan.Merchants.Stops.Select(st => (st.Vendor.Vendor.Name, st.Vendor.Vendor.Place)).Distinct().Count();
        var transfers = view.Route?.Transfers ?? 0;
        var travel = new List<string>();
        if (plan.Market.Count > 0)
        {
            travel.Add($"{plan.Market.Count} world{(plan.Market.Count == 1 ? string.Empty : "s")}");
            travel.Add($"{transfers} transfer{(transfers == 1 ? string.Empty : "s")}");
        }

        if (merchants > 0)
        {
            travel.Add($"{merchants} merchant{(merchants == 1 ? string.Empty : "s")}");
        }

        if (travel.Count > 0)
        {
            var where = string.Join(" · ", travel);
            Next(where);
            ImGui.TextColored(Theme.Muted, where);
        }

        ImGuiHelpers.ScaledDummy(2f);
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

        // The route can buy pieces the item lines left unpriced (it looks at live listings) or leave some out. Those
        // come off Unresolved, or show as their own row, so the rows still add up to what's missing.
        var difference = view.Pieces - b.Buyable;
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

        var notIncluded = b.Craft.Pieces + b.SpecialCurrency.Pieces + b.Manual.Pieces + b.LeftOut.Pieces + unresolved + notPlaced;
        var open = config.ShoppingBreakdownOpen;
        var title = $"Where the {b.Missing:N0} missing pieces come from";
        if (FoldLabel("acquisition-breakdown", title, open))
        {
            open = config.ShoppingBreakdownOpen = !open;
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
        void Section(string id, string heading, Action rows)
        {
            Widgets.Eyebrow(heading);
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
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextColored(strong ? Theme.Text : colour, what);
            ImGui.TableNextColumn();
            RightAlign($"{pieces:N0}", strong ? Theme.Text : colour == Theme.Caution ? Theme.Caution : Theme.Text);
            ImGui.TableNextColumn();
            ImGui.TextColored(Theme.Faint, detail);
            if (action is not null && popup is not null)
            {
                var width = ImGui.CalcTextSize(action).X;
                ImGui.SameLine();
                var room = ImGui.GetContentRegionAvail().X;
                if (room > width)
                {
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + room - width);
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

                if (b.SpecialCurrency.Pieces > 0)
                {
                    Row("Special currency", b.SpecialCurrency.Pieces, $"{Items(b.SpecialCurrency.Items)} · scrips, tokens and the like", Theme.Muted, "View sources", BreakdownSpecial);
                }

                if (b.Manual.Pieces > 0)
                {
                    Row("By hand", b.Manual.Pieces, $"{Items(b.Manual.Items)} you chose to get yourself", Theme.Muted, "View items", BreakdownManual);
                }

                if (b.LeftOut.Pieces > 0)
                {
                    Row("Excluded", b.LeftOut.Pieces, $"{Items(b.LeftOut.Items)} left out of shopping", Theme.Muted, "Manage exclusions", BreakdownExcluded);
                }

                // One Unresolved row: items with no usable price or source, plus pieces this route couldn't place.
                if (unresolved + notPlaced > 0)
                {
                    var why = new List<string>();
                    if (unresolved > 0)
                    {
                        why.Add($"{unresolved:N0} with no usable price or source");
                    }

                    if (notPlaced > 0)
                    {
                        why.Add($"{notPlaced:N0} the route couldn't place (not enough listings)");
                    }

                    Row("Unresolved", unresolved + notPlaced, string.Join(" · ", why), Theme.Caution, unresolved > 0 ? "Review items" : null, unresolved > 0 ? BreakdownUnresolved : null);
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

        DrawBreakdownPopups(lines);
        ImGuiHelpers.ScaledDummy(2f);
    }

    /// <summary>The breakdown's lists: special currency sources, by-hand items, exclusions to manage, unresolved items.</summary>
    private void DrawBreakdownPopups(List<(WishlistItem Item, AcquisitionLine Line, bool LeftOut, DecorProject? List)> lines)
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
        }

        List(BreakdownSpecial, "Sold for scrips, tokens or other currencies. Runs don't buy these.", lines
            .Where(l => !l.LeftOut && Of(l.Line, SourceKind.SpecialCurrency) > 0)
            .Select(l => (l.Item.Name, Of(l.Line, SourceKind.SpecialCurrency), plugin.Sources.SpecialCost(l.Item.ItemId) is { } cost
                ? $"{cost}{(plugin.Sources.SpecialVendors(l.Item.ItemId) is { Count: > 0 } v ? $" · {v[0].Label}" : string.Empty)}"
                : string.Empty)));

        List(BreakdownManual, "You chose to get these yourself.", lines
            .Where(l => !l.LeftOut && Of(l.Line, SourceKind.Manual) > 0)
            .Select(l => (l.Item.Name, Of(l.Line, SourceKind.Manual), string.Empty)));

        List(BreakdownUnresolved, "No usable price or source yet. Refresh prices, widen Shop in, or allow larger stacks in More preferences.", lines
            .Where(l => !l.LeftOut && l.Line.Unresolved is { Reason: not UnresolvedReason.Excluded })
            .Select(l => (l.Item.Name, l.Line.Unresolved!.Quantity, l.Line.Unresolved.Reason switch
            {
                UnresolvedReason.Unpriced => "no price yet",
                UnresolvedReason.OnlyLargerStacks => "only larger stacks listed",
                UnresolvedReason.NotEnoughListings => "not enough listings",
                _ => "no known source",
            })));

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
