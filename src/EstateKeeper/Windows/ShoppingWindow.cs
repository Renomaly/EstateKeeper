using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace EstateKeeper.Windows;

/// <summary>
/// The shopping run's own window (Renomaly approved shopping-window-concept.png, 2026-12-13): pops out on Start with
/// Pause, Resume and Stop, the item being bought, what's next with Universalis links, and what's done. When the run
/// ends it shows the report. Closing it doesn't stop the run; "/estate shop" opens it again.
/// </summary>
internal sealed class ShoppingWindow : Window
{
    private readonly Plugin plugin;
    private long confirmedLimit = -1;
    private string confirmedFor = string.Empty;
    private IDisposable? style;

    public ShoppingWindow(Plugin plugin)
        : base("EstateKeeper · Shopping run###estatekeeper-shopping", ImGuiWindowFlags.NoCollapse)
    {
        this.plugin = plugin;
        Size = new Vector2(520, 560);
        SizeCondition = ImGuiCond.FirstUseEver;
        BgAlpha = 1f;
        WindowOptions.NoMenu(this);

        // Shows or hides the main window from the title bar (Renomaly, 2026-12-14), in place of a checkbox.
        TitleBarButtons.Add(new TitleBarButton
        {
            Icon = FontAwesomeIcon.WindowRestore,
            IconOffset = new Vector2(-4, 1), // Leaves a clear gap before the close button (Renomaly, 2026-12-14).
            Click = _ => plugin.ToggleMainWindow(),
            ShowTooltip = () => ImGui.SetTooltip(plugin.MainWindowOpen ? "Hide the main EstateKeeper window" : "Show the main EstateKeeper window"),
        });
    }

    /// <summary>Gets or sets a value indicating whether the window shows the plan instead of the last report.</summary>
    public bool ShowPlan { get; set; }

    public override void PreDraw()
    {
        WindowOptions.Apply(this, plugin.Configuration, ImGuiWindowFlags.NoCollapse);
        var run = plugin.Shopping;
        var name = !run.Running && PlanShown(run) && plugin.ShoppingPreview is { } preview ? preview.ProjectName : run.ProjectName;
        WindowName = (name.Length > 0 ? $"EstateKeeper · Shopping run · {name}" : "EstateKeeper · Shopping run") + "###estatekeeper-shopping";
        style = Theme.Push();
    }

    public override void PostDraw()
    {
        style?.Dispose();
        style = null;
    }

