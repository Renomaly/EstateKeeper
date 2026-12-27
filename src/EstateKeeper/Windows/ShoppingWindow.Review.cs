using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Windows;

/// <summary>
/// The review before a run (plan Phase 4; Renomaly approved its Daylight mock-up, 2026-12-23): where it goes, the most
/// it may spend, which it enforces, and a tick before Start.
/// </summary>
internal sealed partial class ShoppingWindow
{
    // The run the player ticked the box for.
    private string confirmedStamp = string.Empty;

    /// <summary>A project's run before it starts, handed over by the Decorate tab's Shopping Planner.</summary>
    internal sealed record Preview(ShoppingRun.RunPlan Plan, string ProjectName, ShoppingPlanner.View View, bool CanStart, Action Start)
    {
        /// <summary>Gets a line per list when the run shops for several (plan Phase 7): name, pieces, gil; else null.</summary>
        public IReadOnlyList<(string Name, int Pieces, long Gil)>? For { get; init; }

        /// <summary>Gets the pieces the run collects from retainers before buying (plan Phase 7); empty when it doesn't.</summary>
        public IReadOnlyList<CollectNeed> Collect { get; init; } = [];

        /// <summary>Gets the action behind the planner's "Collect now": fetch the pieces without buying anything.</summary>
        public Action? CollectNow { get; init; }
    }

    private void DrawReview(Preview preview)
    {
        var view = preview.View;
        var auth = plugin.Planner.Authorise(view);
        var gil = InventoryGil();
        var refused = gil is { } have ? auth.RefuseStart(have) : null;
        var continuing = plugin.Planner.ContinuationFor(view);

        // A continued run keeps the first run's limit and price ceilings. Going past either takes a tick of its
        // own here: one for the limit, one per item for a price, so agreeing to one never moves another
        // (Renomaly, 2026-12-15).
        var over = continuing is null ? [] : plugin.Planner.OverCeiling(view);
        var nothingLeft = continuing is not null && over.Count > 0 && preview.Collect.Count == 0 && !plugin.Planner.AnythingToBuy(view);
        var stamp = StampOf(preview, auth.Limit);
        var pieces = view.Pieces > 0 || preview.Collect.Count == 0 ? Pieces(view.Pieces) : $"{Pieces(preview.Collect.Sum(c => c.Quantity))} to retrieve";
        DrawHeader(Features.AutomaticShopping && preview.CanStart ? "Ready to shop" : "Before you shop", $"{preview.ProjectName}, {pieces}", pieces);
        Rows(() =>
        {
            if (continuing is not null)
            {
                Quiet($"This continues the run that was interrupted {When(continuing.Ended, capital: false)}: only what it didn't buy, at fresh prices.");
                Gap(8);
            }
            else if (view.Retrying)
            {
                Quiet("Only the pieces the last run missed, at fresh prices.");
                Gap(8);
            }

            // The review keeps its own list; say so while the main window shows another (PR 31 QA suggestion).
            if (plugin.MainWindowOpen && plugin.Planner.ViewingOther(view.Key) is { } other)
            {
                Say(Theme.Attention, $"This is the plan for {preview.ProjectName}. The main window shows {other}.");
            }

            // With nothing planned there's no route and nothing to pay, only why (DalamudQA on PR 157).
            if (view is { Pieces: 0, Planning: false } && preview.Collect.Count == 0 && !preview.CanStart)
            {
                Say(Theme.Attention, "Nothing here can be bought right now.");
                foreach (var item in preview.Plan.NotBuyable)
                {
                    Quiet($"{item.Name}: {item.How}.");
                }

                foreach (var name in preview.Plan.Unpriced)
                {
                    Quiet($"{name}: no price found.");
                }

                return;
            }

            DrawTerms(preview, auth, continuing, gil, refused, out var needed, out var free);
            if (continuing is not null)
            {
                DrawRaises(view, auth, continuing, over);
            }

            DrawPlanRaises(view);
            DrawWarnings(preview, refused, needed, free);
            DrawTick(stamp);
            if (plugin.Shopping.Report is { Count: > 0 } report)
            {
                var last = plugin.Shopping.LastRecord;
                Gap(10);
                if (Widgets.LinkText($"The last run bought {last?.Bought ?? report.Sum(r => r.Bought)} of {last?.Wanted ?? report.Sum(r => r.Wanted)}: see its report"))
                {
                    ShowPlan = false;
                }
            }

            Gap(6);
        });

        var confirmed = confirmedStamp == stamp;
        frame.Foot(
            [new WindowFrame.Button("back", "Back to the plan", () =>
            {
                // Back to the plan this review is for, in the Shopping tab, whichever tab was open (restructure phase 5).
                IsOpen = false;
                var pinned = plugin.Planner.Pinned;
                plugin.Planner.Unpin();
                plugin.OpenReviewedPlan(pinned is { } pin ? pin.ProjectId : null, pinned is not null);
            })],
            [new WindowFrame.Button(
                "start",
                "Start shopping",
                () =>
                {
                    confirmedStamp = string.Empty;
                    preview.Start();
                },
                !Features.AutomaticShopping ? ShoppingAutomation.Off
                    : gil is null ? "Log in with your character first."
                    : plugin.Gathering.Going ? $"{Core.Gardening.GatherPage.Name} is gathering for a growing plan. Stop that first, or wait until it's done."
                    : refused is not null ? refused
                    : auth.Short.Count > 0 ? "The plan's spending limit doesn't cover this trip. Tick the box that raises it, or leave items out."
                    : auth.CarriedTooLittle ? "The first run's remaining limit doesn't cover these pieces. Tick the box that raises it, or leave items out."
                    : nothingLeft ? "Every piece is above its price ceiling and unticked, so there's nothing left to buy."
                    : !preview.CanStart ? "There's nothing to buy yet."
                    : !confirmed ? "Tick the box first."
                    : "Buys from merchants and exchanges first, then travels to each world and buys from its market board. It pauses by itself in combat or a duty, and you can stop it at any time.",
                FontAwesomeIcon.Play,
                Main: true,
                On: Features.AutomaticShopping && gil is not null && !plugin.Gathering.Going && confirmed && preview.CanStart && refused is null && !auth.CarriedTooLittle && auth.Short.Count == 0 && !nothingLeft)]);
    }

