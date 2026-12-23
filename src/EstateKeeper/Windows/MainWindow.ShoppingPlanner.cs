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
/// A Decorate project's Shopping Planner (plan Phase 4; Renomaly approved estatekeeper/shopping-planner-concept.png and
/// estatekeeper/decorate-settings-concept.png, 2026-12-14): the figures, the three strategies to choose from, the
/// run's settings, the stops by data centre with items that can be left out, and "Preferences for this run".
/// </summary>
internal sealed partial class MainWindow
{
    private static readonly string[] ProjectViews = ["Furnishings", "Retrieval"];
    private static readonly RouteStrategy[] Strategies = [RouteStrategy.MaximumSavings, RouteStrategy.Balanced, RouteStrategy.Fastest];
    private const ImGuiTableFlags StopsFlags = ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.BordersInnerH;
    // Where a left-out item was when it was unticked, so it stays greyed in that stop (as in the approved mock-up).
    private readonly Dictionary<(Guid Project, uint Item), (string Stop, int Quantity, long Each, long Total)> leftOutAt = [];
    private readonly HashSet<string> plannerOpen = new(StringComparer.OrdinalIgnoreCase);
    // The lists of a run of several: their tag on an item's row and their project (null = unsorted), by id (Guid.Empty = unsorted).
    private readonly Dictionary<Guid, string> plannerTags = [];
    private readonly Dictionary<Guid, DecorProject?> plannerProjects = [];
    private IReadOnlySet<uint> plannerBuyInstead = new HashSet<uint>();
    private IReadOnlyDictionary<uint, SkippedPrice> plannerSkippedOld = new Dictionary<uint, SkippedPrice>();
    private IReadOnlyDictionary<(string World, uint ItemId), DateTimeOffset> plannerOldPrices = new Dictionary<(string World, uint ItemId), DateTimeOffset>();
    private IReadOnlyList<RunShare> plannerShares = [];
    // Which list the pieces bought at one stop are for: the lists are filled in picked order along the route.
    private readonly Dictionary<(string Stop, uint Item), List<(Guid List, int Quantity)>> plannerStopTags = [];

    /// <summary>
    /// The two views under a project's name, as underlined tabs, with the shown view's main action at the right of
    /// the tab row (Renomaly approved estatekeeper/decorate-split-concept.png, 2026-12-16). Returns the one shown.
    /// </summary>
    private int DrawProjectViews(Action<float, float>? primary, bool shoppingTab = false, IReadOnlyList<string?>? counts = null)
    {
        var config = plugin.Configuration;
        var views = shoppingTab ? ShoppingViews : ProjectViews;
        var view = Math.Clamp(shoppingTab ? config.ShoppingListView : config.DecorProjectView, 0, views.Length - 1);
        var start = ImGui.GetCursorScreenPos();
        var right = start.X + ImGui.GetContentRegionAvail().X;
        if (Widgets.UnderlineTabs(shoppingTab ? "list-views" : "project-views", views, ref view, counts))
        {
            if (shoppingTab)
            {
                config.ShoppingListView = view;
            }
            else
            {
                config.DecorProjectView = view;
            }

            plugin.SaveConfiguration();
        }

        var after = ImGui.GetCursorScreenPos();
        if (primary is not null)
        {
            // On the tab row, against the right edge, clear of the tab labels.
            var labels = views.Sum(v => ImGui.CalcTextSize(v).X) + (60 * ImGuiHelpers.GlobalScale);
            if (right - start.X > labels + (180 * ImGuiHelpers.GlobalScale))
            {
                primary(right, start.Y);
                ImGui.SetCursorScreenPos(after);
            }
            else
            {
                ImGuiHelpers.ScaledDummy(1f);
                primary(right, ImGui.GetCursorScreenPos().Y);
            }
        }

        ImGuiHelpers.ScaledDummy(2f);
        return view;
    }

    /// <summary>"Prices updated N minutes ago · live", for the faint line under the planner's controls.</summary>
    private string PricesText(ShoppingPlanner.View view)
    {
        var prices = plugin.Prices;
        var text = prices.IsFetching ? "Fetching prices"
            : view.PricesFrom is { } from ? $"Prices updated {(DateTimeOffset.UtcNow - from < TimeSpan.FromMinutes(1) ? "just now" : Ago(DateTimeOffset.UtcNow - from))}"
            : view.Region.Length > 0 ? "Prices from Universalis" : "Log in to fetch prices";
        return prices.Live.Connected ? text + " · live" : text;
    }

    /// <summary>
    /// The one Refresh control. Prices load by themselves when a project is open (Renomaly, 2026-12-14).
    /// </summary>
    private void DrawRefreshPrices(ShoppingPlanner.View view)
    {
        var prices = plugin.Prices;
        using (ImRaii.Disabled(prices.IsFetching || view.Region.Length == 0))
        {
            var refresh = ImGui.Button("Refresh prices");
#if TEST_COMMANDS
            Qa.TestHook.Press("planner.refresh", ref refresh);
#endif
            if (refresh)
            {
                prices.RefreshDataCentre(view.Region);
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip(view.Region.Length == 0
                ? "Log in to a character first."
                : $"Looks up every item's listings on all {view.Region.Replace('-', ' ')} worlds now. "
                    + (prices.Live.Connected ? "The live feed keeps them current while the project is open." : "They also load again when over an hour old."));
        }
    }

    private static string Ago(TimeSpan age) => age.TotalMinutes < 1.5 ? "a minute ago"
        : age.TotalMinutes < 90 ? $"{age.TotalMinutes:0} minutes ago"
        : age.TotalHours < 36 ? $"{age.TotalHours:0} hours ago"
        : $"{age.TotalDays:0} days ago";

    /// <summary>
    /// Changes one of a list's run preferences. The unsorted wishlist keeps its own, like a project (Renomaly,
    /// 2026-12-14: it "should act as its own random item shopping list").
    /// </summary>
    private void ChangeRun(DecorProject? project, Action<RunOverrides, ShoppingPreferences> change)
    {
        var data = plugin.Store.Data;
        var overrides = plugin.Planner.OverridesOf(project) ?? new RunOverrides();
        change(overrides, plugin.Planner.Defaults);
        if (project is null)
        {
            data.UnsortedShopping = overrides.IsEmpty ? null : overrides;
        }
        else
        {
            project.Shopping = overrides.IsEmpty ? null : overrides;
        }

        plugin.Store.Save();
        plugin.Planner.Invalidate();
    }

    private void DrawShoppingPlanner(DecorProject? project, ShoppingPlanner.View view, string name)
    {
        var run = plugin.Shopping;
        var plan = view.Run;
        var prefs = view.Preferences;
        var style = ImGui.GetStyle();
        var scale = ImGuiHelpers.GlobalScale;
        var buys = plan.Merchants.Stops.Count > 0 || plan.Exchanges.Stops.Count > 0 || plan.Market.Count > 0
            || (plugin.Configuration.ShoppingCollectFromRetainers && view.Collect.Count > 0);

        // Carries on along the line when the next group fits, or starts a new line.
        void Along(float width, float gap)
        {
            ImGui.SameLine(0, gap);
            if (ImGui.GetContentRegionAvail().X < width)
            {
                ImGui.NewLine();
            }
        }

        // The same, with the group against the right edge when it fits.
        void Right(float width)
        {
            ImGui.SameLine();
            var room = ImGui.GetContentRegionAvail().X;
            if (room < width)
            {
                ImGui.NewLine();
            }
            else
            {
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + room - width);
            }
        }

        // Summary, breakdown, strategy, preferences, then the stops (Renomaly approved estatekeeper/decorate-split-concept.png
        // with refinements, 2026-12-16): the stops stay the main thing to scroll.
        DrawShoppingFor(project, view);
        DrawPlannerSummary(project, view);
        DrawAcquisitionBreakdown(project, view);
        Widgets.Eyebrow("Strategy");
        DrawStrategyCards(project, view);
        DrawStrategyTradeoffs(view);
        ImGuiHelpers.ScaledDummy(2f);

        // Shop in · Pay up to · Keep · More preferences.
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Shop in");
        ImGui.SameLine();
        var regionName = view.Region.Length > 0 ? view.Region.Replace('-', ' ') : "Whole region";
        var centre = view.Home.Length > 0 ? plugin.Worlds.DataCenterOf(view.Home) : string.Empty;
        string[] scopes =
        [
            view.Home.Length > 0 ? $"{view.Home} only" : "Home world only",
            centre.Length > 0 ? $"{centre} data centre" : "My data centre",
            regionName,
        ];
        var canTravel = ShoppingRun.CanChangeWorld;
        ImGui.SetNextItemWidth(170 * scale);
        using (ImRaii.Disabled(!canTravel))
        {
            using var combo = ImRaii.Combo("##planner-scope", canTravel ? scopes[(int)prefs.Scope] : "This world only");
            if (combo)
            {
                for (var i = 0; i < scopes.Length; i++)
                {
                    if (ImGui.Selectable(scopes[i], i == (int)prefs.Scope))
                    {
                        var scope = (TravelScope)i;
                        ChangeRun(project, (o, d) => o.Scope = scope == d.Scope ? null : scope);
                    }
                }
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip(canTravel
                ? "How far the run may travel for a better price."
                : "Install Lifestream and the run can buy on other worlds. Without it, the plan only uses the world you're on.");
        }

        Along(ImGui.CalcTextSize("Pay up to % over").X + (46 * scale) + (style.ItemSpacing.X * 2), 16 * scale);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Pay up to");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(46 * scale);
        var tolerance = prefs.TolerancePercent;
        if (Widgets.NumberBox("##planner-tolerance", ref tolerance, 0, 500))
        {
            tolerance = Math.Clamp(tolerance, 0, 500);
            ChangeRun(project, (o, d) => o.TolerancePercent = tolerance == d.TolerancePercent ? null : tolerance);
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("How far over the planned price the run may go, for one listing and for the whole run. 0 = only the planned prices. Listing prices are compared before tax; the run's limit and what it spends include the 5% market tax.");
        }

        ImGui.SameLine(0, 4 * scale);
        ImGui.TextColored(Theme.Muted, "% over");
        var keepWidth = ImGui.CalcTextSize("Keep").X + (90 * scale) + ImGui.CalcTextSize("gil").X + (style.ItemSpacing.X * 2);
        Along(keepWidth, 16 * scale);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Keep");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(90 * scale);
        var keep = (int)Math.Clamp(prefs.KeepGil, 0, int.MaxValue);
        if (Widgets.NumberBox("##planner-keep", ref keep, 0, int.MaxValue))
        {
            long kept = Math.Max(0, keep);
            ChangeRun(project, (o, d) => o.KeepGil = kept == d.KeepGil ? null : kept);
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("The run won't start, and stops buying, if it would leave you with less gil than this. 0 = spend it all.");
        }

        ImGui.SameLine(0, 4 * scale);
        ImGui.TextColored(Theme.Muted, "gil");
        // More preferences, Refresh prices, Past runs and Export on the same line (Renomaly approved
        // estatekeeper/planner-compact-concept.png, 2026-12-16), wrapping as a group when there's no room.
        var changed = plugin.Planner.OverridesOf(project) is { } set && (set.WorldThreshold is not null || set.TransferThreshold is not null || set.ReturnHome is not null
            || set.MaxExcess is not null || set.CountRetrieval is not null || set.CountPlacedElsewhere is not null || set.MaxPriceAgeHours is not null || set.Fallback is not null || set.FallbackPercent is not null || set.ExcludedWorlds.Count > 0);
        var moreLabel = changed ? "More preferences · changed" : "More preferences";
        var secondLabel = run.Running ? "Run window" : "Export list";
        var pastRuns = ShoppingHistory.For(plugin.Store.Data.ShoppingHistory, project?.Id);
        var pastLabel = $"Past runs · {pastRuns.Count}";
        var showPast = !run.Running && pastRuns.Count > 0;
        float ButtonWidth(string label) => ImGui.CalcTextSize(label).X + (style.FramePadding.X * 2);
        var group = ButtonWidth(moreLabel) + ButtonWidth("Refresh prices") + ButtonWidth(secondLabel) + (style.ItemSpacing.X * 3)
            + (showPast ? ButtonWidth(pastLabel) + style.ItemSpacing.X : 0);
        Right(group);

        if (ImGui.Button($"{moreLabel}###planner-more"))
        {
            ImGui.OpenPopup("##run-preferences");
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip($"Travel thresholds, extra pieces, what counts as owned and worlds to skip, for {(project is null ? "the unsorted wishlist's" : "this project's")} runs only.");
        }

        DrawRunPreferences(project, name, view);

        // Below the group's width each button moves down when it doesn't fit, so none clips (DalamudQA on PR 31).
        void Next(string label)
        {
            ImGui.SameLine();
            if (ImGui.GetContentRegionAvail().X < ButtonWidth(label))
            {
                ImGui.NewLine();
            }
        }

        Next("Refresh prices");
        DrawRefreshPrices(view);
        Next(showPast ? pastLabel : secondLabel);
        if (run.Running)
        {
            if (ImGui.Button(secondLabel))
            {
                plugin.ShowShoppingWindow();
            }
        }
        else
        {
            if (showPast)
            {
                if (ImGui.Button($"{pastLabel}###past-runs-button"))
                {
                    ImGui.OpenPopup("##past-runs");
                }

                DrawPastRuns(name, pastRuns);
                Next(secondLabel);
            }

            using (ImRaii.Disabled(!buys))
            {
                if (ImGui.Button(secondLabel))
                {
                    ImGui.OpenPopup("##shopping-export");
                }
            }

            DrawShoppingExport(project, plan);
        }

        // One faint line: prices, then the last run with its report.
        var faint = PricesText(view);
        ImGui.TextColored(Theme.Faint, faint);
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(plugin.Prices.Live.Connected
                ? "Prices come from Universalis. They load when you open a project and the live feed keeps them current while it's open."
                : "Prices come from Universalis. They load when you open a project, and again when they're over an hour old.");
        }

        if (showPast)
        {
            var last = pastRuns[0];
            var pieces = last.CutOff || last.Wanted <= 0 ? $"{last.Bought}" : $"{last.Bought} of {last.Wanted}";
            var lastText = last.Lines.Count == 0 && last.Collected.Count > 0
                ? $" · last run {ShoppingWindow.When(last.Ended, capital: false)}, collected {last.Collected.Sum(c => c.Bought)} of {last.Collected.Sum(c => c.Wanted)} from retainers ·"
                : $" · last run {ShoppingWindow.When(last.Ended, capital: false)}, bought {pieces} · {last.Spent:N0} gil ·";
            ImGui.SameLine(0, 0);
            ImGui.TextColored(Theme.Faint, lastText);
            ImGui.SameLine();
            if (Widgets.LinkText("View report"))
            {
                plugin.ShowShoppingReport(last);
            }
        }

        if (plugin.Prices.Status is { } priceStatus && !plugin.Prices.IsFetching && view.PricesFrom is null)
        {
            Widgets.Hint(priceStatus);
        }

        // A finished or interrupted run's status shows only under the lists it served (PR 31 live check, 2026-12-18).
        if (run.Status is { } status && (run.Running || run.LastRecord is not { } lastRun || ShoppingHistory.SourcesOf(lastRun).Any(view.Lists.Contains)))
        {
            ImGui.TextColored(run.Running ? Theme.Entry : Theme.Faint, status);
        }

        // A retry or continued run waits with this list after its review is closed; say so here, with the way out.
        if (view.Retrying && !run.Running)
        {
            var continuing = plugin.Planner.ContinuationFor(view);
            ImGui.TextColored(Theme.Caution, continuing is not null
                ? $"Continuing the run that was interrupted {ShoppingWindow.When(continuing.Ended, capital: false)}: only what it didn't buy."
                : "Only the pieces the last run missed.");
            // On a narrow window the link goes on its own line rather than wrapping.
            const string whole = "Plan the whole list instead";
            ImGui.SameLine();
            if (ImGui.GetContentRegionAvail().X < ImGui.CalcTextSize(whole).X)
            {
                ImGui.NewLine();
            }

            if (Widgets.LinkText(whole))
            {
                plugin.Planner.ClearRetry();
            }
        }

        if (!run.Running && !Features.AutomaticShopping)
        {
            // Automatic shopping is an opt-in beta (Renomaly approved estatekeeper/shopping-beta-concept.png, 2026-12-16).
            ImGui.TextColored(Theme.Faint, "Automatic shopping is off.");
            ImGui.SameLine(0, 4 * scale);
            if (Widgets.LinkText("Turn it on in Settings"))
            {
                plugin.OpenShoppingSettings();
            }

            ImGui.SameLine(0, 4 * scale);
            ImGui.TextColored(Theme.Faint, "(beta), or buy these yourself: the flag marks each merchant on your map.");
        }

        if (!buys && !view.Planning && view.Skipped.Count == 0)
        {
            ImGuiHelpers.ScaledDummy(4f);
            Widgets.Hint(plan.Unpriced.Count > 0 || plan.NotBuyable.Count > 0 || plan.Merchants.Unreachable.Count > 0
                ? "Nothing here can be bought by a run right now."
                : "Nothing left to buy. Everything on this list is owned or can't be bought with gil.");
        }

        DrawPlannerStops(project, view);
        DrawPlannerWarnings(view);
    }

