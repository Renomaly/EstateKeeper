using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// The Shopping page's plan (Renomaly approved the Daylight mock-ups, 2026-12-23): three routes to choose from, what the
/// trip may do, and its stops in the order a run takes them. "Review the run" at the foot opens the run's own window;
/// nothing is bought from here.
/// </summary>
internal sealed partial class MainWindow
{
    private const float WayPictureTall = 12;

    private static readonly RouteStrategy[] Ways = [RouteStrategy.MaximumSavings, RouteStrategy.Balanced, RouteStrategy.Fastest];

    private float WayTall => Theme.Display == DisplayOption.Minimal ? 77 : SmallPage ? 105 : 113;

    private void DrawShoppingPlan(List<SourceItems> sources, ShoppingPlanner.View view, string name)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var spacing = ImGui.GetStyle().ItemSpacing;
        var project = sources[0].Project;
        var trip = TripOf(sources, view);
        var foot = ImGui.GetWindowPos().Y + ImGui.GetWindowHeight() - (PageFootHeight * scale);

        // In a low window the routes scroll with the stops, so there's always room for a few of them.
        var low = foot - ImGui.GetCursorScreenPos().Y < (WayTall + 38 + 110) * scale;
        if (!low)
        {
            Head();
        }

        DrawScroll("##plan-stops", foot, () =>
        {
            if (low)
            {
                using var usual = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, spacing);
                Head();
            }

            DrawPlanNotices(view);
            DrawPlanStops(sources, trip);
            DrawPlanHints(view);
        });
        DrawPlanFoot(view, trip);

        void Head()
        {
            DrawWays(project, view, trip);
            DrawPlanChoices(project, name, view);
        }
    }

    /// <summary>
    /// The three routes as cards: what each costs, a dot for every world it visits with a ship wherever it changes data
    /// centre, and the same in words. A click plans the trip that way.
    /// </summary>
    private void DrawWays(DecorProject? project, ShoppingPlanner.View view, PlannedTrip? trip)
    {
        // While another plan is worked out the cards keep the last one's figures.
        var shown = view.Planning ? trip?.View : view;
        if (!view.Planning && view.Comparison is null)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var small = SmallPage;
        var gap = small ? 8f : 12f;
        var at = ImGui.GetCursorScreenPos();
        var wide = ((ImGui.GetContentRegionAvail().X / scale) - (gap * 2)) / 3;
        var size = new Vector2(wide, WayTall) * scale;
        var home = view.Home.Length > 0 ? plugin.Worlds.DataCenterOf(view.Home) : string.Empty;
        var start = view.Current.Length > 0 ? plugin.Worlds.DataCenterOf(view.Current) : home;
        for (var i = 0; i < Ways.Length; i++)
        {
            var way = Ways[i];
            var chosen = view.Preferences.Strategy == way;
            var result = shown?.Comparison?.Of(way);
            var min = at + new Vector2(i * (wide + gap) * scale, 0);
            ImGui.SetCursorScreenPos(min);
            var clicked = ImGui.InvisibleButton($"##way-{way}", size);
#if TEST_COMMANDS
            Qa.TestHook.Press($"plan.way.{way}", ref clicked, chosen ? "on" : null);
#endif
            if (clicked && !chosen)
            {
                ChangeRun(project, (o, d) => o.Strategy = way == d.Strategy ? null : way);
            }

            var hovered = ImGui.IsItemHovered();
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.Tooltip(AboutWay(way, view, shown));
            }

            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled(min, min + size, ImGui.GetColorU32(chosen ? Theme.Plain : hovered ? Theme.Surface2 : Theme.Surface), 13 * scale);
            Widgets.Outline(min, min + size, 13 * scale);
            DrawWay(new Lettering(draw, min), wide, way, chosen, result, shown, start);
        }

        ImGui.SetCursorScreenPos(at + new Vector2(0, size.Y));
    }

    private void DrawWay(Lettering pen, float wide, RouteStrategy way, bool chosen, StrategyResult? result, ShoppingPlanner.View? shown, string start)
    {
        var fonts = plugin.Fonts;
        var small = SmallPage;
        var plain = Theme.Display == DisplayOption.Minimal;
        var (left, top) = small ? (11f, plain ? 8f : 9f) : (15f, plain ? 8f : 11f);
        var room = wide - (left * 2);
        var ink = chosen ? Theme.OnAccent : Theme.Text;
        var quiet = chosen ? Theme.Surface : Theme.Muted;
        var name = StrategyResult.Label(way);
        if (small || pen.Width(fonts.Stat, name) > room)
        {
            name = name.Replace("Maximum", "Max", StringComparison.Ordinal);
        }

        const float Title = 22.5f, Note = 18.9f;
        var end = pen.Write(fonts.Stat, left, top, Title, ink, pen.Fit(fonts.Stat, name, room));
        const string best = "recommended";
        if (way == RouteStrategy.Balanced && !small && end + 10 + pen.Width(fonts.NoteStrong, best) <= left + room)
        {
            pen.Right(fonts.NoteStrong, left + room, top, Title, ink, best);
        }

        var y = top + Title + (plain ? 0 : 1);
        if (result is null || shown is null)
        {
            // No plan yet: the room stays, so nothing moves when it comes.
            pen.Write(fonts.Note, left, y, Note, quiet, pen.Fit(fonts.Note, "Working out the route", room));
            return;
        }

        var route = result.Plan;
        var (font, line) = small || plain ? (fonts.NoteStrong, Note) : (fonts.Strong, 21f);

        // What it pays at exchanges stands beside the gil, or alone when it pays none (DalamudQA rechecks of PR 157).
        var cost = CostOf(route, shown);
        var others = OtherCosts(shown.Run);
        var figure = Priced(pen, font, cost, null, room);
        var tiny = string.Join(", ", shown.Run.CurrencyNeeds.Select(n => $"{Figure(n.Cost)} {Core.Shopping.ExchangeCurrencies.Tiny(n.Currency)}"));
        var names = string.Join(", ", shown.Run.CurrencyNeeds.Select(n => Core.Shopping.ExchangeCurrencies.Tiny(n.Currency)).Distinct());
        var brief = Core.Housing.Gil.Short(cost) + Lettering.Coin;
        string[] costs = others.Length == 0 ? [figure]
            : cost == 0 ? [others, tiny]
            : [$"{figure}, {others}", $"{figure}, {tiny}", $"{brief}, {tiny}", $"{figure} + {names}", $"{brief} + {names}", figure];
        pen.Write(font, left, y, line, ink, pen.Fit(font, costs, room));
        y += line;
        if (!plain)
        {
            y += small ? 7 : 8;
            DrawBeads(pen, left, y + (WayPictureTall / 2), room, small, RouteLeg.Of(route.Stops.Select(s => s.DataCentre), start), chosen ? Theme.Middle : Theme.Muted);
            y += WayPictureTall + (small ? 5 : 6);
        }

        // A route that can't buy everything says so before anything else.
        var worlds = route.Worlds == 0 ? "Merchants only" : $"{route.Worlds} world{(route.Worlds == 1 ? string.Empty : "s")}";
        var transfers = route.Worlds == 0 || small ? string.Empty : route.Transfers == 0 ? ", no transfers" : $", {route.Transfers} transfer{(route.Transfers == 1 ? string.Empty : "s")}";
        if (result.LeftOut > 0)
        {
            var without = $"leaves out {result.LeftOut}";
            var caution = chosen ? Theme.OnAccent : Theme.Attention;
            var both = pen.Width(fonts.Note, $"{worlds}, ") + pen.Width(fonts.NoteStrong, without) <= room;
            pen.Write(fonts.NoteStrong, both ? pen.Write(fonts.Note, left, y, Note, quiet, $"{worlds}, ") : left, y, Note, caution, pen.Fit(fonts.NoteStrong, without, room));
        }
        else
        {
            pen.Write(fonts.Note, left, y, Note, quiet, pen.Width(fonts.Note, worlds + transfers) <= room ? worlds + transfers : pen.Fit(fonts.Note, worlds, room));
        }
    }

    // What a route costs with the merchants every route visits. What it moved to a merchant itself is in its own cost.
    private static long CostOf(RoutePlan route, ShoppingPlanner.View view) =>
        route.Cost + view.Run.Merchants.Total - (view.Route?.MerchantCost ?? 0);

    // "Costs 311 gil and 600 Allied Seals.", for a tooltip.
    private static string AllCosts(long gil, string others) => gil > 0 ? $"Costs {Figure(gil)} gil and {others}." : $"Costs {others}, and no gil.";

    // What a trip pays at the exchanges, which every route visits alike.
    private static string OtherCosts(ShoppingRun.RunPlan plan) =>
        string.Join(" and ", plan.CurrencyCosts.Select(c => $"{Figure(c.Value)} {c.Key}"));

    /// <summary>A dot for every world, with a ship where the route changes data centre. A long route's dots are smaller.</summary>
    private static void DrawBeads(Lettering pen, float x, float middle, float room, bool small, IReadOnlyList<RouteLeg> legs, Vector4 ink)
    {
        const float Ship = 12;
        var draw = ImGui.GetWindowDrawList();
        var scale = ImGuiHelpers.GlobalScale;
        var (dots, ships) = (legs.Sum(l => l.Worlds), legs.Count(l => l.Transfer));
        var end = x + room;
        ReadOnlySpan<(float Dot, float Gap)> sizes = [(7, 5), (6, 4), (5, 2), (4, 1.5f), (3, 1)];
        var (dot, gap) = sizes[^1];
        for (var i = small ? 2 : 0; i < sizes.Length; i++)
        {
            if ((dots * sizes[i].Dot) + (ships * Ship) + ((dots + ships - 1) * sizes[i].Gap) <= room)
            {
                (dot, gap) = sizes[i];
                break;
            }
        }

        foreach (var leg in legs)
        {
            if (leg.Transfer)
            {
                pen.Icon(FontAwesomeIcon.Ship, x + (Ship / 2), middle, Ship, ink);
                x += Ship + gap;
            }

            for (var i = 0; i < leg.Worlds && x + dot <= end + 0.5f; i++)
            {
                draw.AddCircleFilled(pen.At(x + (dot / 2), middle), dot / 2 * scale, ImGui.GetColorU32(ink), 16);
                x += dot + gap;
            }
        }
    }

    /// <summary>What a route is about, what it trades against the one before it, and what it saves against buying at home.</summary>
    private static string AboutWay(RouteStrategy way, ShoppingPlanner.View view, ShoppingPlanner.View? shown)
    {
        List<string> lines =
        [
            way switch
            {
                RouteStrategy.MaximumSavings => "The lowest total, however many worlds it takes.",
                RouteStrategy.Fastest => "The fewest data centre transfers, then the fewest worlds to travel to, without leaving pieces out.",
                _ => $"Adds a world only when it saves at least {Figure(view.Preferences.WorldThreshold)} gil, and a data centre transfer only for {Figure(view.Preferences.TransferThreshold)} gil.",
            },
        ];
        if (shown?.Comparison is not { Results.Count: >= 3 } all)
        {
            return lines[0];
        }

        if (OtherCosts(shown.Run) is { Length: > 0 } others)
        {
            lines.Add(AllCosts(CostOf(all.Of(way).Plan, shown), others));
        }

        if (way != RouteStrategy.MaximumSavings)
        {
            lines.Add(StrategyTradeoff.Describe(all.Of(way), all.Of(way == RouteStrategy.Balanced ? RouteStrategy.MaximumSavings : RouteStrategy.Balanced)));
        }

        var result = all.Of(way);
        if (result is { Savings: > 0 and var saved, SavingsItems: > 0 } && view.Home.Length > 0)
        {
            var some = result.SavingsItems < all.Items ? $", counting the {result.SavingsItems} of {all.Items} items with fresh prices there" : string.Empty;
            lines.Add($"{Figure(saved)} gil less than on {view.Home}{some}.");
        }

        if (result?.Plan.Worlds > 0 && Theme.Display != DisplayOption.Minimal)
        {
            lines.Add("A dot is a world to visit, and a ship is a data centre transfer.");
        }

        return string.Join('\n', lines);
    }

    /// <summary>Says how much of a currency is missing for a trip that can still buy a part, in the list and in its plan.</summary>
    internal static string ShortBy(long held, long cost, string currency) =>
        $"You're {Figure(cost - held)} {currency} short. The trip buys what your {Figure(held)} cover and reports the rest.";

    /// <summary>What the player should know before the stops: what the plan is for, and what stands in its way.</summary>
    private void DrawPlanNotices(ShoppingPlanner.View view)
    {
        var run = plugin.Shopping;

        // A retry or continued run waits with this list after its review is closed. Say so, with the way out.
        if (view.Retrying && !run.Running)
        {
            DrawNotice(
                plugin.Planner.ContinuationFor(view) is { } continuing
                    ? $"Continues the run that was interrupted {ShoppingWindow.When(continuing.Ended, capital: false)}: only what it didn't buy."
                    : "Only the pieces the last run missed.",
                Theme.Muted,
                "Plan the whole list instead",
                plugin.Planner.ClearRetry);
        }

        // The list says it too, but the plan is where the trip starts (DalamudQA on PR 182). A run spends as it goes.
        foreach (var need in run.Running ? [] : view.Run.CurrencyNeeds)
        {
            if (ShoppingWindow.CurrencyHeld(need.Currency) is { } held && held < need.Cost)
            {
                DrawNotice(ShortBy(held, need.Cost, need.Name), Theme.Attention);
            }
        }

        // Only when the trip has something to buy on a market board (DalamudQA recheck of PR 157).
        if (view.Run.NeedsBoard && plugin.Prices is { IsFetching: false, Status: { } prices } && view.PricesFrom is null)
        {
            DrawNotice(prices, Theme.Attention);
        }

        // How the last run ended shows only under the lists it served (PR 31 live check, 2026-12-18).
        if (run.Status is { } status && (run.Running || run.LastRecord is not { } last || ShoppingHistory.SourcesOf(last).Any(view.Lists.Contains)))
        {
            DrawNotice(status, Theme.Muted);
        }

        // Worlds a run found congested are left out for an hour (Renomaly, 2026-12-16). They can be tried sooner.
        var now = DateTimeOffset.UtcNow;
        foreach (var (world, at) in plugin.Planner.Congested.Current(now))
        {
            using var id = ImRaii.PushId(world);
            var again = Math.Max(1, (int)Math.Ceiling((CongestedWorlds.Hold - (now - at)).TotalMinutes));
            DrawNotice($"{world} was congested, so trips skip it for another {again} minute{(again == 1 ? string.Empty : "s")}.", Theme.Muted, "Try it now", () => plugin.Planner.TryAgain(world), !run.Running);
        }

        if (!run.Running && !Features.AutomaticShopping)
        {
            // Automatic shopping is an opt-in beta (Renomaly approved estatekeeper/shopping-beta-concept.png, 2026-12-16).
            DrawNotice("Automatic shopping is off, so you make this trip yourself.", Theme.Muted, "Turn it on", plugin.OpenShoppingSettings);
        }
    }

    /// <summary>What another plugin would add to the trip, under the stops.</summary>
    private void DrawPlanHints(ShoppingPlanner.View view)
    {
        ImGuiHelpers.ScaledDummy(9f);
        if (!ShoppingRun.CanChangeWorld && view.Pieces > 0)
        {
            DrawNotice("Lifestream isn't installed, so this plan only buys on the world you're on.", Theme.Muted);
        }

        if (!ShoppingRun.CanWalk && (view.Run.Merchants.Stops.Count > 0 || view.Run.Market.Count > 0))
        {
            DrawNotice(
                NavmeshWalker.StandInOff
                    ? $"MappingTheRealm is on, but doesn't walk for other plugins yet. Type {NavmeshWalker.StandInCommand} in chat and a run also walks to each merchant and market board. Without it you walk, and it carries on from there."
                    : "With vnavmesh or MappingTheRealm, a run also walks to each merchant and market board. Without it you walk, and it carries on from there.",
                Theme.Muted);
        }

        ImGuiHelpers.ScaledDummy(4f);
    }

    /// <summary>A quiet line on as many lines as it needs, and words after it that do something about it.</summary>
    private void DrawNotice(string text, Vector4 ink, string? words = null, Action? click = null, bool can = true)
    {
        const float Line = 18.9f, Link = 21;
        var scale = ImGuiHelpers.GlobalScale;
        var font = plugin.Fonts.Note;
        var at = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X / scale;
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        var y = 0f;
        var end = 0f;
        foreach (var line in pen.Wrap(font, text, width))
        {
            end = pen.Write(font, 0, y, Line, ink, line);
            y += Line;
        }

        if (words is not null)
        {
            var wide = Widgets.LinkWidth(words) / scale;
            if (end + 10 + wide > width)
            {
                (end, y) = (-10, y + Link);
            }

            ImGui.SetCursorScreenPos(pen.At(end + 10, y - Line + ((Line - Link) / 2)));
            using var off = ImRaii.Disabled(!can);
            if (Widgets.LinkText(words))
            {
                click?.Invoke();
            }
        }

        ImGui.SetCursorScreenPos(pen.At(0, y + 6));
    }

    /// <summary>What the trip costs and how many stops it makes, beside the button that opens the run's review.</summary>
    private void DrawPlanFoot(ShoppingPlanner.View view, PlannedTrip? trip)
    {
        var run = plugin.Shopping;
        var plan = (trip?.View ?? view).Run;
        var stops = trip?.Stops.Count(OnTrip) ?? 0;
        var currencies = OtherCosts(plan);
        var gil = plan.Total > 0 || currencies.Length == 0;

        // A small window has no room for words beside the total, so the currencies are in it.
        var total = trip is null ? "…" : !gil ? currencies : Figure(plan.Total) + Lettering.Coin + (SmallPage && currencies.Length > 0 ? $", {currencies}" : string.Empty);
        var count = $"{stops} stop{(stops == 1 ? string.Empty : "s")}";
        var both = gil && currencies.Length > 0;
        var made = $"{(both ? $"and {currencies}, " : gil ? "With tax, " : string.Empty)}{count}.";
        var (first, second) = trip is null ? ("Working out the route", string.Empty)
            : stops == 0 ? ("Nothing here can be bought", "by a run right now.")
            : run.Running ? (made, "A run is under way.")
            : both ? ($"{made} Nothing", "is bought until you start the run.")
            : ($"{made} Nothing is", "bought until you start the run.");
        var comes = new PageTotal(total, (first, string.Empty), (second, string.Empty), Tip: trip is null ? null : AboutTotal(trip), Labels: trip is null ? null : [$"This trip, {Figure(view.Pieces)} piece{(view.Pieces == 1 ? string.Empty : "s")}", "This trip"]);
        if (run.Running)
        {
            DrawPageFoot("shopping", comes,
                new("stop", "Stop the run", () => run.Stop()),
                new("show-run", "Show the run", plugin.ShowShoppingWindow, Main: true));
            return;
        }

        // Without automatic shopping the review still shows the plan. Only its start waits for the beta (restructure, 2026-12-18).
        var automatic = Features.AutomaticShopping;
        var about = view.Planning ? "Still working out the route."
            : stops == 0 ? "Nothing here can be bought by a run right now."
            : automatic ? "Shows what the run will buy and the most it may spend. Nothing is bought until you confirm there."
            : "Shows the stops, the pieces and the most it would spend. Starting it needs automatic shopping (beta), in Settings, Shopping.";
        DrawPageFoot("shopping", comes,
            new WindowFrame.Button("review", automatic ? "Review the run" : "Review the plan", () =>
            {
                // The review stays on this selection while it's open, whatever list is opened next.
                plugin.Planner.Pin(view.ProjectId);
                plugin.ShowShoppingPlan();
            }, about, FontAwesomeIcon.Tasks, Main: true, On: !view.Planning && stops > 0));
    }

    /// <summary>What the total is made of, for when it's pointed at.</summary>
    private string AboutTotal(PlannedTrip trip)
    {
        var view = trip.View;
        var plan = view.Run;
        List<string> lines = [$"{Figure(view.Pieces)} piece{(view.Pieces == 1 ? string.Empty : "s")} of {Figure(view.Items)} item{(view.Items == 1 ? string.Empty : "s")}{(plan.PaysNoGil ? string.Empty : ", with the market's 5% tax")}."];
        if (OtherCosts(plan) is { Length: > 0 } others)
        {
            lines.Add(AllCosts(plan.Total, others));
        }

        var cheapest = Core.Shopping.BuyRows.Total(buyRows);
        var more = plan.Total - cheapest;
        if (cheapest > 0 && more != 0 && plan.Market.Count > 0)
        {
            lines.Add($"Every item at its cheapest price would be {Figure(cheapest)} gil."
                + (more > 0 && view.Preferences.Strategy != RouteStrategy.MaximumSavings ? $" {StrategyResult.Label(view.Preferences.Strategy)} pays {Figure(more)} more to visit fewer worlds." : string.Empty));
        }

        var extra = trip.Stops.Where(s => s.Kind != StopKind.Retainers).SelectMany(s => s.Pieces).GroupBy(p => p.ItemId)
            .Sum(g => Math.Max(0, g.Sum(p => p.Quantity) - (buyRows.Find(r => r.ItemId == g.Key)?.Lines.Sum(l => plugin.Plans.Left(l.Item)) ?? int.MaxValue)));
        if (extra > 0)
        {
            lines.Add($"{Figure(extra)} more than you need, because they're sold in bigger stacks.");
        }

        if (!plan.PaysNoGil)
        {
            lines.Add($"{PricesText(view)}.");
        }

        return string.Join('\n', lines);
    }
}