    /// <summary>Lists what the run does: its route, what it may spend, and where that leaves the player.</summary>
    private void DrawTerms(Preview preview, RunAuthorisation auth, ShoppingPlanner.Continuation? continuing, long? gil, string? refused, out int needed, out int? free)
    {
        var plan = preview.Plan;
        var view = preview.View;
        var prefs = view.Preferences;
        var (route, stops) = RouteOf(preview);
        Fact("Route", route, tip: stops, line: false);
        if (preview.For is { Count: > 1 } lists)
        {
            // A ticked list this run buys nothing for isn't named (DalamudQA recheck on PR 39).
            foreach (var list in lists.Where(l => l.Pieces > 0))
            {
                Fact($"For {list.Name}", list.Gil > 0 || plan.CurrencyCosts.Count == 0 ? $"{Pieces(list.Pieces)}, {Sum(list.Gil)}" : Pieces(list.Pieces));
            }
        }

        var collected = preview.Collect.Sum(c => c.Quantity);
        if (collected > 0)
        {
            var holders = preview.Collect.Select(c => c.RetainerId).Distinct().Count();
            Fact("Collected before buying", $"{Pieces(collected)} from {holders} retainer{(holders == 1 ? string.Empty : "s")}");
        }

        // The exchanges' currencies stand beside the gil, and alone when no gil is paid (DalamudQA rechecks of PRs 58 and 157).
        var currencies = plan.CurrencyCosts.Select(c => (c.Key, c.Value)).ToList();

        // What the limit covers (follow-up review, 2026-12-15): purchases, not the game's teleport fees.
        const string Covers = "Counts purchases with the 5% market tax. Teleport fees are paid on top and aren't included.";
        Fact("Expected total, with tax", Paid(auth.Estimate, currencies), tip: Covers);
        var tolerance = $"A listing may cost up to {prefs.TolerancePercent}% more than planned, compared before tax.\n{Covers}";
        if (continuing is null)
        {
            Fact("Most this run may spend", Paid(auth.Limit, currencies), note: prefs.TolerancePercent > 0 && auth.Limit > 0 ? $"+{prefs.TolerancePercent}%" : null, tip: tolerance);
        }
        else
        {
            Fact(
                "Spending limit",
                Paid(auth.Limit, currencies),
                auth.CarriedTooLittle ? Theme.Lost : auth.IsRaised ? Theme.Attention : null,
                auth.IsRaised ? $"raised by you from {Sum(continuing.Left)}" : $"left of the last run's {Sum(continuing.LastLimit)}",
                tolerance);
        }

        // What a growing plan's own limit leaves. The trip never spends more for it (approved mock-up, 2026-12-26).
        var plans = plugin.Planner.PlanCaps(view);
        foreach (var cap in plans)
        {
            Fact(
                plans.Count == 1 ? "Left for this plan" : $"Left for {cap.Cap.Name}",
                Sum(cap.Cap.Left),
                cap.Raised ? Theme.Attention : cap.Raise is null ? null : Theme.Lost,
                cap.Raised ? $"raised by you to {Sum(cap.Raise!.Value)} in all" : null,
                $"The spending limit of {cap.Cap.Name}, less what has been spent for it so far. This run stops buying for it before it's over.");
        }

        // In words, not only when pointed at: a run with a limit of 10 gil cost 79 (DalamudQA, 2026-12-23).
        var fees = plugin.Shopping.FeesFor(plan);
        if (fees.Trips > 0)
        {
            Fact(
                "Teleport fees, on top",
                fees.Gil is { } fee ? $"About {Sum(fee)}" : "Not known yet",
                tip: $"{fees.Trips} teleport{(fees.Trips == 1 ? string.Empty : "s")}, at the fees from where you are now. The spending limit doesn't include them. Trips to retainers and detours can add more.");
        }

        // A trip that pays no gil has nothing to leave (DalamudQA recheck of PR 157).
        if (auth.Limit > 0 || currencies.Count == 0 || refused is not null)
        {
            Fact(
                "Always left in your bags",
                Sum(prefs.KeepGil),
                refused is null ? null : Theme.Lost,
                gil is { } owned ? $"you have {Gil.Short(owned)}{Lettering.Coin}" : null,
                gil is { } all ? $"You have {all:N0} gil. The run always leaves {prefs.KeepGil:N0}." : "Your gil isn't known while you're logged out.");
        }

        (needed, free) = InventorySpace(plan);
        needed += collected;
        if (free is { } slots)
        {
            Fact("Bag slots", $"{needed:N0} needed, {slots:N0} free", needed > slots ? Theme.Attention : Theme.Good);
            Fact("When bags are full", plugin.Configuration.ShoppingUseRetainers ? "Hand pieces to retainers" : "Stop the run");
        }

        var travels = plan.Market.Any(m => !m.World.Equals(view.Home, StringComparison.OrdinalIgnoreCase));
        Fact("Afterwards", prefs.ReturnHome && travels && view.Home.Length > 0 ? $"Back to {view.Home}" : "Stay where the run ends");
        EndRows();
    }