    /// <summary>
    /// "Past runs" (plan Phase 6; Renomaly approved estatekeeper/run-report-concept.png, then moved it to a button
    /// beside Export list, estatekeeper/past-runs-place-concept.png option B, 2026-12-15): the list's last runs in a
    /// small window with when, how it ended, pieces, gil and a link to the report. The unsorted wishlist has its own.
    /// </summary>
    private void DrawPastRuns(string name, IReadOnlyList<ShoppingRunRecord> runs)
    {
        ImGui.SetNextWindowSize(new Vector2(600 * ImGuiHelpers.GlobalScale, 0));
        using var popup = ImRaii.Popup("##past-runs");
        if (!popup)
        {
            return;
        }

        ImGui.TextColored(Theme.Muted, $"Past runs · {name}");
        DrawPastRunsTable(runs, inPopup: true);
    }

    /// <summary>The Shopping tab's Past runs view: the same table as the planner's Past runs button, in the page.</summary>
    private void DrawPastRunsTab(IReadOnlyList<ShoppingRunRecord> runs)
    {
        if (runs.Count == 0)
        {
            Widgets.Hint("No shopping runs yet. A run shows here once it ends, with its report.");
            return;
        }

        DrawPastRunsTable(runs, inPopup: false);
        ImGuiHelpers.ScaledDummy(4f);
        ImGui.TextColored(Theme.Faint, "A run that shopped for several lists is one run; it shows under each of them.");
    }

    private void DrawPastRunsTable(IReadOnlyList<ShoppingRunRecord> runs, bool inPopup)
    {
        using var table = ImRaii.Table("##past-runs-table", 5, StopsFlags);
        if (!table)
        {
            return;
        }

        var link = ImGui.CalcTextSize("View report").X;
        ImGui.TableSetupColumn("When", ImGuiTableColumnFlags.WidthStretch, 0.9f);
        ImGui.TableSetupColumn("Result", ImGuiTableColumnFlags.WidthStretch, 1.5f);
        ImGui.TableSetupColumn("Pieces", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("000 of 000").X);
        ImGui.TableSetupColumn("Gil spent", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("00,000,000").X);
        ImGui.TableSetupColumn("##report", ImGuiTableColumnFlags.WidthFixed, link + (12 * ImGuiHelpers.GlobalScale));
        ImGui.TableNextRow();
        foreach (var (title, right) in new[] { ("When", false), ("Result", false), ("Pieces", true), ("Gil spent", true) })
        {
            ImGui.TableNextColumn();
            if (right)
            {
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(title).X));
            }