    public override void Draw()
    {
        var run = plugin.Shopping;
        var style = ImGui.GetStyle();

        if (!run.Running && PlanShown(run))
        {
            if (plugin.ShoppingPreview is { } preview)
            {
                DrawPlan(preview);
            }
            else
            {
                Widgets.Hint("No shopping run yet. Open a project in the Decorate tab and click Review Shopping Run in its Shopping Planner.");
            }

            return;
        }

        // Header: step, Pause/Resume and Stop.
        var (current, total) = run.Steps;
        if (run.Running)
        {
            ImGui.TextColored(Theme.Text, $"Step {current} of {total}");
        }
        else
        {
            ImGui.TextColored(Theme.Text, "Run finished");
        }

        if (run.Running)
        {
            var pauseLabel = run.Paused ? "Resume" : run.PausePending ? "Pausing" : "Pause";
            var width = ImGui.CalcTextSize(pauseLabel).X + ImGui.CalcTextSize("Stop").X + (style.FramePadding.X * 4) + style.ItemSpacing.X;
            Widgets.SameLineRight(width);
            using (ImRaii.Disabled(run.PausePending))
            {
                if (run.Paused ? Widgets.PrimaryButton(pauseLabel) : ImGui.Button(pauseLabel))
                {
                    if (run.Paused)
                    {
                        run.Resume();
                    }
                    else
                    {
                        run.Pause();
                    }
                }
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(run.Paused ? "Carry on from the same item." : "Finishes the purchase in progress, then waits where you are.");
            }

            ImGui.SameLine();
            using (ImRaii.PushColor(ImGuiCol.Text, Theme.Danger))
            {
                if (ImGui.Button("Stop"))
                {
                    run.Stop();
                }
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Ends the run. Everything bought so far stays bought.");
            }
        }

        if (run.Status is { } status)
        {
            ImGui.TextColored(run.Paused ? Theme.Results : Theme.Muted, status);
        }

        var results = run.Report ?? run.Results;
        var now = run.Now;
        var bought = results.Sum(r => r.Bought) + (now?.Bought ?? 0);
        var spent = results.Sum(r => r.Spent);
        var planned = run.Planned;
        var fraction = run.Running ? (float)(current - 1) / Math.Max(1, total) : 1f;
        ImGui.SetNextItemWidth(-1);
        Widgets.ProgressLine(fraction, Theme.Entry);
        var gil = InventoryGil();
        ImGui.TextColored(Theme.Faint, $"{bought} of {planned.Pieces} pieces bought · {spent:N0} of {ShortGil(planned.Gil)} gil spent{(gil is { } have ? $" · you have {ShortGil(have)}" : string.Empty)}");
        ImGuiHelpers.ScaledDummy(4f);

        // Now.
        if (now is { } item)
        {
            using (ImRaii.PushColor(ImGuiCol.ChildBg, Theme.WithAlpha(Theme.Entry, 0.08f)))
            using (var card = ImRaii.Child("##shop-now", new Vector2(-1, ImGui.GetTextLineHeightWithSpacing() * 4.3f), true))
            {
                if (card)
                {
                    ImGui.TextColored(Theme.Entry, "NOW");
                    ImGui.TextColored(Theme.Text, item.Name);
                    ImGui.SameLine(0, 0);
                    ImGui.TextColored(Theme.Muted, $" · buying {Math.Min(item.Bought + 1, item.Wanted)} of {item.Wanted} · {item.Where}");
                    var cheapest = run.CheapestSeen is { } seen ? $" · cheapest listing {seen:N0}" : string.Empty;
                    ImGui.TextColored(Theme.Faint, item.Cap is { } cap ? $"Up to {cap:N0} each{cheapest}" : cheapest.TrimStart(' ', '·'));
                    Link("Open on Universalis", item.ItemId);
                }
            }
        }

        // Next.
        var upcoming = run.Upcoming;
        if (upcoming.Count > 0 || run.ReturnsTo is not null)
        {
            Widgets.Eyebrow("Next");
            using var table = ImRaii.Table("##shop-next", 3, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.BordersInnerH);
            if (table)
            {
                ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthStretch, 1.1f);
                ImGui.TableSetupColumn("Link", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("Universalis").X);
                foreach (var next in upcoming.Take(12))
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted($"{next.Name} ×{next.Quantity}");
                    ImGui.TableNextColumn();
                    ImGui.TextColored(Theme.Faint, $"{next.Where} · up to {next.Cap:N0}");
                    ImGui.TableNextColumn();
                    Link($"Universalis##next-{next.ItemId}-{next.Where}", next.ItemId);
                }

                if (upcoming.Count > 12)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextColored(Theme.Faint, $"and {upcoming.Count - 12} more");
                }