    /// <summary>Gets the route in a few words, and stop by stop.</summary>
    private (string Words, string Stops) RouteOf(Preview preview)
    {
        var plan = preview.Plan;
        var view = preview.View;
        List<string> words = [];
        List<string> stops = [$"{Pieces(view.Pieces)} of {view.Items:N0} item{(view.Items == 1 ? string.Empty : "s")}"];
        void Sellers(IEnumerable<ShoppingRun.Merchant> sellers, string one, string many)
        {
            var all = sellers.Select(s => (s.Vendor.Name, s.Vendor.Place)).Distinct().ToList();
            if (all.Count > 0)
            {
                words.Add(all.Count == 1 ? all[0].Place : $"{all.Count} {many}");
                stops.Add($"{(all.Count == 1 ? one : many)[..1].ToUpperInvariant()}{(all.Count == 1 ? one : many)[1..]}: {string.Join(", ", all.Select(s => $"{s.Name} ({s.Place})"))}");
            }
        }

        Sellers(plan.Merchants.Stops.Select(s => s.Vendor), "merchant", "merchants");
        Sellers(plan.Exchanges.Stops.Select(s => s.Vendor), "exchange", "exchanges");
        var centres = plan.Market.GroupBy(m => m.DataCentre).ToList();
        for (var i = 0; i < centres.Count; i++)
        {
            var count = centres[i].Count();
            words.Add($"{count}{(i == 0 ? count == 1 ? " world" : " worlds" : string.Empty)} on {centres[i].Key}");
            stops.Add($"{centres[i].Key}: {string.Join(", ", centres[i].Select(m => m.World))}");
        }

        var transfers = view.Route?.Transfers ?? 0;
        if (transfers > 0)
        {
            stops.Add($"{transfers} data centre transfer{(transfers == 1 ? string.Empty : "s")}");
        }

        var prefs = view.Preferences;
        var scope = !ShoppingRun.CanChangeWorld ? "this world only" : prefs.Scope switch
        {
            TravelScope.HomeWorld => $"{view.Home} only",
            TravelScope.DataCentre => $"{plugin.Worlds.DataCenterOf(view.Home)} data centre",
            _ => view.Region.Replace('-', ' '),
        };
        stops.Add($"\n{StrategyResult.Label(prefs.Strategy)}, {scope}");
        return (words.Count > 0 ? string.Join(", ", words) : preview.Collect.Count > 0 ? "Your retainers" : "Nothing to buy", string.Join("\n", stops));
    }