            ImGui.TextColored(Theme.Faint, title);
        }

        foreach (var record in runs)
        {
            var missed = record.Unresolved().Sum(m => m.Quantity);
            var (result, colour, detail) = record.CutOff ? ("Interrupted", Theme.Results, record.StoppedBecause is { Length: > 0 } how && how != Core.Decorating.ShoppingHistory.UnknownInterruption && !how.Contains("cut off", StringComparison.OrdinalIgnoreCase) ? how : "reason not recorded")
                : record.StoppedBecause is { Length: > 0 } why ? ("Stopped", Theme.Results, why)
                : missed > 0 ? ($"{missed} piece{(missed == 1 ? string.Empty : "s")} missed", Theme.Results, record.Strategy)
                : ("Complete", Theme.Entry, record.Strategy);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(ShoppingWindow.When(record.Ended, capital: true));
            ImGui.TableNextColumn();
            ImGui.TextColored(colour, result);

            // A run of several lists names them (one record for one run, restructure 2026-12-18).
            if (record.Projects.Count > 1)
            {
                ImGui.SameLine(0, 0);
                ImGui.TextColored(Theme.Muted, $" · for {string.Join(", ", record.Projects.Select(p => p.Name))}");
            }

            if (detail.Length > 0)
            {
                ImGui.SameLine(0, 0);
                ImGui.PushStyleColor(ImGuiCol.Text, Theme.Muted);
                ImGui.TextWrapped($" · {detail}");
                ImGui.PopStyleColor();
            }

            ImGui.TableNextColumn();
            var pieces = record.CutOff || record.Wanted <= 0 ? $"{record.Bought}" : $"{record.Bought} of {record.Wanted}";
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(pieces).X));
            ImGui.TextUnformatted(pieces);
            ImGui.TableNextColumn();
            var gil = $"{record.Spent:N0}";
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(gil).X));
            ImGui.TextUnformatted(gil);
            ImGui.TableNextColumn();
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - link));
            ImGui.TextColored(Theme.Accent, "View report");
            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }

            if (ImGui.IsItemClicked())
            {
                plugin.ShowShoppingReport(record);
                if (inPopup)
                {
                    ImGui.CloseCurrentPopup();
                }
            }
        }
    }

    /// <summary>
    /// "Shopping for" (plan Phase 7; Renomaly approved estatekeeper/multi-project-concept.png "Build it as shown",
    /// 2026-12-15): the open list, always in, then every other list with something on it as a chip that adds it to
    /// this run or takes it out.
    /// </summary>
    private void DrawShoppingFor(DecorProject? project, ShoppingPlanner.View view)
    {
        var data = plugin.Store.Data;
        var open = project?.Id ?? Guid.Empty;
        // Every source can be in a run (restructure phase 3), so the tags know them all. Decorate's own "Shopping for"
        // chips still offer only Decorate projects; the Shopping tab picks with its rail ticks instead.
        var shoppingList = project?.IsShoppingList == true;
        var all = data.DecorProjects.Select(p => (Id: p.Id, p.Name, p.IsShoppingList)).ToList();
        if (DecorProjects.ItemsOf(data.Wishlist, null, data.DecorProjects).Any())
        {
            all.Add((Guid.Empty, "Unsorted wishlist", false));
        }

        plannerShares = view.Shares;
        plannerTags.Clear();
        plannerProjects.Clear();
        if (view.Lists.Count > 1)
        {
            // A tag is the name's first word when that tells the lists apart ("CM05"), else the whole name.
            var picked = view.Lists.Select(id => all.FirstOrDefault(a => a.Id == (id ?? Guid.Empty))).Where(a => a.Name is not null).ToList();
            var firsts = picked.Select(p => p.Name.Split(' ', 2)[0]).ToList();
            var distinct = firsts.Distinct(StringComparer.OrdinalIgnoreCase).Count() == firsts.Count;
            for (var i = 0; i < picked.Count; i++)
            {
                plannerTags[picked[i].Id] = distinct ? firsts[i] : picked[i].Name;
                plannerProjects[picked[i].Id] = data.DecorProjects.FirstOrDefault(p => p.Id == picked[i].Id);
            }
        }

        // Each stop's pieces go to the lists in picked order, so a row's tags say who that stop buys for
        // (Renomaly's screenshot showed each list's whole need on every stop, 2026-12-15).
        plannerStopTags.Clear();
        if (plannerTags.Count > 1)
        {
            var left = view.Shares.GroupBy(s => s.ItemId).ToDictionary(g => g.Key, g => RunShares.Of(g, g.Key).Select(s => (List: s.ProjectId ?? Guid.Empty, s.Quantity)).ToList());
            var rows = view.Run.Merchants.Stops.SelectMany(st => st.Items.Select(i => (Stop: $"merchant:{st.Vendor.Vendor.Name}:{st.Vendor.Vendor.Place}", i.ItemId, i.Quantity)))
                .Concat(view.Run.Market.SelectMany(m => m.Items.Select(i => (Stop: $"world:{m.World}", ItemId: i.Key, i.Quantity))));
            foreach (var (stop, itemId, quantity) in rows)
            {
                if (!left.TryGetValue(itemId, out var wants))
                {
                    continue;
                }

                var toGive = quantity;
                if (!plannerStopTags.TryGetValue((stop, itemId), out var tags))
                {
                    plannerStopTags[(stop, itemId)] = tags = [];
                }

                for (var i = 0; i < wants.Count && toGive > 0; i++)
                {
                    var take = Math.Min(toGive, wants[i].Quantity);
                    if (take <= 0)
                    {
                        continue;
                    }

                    wants[i] = (wants[i].List, wants[i].Quantity - take);
                    toGive -= take;
                    var at = tags.FindIndex(t => t.List == wants[i].List);
                    if (at < 0)
                    {
                        tags.Add((wants[i].List, take));
                    }
                    else
                    {
                        tags[at] = (tags[at].List, tags[at].Quantity + take);
                    }
                }
            }
        }

        var others = all.Where(a => a.Id != open && a.IsShoppingList == shoppingList).Select(a => (a.Id, a.Name)).ToList();
        if (others.Count == 0 || previewFromShoppingTab)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var extras = plugin.Planner.ExtrasOf(project?.Id);
        var running = plugin.Shopping.Running;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Shopping for");
        var chips = new List<(Guid Id, string Name, bool On, bool Fixed)> { (open, project?.Name ?? "Unsorted wishlist", true, true) };
        chips.AddRange(extras.Where(e => others.Any(o => o.Id == e)).Select(e => (e, others.First(o => o.Id == e).Name, true, false)));
        chips.AddRange(others.Where(o => !extras.Contains(o.Id)).Select(o => (o.Id, o.Name, false, false)));
        var high = ImGui.GetFrameHeight();
        var padX = 12 * scale;
        var em = ImGui.GetTextLineHeight();
        foreach (var chip in chips)
        {
            var label = chip.On ? chip.Name : $"+ {chip.Name}";
            var tick = chip.On && !chip.Fixed ? em + (2 * scale) : 0;
            var wide = ImGui.CalcTextSize(label).X + tick + (padX * 2);
            ImGui.SameLine(0, 8 * scale);
            if (ImGui.GetContentRegionAvail().X < wide)
            {
                ImGui.NewLine();
            }

            var at = ImGui.GetCursorScreenPos();
            var clicked = false;
            using (ImRaii.Disabled(chip.Fixed || running))
            {
                clicked = ImGui.InvisibleButton($"##shopping-for-{chip.Id}", new Vector2(wide, high));
            }

            var hovered = ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled);
            var fill = chip.On ? Theme.WithAlpha(Theme.Accent, 0.18f) : hovered && !running ? Theme.Surface3 : Theme.Surface2;
            draw.AddRectFilled(at, at + new Vector2(wide, high), ImGui.GetColorU32(fill), high / 2);
            if (chip.On)
            {
                draw.AddRect(at, at + new Vector2(wide, high), ImGui.GetColorU32(Theme.Accent), high / 2);
            }

            var textAt = at + new Vector2(padX, (high - em) / 2);
            if (tick > 0)
            {
                // The font has no tick glyph, so it's drawn.
                var colour = ImGui.GetColorU32(Theme.Text);
                draw.AddLine(textAt + new Vector2(em * 0.10f, em * 0.55f), textAt + new Vector2(em * 0.35f, em * 0.80f), colour, 1.6f * scale);
                draw.AddLine(textAt + new Vector2(em * 0.35f, em * 0.80f), textAt + new Vector2(em * 0.80f, em * 0.25f), colour, 1.6f * scale);
                textAt.X += tick;
            }

            draw.AddText(textAt, ImGui.GetColorU32(chip.On ? Theme.Text : Theme.Muted), label);
            if (hovered)
            {
                Widgets.Tooltip(chip.Fixed ? "The list you have open is always part of its run."
                    : running ? "A run is going. Lists can be changed when it ends."
                    : chip.On ? "Click to take this list out of the run."
                    : "Click to shop for this list in the same run.");
            }

            if (clicked)
            {
                plugin.Planner.ToggleExtra(project?.Id, chip.Id);
            }
        }

        ImGuiHelpers.ScaledDummy(2f);
    }

    // Whether the strategy cards need another line for their figures at the current width.
    private bool strategyCardsTall;

    private void DrawStrategyCards(DecorProject? project, ShoppingPlanner.View view)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var style = ImGui.GetStyle();
        var spacing = 8 * scale;
        var available = ImGui.GetContentRegionAvail().X;
        var stacked = available < 620 * scale;
        var width = stacked ? available : (available - (spacing * 2)) / 3;
        // Compact (planner-compact-concept.png): tighter padding, and one line per card when they stack.
        var pad = new Vector2(10, 6) * scale;
        var line = ImGui.GetTextLineHeight();
        var anyNote = view.Comparison?.Results.Any(r => r.LeftOut > 0) == true;

        // The merchants every strategy uses; what a route moved to a merchant is in that route's own cost.
        var merchants = view.Run.Merchants.Total - (view.Route?.MerchantCost ?? 0);
        string Places(RoutePlan route) => $"{route.Cost + merchants:N0} gil · {route.Worlds} world{(route.Worlds == 1 ? string.Empty : "s")}";
        static string Moves(RoutePlan route) => $"{route.Transfers} transfer{(route.Transfers == 1 ? string.Empty : "s")}";
        string Figures(StrategyResult result) => $"{Places(result.Plan)} · {Moves(result.Plan)}{(stacked && result.CoverageNote is not null ? $" · leaves out {result.LeftOut}" : string.Empty)}";
        static string Heading(RouteStrategy strategy) => StrategyResult.Label(strategy) + (strategy == RouteStrategy.Balanced ? " · recommended" : string.Empty);

        // When a card's figures don't fit on one line, every card gets another: stacked cards put the figures under the
        // name, side by side cards put the transfers under the gil and worlds. The transfers used to be dropped
        // (DalamudQA on PR 95). While a plan is worked out the cards keep their last height, so nothing jumps.
        if (view.Comparison is { } sized)
        {
            strategyCardsTall = Strategies.Any(s => ImGui.CalcTextSize(Figures(sized.Of(s))).X > width - (pad.X * 2) - (stacked ? ImGui.CalcTextSize(Heading(s)).X + (12 * scale) : 0));
        }

        var tall = strategyCardsTall;
        var rows = (stacked ? 1 : anyNote ? 3 : 2) + (tall ? 1 : 0);
        var height = (pad.Y * 2) + (line * rows) + (style.ItemSpacing.Y * (rows - 1));
        var draw = ImGui.GetWindowDrawList();
        for (var i = 0; i < Strategies.Length; i++)
        {
            var strategy = Strategies[i];
            if (i > 0 && !stacked)
            {
                ImGui.SameLine(0, spacing);
            }

            var chosen = view.Preferences.Strategy == strategy;
            var min = ImGui.GetCursorScreenPos();
            var max = min + new Vector2(width, height);
            var pick = ImGui.InvisibleButton($"##strategy-{i}", new Vector2(width, height));
#if TEST_COMMANDS
            Qa.TestHook.Press($"planner.strategy.{strategy}", ref pick, chosen);
#endif
            if (pick && !chosen)
            {
                ChangeRun(project, (o, d) => o.Strategy = strategy == d.Strategy ? null : strategy);
            }

            var hovered = ImGui.IsItemHovered();
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.Tooltip(strategy switch
                {
                    RouteStrategy.MaximumSavings => "The lowest total, however many worlds it takes.",
                    RouteStrategy.Fastest => "The fewest data centre transfers, then the fewest worlds to travel to, without leaving pieces out.",
                    _ => $"Adds a world only when it saves at least {view.Preferences.WorldThreshold:N0} gil, and a data centre transfer only for {view.Preferences.TransferThreshold:N0} gil.",
                });
            }

            var fill = chosen ? Theme.WithAlpha(Theme.Entry, 0.10f) : hovered ? Theme.Surface2 : Theme.Surface;
            draw.AddRectFilled(min, max, ImGui.GetColorU32(fill), style.ChildRounding);
            draw.AddRect(min, max, ImGui.GetColorU32(chosen ? Theme.Entry : Theme.Border), style.ChildRounding, ImDrawFlags.None, (chosen ? 1.5f : 1f) * scale);
            var at = min + pad;
            var label = StrategyResult.Label(strategy);
            draw.AddText(at, ImGui.GetColorU32(Theme.Text), label);
            if (strategy == RouteStrategy.Balanced)
            {
                draw.AddText(at + new Vector2(ImGui.CalcTextSize(label).X, 0), ImGui.GetColorU32(Theme.Entry), " · recommended");
            }

            if (stacked && !tall)
            {
                at.X += ImGui.CalcTextSize(Heading(strategy)).X + (12 * scale);
            }
            else
            {
                at.Y += line + style.ItemSpacing.Y;
            }

            string under;
            if (view.Comparison?.Of(strategy) is { } result)
            {
                under = tall && !stacked ? Places(result.Plan) : Figures(result);
                if (tall && !stacked)
                {
                    draw.AddText(at + new Vector2(0, line + style.ItemSpacing.Y), ImGui.GetColorU32(Theme.Muted), Moves(result.Plan));
                }

                if (result.CoverageNote is not null && !stacked)
                {
                    draw.AddText(at + new Vector2(0, (line + style.ItemSpacing.Y) * (tall ? 2 : 1)), ImGui.GetColorU32(Theme.Results), $"leaves out {result.LeftOut} piece{(result.LeftOut == 1 ? string.Empty : "s")}");
                }
            }
            else
            {
                under = view.Planning ? "Working out the route" : "Nothing to buy on the market board";
            }

            // Shortens with "…" if even its own line is too narrow, rather than cutting a word (DalamudQA on PR 31).
            under = FitText(under, max.X - pad.X - at.X);

            draw.PushClipRect(min, max - new Vector2(pad.X / 2, 0), true);
            draw.AddText(at, ImGui.GetColorU32(Theme.Muted), under);
            draw.PopClipRect();
        }
    }

    /// <summary>
    /// "Collect from retainers" (plan Phase 7; Renomaly approved estatekeeper/retainer-collect-concept.png "Build it
    /// as shown" and asked for collecting without a run, 2026-12-15): the first stop, listing the pieces the list
    /// needs that a retainer was last seen holding, each tickable, with "Collect now" on the card.
    /// </summary>
    private void DrawCollectStop(DecorProject? project, ShoppingPlanner.View view, int number, int section)
    {
        var all = view.CollectAll;
        var plan = view.Run;
        if (all.Count == 0)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var style = ImGui.GetStyle();
        var run = plugin.Shopping;
        var first = plugin.Configuration.ShoppingCollectFromRetainers;
        // "Retrieve before shopping": a run only collects them itself when automatic shopping is on and it's set to.
        Widgets.Eyebrow(first && Features.AutomaticShopping ? $"{section} · Retrieve before shopping · the run collects these first" : $"{section} · Retrieve before shopping · use Collect now");
        const string Key = "collect:retainers";
        var open = plannerOpen.Contains(Key);
        var width = ImGui.GetContentRegionAvail().X;
        var frame = ImGui.GetFrameHeight();
        var height = frame * 1.35f;
        var min = ImGui.GetCursorScreenPos();
        var max = min + new Vector2(width, height);
        var buttonWide = ImGui.CalcTextSize("Collect now").X + (style.FramePadding.X * 2);
        var rightWide = buttonWide + (style.CellPadding.X * 2);
        if (ImGui.InvisibleButton("##planner-stop-collect", new Vector2(width - rightWide, height)))
        {
            open = !open;
            if (!plannerOpen.Remove(Key))
            {
                plannerOpen.Add(Key);
            }
        }

        var hovered = ImGui.IsItemHovered();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        var draw = ImGui.GetWindowDrawList();
        var textX = StopChrome(draw, min, max, hovered, open, number);

        const string Name = "Collect from retainers";
        // Counted as Furnishings counts "Requires Retrieval" (Renomaly, 2026-12-16): each item once, without items the
        // list buys instead, and storeroom pieces (which this stop can't fetch) said apart.
        var counted = all.Where(c => !view.BuyInstead.Contains(c.ItemId)).ToList();
        var retainers = counted.Select(c => c.RetainerId).Distinct().Count();
        var items = counted.Select(c => c.ItemId).Distinct().Count();
        var toRetrieve = ProjectBreakdown.Of(RunLines(project, view).Select(l => (l.Line, false))).ToRetrieve.Items;
        var storeroom = Math.Max(0, toRetrieve - items);
        var detail = $" · Limsa Lominsa · {retainers} retainer{(retainers == 1 ? string.Empty : "s")} · {items} item{(items == 1 ? string.Empty : "s")}"
            + (storeroom > 0 ? $" · {storeroom} more in a storeroom" : string.Empty);
        var text = new Vector2(textX, min.Y + ((height - ImGui.GetTextLineHeight()) / 2));
        var white = ImGui.GetColorU32(Theme.Text);
        draw.AddText(text, white, Name);
        draw.AddText(text + new Vector2(0.7f * scale, 0), white, Name);
        const string NoGil = "no gil";
        var buttonX = max.X - buttonWide - style.CellPadding.X;
        var noGilX = buttonX - (10 * scale) - ImGui.CalcTextSize(NoGil).X;
        draw.PushClipRect(min, new Vector2(noGilX - (8 * scale), max.Y), true);
        draw.AddText(text + new Vector2(ImGui.CalcTextSize(Name).X + (1 * scale), 0), ImGui.GetColorU32(Theme.Muted), detail);
        draw.PopClipRect();
        draw.AddText(new Vector2(noGilX, text.Y), ImGui.GetColorU32(Theme.Entry), NoGil);
        ImGui.SetCursorScreenPos(new Vector2(buttonX, min.Y + ((height - frame) / 2)));
        var ticked = view.Collect;
        using (ImRaii.Disabled(!Features.AutomaticShopping || run.Running || ticked.Count == 0 || plugin.ShoppingPreview?.CollectNow is null))
        {
            if (ImGui.Button("Collect now"))
            {
                plugin.ShoppingPreview?.CollectNow?.Invoke();
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            var pieces = ticked.Sum(c => c.Quantity);
            Widgets.Tooltip(!Features.AutomaticShopping ? "Automatic shopping (beta) is off. Turn it on in Settings › Shopping, or take these pieces at a summoning bell."
                : run.Running ? "A run is going."
                : ticked.Count == 0 ? "Tick at least one piece."
                : $"Goes to the summoning bell in Limsa on your home world and takes the {pieces} ticked piece{(pieces == 1 ? string.Empty : "s")}. Nothing is bought.");
        }

        ImGui.SetCursorScreenPos(new Vector2(min.X, max.Y));
        ImGuiHelpers.ScaledDummy(open ? 0f : 3f);
        if (!open)
        {
            return;
        }

        // One click for the whole list (Renomaly, 2026-12-15: "Add a button to untick all"); it ticks all again when none are.
        var anyTicked = ticked.Count > 0;
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (14 * scale));
        using (ImRaii.Disabled(run.Running))
        {
            if (ImGui.SmallButton(anyTicked ? "Untick all##collect-all" : "Tick all##collect-all"))
            {
                var every = all.Select(c => c.ItemId).Distinct().ToList();
                ChangeRun(project, (o, _) =>
                {
                    o.NotCollected.RemoveAll(every.Contains);
                    if (anyTicked)
                    {
                        o.NotCollected.AddRange(every);
                    }
                });
            }
        }

        using (var table = ImRaii.Table("##planner-items-collect", 2, StopsFlags))
        {
            if (table)
            {
                var now = DateTimeOffset.UtcNow;
                var whereWide = all.Select(c => ImGui.CalcTextSize($"{c.Retainer} · {RetainerCollection.Seen(c.SeenAt, now)}").X).Max();
                ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthFixed, whereWide + (style.CellPadding.X * 2));
                foreach (var need in all)
                {
                    var buying = view.BuyInstead.Contains(need.ItemId);
                    var include = !buying && !view.NotCollected.Contains(need.ItemId);
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (14 * scale));
                    ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(2, 2) * scale);
                    if (ImGui.Checkbox($"##planner-collect-{need.ItemId}-{need.RetainerId}", ref include))
                    {
                        var itemId = need.ItemId;
                        var on = include;
                        ChangeRun(project, (o, _) =>
                        {
                            o.NotCollected.Remove(itemId);
                            if (!on)
                            {
                                o.NotCollected.Add(itemId);
                            }
                        });
                        if (on && buying)
                        {
                            SetBuyInstead(project, itemId, false);
                        }
                    }

                    ImGui.PopStyleVar();
                    if (ImGui.IsItemHovered())
                    {
                        Widgets.Tooltip(include ? "Untick to leave it with your retainer." : "Tick to collect it.");
                    }

                    ImGui.SameLine();
                    ImGui.TextColored(include ? Theme.Text : Theme.Faint, $"{need.Name} ×{need.Quantity}");
                    if (!include)
                    {
                        // "Buy instead" (Renomaly approved estatekeeper/retainer-buy-instead-concept.png, 2026-12-15):
                        // an unticked piece stays with its retainer unless the player asks to buy it.
                        var space = ImGui.CalcTextSize(" ").X;
                        ImGui.SameLine(0, space);
                        // Renomaly, 2026-12-15: a piece set to buy instead shows what it will cost and where.
                        var label = "· stays with the retainer";
                        if (buying)
                        {
                            var worlds = plan.Market.Where(m => m.Items.Any(i => i.ItemId == need.ItemId)).ToList();
                            var shops = plan.Merchants.Stops.Where(st => st.Items.Any(i => i.ItemId == need.ItemId)).ToList();
                            var gil = worlds.Sum(m => m.Items.Where(i => i.ItemId == need.ItemId).Sum(i => i.TotalWithTax))
                                + shops.Sum(st => st.Items.Where(i => i.ItemId == need.ItemId).Sum(i => i.Total));
                            var where = worlds.Count == 1 && shops.Count == 0 ? $" on {worlds[0].World}"
                                : worlds.Count == 0 && shops.Count > 0 ? " from a merchant"
                                : worlds.Count > 1 && shops.Count == 0 ? $" on {worlds.Count} worlds" : string.Empty;

                            // The price is for every piece of the item the run buys, also when two retainers hold
                            // it and it has two rows here: say for how many (Renomaly's screenshot, 2026-12-15).
                            var pieces = worlds.Sum(m => m.Items.Where(i => i.ItemId == need.ItemId).Sum(i => i.Quantity))
                                + shops.Sum(st => st.Items.Where(i => i.ItemId == need.ItemId).Sum(i => i.Quantity));
                            label = worlds.Count + shops.Count == 0 ? "· buying instead, but no price was found" : $"· buying instead · {gil:N0} gil for {pieces}{where}";
                        }

                        ImGui.TextColored(buying ? Theme.Results : Theme.Faint, label);
                        ImGui.SameLine(0, 8 * scale);
                        using (ImRaii.Disabled(run.Running))
                        {
                            if (ImGui.SmallButton($"{(buying ? "Undo" : "Buy instead")}##collect-buy-{need.ItemId}-{need.RetainerId}"))
                            {
                                SetBuyInstead(project, need.ItemId, !buying);
                            }
                        }
                    }

                    ImGui.TableNextColumn();
                    RightAlign($"{need.Retainer} · {RetainerCollection.Seen(need.SeenAt, now)}", include ? Theme.Muted : Theme.Faint);
                }
            }
        }

        ImGuiHelpers.ScaledDummy(3f);
    }

    // "Buy instead" is for every list picked for the run; each keeps its own, like the ticks.
    private void SetBuyInstead(DecorProject? project, uint itemId, bool buy)
    {
        var owners = plannerTags.Count > 1 ? plannerProjects.Values.Distinct().ToList() : [project];
        foreach (var owner in owners)
        {
            ChangeRun(owner, (o, _) =>
            {
                o.BuyInstead.Remove(itemId);
                if (buy)
                {
                    o.BuyInstead.Add(itemId);
                }
            });
        }
    }

    /// <summary>The stops: merchants, then each data centre's worlds, folding open to items that can be left out.</summary>
    private void DrawPlannerStops(DecorProject? project, ShoppingPlanner.View view)
    {
        var plan = view.Run;
        plannerBuyInstead = view.BuyInstead;
        plannerSkippedOld = view.SkippedOld;
        plannerOldPrices = view.OldPrices;
        var listId = project?.Id ?? Guid.Empty;
        var shownStops = plan.Market.Select(m => $"world:{m.World}")
            .Concat(plan.Merchants.Stops.Select(st => $"merchant:{st.Vendor.Vendor.Name}:{st.Vendor.Vendor.Place}"))
            .Concat(plan.Exchanges.Stops.Select(st => $"exchange:{st.Vendor.Vendor.Name}:{st.Vendor.Vendor.Place}"))
            .ToHashSet(StringComparer.Ordinal);
        var merchants = plan.Merchants.Stops
            .GroupBy(st => (st.Vendor.Vendor.Name, st.Vendor.Vendor.Place, st.Vendor.Vendor.Territory))
            .Select(g => (Vendor: g.First().Vendor.Vendor, Items: g.SelectMany(st => st.Items).ToList(), Total: g.Sum(st => st.Total)))
            .ToList();
        // "Shopping stops" heading, then numbered stops in the order the run takes them (Renomaly approved
        // estatekeeper/planner-compact-concept.png, 2026-12-16).
        var collects = view.CollectAll.Count > 0;
        // Tomestone and scrip exchanges: their own stops, costed in the currency rather than gil.
        var exchanges = plan.Exchanges.Stops
            .GroupBy(st => (st.Vendor.Vendor.Name, st.Vendor.Vendor.Place, st.Vendor.Vendor.Territory))
            .Select(g => (Vendor: g.First().Vendor.Vendor, Stops: g.ToList()))
            .ToList();
        var stopCount = (collects ? 1 : 0) + merchants.Count + exchanges.Count + plan.Market.Count;
        if (stopCount > 0)
        {
            ImGuiHelpers.ScaledDummy(4f);
            using (plugin.Fonts.Stat.Push())
            {
                ImGui.TextUnformatted("Shopping stops");
            }

            ImGui.SameLine(0, 10 * ImGuiHelpers.GlobalScale);
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + ((ImGui.GetItemRectSize().Y - ImGui.GetTextLineHeight()) / 2));
            var currencies = string.Concat(plan.CurrencyCosts.Select(c => $" · {c.Value:N0} {c.Key}"));
            // Shortened with "…" in a narrow window, the whole line on hover (DalamudQA on PR 46).
            var stopsLine = $"{stopCount} stop{(stopCount == 1 ? string.Empty : "s")} · {Pieces(view.Pieces)} · {plan.Total:N0} gil{currencies}";
            var stopsShown = FitText(stopsLine, ImGui.GetContentRegionAvail().X);
            ImGui.TextColored(Theme.Muted, stopsShown);
            if (stopsShown != stopsLine && ImGui.IsItemHovered())
            {
                Widgets.Tooltip(stopsLine);
            }
            ImGuiHelpers.ScaledDummy(2f);
        }

        var number = 0;
        var section = 0;
        if (collects)
        {
            DrawCollectStop(project, view, ++number, ++section);
        }

        if (merchants.Count > 0)
        {
            Widgets.Eyebrow($"{++section} · Merchants · {merchants.Count} stop{(merchants.Count == 1 ? string.Empty : "s")}");
            foreach (var merchant in merchants)
            {
                var key = $"merchant:{merchant.Vendor.Name}:{merchant.Vendor.Place}";
                var place = merchant.Vendor.Coords.Length > 0 ? $"{merchant.Vendor.Place} ({merchant.Vendor.Coords})" : merchant.Vendor.Place;
                if (!StopHeader(key, ++number, merchant.Vendor.Name, $"{place} · {Count(merchant.Items.Count)} · {Pieces(merchant.Items.Sum(i => i.Quantity))}", merchant.Total, merchant.Vendor.Map != 0 ? merchant.Vendor : null))
                {
                    continue;
                }

                using (var table = ImRaii.Table($"##planner-items-{key}", 5, StopsFlags))
                {
                    if (table)
                    {
                        SetupStops();
                        foreach (var item in merchant.Items)
                        {
                            StopItem(project, key, item.ItemId, item.Name, item.Quantity, item.Quantity > 0 ? item.Total / item.Quantity : 0, item.Total, false, link: false);
                        }

                        LeftOutIn(key, false);
                    }
                }

                ImGuiHelpers.ScaledDummy(3f);
            }
        }

        if (exchanges.Count > 0)
        {
            Widgets.Eyebrow($"{++section} · Exchanges · {exchanges.Count} stop{(exchanges.Count == 1 ? string.Empty : "s")}");
            foreach (var exchange in exchanges)
            {
                var key = $"exchange:{exchange.Vendor.Name}:{exchange.Vendor.Place}";
                var place = exchange.Vendor.Coords.Length > 0 ? $"{exchange.Vendor.Place} ({exchange.Vendor.Coords})" : exchange.Vendor.Place;
                var items = exchange.Stops.SelectMany(st => st.Items).ToList();
                var paid = string.Join(" + ", exchange.Stops.GroupBy(st => st.Vendor.CurrencyName ?? "currency").Select(c => $"{c.Sum(st => st.Items.Sum(i => i.Total)):N0} {c.Key}"));
                if (!StopHeader(key, ++number, exchange.Vendor.Name, $"{place} · {Count(items.Count)} · {Pieces(items.Sum(i => i.Quantity))} · {paid}", 0, exchange.Vendor.Map != 0 ? exchange.Vendor : null, currency: true))
                {
                    continue;
                }

                using (var table = ImRaii.Table($"##planner-items-{key}", 5, StopsFlags))
                {
                    if (table)
                    {
                        SetupStops();
                        foreach (var st in exchange.Stops)
                        {
                            foreach (var item in st.Items)
                            {
                                StopItem(project, key, item.ItemId, item.Name, item.Quantity, item.UnitPrice, item.Total, false, link: false, currency: st.Vendor.CurrencyName);
                            }
                        }

                        LeftOutIn(key, false);
                    }
                }

                ImGuiHelpers.ScaledDummy(3f);
            }
        }

        // Worlds in the order the run visits them, under their data centre.
        var transfer = 0;
        var homeCentre = view.Home.Length > 0 ? plugin.Worlds.DataCenterOf(view.Home) : string.Empty;
        var startCentre = view.Current.Length > 0 ? plugin.Worlds.DataCenterOf(view.Current) : homeCentre;
        var previous = startCentre;
        var groups = new List<(string Title, List<int> Stops)>();
        for (var i = 0; i < plan.Market.Count; i++)
        {
            var centre = plan.Market[i].DataCentre;
            if (groups.Count == 0 || !centre.Equals(previous, StringComparison.OrdinalIgnoreCase))
            {
                var moved = !centre.Equals(previous, StringComparison.OrdinalIgnoreCase);
                if (moved)
                {
                    transfer++;
                }

                var title = centre.Equals(homeCentre, StringComparison.OrdinalIgnoreCase) ? $"{centre} · your data centre" : centre;
                groups.Add((moved ? $"{title} · transfer {transfer}" : title, []));
            }

            groups[^1].Stops.Add(i);
            previous = centre;
        }

        for (var g = 0; g < groups.Count; g++)
        {
            Widgets.Eyebrow($"{++section} · {groups[g].Title}");
            foreach (var index in groups[g].Stops)
            {
                var stop = plan.Market[index];
                var lines = view.Route?.Stops.FirstOrDefault(s => s.World.Equals(stop.World, StringComparison.OrdinalIgnoreCase))?.Lines;
                var total = lines?.Sum(l => l.Cost) ?? stop.TotalWithTax;
                var here = stop.World.Equals(view.Current, StringComparison.OrdinalIgnoreCase) ? "you are here · "
                    : stop.World.Equals(view.Home, StringComparison.OrdinalIgnoreCase) ? "your world · " : string.Empty;
                var key = $"world:{stop.World}";
                var stale = view.OldPrices.Keys.Any(k => k.World.Equals(stop.World, StringComparison.OrdinalIgnoreCase)) ? " · some prices over a day old" : string.Empty;
                if (!StopHeader(key, ++number, stop.World, $"{here}{Count(stop.Items.Count)} · {Pieces(stop.Items.Sum(i => i.Quantity))}{stale}", total))
                {
                    continue;
                }

                using (var table = ImRaii.Table($"##planner-items-{key}", 5, StopsFlags))
                {
                    if (table)
                    {
                        SetupStops();
                        foreach (var item in stop.Items)
                        {
                            var cost = lines?.FirstOrDefault(l => l.ItemId == item.Key)?.Cost ?? item.TotalWithTax;
                            StopItem(project, key, item.ItemId, item.Name, item.Quantity, item.Quantity > 0 ? cost / item.Quantity : 0, cost, false, link: true, needKey: item.Key);
                        }

                        LeftOutIn(key, true);
                    }
                }

                ImGuiHelpers.ScaledDummy(3f);
            }
        }

        // Left-out items whose stop isn't in the plan any more (or from an earlier session) are listed last.
        var loose = view.Skipped
            .Where(id => !leftOutAt.TryGetValue((listId, id), out var at) || !shownStops.Contains(at.Stop))
            .OrderBy(ItemSources.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (loose.Count > 0)
        {
            Widgets.Eyebrow("Left out of this run");
            using var table = ImRaii.Table("##planner-skipped", 5, StopsFlags);
            if (table)
            {
                SetupStops();
                foreach (var id in loose)
                {
                    StopItem(project, string.Empty, id, ItemSources.Name(id), 0, 0, 0, true, link: true);
                }
            }
        }

        void LeftOutIn(string stop, bool link)
        {
            foreach (var id in view.Skipped)
            {
                if (leftOutAt.TryGetValue((listId, id), out var at) && at.Stop == stop)
                {
                    StopItem(project, stop, id, ItemSources.Name(id), at.Quantity, at.Each, at.Total, true, link);
                }
            }
        }

        static string Count(int items) => $"{items} item{(items == 1 ? string.Empty : "s")}";
        static string Pieces(int pieces) => $"{pieces:N0} piece{(pieces == 1 ? string.Empty : "s")}";
    }

    /// <summary>
    /// A stop card's frame: background, the accent edge on the left, the fold arrow and the stop's number in the
    /// run's order. Returns where the name starts.
    /// </summary>
    private static float StopChrome(ImDrawListPtr draw, Vector2 min, Vector2 max, bool hovered, bool open, int number)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var rounding = 6 * scale;
        draw.AddRectFilled(min, max, ImGui.GetColorU32(hovered ? Theme.Surface3 : Theme.Surface2), rounding);
        draw.AddRectFilled(min, new Vector2(min.X + (3 * scale), max.Y), ImGui.GetColorU32(Theme.Accent), rounding, ImDrawFlags.RoundCornersLeft);
        var size = ImGui.GetFontSize();
        var centre = new Vector2(min.X + (16 * scale), (min.Y + max.Y) / 2);
        var r = size * 0.26f;
        var arrow = ImGui.GetColorU32(Theme.Muted);
        if (open)
        {
            draw.AddTriangleFilled(centre + new Vector2(-r, -r * 0.6f), centre + new Vector2(r, -r * 0.6f), centre + new Vector2(0, r * 0.8f), arrow);
        }
        else
        {
            draw.AddTriangleFilled(centre + new Vector2(-r * 0.6f, -r), centre + new Vector2(-r * 0.6f, r), centre + new Vector2(r * 0.8f, 0), arrow);
        }

        var label = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var labelSize = ImGui.CalcTextSize(label);
        var radius = Math.Max(size * 0.62f, (labelSize.X / 2) + (4 * scale));
        var badge = new Vector2(min.X + (30 * scale) + radius, centre.Y);
        draw.AddCircleFilled(badge, radius, ImGui.GetColorU32(Theme.Accent with { W = 0.22f }));
        draw.AddText(badge - (labelSize / 2), ImGui.GetColorU32(Theme.Accent), label);
        return badge.X + radius + (8 * scale);
    }

    private static void SetupStops()
    {
        var font = ImGui.GetFontSize();
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("Qty", ImGuiTableColumnFlags.WidthFixed, font * 2.5f);
        ImGui.TableSetupColumn("Each", ImGuiTableColumnFlags.WidthFixed, font * 6.5f);
        ImGui.TableSetupColumn("Total", ImGuiTableColumnFlags.WidthFixed, font * 6f);
        ImGui.TableSetupColumn(string.Empty, ImGuiTableColumnFlags.WidthFixed, ImGui.GetFrameHeight());
    }

    /// <summary>
    /// A stop as a rounded card (the approved mock-up's rows): fold arrow, name, what's there, and the total on the
    /// right in line with the items' Total column. Click anywhere on it to fold. Returns whether it's open.
    /// </summary>
    private bool StopHeader(string key, int number, string name, string detail, long total, ItemSources.Vendor? flag = null, bool currency = false)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var style = ImGui.GetStyle();
        var open = plannerOpen.Contains(key);
        var width = ImGui.GetContentRegionAvail().X;
        var frame = ImGui.GetFrameHeight();
        var height = frame * 1.35f;
        var min = ImGui.GetCursorScreenPos();
        var max = min + new Vector2(width, height);
        var lastColumn = frame + (style.CellPadding.X * 2);
        if (ImGui.InvisibleButton($"##planner-stop-{key}", new Vector2(width - (flag is null ? 0 : lastColumn), height)))
        {
            open = !open;
            if (!plannerOpen.Remove(key))
            {
                plannerOpen.Add(key);
            }
        }

        var hovered = ImGui.IsItemHovered();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        var draw = ImGui.GetWindowDrawList();
        var textX = StopChrome(draw, min, max, hovered, open, number);

        // The name twice, a hair apart, stands in for the bold the game's font doesn't have.
        var text = new Vector2(textX, min.Y + ((height - ImGui.GetTextLineHeight()) / 2));
        var white = ImGui.GetColorU32(Theme.Text);
        draw.AddText(text, white, name);
        draw.AddText(text + new Vector2(0.7f * scale, 0), white, name);
        var totalText = currency ? string.Empty : $"{total:N0}";
        var totalX = max.X - lastColumn - style.CellPadding.X - ImGui.CalcTextSize(totalText).X;
        draw.PushClipRect(min, new Vector2(totalX - (8 * scale), max.Y), true);
        draw.AddText(text + new Vector2(ImGui.CalcTextSize(name).X + (1 * scale), 0), ImGui.GetColorU32(Theme.Muted), $" · {detail}");
        draw.PopClipRect();
        draw.AddText(new Vector2(totalX, text.Y), white, totalText);
        if (flag is not null)
        {
            ImGui.SetCursorScreenPos(new Vector2(max.X - frame - style.CellPadding.X, min.Y + ((height - frame) / 2)));
            if (Widgets.IconButton($"##planner-flag-{key}", FontAwesomeIcon.Flag))
            {
                FlagVendor(flag);
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Flags this merchant on your map.");
            }
        }

        ImGui.SetCursorScreenPos(new Vector2(min.X, max.Y));
        ImGuiHelpers.ScaledDummy(open ? 0f : 3f);
        return open;
    }

    /// <summary>A name with a fold arrow drawn in front (the game's font has no arrow glyphs). Returns true on click.</summary>
    internal static bool FoldLabel(string id, string name, bool open)
    {
        var size = ImGui.GetFontSize();
        var indent = size * 1.1f;
        var at = ImGui.GetCursorScreenPos();
        var clicked = ImGui.Selectable($"##{id}", false, ImGuiSelectableFlags.None, new Vector2(indent + ImGui.CalcTextSize(name).X, 0));
        var min = ImGui.GetItemRectMin();
        var centre = new Vector2(at.X + (size * 0.4f), (min.Y + ImGui.GetItemRectMax().Y) / 2);
        var r = size * 0.28f;
        var draw = ImGui.GetWindowDrawList();
        var colour = ImGui.GetColorU32(Theme.Muted);
        if (open)
        {
            draw.AddTriangleFilled(centre + new Vector2(-r, -r * 0.6f), centre + new Vector2(r, -r * 0.6f), centre + new Vector2(0, r * 0.8f), colour);
        }
        else
        {
            draw.AddTriangleFilled(centre + new Vector2(-r * 0.6f, -r), centre + new Vector2(-r * 0.6f, r), centre + new Vector2(r * 0.8f, 0), colour);
        }

        draw.AddText(new Vector2(at.X + indent, min.Y + ((ImGui.GetItemRectSize().Y - ImGui.GetTextLineHeight()) / 2)), ImGui.GetColorU32(Theme.Text), name);
        return clicked;
    }

    private void StopItem(DecorProject? project, string stop, uint itemId, string name, int quantity, long each, long total, bool skipped, bool link, string? currency = null, uint needKey = 0)
    {
        // An item bought in both qualities has two rows, one per need (restructure phase 3); tags and ids follow the need.
        var tagKey = needKey != 0 ? needKey : itemId;
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (14 * scale));
        var included = !skipped;
        var listId = project?.Id ?? Guid.Empty;
        {
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(2, 2) * scale);
            if (ImGui.Checkbox($"##planner-include-{tagKey}-{(skipped ? 1 : 0)}", ref included))
            {
                var include = included;
                if (include)
                {
                    leftOutAt.Remove((listId, itemId));
                }
                else if (stop.Length > 0)
                {
                    leftOutAt[(listId, itemId)] = (stop, quantity, each, total);
                }

                // In a run of several lists the tick is for every list that wants the item; each keeps its own.
                var owners = plannerTags.Count > 1
                    ? RunShares.Of(plannerShares, itemId).Concat(RunShares.Of(plannerShares, Core.Shopping.MixedQuality.Of(itemId, true))).Select(s => s.ProjectId).Distinct().Select(id => plannerProjects.GetValueOrDefault(id ?? Guid.Empty)).ToList()
                    : [];
                if (owners.Count == 0 || skipped)
                {
                    owners = [project];
                }

                foreach (var owner in owners)
                {
                    ChangeRun(owner, (o, _) =>
                    {
                        o.SkippedItems.Remove(itemId);
                        if (!include)
                        {
                            o.SkippedItems.Add(itemId);
                        }
                    });
                }
            }

            ImGui.PopStyleVar();
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip(skipped ? "Tick to buy it on this list's runs again." : "Untick to leave it out of this list's runs.");
        }

        ImGui.SameLine();
        ImGui.TextColored(skipped ? Theme.Faint : Theme.Text, skipped ? $"{name} (left out)" : name);
        if (!skipped && plannerBuyInstead.Contains(itemId))
        {
            // Bought although a retainer holds it: say why it's on the list.
            const string Also = "also with a retainer";
            var tagDraw = ImGui.GetWindowDrawList();
            var tagLine = ImGui.GetTextLineHeight();
            var tagSize = ImGui.CalcTextSize(Also);
            ImGui.SameLine(0, 8 * scale);
            var tagAt = ImGui.GetCursorScreenPos();
            var tagPad = 7 * scale;
            tagDraw.AddRectFilled(tagAt, tagAt + new Vector2(tagSize.X + (tagPad * 2), tagLine), ImGui.GetColorU32(Theme.Surface3), tagLine / 2);
            tagDraw.AddText(tagAt + new Vector2(tagPad, 0), ImGui.GetColorU32(Theme.Muted), Also);
            ImGui.Dummy(new Vector2(tagSize.X + (tagPad * 2), tagLine));
        }

        if (!skipped && plannerTags.Count > 1 && plannerStopTags.TryGetValue((stop, tagKey), out var wants) && wants.Count > 0)
        {
            // Which list each piece is for.
            var draw = ImGui.GetWindowDrawList();
            var line = ImGui.GetTextLineHeight();
            foreach (var want in wants)
            {
                if (!plannerTags.TryGetValue(want.List, out var tag))
                {
                    continue;
                }

                var text = wants.Count > 1 ? $"{tag} ×{want.Quantity}" : tag;
                var size = ImGui.CalcTextSize(text);
                ImGui.SameLine(0, 8 * scale);
                var at = ImGui.GetCursorScreenPos();
                var pad = 7 * scale;
                draw.AddRectFilled(at, at + new Vector2(size.X + (pad * 2), line), ImGui.GetColorU32(Theme.Surface3), line / 2);
                draw.AddText(at + new Vector2(pad, 0), ImGui.GetColorU32(Theme.Muted), text);
                ImGui.Dummy(new Vector2(size.X + (pad * 2), line));
            }
        }
        // Old market prices (Renomaly approved estatekeeper/old-prices-concept.png, 2026-12-15): a price over a day old
        // that the plan uses is marked, and a cheaper one left out for its age is named under the item. No hovering.
        const string WorldStop = "world:";
        if (!skipped && stop.StartsWith(WorldStop, StringComparison.Ordinal))
        {
            var world = stop[WorldStop.Length..];
            var nowUtc = DateTimeOffset.UtcNow;
            if (plannerOldPrices.TryGetValue((world, itemId), out var seen))
            {
                var aged = $"price seen {PriceAge.Ago(seen, nowUtc)}";
                var agedDraw = ImGui.GetWindowDrawList();
                var agedLine = ImGui.GetTextLineHeight();
                var agedSize = ImGui.CalcTextSize(aged);
                ImGui.SameLine(0, 8 * scale);
                var agedAt = ImGui.GetCursorScreenPos();
                var agedPad = 7 * scale;
                agedDraw.AddRectFilled(agedAt, agedAt + new Vector2(agedSize.X + (agedPad * 2), agedLine), ImGui.GetColorU32(Theme.Surface3), agedLine / 2);
                agedDraw.AddText(agedAt + new Vector2(agedPad, 0), ImGui.GetColorU32(Theme.Results), aged);
                ImGui.Dummy(new Vector2(agedSize.X + (agedPad * 2), agedLine));
            }

            if (plannerSkippedOld.TryGetValue(itemId, out var cheaper) && !cheaper.World.Equals(world, StringComparison.OrdinalIgnoreCase))
            {
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (14 * scale) + ImGui.GetFontSize() + (4 * scale) + ImGui.GetStyle().ItemSpacing.X);
                ImGui.PushTextWrapPos(0);
                ImGui.TextColored(Theme.Muted, $"Cheaper on {cheaper.World} · {MarketRun.WithTax(cheaper.Unit):N0} · seen {PriceAge.Ago(cheaper.Uploaded, nowUtc)}, too old to use");
                ImGui.PopTextWrapPos();
            }
        }

        ImGui.TableNextColumn();
        if (!skipped || quantity > 0)
        {
            RightAlign($"×{quantity}", skipped ? Theme.Faint : Theme.Muted);
        }

        ImGui.TableNextColumn();
        if (!skipped || quantity > 0)
        {
            RightAlign(currency is null ? $"{each:N0} each" : $"{each:N0} {currency} each", skipped ? Theme.Faint : Theme.Muted);
        }

        ImGui.TableNextColumn();
        if (!skipped || quantity > 0)
        {
            RightAlign(currency is null ? $"{total:N0}" : $"{total:N0} {currency}", skipped ? Theme.Faint : Theme.Text);
        }

        ImGui.TableNextColumn();
        if (link)
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                ImGui.TextColored(Theme.Faint, FontAwesomeIcon.ExternalLinkAlt.ToIconString());
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.Tooltip("Opens the item on Universalis.");
            }

            if (ImGui.IsItemClicked())
            {
                Dalamud.Utility.Util.OpenLink($"https://universalis.app/market/{itemId}");
            }
        }
    }

    private void DrawPlannerWarnings(ShoppingPlanner.View view)
    {
        var plan = view.Run;
        static string Names(IEnumerable<string> names, int count) =>
            string.Join(", ", names.Take(5)) + (count > 5 ? $" and {count - 5} more" : string.Empty);

        void Amber(string text, string? tip = null)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Results);
            ImGui.TextWrapped(text);
            ImGui.PopStyleColor();
            if (tip is not null && ImGui.IsItemHovered())
            {
                Widgets.Tooltip(tip);
            }
        }

        ImGuiHelpers.ScaledDummy(2f);

        // Worlds a run found congested are left out for an hour (Renomaly, 2026-12-16): say so, and let her try sooner.
        var congestedNow = DateTimeOffset.UtcNow;
        foreach (var (world, at) in plugin.Planner.Congested.Current(congestedNow))
        {
            var ago = Math.Max(1, (int)(congestedNow - at).TotalMinutes);
            var again = Math.Max(1, (int)Math.Ceiling((Core.Decorating.CongestedWorlds.Hold - (congestedNow - at)).TotalMinutes));
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Results);
            ImGui.TextUnformatted($"Not shopping on {world} · congested {ago} min ago · tried again in {again} min");
            ImGui.PopStyleColor();
            ImGui.SameLine();
            using (ImRaii.Disabled(plugin.Shopping.Running))
            {
                if (ImGui.SmallButton($"Try now##congested-{world}"))
                {
                    plugin.Planner.TryAgain(world);
                }
            }
        }

        // Items whose merchant needs a quest or an achievement first name it (DalamudQA on PR 100 and PR 109).
        var hints = new List<string>();
        foreach (var locked in plan.NotBuyable.Where(i => i.Lock is not null).GroupBy(i => i.Lock!))
        {
            var count = locked.Count();
            Amber($"Not in this plan · {count} item{(count == 1 ? string.Empty : "s")} sold by a merchant only {locked.Key.When}: {Names(locked.Select(i => i.Name), count)}");
            if (locked.Key.Hint is { } hint)
            {
                hints.Add(hint);
            }
        }

        // Planned on the market board while a merchant may sell it for less: worth a look before overpaying (DalamudQA
        // on PR 112: 96,600 gil on the board, 1,000 at a merchant).
        foreach (var item in plan.Market.SelectMany(m => m.Items).Where(i => i.Quality != Core.Shopping.ItemQuality.HqOnly).DistinctBy(i => i.ItemId))
        {
            if (plugin.Sources.MerchantLockedBy(item.ItemId) is { Hint: { } hint } needed && plugin.Sources.GilPrice(item.ItemId) is { } atMerchant && atMerchant < item.Price)
            {
                Amber($"{item.Name} might be {atMerchant:N0} gil each from a merchant, {needed.When}.");
                hints.Add(hint);
            }
        }

        // Each hint once, under the lines it's about.
        foreach (var hint in hints.Distinct())
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Muted);
            ImGui.TextWrapped(hint);
            ImGui.PopStyleColor();
        }

        var notSold = plan.NotBuyable.Where(i => !i.ShortOfCurrency && i.Lock is null).ToList();
        if (notSold.Count > 0)
        {
            var count = notSold.Count;
            Amber(
                $"Not in this plan · {count} item{(count == 1 ? string.Empty : "s")} no gil merchant or market board sells: {Names(notSold.Select(i => i.Name), count)}",
                string.Join("\n", notSold.Select(i => $"{i.Name} ×{i.Quantity}: {i.How}")));
        }

        // An exchange the balance can't pay for one piece at gets no stop (owner, 2026-12-18).
        var shortOf = plan.NotBuyable.Where(i => i.ShortOfCurrency).ToList();
        if (shortOf.Count > 0)
        {
            var count = shortOf.Count;
            Amber(
                $"Not in this plan · {count} item{(count == 1 ? string.Empty : "s")} you don't have enough {string.Join(" or ", shortOf.Select(i => i.ShortOf).Distinct())} for: {Names(shortOf.Select(i => i.Name), count)}",
                string.Join("\n", shortOf.Select(i => $"{i.Name} ×{i.Quantity}: {i.How}")));
        }

        // While prices load, an unpriced item isn't "not in this plan" yet: it may well end up at an exchange or on a
        // board (DalamudQA, 2026-12-19: Red Maggots showed "no usable listings yet", then became the exchange plan).
        if (plan.Unpriced.Count > 0 && plugin.Prices.IsFetching)
        {
            var count = plan.Unpriced.Count;
            ImGui.TextColored(Theme.Muted, $"Fetching prices for {count} item{(count == 1 ? string.Empty : "s")}…");
        }
        else if (plan.Unpriced.Count > 0)
        {
            // After a failed fetch nothing is known about these, so they aren't "with no usable listings" (DalamudQA on PR 103).
            List<string> notFetched = plugin.Prices.Failure is null ? [] : [.. plan.Unpriced.Where(n => plan.NeverPriced.Contains(n))];
            if (notFetched.Count > 0)
            {
                Amber(
                    $"Not in this plan · couldn't fetch prices for {notFetched.Count} item{(notFetched.Count == 1 ? string.Empty : "s")}: {Names(notFetched, notFetched.Count)}",
                    string.Join("\n", notFetched));
            }

            var checkedItems = plan.Unpriced.Where(n => !notFetched.Contains(n)).ToList();
            var count = checkedItems.Count;

            // Renomaly, 2026-12-15: an item whose prices are all too old says so, with the cheapest of them.
            var unpriced = checkedItems.ToHashSet(StringComparer.Ordinal);
            var onlyOld = plannerSkippedOld.Where(o => unpriced.Contains(ItemSources.Name(o.Key))).OrderBy(o => ItemSources.Name(o.Key), StringComparer.Ordinal).ToList();
            var why = onlyOld.Count >= count ? "with only prices too old to use" : "with no usable listings";
            if (count > 0)
            {
                Amber(
                    $"Not in this plan · {count} item{(count == 1 ? string.Empty : "s")} {why}: {Names(checkedItems, count)}",
                    string.Join("\n", checkedItems));
            }

            var nowUtc = DateTimeOffset.UtcNow;
            ImGui.PushTextWrapPos(0);
            foreach (var (itemId, old) in onlyOld.Take(8))
            {
                ImGui.TextColored(Theme.Muted, $"{ItemSources.Name(itemId)} · only on {old.World} · {MarketRun.WithTax(old.Unit):N0} · seen {PriceAge.Ago(old.Uploaded, nowUtc)}, too old to use");
            }

            if (onlyOld.Count > 8)
            {
                ImGui.TextColored(Theme.Muted, $"and {onlyOld.Count - 8} more with only old prices");
            }

            if (onlyOld.Count > 0)
            {
                ImGui.TextColored(Theme.Faint, "To buy from old prices, raise \"Ignore market prices older than\" in More preferences.");
            }

            ImGui.PopTextWrapPos();
        }

        if (plan.Merchants.Unreachable.Count > 0)
        {
            var count = plan.Merchants.Unreachable.Count;
            Amber($"Get these yourself · EstateKeeper can't travel to {(count == 1 ? "its merchant" : "their merchants")}{(LifestreamTravel.IsAvailable ? string.Empty : " without Lifestream")}: {Names(plan.Merchants.Unreachable.Select(i => i.Name), count)}");
        }

        if (plan.Unreachable.Count > 0)
        {
            Widgets.Hint($"Install Lifestream to buy on other worlds: {string.Join(", ", plan.Unreachable.Select(i => $"{i.Name} ({i.World})"))}.");
        }

        if (!ShoppingRun.CanChangeWorld && view.Pieces > 0)
        {
            Widgets.Hint("Lifestream isn't installed, so this plan only buys on the world you're on. The planner and Export list still work.");
        }

        if (!ShoppingRun.CanWalk && (plan.Merchants.Stops.Count > 0 || plan.Market.Count > 0))
        {
            Widgets.Hint("Install vnavmesh and EstateKeeper walks to each merchant and market board too. Without it, you walk there and it carries on.");
        }
    }

    /// <summary>"Preferences for this run": what isn't on the planner's own row, for this project's runs only.</summary>
    private void DrawRunPreferences(DecorProject? project, string name, ShoppingPlanner.View view)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.SetNextWindowSize(new Vector2(460 * scale, 0));
        using var popup = ImRaii.Popup("##run-preferences");
        if (!popup)
        {
            return;
        }

        var style = ImGui.GetStyle();
        var defaults = plugin.Planner.Defaults;
        var prefs = view.Preferences;
        var set = plugin.Planner.OverridesOf(project);
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(Theme.Text, "Preferences for this run");
        }

        Widgets.Hint($"{name} · changes here don't touch your defaults");

        void Label(string text, bool changed, string? under = null)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Text, text);
            if (changed)
            {
                ImGui.SameLine(0, 0);
                ImGui.TextColored(Theme.Accent, " · changed");
            }

            if (under is not null && ImGui.IsItemHovered())
            {
                Widgets.Tooltip(under);
            }
        }

        // A hairline under each row and an optional quiet note, as in the mock-up.
        void EndRow(string? under = null)
        {
            if (under is not null)
            {
                ImGui.SetCursorPosY(ImGui.GetCursorPosY() - style.ItemSpacing.Y);
                ImGui.TextColored(Theme.Faint, under);
            }

            var at = ImGui.GetCursorScreenPos();
            ImGui.GetWindowDrawList().AddLine(at, at + new Vector2(ImGui.GetContentRegionAvail().X, 0), ImGui.GetColorU32(Theme.WithAlpha(Theme.Border, 0.6f)));
            ImGuiHelpers.ScaledDummy(2f);
        }

        void Number(string id, string label, bool changed, long value, int step, int max, string unit, string help, Action<RunOverrides, ShoppingPreferences, long> apply)
        {
            Label(label, changed, help);

            // Every box keeps room for "gil", so the boxes line up whether or not a row has a unit.
            var unitWidth = ImGui.CalcTextSize("gil").X + style.ItemInnerSpacing.X;
            Widgets.SameLineRight((90 * scale) + unitWidth);
            ImGui.SetNextItemWidth(90 * scale);
            var number = (int)Math.Clamp(value, 0, max);
            if (Widgets.NumberBox(id, ref number, 0, max))
            {
                long chosen = Math.Clamp(number, 0, max);
                ChangeRun(project, (o, d) => apply(o, d, chosen));
            }

            if (unit.Length > 0)
            {
                ImGui.SameLine(0, style.ItemInnerSpacing.X);
                ImGui.TextColored(Theme.Muted, unit);
            }

            EndRow();
        }

        void Switch(string id, string label, bool changed, bool value, string help, Action<RunOverrides, ShoppingPreferences, bool> apply, string? under = null)
        {
            Label(label, changed, help);
            Widgets.SameLineRight(ImGui.GetFrameHeight() * 0.8f * 1.8f);
            var current = value;
            if (Widgets.Toggle(id, ref current))
            {
                ChangeRun(project, (o, d) => apply(o, d, current));
            }

            EndRow(under);
        }

        Widgets.Eyebrow("Travel");
        Number("##run-world", "An extra world must save", set?.WorldThreshold is not null, prefs.WorldThreshold, 5_000, 100_000_000, "gil",
            "Balanced only adds a world to the route when it saves at least this much.",
            (o, d, v) => o.WorldThreshold = v == d.WorldThreshold ? null : v);
        Number("##run-transfer", "A data centre transfer must save", set?.TransferThreshold is not null, prefs.TransferThreshold, 10_000, 100_000_000, "gil",
            "Balanced only travels to another data centre when it saves at least this much.",
            (o, d, v) => o.TransferThreshold = v == d.TransferThreshold ? null : v);
        Switch("##run-home", "Return home when done", set?.ReturnHome is not null, prefs.ReturnHome,
            "Goes back to your home world after the last market board.",
            (o, d, v) => o.ReturnHome = v == d.ReturnHome ? null : v);

        Widgets.Eyebrow("Buying");
        Number("##run-excess", "Extra pieces allowed", set?.MaxExcess is not null, prefs.MaxExcess, 1, 99, string.Empty,
            "How many more than you need the run may buy of one item, when only bigger stacks are for sale.",
            (o, d, v) => o.MaxExcess = v == d.MaxExcess ? null : (int)v);
        {
            // What another world may charge when a planned listing is gone (Renomaly approved
            // estatekeeper/continue-run-concept.png, 2026-12-15).
            Label("When a planned listing is gone", set?.Fallback is not null, "What another seller or world may charge for the same piece. The run's total limit always applies.");
            var ruleWidth = 250 * scale;
            Widgets.SameLineRight(ruleWidth);
            ImGui.SetNextItemWidth(ruleWidth);
            using (var combo = ImRaii.Combo("##run-fallback", FallbackCeiling.Labels[(int)prefs.Fallback]))
            {
                if (combo)
                {
                    for (var i = 0; i < FallbackCeiling.Labels.Length; i++)
                    {
                        if (ImGui.Selectable(FallbackCeiling.Labels[i], i == (int)prefs.Fallback) && i != (int)prefs.Fallback)
                        {
                            var picked = (FallbackRule)i;
                            ChangeRun(project, (o, d) => o.Fallback = picked == d.Fallback ? null : picked);
                        }
                    }
                }
            }

            EndRow("what another seller or world may charge for the same piece");
            if (prefs.Fallback == FallbackRule.Limited)
            {
                Number("##run-fallback-percent", "Another seller or world may cost up to", set?.FallbackPercent is not null, prefs.FallbackPercent, 5, 500, "%",
                    "Above the price first planned, compared before tax. Never above an earlier fallback.",
                    (o, d, v) => o.FallbackPercent = v == d.FallbackPercent ? null : (int)v);
            }
        }

        Switch("##run-retrieval", "Count pieces to retrieve as owned", set?.CountRetrieval is not null, prefs.CountRetrieval,
            "Pieces in retainers and storerooms. Off = buy them again.",
            (o, d, v) => o.CountRetrieval = v == d.CountRetrieval ? null : v, "off = buy them again");
        {
            // The list's own age limit for market prices (Renomaly approved estatekeeper/old-prices-concept.png, 2026-12-15).
            var hours = (int)Math.Round(prefs.MaxPriceAgeHours);
            var usual = (int)Math.Round(defaults.MaxPriceAgeHours);
            var ages = PriceAge.Choices.Append(hours).Append(usual).Distinct().Order().ToList();
            Label("Ignore market prices older than", set?.MaxPriceAgeHours is not null,
                "Older prices are often sold or undercut. A run that finds one gone moves to the next cheapest world.");
            var ageWidth = 150 * scale;
            Widgets.SameLineRight(ageWidth);
            ImGui.SetNextItemWidth(ageWidth);
            using (var combo = ImRaii.Combo("##run-price-age", PriceAge.Label(hours)))
            {
                if (combo)
                {
                    foreach (var age in ages)
                    {
                        if (ImGui.Selectable(PriceAge.Label(age), age == hours) && age != hours)
                        {
                            var picked = age;
                            ChangeRun(project, (o, d) => o.MaxPriceAgeHours = picked == (int)Math.Round(d.MaxPriceAgeHours) ? null : picked);
                        }
                    }
                }
            }

            EndRow();
        }
        Switch("##run-placed", "Count pieces placed in another house", set?.CountPlacedElsewhere is not null, prefs.CountPlacedElsewhere,
            "On = pieces placed in your other houses count as owned, so the run doesn't buy them.",
            (o, d, v) => o.CountPlacedElsewhere = v == d.CountPlacedElsewhere ? null : v);

        Widgets.Eyebrow("Worlds to skip");
        foreach (var world in defaults.ExcludedWorlds)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Muted);
            ImGui.Button($"{world}##run-default-skip");
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("From your defaults. Change it in Settings › Shopping.");
            }

            ImGui.SameLine();
        }

        string? remove = null;
        foreach (var world in set?.ExcludedWorlds ?? [])
        {
            if (WorldChip(world, "run-skip"))
            {
                remove = world;
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Skipped for this list's runs. Click to remove.");
            }

            ImGui.SameLine();
        }

        if (remove is not null)
        {
            ChangeRun(project, (o, _) => o.ExcludedWorlds.Remove(remove));
        }

        if (WorldPicker(plugin.Worlds, "##run-skip-add", view.Region, prefs.ExcludedWorlds) is { } added)
        {
            ChangeRun(project, (o, _) => o.ExcludedWorlds.Add(added));
        }

        ImGuiHelpers.ScaledDummy(6f);
        var hasChanges = set is not null && (set.Strategy is not null || set.Scope is not null || set.TolerancePercent is not null || set.KeepGil is not null
            || set.WorldThreshold is not null || set.TransferThreshold is not null || set.ReturnHome is not null || set.MaxExcess is not null
            || set.CountRetrieval is not null || set.CountPlacedElsewhere is not null || set.MaxPriceAgeHours is not null || set.Fallback is not null || set.FallbackPercent is not null || set.ExcludedWorlds.Count > 0);
        using (ImRaii.Disabled(!hasChanges))
        {
            ImGui.PushStyleColor(ImGuiCol.Button, Vector4.Zero);
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Accent);
            if (ImGui.Button("Reset to my defaults"))
            {
                ChangeRun(project, (o, _) => ClearPreferences(o));
            }

            ImGui.PopStyleColor(2);
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                Widgets.Tooltip("Drops everything this list changed, here and on the planner's own row. Items you left out stay left out.");
            }
        }

        var saveWidth = ImGui.CalcTextSize("Save as my defaults").X + ImGui.CalcTextSize("Done").X + (style.FramePadding.X * 4) + style.ItemSpacing.X;
        Widgets.SameLineRight(saveWidth);
        using (ImRaii.Disabled(!hasChanges))
        {
            if (ImGui.Button("Save as my defaults"))
            {
                var config = plugin.Configuration;
                config.ShoppingStrategy = (int)prefs.Strategy;
                config.ShoppingScope = (int)prefs.Scope;
                config.ShoppingWorldThreshold = prefs.WorldThreshold;
                config.ShoppingTransferThreshold = prefs.TransferThreshold;
                config.ShoppingPriceCap = prefs.TolerancePercent;
                config.ShoppingMinGil = prefs.KeepGil;
                config.ShoppingMaxExcess = prefs.MaxExcess;
                config.ShoppingReturnHome = prefs.ReturnHome;
                config.DecorCountRetrieval = prefs.CountRetrieval;
                config.PriceHistoricalHours = prefs.MaxPriceAgeHours;
                config.PriceStaleHours = Math.Min(config.PriceStaleHours, config.PriceHistoricalHours);
                config.PriceWarnHours = Math.Min(config.PriceWarnHours, config.PriceStaleHours);
                config.DecorCountPlacedElsewhere = prefs.CountPlacedElsewhere;
                config.ShoppingFallbackRule = (int)prefs.Fallback;
                config.ShoppingFallbackPercent = prefs.FallbackPercent;
                config.ShoppingExcludedWorlds = [.. prefs.ExcludedWorlds];
                plugin.SaveConfiguration();
                ChangeRun(project, (o, _) => ClearPreferences(o));
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip("Copies this list's preferences to Settings › Shopping, for every list.");
        }

        ImGui.SameLine();
        if (Widgets.PrimaryButton("Done"))
        {
            ImGui.CloseCurrentPopup();
        }
    }

    private static void ClearPreferences(RunOverrides overrides)
    {
        overrides.Strategy = null;
        overrides.Scope = null;
        overrides.WorldThreshold = null;
        overrides.TransferThreshold = null;
        overrides.TolerancePercent = null;
        overrides.KeepGil = null;
        overrides.MaxExcess = null;
        overrides.ReturnHome = null;
        overrides.CountRetrieval = null;
        overrides.CountPlacedElsewhere = null;
        overrides.MaxPriceAgeHours = null;
        overrides.Fallback = null;
        overrides.FallbackPercent = null;
        overrides.ExcludedWorlds.Clear();
    }

    /// <summary>A removable world chip. Returns true when it's clicked.</summary>
    internal static bool WorldChip(string world, string id)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, Theme.WithAlpha(Theme.Danger, 0.18f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.WithAlpha(Theme.Danger, 0.30f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Theme.WithAlpha(Theme.Danger, 0.40f));
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Danger);
        var clicked = ImGui.Button($"{world} ×##{id}-{world}");
        ImGui.PopStyleColor(4);
        return clicked;
    }

    /// <summary>"+ Add a world": the region's worlds that aren't picked yet. Returns the one chosen.</summary>
    internal static string? WorldPicker(WorldDirectory worlds, string id, string region, IReadOnlyCollection<string> taken)
    {
        string? chosen = null;
        ImGui.SetNextItemWidth(ImGui.CalcTextSize("+ Add a world").X + (ImGui.GetStyle().FramePadding.X * 2) + ImGui.GetFrameHeight());
        using var combo = ImRaii.Combo(id, "+ Add a world", ImGuiComboFlags.HeightLarge);
        if (!combo)
        {
            return null;
        }

        foreach (var centre in worlds.Worlds
            .Where(w => region.Length == 0 || string.Equals(worlds.RegionOf(w.Name), region, StringComparison.OrdinalIgnoreCase))
            .Where(w => !taken.Contains(w.Name, StringComparer.OrdinalIgnoreCase))
            .GroupBy(w => w.DataCenter)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            ImGui.TextColored(Theme.Faint, centre.Key.ToUpperInvariant());
            foreach (var world in centre.OrderBy(w => w.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (ImGui.Selectable($"{world.Name}##{id}-{world.Name}"))
                {
                    chosen = world.Name;
                }
            }
        }

        return chosen;
    }
}