                if (run.ReturnsTo is { } home)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted($"Return to {home}");
                    ImGui.TableNextColumn();
                    ImGui.TextColored(Theme.Faint, "home world");
                }
            }
        }

        // Done.
        if (results.Count > 0)
        {
            Widgets.Eyebrow(run.Running ? "Done" : $"Report · bought {results.Sum(r => r.Bought)} of {results.Sum(r => r.Wanted)} · {spent:N0} gil");
            using var table = ImRaii.Table("##shop-done", 3, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.BordersInnerH);
            if (table)
            {
                ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableSetupColumn("Result", ImGuiTableColumnFlags.WidthStretch, 1.3f);
                ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthStretch, 0.8f);
                foreach (var line in results.Reverse())
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted($"{line.Name} ×{line.Wanted}");
                    ImGui.TableNextColumn();
                    var ok = line.Bought >= line.Wanted;
                    ImGui.PushStyleColor(ImGuiCol.Text, ok ? Theme.Entry : Theme.Results);
                    ImGui.TextWrapped(ok ? $"bought · {line.Spent:N0}" : $"{line.Bought} of {line.Wanted} · {line.Problem}");
                    ImGui.PopStyleColor();
                    ImGui.TableNextColumn();
                    ImGui.TextColored(Theme.Faint, line.Where);
                }
            }
        }
    }

    /// <summary>A project's run before it starts, handed over by the Decorate tab's Shopping Planner.</summary>
    internal sealed record Preview(ShoppingRun.RunPlan Plan, string ProjectName, ShoppingPlanner.View View, bool CanStart, Action Start);

    private bool PlanShown(ShoppingRun run) => ShowPlan || run.Report is null;

    /// <summary>
    /// "Review shopping run" (plan Phase 4; Renomaly approved estatekeeper/shopping-planner-concept.png, 2026-12-14):
    /// what the run buys, the most it may spend, which it enforces, and a tick before Start.
    /// </summary>
    private void DrawPlan(Preview preview)
    {
        var run = plugin.Shopping;
        var plan = preview.Plan;
        var view = preview.View;
        var prefs = view.Preferences;
        var style = ImGui.GetStyle();
        var auth = ShoppingPlanner.Authorise(view);
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(Theme.Text, "Review shopping run");
        }

        ImGui.TextColored(Theme.Muted, "Nothing is bought until you confirm.");
        ImGuiHelpers.ScaledDummy(2f);

        var gil = InventoryGil();
        var refused = gil is { } have ? auth.RefuseStart(have) : null;
        var merchants = plan.Merchants.Stops.Select(st => (st.Vendor.Vendor.Name, st.Vendor.Vendor.Place)).Distinct().Count();
        var transfers = view.Route?.Transfers ?? 0;
        var route = new List<string>();
        if (merchants > 0)
        {
            route.Add($"{merchants} merchant{(merchants == 1 ? string.Empty : "s")}");
        }

        if (plan.Market.Count > 0)
        {
            route.Add($"{plan.Market.Count} world{(plan.Market.Count == 1 ? string.Empty : "s")}");
            route.Add($"{transfers} data centre transfer{(transfers == 1 ? string.Empty : "s")}");
        }

        var scope = !ShoppingRun.CanChangeWorld ? "this world only" : prefs.Scope switch
        {
            Core.Decorating.TravelScope.HomeWorld => $"{view.Home} only",
            Core.Decorating.TravelScope.DataCentre => $"{plugin.Worlds.DataCenterOf(view.Home)} data centre",
            _ => view.Region.Replace('-', ' '),
        };
        var (needed, free) = InventorySpace(plan);
        var travels = plan.Market.Any(m => !m.World.Equals(view.Home, StringComparison.OrdinalIgnoreCase));
        using (var table = ImRaii.Table("##review", 2, ImGuiTableFlags.SizingStretchProp))
        {
            if (table)
            {
                ImGui.TableSetupColumn("What", ImGuiTableColumnFlags.WidthStretch, 0.9f);
                ImGui.TableSetupColumn("Value", ImGuiTableColumnFlags.WidthStretch, 1.1f);
                void Row(string label, string value, System.Numerics.Vector4? colour = null, bool strong = false)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextColored(strong ? Theme.Text : Theme.Muted, label);
                    ImGui.TableNextColumn();
                    ImGui.PushStyleColor(ImGuiCol.Text, colour ?? Theme.Text);
                    ImGui.TextWrapped(value);
                    ImGui.PopStyleColor();
                }

                Row("Strategy", $"{Core.Decorating.StrategyResult.Label(prefs.Strategy)} · {scope}");
                Row("Buys", $"{view.Pieces} piece{(view.Pieces == 1 ? string.Empty : "s")} of {view.Items} item{(view.Items == 1 ? string.Empty : "s")}");
                Row("Route", route.Count > 0 ? string.Join(" · ", route) : "Nothing to buy");
                Row("Estimated total", $"{auth.Estimate:N0} gil");
                Row("Price tolerance", $"+{prefs.TolerancePercent}%");
                Row("Most this run may spend", $"{auth.Limit:N0} gil", strong: true);
                if (gil is { } owned)
                {
                    Row("You have", $"{ShortGil(owned)} gil", refused is null ? null : Theme.Danger);
                }

                Row("Keeps at least", $"{prefs.KeepGil:N0} gil");
                if (free is { } slots)
                {
                    Row("Inventory space", $"{needed} slot{(needed == 1 ? string.Empty : "s")} needed · {slots} free", needed > slots ? Theme.Results : Theme.Entry);
                    if (needed > slots)
                    {
                        Row("When bags are full", plugin.Configuration.ShoppingUseRetainers ? "Hands purchases to your retainers, then carries on" : "The run stops");
                    }
                }

                Row("Afterwards", prefs.ReturnHome && travels && view.Home.Length > 0 ? $"Returns to {view.Home}" : "Stays where the run ends");
            }
        }

        void Box(string text, System.Numerics.Vector4 colour)
        {
            ImGuiHelpers.ScaledDummy(2f);
            var pad = new System.Numerics.Vector2(10, 7) * ImGuiHelpers.GlobalScale;
            var width = ImGui.GetContentRegionAvail().X;
            var size = ImGui.CalcTextSize(text, false, width - (pad.X * 2));
            var min = ImGui.GetCursorScreenPos();
            var max = min + new System.Numerics.Vector2(width, size.Y + (pad.Y * 2));
            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.WithAlpha(colour, 0.10f)), style.ChildRounding);
            draw.AddRect(min, max, ImGui.GetColorU32(Theme.WithAlpha(colour, 0.55f)), style.ChildRounding);
            ImGui.SetCursorScreenPos(min + pad);
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width - (pad.X * 2));
            ImGui.TextColored(colour, text);
            ImGui.PopTextWrapPos();
            ImGui.SetCursorScreenPos(new System.Numerics.Vector2(min.X, max.Y));
            ImGuiHelpers.ScaledDummy(2f);
        }

        if (refused is not null)
        {
            Box($"{refused} Lower \"Keep\" in the Shopping Planner, or leave items out.", Theme.Danger);
        }

        if (free is { } room && InventoryCapacityText(needed, room) is { } shortfall)
        {
            Box(
                plugin.Configuration.ShoppingUseRetainers
                    ? $"{shortfall} When your bags fill up, the run goes home and hands what it bought to your retainers, then carries on."
                    : $"{shortfall} The run stops when your inventory is full. Settings › Decorate can have it hand purchases to your retainers instead.",
                Theme.Results);
        }

        if (view.PricesFrom is { } from && DateTimeOffset.UtcNow - from > TimeSpan.FromHours(Math.Max(0.1, plugin.Configuration.PriceWarnHours)))
        {
            Box("Some prices are over an hour old. The run checks every listing at the market board before paying.", Theme.Results);
        }

        if (plan.Unpriced.Count > 0 || plan.NotBuyable.Count > 0 || plan.Merchants.Unreachable.Count > 0)
        {
            var left = plan.Unpriced.Count + plan.NotBuyable.Count + plan.Merchants.Unreachable.Count;
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Results);
            ImGui.TextWrapped($"{left} item{(left == 1 ? " isn't" : "s aren't")} in this run. The planner lists {(left == 1 ? "it" : "them")}.");
            ImGui.PopStyleColor();
        }

        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Faint);
        ImGui.TextWrapped(ShoppingRun.CanWalk
            ? "Automatic shopping uses Lifestream and vnavmesh to travel and buy for you. Third-party automation is used at your own risk."
            : "Automatic shopping travels and buys for you. Third-party automation is used at your own risk.");
        ImGui.PopStyleColor();
        ImGuiHelpers.ScaledDummy(2f);

        // The tick belongs to this limit: a plan that changes has to be confirmed again.
        var confirmed = confirmedLimit == auth.Limit && confirmedFor == preview.ProjectName;
        if (ImGui.Checkbox("I've checked the route and the spending limit", ref confirmed))
        {
            confirmedLimit = confirmed ? auth.Limit : -1;
            confirmedFor = preview.ProjectName;
        }

        var startWidth = ImGui.CalcTextSize("Back to planner").X + ImGui.CalcTextSize("Start shopping run").X + (style.FramePadding.X * 4) + style.ItemSpacing.X;
        ImGui.Dummy(System.Numerics.Vector2.Zero);
        Widgets.SameLineRight(startWidth);
        if (ImGui.Button("Back to planner"))
        {
            IsOpen = false;
            plugin.ShowMainWindow();
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(!confirmed || !preview.CanStart || refused is not null))
        {
            if (Widgets.PrimaryButton("Start shopping run"))
            {
                confirmedLimit = -1;
                preview.Start();
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip(refused is not null ? refused
                : !preview.CanStart ? "There's nothing to buy yet."
                : !confirmed ? "Tick the box first."
                : "Buys from merchants first, then travels to each world and buys from its market board. Stops on combat, low gil, a full inventory or Stop.");
        }

        if (run.Report is { Count: > 0 } report)
        {
            ImGuiHelpers.ScaledDummy(4f);
            ImGui.TextColored(Theme.Faint, $"Last run · bought {report.Sum(r => r.Bought)} of {report.Sum(r => r.Wanted)} ·");
            ImGui.SameLine();
            ImGui.TextColored(Theme.Accent, "See report");
            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }

            if (ImGui.IsItemClicked())
            {
                ShowPlan = false;
            }
        }
    }

    private static string? InventoryCapacityText(int needed, int free) => Core.Decorating.InventoryCapacity.Shortfall(needed, free);

    /// <summary>Gets the bag slots the run's purchases need and how many are free, or no free count when it can't be read.</summary>
    private static unsafe (int Needed, int? Free) InventorySpace(ShoppingRun.RunPlan plan)
    {
        var sheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Item>();
        var bought = plan.Merchants.Stops.SelectMany(st => st.Items).Select(i => (i.ItemId, i.Quantity))
            .Concat(plan.Market.SelectMany(m => m.Items).Select(i => (i.ItemId, i.Quantity)))
            .GroupBy(i => i.ItemId)
            .Select(g => (g.Sum(i => i.Quantity), sheet.GetRowOrDefault(g.Key) is { } row ? Math.Max(1, (int)row.StackSize) : 1, 0));
        var needed = Core.Decorating.InventoryCapacity.SlotsNeeded(bought);
        try
        {
            return (needed, (int)FFXIVClientStructs.FFXIV.Client.Game.InventoryManager.Instance()->GetEmptySlotsInBag());
        }
        catch (Exception)
        {
            return (needed, null);
        }
    }

    private static unsafe long? InventoryGil()
    {
        try
        {
            return FFXIVClientStructs.FFXIV.Client.Game.InventoryManager.Instance()->GetGil();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string ShortGil(long gil) => EstateKeeper.Core.Housing.Gil.Short(gil);

    private static void Link(string label, uint itemId)
    {
        var text = label.Split("##")[0];
        ImGui.TextColored(Theme.Accent, text);
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        if (ImGui.IsItemClicked())
        {
            Dalamud.Utility.Util.OpenLink($"https://universalis.app/market/{itemId}");
        }
    }
}
