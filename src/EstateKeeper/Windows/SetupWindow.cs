using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Dashboard;

namespace EstateKeeper.Windows;

/// <summary>
/// The first-time setup wizard: asks what the player is doing with housing (looking, owns a house, runs an FC house,
/// relocating), then sets up the Overview and the alerts to match. Shown once on first use, and again from Settings.
/// </summary>
internal sealed class SetupWindow : Window
{
    private readonly Plugin plugin;
    private IDisposable? style;
    private int page;
    private bool looking;
    private bool owns;
    private bool fc;
    private bool relocating;
    private SetupPlan? applied;

    public SetupWindow(Plugin plugin)
        : base("Set up EstateKeeper##ek-setup", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoDocking)
    {
        this.plugin = plugin;
        Size = new Vector2(520, 520);
        SizeCondition = ImGuiCond.Appearing;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(420, 320) };
        BgAlpha = 0.98f;
    }

    /// <summary>Opens the wizard at its first page, starting from what EstateKeeper already knows.</summary>
    public void Open()
    {
        page = 0;
        applied = null;
        var store = plugin.Store;
        owns = store.Estates.All.Any(e => e.Kind == Core.Estates.EstateKind.PersonalHouse);
        fc = store.Estates.All.Any(e => e.Kind == Core.Estates.EstateKind.FreeCompanyHouse);
        relocating = store.Data.Relocations.Count > 0;
        looking = store.Data.Budgets.Count > 0 || store.Data.Entries.Count > 0 || (!owns && !fc);
        IsOpen = true;
        BringToFront();
    }

    public override void PreDraw() => style = Theme.Push();

    public override void PostDraw()
    {
        style?.Dispose();
        style = null;
    }

    public override void OnClose()
    {
        // Closing the wizard counts as an answer: it isn't shown again by itself. It's still in Settings.
        if (!plugin.Configuration.SetupDone)
        {
            plugin.Configuration.SetupDone = true;
            plugin.SaveConfiguration();
        }
    }

    public override void OnOpen()
    {
        // Centre it over the game window.
        var viewport = ImGui.GetMainViewport();
        Position = viewport.Pos + (viewport.Size / 2) - (new Vector2(520, 520) * ImGuiHelpers.GlobalScale / 2);
        PositionCondition = ImGuiCond.Appearing;
    }

    public override void Draw()
    {
        using var content = Theme.PushContent();
        var plan = page == 1 ? SetupPlan.For(Answers, plugin.Store.Data.Budgets.Count > 0) : null;

        // The page scrolls; its buttons stay pinned to the bottom so they're visible at any window size or UI scale.
        var footer = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y;
        using (var body = ImRaii.Child("##setup-body", new Vector2(0, -footer)))
        {
            if (body)
            {
                ImGui.PushTextWrapPos(0);
                switch (page)
                {
                    case 0:
                        DrawQuestions();
                        break;
                    case 1:
                        DrawReview(plan!);
                        break;
                    default:
                        DrawDone();
                        break;
                }

                ImGui.PopTextWrapPos();
            }
        }

        switch (page)
        {
            case 0:
                DrawQuestionsButtons();
                break;
            case 1:
                DrawReviewButtons(plan!);
                break;
            default:
                DrawDoneButtons();
                break;
        }
    }

    private SetupAnswers Answers => new(looking, owns, fc, relocating);

    private void DrawQuestions()
    {
        ImGui.TextColored(Theme.Text, "Welcome to EstateKeeper");
        ImGui.TextColored(Theme.Muted, "Tell EstateKeeper what you're doing with housing and it sets up the Overview and reminders to match. Pick everything that applies.");
        ImGuiHelpers.ScaledDummy(6f);

        Choice("I'm looking for a house", "Lottery entries, deadlines, odds and the best plots for your goals.", ref looking);
        Choice("I already own a house", "Demolition timers and visit reminders for your home.", ref owns);
        Choice("I manage a Free Company house", "The company house's demolition timer, counting visits by any of your characters in the company.", ref fc);
        Choice("I want to relocate", "Finding a better plot for a home you already have, with the relocation refund worked out.", ref relocating);

        ImGuiHelpers.ScaledDummy(4f);
        ImGui.TextColored(Theme.Faint, "You can run this again from Settings.");
    }

    private void DrawQuestionsButtons()
    {
        if (Widgets.PrimaryButton("Next"))
        {
            page = 1;
        }

        ImGui.SameLine();
        if (ImGui.Button("Skip for now"))
        {
            IsOpen = false;
        }
    }

    private static void Choice(string label, string detail, ref bool value)
    {
        ImGui.Checkbox($"{label}##setup-{label}", ref value);
        ImGui.Indent(ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X);
        ImGui.TextColored(Theme.Faint, detail);
        ImGui.Unindent(ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X);
        ImGuiHelpers.ScaledDummy(3f);
    }

    private void DrawReview(SetupPlan plan)
    {
        ImGui.TextColored(Theme.Text, "Here's what EstateKeeper will set up");
        ImGuiHelpers.ScaledDummy(4f);
        foreach (var line in plan.Summary)
        {
            Widgets.Dot(Theme.Accent);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Muted, line);
        }

        if (Answers.WantsAPlot)
        {
            ImGuiHelpers.ScaledDummy(4f);
            DrawWorlds();
        }

        ImGuiHelpers.ScaledDummy(6f);
        ImGui.TextColored(Theme.Faint, "This replaces your current Overview layout and these alert switches. Everything else stays as it is, and you can change any of it later.");
    }

    private void DrawReviewButtons(SetupPlan plan)
    {
        if (Widgets.PrimaryButton("Set it up"))
        {
            Apply(plan);
            applied = plan;
            page = 2;
        }

        ImGui.SameLine();
        if (ImGui.Button("Back"))
        {
            page = 0;
        }
    }

    private void DrawWorlds()
    {
        var config = plugin.Configuration;
        ImGui.TextColored(Theme.Muted, config.WatchedWorlds.Count == 0
            ? "No worlds are watched for open plots yet."
            : $"Open plots are watched on: {string.Join(", ", config.WatchedWorlds)}.");

        var homes = plugin.Store.Characters.All.Select(c => c.HomeWorldName)
            .Where(w => w.Length > 0 && !config.WatchedWorlds.Contains(w, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var world in homes)
        {
            if (ImGui.SmallButton($"Also watch {world}##watch-{world}"))
            {
                config.WatchedWorlds.Add(world);
                plugin.SaveConfiguration();
            }

            ImGui.SameLine();
        }

        if (homes.Count > 0)
        {
            ImGui.NewLine();
        }
    }

    private void Apply(SetupPlan plan)
    {
        var config = plugin.Configuration;
        config.DashboardOrder = plan.Order.ToList();
        config.DashboardChoices = new Dictionary<DashboardSection, bool>(plan.Shown);
        config.HiddenDashboard = null;

        var a = plan.Alerts;
        config.AlertEntryCloseDay = a.LotteryReminders;
        config.AlertEntryCloseHour = a.LotteryReminders;
        config.AlertResultsOpen = a.LotteryReminders;
        config.AlertResultsCloseDay = a.LotteryReminders;
        config.AlertResultsCloseHour = a.LotteryReminders;
        config.AlertUnclaimedWin = a.LotteryReminders || plugin.Store.Data.Entries.Count > 0;
        config.AlertUncollectedRefund = a.LotteryReminders || plugin.Store.Data.Entries.Count > 0;
        config.AlertEntryOpens = a.EntryPeriodBegins;
        config.AlertWatchedOpens = a.WatchedPlotOpens;
        config.AlertWatchedFavourable = a.FavourableOpportunity;
        config.DemolitionWarnings = a.DemolitionWarnings;
        config.SetupDone = true;
        plugin.SaveConfiguration();
    }

    private void DrawDone()
    {
        ImGui.TextColored(Theme.Entry, "All set");
        ImGui.TextColored(Theme.Muted, "Your Overview and alerts are ready. Use Customize on the Overview or Settings › Notifications to fine-tune them.");
        if (applied?.SuggestGoal == true)
        {
            ImGuiHelpers.ScaledDummy(6f);
            ImGui.TextColored(Theme.Muted, "Next, add a housing goal (size, districts, budget) so recommendations, odds and the entry planner fit what you're after.");
        }
    }

    private void DrawDoneButtons()
    {
        if (applied?.SuggestGoal == true)
        {
            if (Widgets.PrimaryButton("Add a housing goal"))
            {
                plugin.OpenMain(NavTarget.Open(MainTab.Planner));
                IsOpen = false;
            }

            ImGui.SameLine();
        }
        else if (Widgets.PrimaryButton("Open the Overview"))
        {
            plugin.OpenMain(NavTarget.Open(MainTab.Overview));
            IsOpen = false;
        }

        if (applied?.SuggestGoal == true)
        {
            if (ImGui.Button("Open the Overview"))
            {
                plugin.OpenMain(NavTarget.Open(MainTab.Overview));
                IsOpen = false;
            }

            ImGui.SameLine();
        }
        else
        {
            ImGui.SameLine();
        }

        if (ImGui.Button("Close"))
        {
            IsOpen = false;
        }
    }
}