    /// <summary>Asks for a tick to go past what the first run was allowed: its limit, and each piece's price ceiling.</summary>
    private void DrawRaises(ShoppingPlanner.View view, RunAuthorisation auth, ShoppingPlanner.Continuation continuing, IReadOnlyList<(uint ItemId, long Now, long Ceiling)> over)
    {
        if (auth.Estimate > continuing.Left)
        {
            var raised = plugin.Planner.LimitAccepted(view);
            Say(raised ? Theme.Attention : Theme.Lost, $"The first run left {continuing.Left:N0} gil of its limit. These pieces are now estimated at {auth.Estimate:N0} gil. Without the tick below this run can't start.");
            if (WrappedCheckbox("raise-limit", $"Raise this run's limit to {auth.Fresh:N0} gil", ref raised))
            {
                plugin.Planner.AcceptLimit(view, raised);
                confirmedStamp = string.Empty;
            }
        }

        if (over.Count == 0)
        {
            return;
        }

        var names = view.Run.Market.SelectMany(m => m.Items.Select(i => (ItemId: i.Key, i.Name)))
            .Concat(view.Run.Merchants.Stops.SelectMany(s => s.Items.Select(i => (i.ItemId, i.Name))))
            .GroupBy(n => n.ItemId).ToDictionary(g => g.Key, g => g.First().Name);
        Say(
            over.Any(o => !plugin.Planner.PriceAccepted(o.ItemId, o.Now)) ? Theme.Lost : Theme.Attention,
            $"{over.Count} item{(over.Count == 1 ? " costs" : "s cost")} more than the price ceiling first agreed to (both shown as you'd pay them, with tax). Tick the ones to buy at today's price. An unticked item is left out of this run and stays on your list.");
        foreach (var item in over)
        {
            var allowed = plugin.Planner.PriceAccepted(item.ItemId, item.Now);
            if (WrappedCheckbox($"over-{item.ItemId}", $"{names.GetValueOrDefault(item.ItemId, "Item")}, now {item.Now:N0}, ceiling {item.Ceiling:N0}", ref allowed))
            {
                plugin.Planner.AcceptPrice(item.ItemId, item.Now, allowed);
                confirmedStamp = string.Empty;
            }
        }
    }

    /// <summary>Asks before a trip takes a growing plan over its spending limit. Without the tick it can't start.</summary>
    private void DrawPlanRaises(ShoppingPlanner.View view)
    {
        foreach (var cap in plugin.Planner.PlanCaps(view).Where(c => c.Raise is not null))
        {
            var raised = cap.Raised;
            Say(raised ? Theme.Attention : Theme.Lost, $"These pieces cost about {Sum(cap.Part)} for {cap.Cap.Name}. That's more than its spending limit leaves.");
            var ticked = WrappedCheckbox($"raise-plan-{cap.Use.Id}", $"Raise the plan's limit to {cap.Raise:N0} gil", ref raised);
#if TEST_COMMANDS
            var asked = false;
            Qa.TestHook.Press("shopping-run.raise-plan", ref asked, raised ? "on" : null);
            (raised, ticked) = asked ? (!raised, true) : (raised, ticked);
#endif
            if (ticked)
            {
                plugin.Planner.AcceptPlanLimit(cap, raised);
                confirmedStamp = string.Empty;
            }
        }
    }

    private void DrawWarnings(Preview preview, string? refused, int needed, int? free)
    {
        if (refused is not null)
        {
            Say(Theme.Lost, $"{refused} Lower \"Keep\" in the plan, or leave items out.");
        }

        if (free is { } room && InventoryCapacityText(needed, room) is { } shortfall)
        {
            Say(
                Theme.Attention,
                plugin.Configuration.ShoppingUseRetainers
                    ? $"{shortfall} When your bags fill up, the run goes home and hands what it bought to your retainers, then carries on."
                    : $"{shortfall} The run stops when your inventory is full. Settings › Shopping › Retainers can have it hand purchases to your retainers instead.");
        }

        if (TooFew(preview.Plan.CurrencyNeeds, CurrencyHeld) is { } few)
        {
            Say(Theme.Attention, few);
        }

        if (preview.View.PricesFrom is { } from && DateTimeOffset.UtcNow - from > TimeSpan.FromHours(Math.Max(0.1, plugin.Configuration.PriceWarnHours)))
        {
            Say(Theme.Muted, "Some prices are over an hour old. The run checks every listing at the market board before paying.", FontAwesomeIcon.Clock);
        }

        var left = preview.Plan.Unpriced.Count + preview.Plan.NotBuyable.Count + preview.Plan.Merchants.Unreachable.Count;
        if (left > 0)
        {
            Say(Theme.Attention, $"{left} item{(left == 1 ? " isn't" : "s aren't")} in this run. The plan lists {(left == 1 ? "it" : "them")}.");
        }

        // With the beta off the reason shows as a line too, not only on hover (DalamudQA on PR 35).
        if (!Features.AutomaticShopping)
        {
            Say(Theme.Muted, ShoppingAutomation.Off, FontAwesomeIcon.InfoCircle);
        }
    }

