using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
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
    private static readonly Vector2 FirstSize = new(560, 600);

    private readonly Plugin plugin;
    private IDisposable? style;
    private int page;
    private bool looking;
    private bool owns;
    private bool fc;
    private bool relocating;
    private SetupPlan? applied;

    public SetupWindow(Plugin plugin)
        : base("Set up EstateKeeper##ek-setup", WindowHeader.Flags | ImGuiWindowFlags.NoDocking)
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(380, 280) };
        BgAlpha = 1f;
        WindowOptions.NoMenu(this);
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

    public override void PreDraw() => style = Theme.Push(ownHeader: true);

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

    public override void OnOpen() => WindowOptions.Centre(this, FirstSize);

    public override void Draw()
    {
        using var content = Theme.PushContent();
        var plan = page == 1 ? SetupPlan.For(Answers, plugin.Store.Data.Budgets.Count > 0) : null;
        var (title, line) = page switch
        {
            0 => ("Welcome", "Let's set up EstateKeeper"),
            1 => ("Your setup", "What EstateKeeper will change"),
            _ => ("All set", "Your Overview and alerts are ready"),
        };
        if (WindowHeader.DrawSea("setup", title, line, [WindowHeader.Close], greets: true) is not null)
        {
            IsOpen = false;
        }

        // The page scrolls; its buttons stay at the bottom, so they're visible at any window size or UI scale.
        var frame = WindowFrame.Of("setup");
        switch (page)
        {
            case 0:
                frame.Body(DrawQuestions);
                frame.Foot(
                    [new WindowFrame.Button("skip", "Skip for now", () => IsOpen = false)],
                    [new WindowFrame.Button("next", "Next", () => page = 1, Main: true)]);
                break;
            case 1:
                frame.Body(() => DrawReview(plan!));
                frame.Foot(
                    [new WindowFrame.Button("back", "Back", () => page = 0)],
                    [new WindowFrame.Button("apply", "Set it up", () => Finish(plan!), Main: true)]);
                break;
            default:
                frame.Body(DrawDone);
                var goal = applied?.SuggestGoal == true;
                var overview = new WindowFrame.Button("overview", "Open the Overview", () => Leave(MainTab.Overview), Main: !goal);
                frame.Foot(
                    [new WindowFrame.Button("done", "Close", () => IsOpen = false)],
                    goal ? [overview, new WindowFrame.Button("goal", "Add a housing goal", () => Leave(MainTab.Planner), Main: true)] : [overview]);
                break;
        }
    }

    private SetupAnswers Answers => new(looking, owns, fc, relocating);

    private void Finish(SetupPlan plan)
    {
        Apply(plan);
        applied = plan;
        page = 2;
    }

    private void Leave(MainTab to)
    {
        plugin.OpenMain(NavTarget.Open(to));
        IsOpen = false;
    }

    private void DrawQuestions()
    {
        Widgets.WrappedText(Theme.Text, "What are you doing with housing? Pick everything that applies, and EstateKeeper sets up the Overview and its reminders to match.");
        ImGuiHelpers.ScaledDummy(3f);
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero))
        {
            Choice("looking", "I'm looking for a house", "Lottery entries, deadlines, odds and the best plots for your goals.", ref looking);
            Choice("house", "I already own a house", "Demolition timers and visit reminders for your home.", ref owns);
            Choice("company", "I manage a Free Company house", "The company house's demolition timer, counting visits by any of your characters in the company.", ref fc);
            Choice("move", "I want to relocate", "Finding a better plot for a home you already have, with the relocation refund worked out.", ref relocating);
        }

        Widgets.Rule(ImGui.GetCursorScreenPos(), ImGui.GetContentRegionAvail().X);
        ImGuiHelpers.ScaledDummy(4f);
        Widgets.Note("You can run this again from Settings.");
    }

    /// <summary>One thing the player may be doing: a box to tick, its name, and what it's for. All of it can be clicked.</summary>
    private void Choice(string id, string name, string about, ref bool on)
    {
        const float words = 30;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var at = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        var lines = pen.Wrap(fonts.Note, about, (width / scale) - words);
        var tall = 11 + 21 + 1 + (lines.Count * 18.9f) + 11;
        Widgets.Rule(at, width);
        if (ImGui.InvisibleButton($"##setup-{id}", new Vector2(width, tall * scale)))
        {
            on = !on;
        }

#if QA_BUILD
        Qa.QaProbe.MarkItem($"setup.{id}", on ? "selected" : null);
#endif
        var hovered = ImGui.IsItemHovered();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        Widgets.Outline(at, at + new Vector2(width, tall * scale), 9 * scale);
        Widgets.Tick(pen.At(0, 13), 18 * scale, on, hovered);
        pen.Write(fonts.Strong, words, 11, 21, Theme.Text, name);
        for (var i = 0; i < lines.Count; i++)
        {
            pen.Write(fonts.Note, words, 33 + (i * 18.9f), 18.9f, Theme.Muted, lines[i]);
        }
    }

    private void DrawReview(SetupPlan plan)
    {
        foreach (var line in plan.Summary)
        {
            var at = ImGui.GetCursorScreenPos();
            var scale = ImGuiHelpers.GlobalScale;
            Widgets.DrawIcon(FontAwesomeIcon.Check, at + new Vector2(6 * scale, ImGui.GetTextLineHeight() * 0.52f), 12 * scale, ImGui.GetColorU32(Theme.Good));
            ImGui.Indent(23 * scale);
            Widgets.WrappedText(Theme.Text, line);
            ImGui.Unindent(23 * scale);
        }

        if (Answers.WantsAPlot)
        {
            ImGuiHelpers.ScaledDummy(4f);
            DrawWorlds();
        }

        ImGuiHelpers.ScaledDummy(4f);
        Widgets.Rule(ImGui.GetCursorScreenPos(), ImGui.GetContentRegionAvail().X);
        ImGuiHelpers.ScaledDummy(4f);
        using (plugin.Fonts.Note.Push())
        {
            Widgets.WrappedText(Theme.Muted, "This replaces your current Overview layout and these alert switches. Everything else stays as it is, and you can change any of it later.");
        }
    }

    private void DrawWorlds()
    {
        var config = plugin.Configuration;
        Widgets.WrappedText(Theme.Text, config.WatchedWorlds.Count == 0
            ? "No worlds are watched for open plots yet."
            : $"Open plots are watched on {string.Join(", ", config.WatchedWorlds)}.");

        var homes = plugin.Store.Characters.All.Select(c => c.HomeWorldName)
            .Where(w => w.Length > 0 && !config.WatchedWorlds.Contains(w, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var end = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        for (var i = 0; i < homes.Count; i++)
        {
            var label = $"Also watch {homes[i]}";
            if (i > 0)
            {
                ImGui.SameLine();
                if (ImGui.GetCursorScreenPos().X + Widgets.SmallButtonWidth(label) > end)
                {
                    ImGui.NewLine();
                    Widgets.SmallButtonLine();
                }
            }
            else
            {
                Widgets.SmallButtonLine();
            }

            if (Widgets.SmallButton($"{label}##watch"))
            {
                config.WatchedWorlds.Add(homes[i]);
                plugin.SaveConfiguration();
            }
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
        Widgets.WrappedText(Theme.Text, "Use Customize on the Overview, or Settings › Notifications, to fine-tune what you see and hear.");
        if (applied?.SuggestGoal == true)
        {
            ImGuiHelpers.ScaledDummy(4f);
            Widgets.WrappedText(Theme.Text, "Next, add a housing goal (size, districts, budget) so recommendations, odds and the entry planner fit what you're after.");
        }
    }
}