    /// <summary>
    /// Asks for the tick that lets the run start. It belongs to the run that was read (Renomaly's review, 2026-12-15):
    /// what it buys, how many, where, in which order and at which planned price, what it collects and leaves out, and its
    /// terms. Anything that changes, also with the same spending limit, has to be confirmed again.
    /// </summary>
    private void DrawTick(string stamp)
    {
        Gap(7);
        var confirmed = confirmedStamp == stamp;
        var ticked = WrappedCheckbox("review-checked", "I've checked the route and the spending limit", ref confirmed);
#if TEST_COMMANDS
        var asked = false;
        Qa.TestHook.Press("shopping-run.checked", ref asked, confirmed ? "on" : null);
        if (asked)
        {
            confirmed = !confirmed;
            ticked = true;
        }

#endif
        if (ticked)
        {
            confirmedStamp = confirmed ? stamp : string.Empty;
        }

        // Under the box, so ticking it again moves nothing (DalamudQA on PR 96).
        Gap(2);
        if (!confirmed && confirmedStamp.Length > 0)
        {
            Quiet("The plan changed after you ticked the box. Check it and tick again.", Theme.Attention);
        }
        else
        {
            Quiet("Nothing is bought until you start.");
        }
    }

    // Everything the review states about the run that Start would begin, as one text to compare.
    private string StampOf(Preview preview, long limit)
    {
        var view = preview.View;
        var plan = preview.Plan;
        var buys = plan.Merchants.Stops.Concat(plan.Exchanges.Stops).SelectMany(s => s.Items.Select(i => new ReviewedLine($"merchant:{s.Vendor.ShopId}:{s.Vendor.Vendor.Label}", i.ItemId, i.Quantity, i.UnitPrice)))
            .Concat(plan.Market.SelectMany(m => m.Items.Select(i => new ReviewedLine($"{m.DataCentre}:{m.World}", i.ItemId, i.Quantity, i.Price))));
        var terms = new List<string>
        {
            $"bags:{plugin.Configuration.ShoppingUseRetainers}",
            $"continues:{plugin.Planner.ContinuationFor(view)?.RunId}",
            $"retry:{view.Retrying}",
            $"selection:{view.Key}",
        };
        terms.AddRange(plugin.Planner.PlanCaps(view).Where(c => c.Raise is not null).Select(c => $"plan:{c.Use.Id}:{c.Raise}:{c.Raised}"));
        terms.AddRange(plugin.Planner.OverCeiling(view).Select(o => $"price:{o.ItemId}:{o.Now}:{o.Ceiling}:{plugin.Planner.PriceAccepted(o.ItemId, o.Now)}"));
        if (preview.For is { } lists)
        {
            terms.AddRange(lists.Select(l => $"for:{l.Name}:{l.Pieces}:{l.Gil}"));
        }

        return ReviewStamp.Of(
            preview.ProjectName,
            limit,
            view.Preferences,
            buys,
            preview.Collect.Select(c => (c.RetainerId, c.ItemId, c.Quantity)),
            plugin.Planner.Declined(view).Select(d => d.ItemId),
            terms);
    }

    // A checkbox whose label wraps instead of being cut off at the window's edge; clicking the label ticks it too.
    private static bool WrappedCheckbox(string id, string label, ref bool value)
    {
        var room = ImGui.GetContentRegionAvail().X - ImGui.GetFrameHeight() - (9 * Scale);
        if (ImGui.CalcTextSize(label).X <= room)
        {
            return Widgets.Checkbox($"{label}##{id}", ref value);
        }

        var changed = Widgets.Checkbox($"##{id}", ref value);
        ImGui.SameLine(0, 0);
        ImGui.AlignTextToFramePadding();
        ImGui.TextWrapped(label);
        if (ImGui.IsItemClicked())
        {
            value = !value;
            changed = true;
        }

        return changed;
    }
}
