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
/// relocating, decorating) and where the window should open, then sets up the alerts to match. Shown once on first use,
/// and again from Settings.
/// </summary>
internal sealed class SetupWindow : ThemedWindow
{
    private static readonly Vector2 FirstSize = new(560, 700);

    // On a low screen, or at a large UI scale, the questions stand two in a row so that all of them show.
    private static readonly Vector2 LowSize = new(900, 700);
    private const float TwoFrom = 720;

    private static readonly Widgets.Segment[] Openings = [.. new[] { "Where I left off" }.Concat(Places.All.Select(Places.Name)).Select(n => new Widgets.Segment(n))];

    private readonly Plugin plugin;
    private int page;
    private bool looking;
    private bool owns;
    private bool fc;
    private bool relocating;
    private bool decorating;
    private int opens;
    private SetupPlan? applied;

    public SetupWindow(Plugin plugin)
        : base("Set up EstateKeeper##ek-setup", WindowHeader.Flags | ImGuiWindowFlags.NoDocking)
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(380, 280) };
        BgAlpha = 1f;
        WindowOptions.NoMenu(this);
    }

    // A window that's only just opening takes the focus as it's drawn, so this one takes it back after that.
    private bool focus;

    /// <summary>Keeps the wizard in front of the main window, which opens in this moment.</summary>
    public void StayInFront() => focus = IsOpen;

    public override void PreDraw()
    {
        base.PreDraw();
        if (focus)
        {
            focus = false;
            ImGui.SetNextWindowFocus();
        }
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
        decorating = store.Data.DecorProjects.Count > 0;
        looking = store.Data.Budgets.Count > 0 || store.Data.Entries.Count > 0 || (!owns && !fc && !decorating);
        opens = Math.Clamp((int)plugin.Configuration.OpensAt, 0, Openings.Length - 1);
        IsOpen = true;
        BringToFront();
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

    public override void OnOpen() => WindowOptions.Centre(this, (ImGui.GetMainViewport().WorkSize.Y / ImGuiHelpers.GlobalScale) - 40 < FirstSize.Y ? LowSize : FirstSize);

    public override void Draw()
    {
        using var content = Theme.PushContent();
        var plan = page == 1 ? SetupPlan.For(Answers, plugin.Store.Data.Budgets.Count > 0) : null;
        var (title, line) = page switch
        {
            0 => ("Welcome", "Let's set up EstateKeeper"),
            1 => ("Your setup", "What EstateKeeper will change"),
            _ => ("All set", "Your alerts are ready"),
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
                var start = applied?.Start ?? MainTab.Overview;
                var open = new WindowFrame.Button("start", $"Open {Places.Name(Places.Of(start))}", () => Leave(start), Main: !goal);
                frame.Foot(
                    [new WindowFrame.Button("done", "Close", () => IsOpen = false)],
                    goal ? [open, new WindowFrame.Button("goal", "Add a housing goal", () => Leave(MainTab.Planner), Main: true)] : [open]);
                break;
        }
    }

    private SetupAnswers Answers => new(looking, owns, fc, relocating, decorating, (OpensAt)opens);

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
        Widgets.WrappedText(Theme.Text, "What are you doing with housing? Pick everything that applies, and EstateKeeper sets up its reminders to match.");
        ImGuiHelpers.ScaledDummy(3f);
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero))
        {
            const float Gap = 28;
            var scale = ImGuiHelpers.GlobalScale;
            var (from, room) = (ImGui.GetCursorScreenPos(), ImGui.GetContentRegionAvail().X);
            var columns = room >= TwoFrom * scale ? 2 : 1;
            var width = (room - ((columns - 1) * Gap * scale)) / columns;
            var (n, y, tall) = (0, 0f, 0f);
            Choice("looking", "I'm looking for a house", "Lottery entries, deadlines, odds and the best plots.", Next(), width, ref looking, ref tall);
            Choice("house", "I already own a house", "Demolition timers and visit reminders for your home.", Next(), width, ref owns, ref tall);
            Choice("company", "I manage a Free Company house", "Its demolition timer, counting visits by all your characters.", Next(), width, ref fc, ref tall);
            Choice("move", "I want to relocate", "A better plot for a home you already have, with the refund worked out.", Next(), width, ref relocating, ref tall);
            Choice("decorating", "I'm decorating", "Projects, layouts from Re:MakePlace and price alerts. No house needed.", Next(), width, ref decorating, ref tall);
            if (columns > 1)
            {
                // The free place beside the last one.
                var at = Next();
                Widgets.Rule(at, width);
                ImGui.SetCursorScreenPos(at + new Vector2(0, 9 * scale));
                DrawOpening(width);
                tall = Math.Max(tall, ImGui.GetCursorScreenPos().Y - at.Y);
            }

            ImGui.SetCursorScreenPos(from + new Vector2(0, y + tall));
            Widgets.Rule(from + new Vector2(0, y + tall), room);
            if (columns == 1)
            {
                ImGuiHelpers.ScaledDummy(9f);
                DrawOpening(room);
            }

            Vector2 Next()
            {
                if (n % columns == 0)
                {
                    (y, tall) = (y + tall, 0);
                }

                return from + new Vector2(n++ % columns * (width + (Gap * scale)), y);
            }
        }

        ImGuiHelpers.ScaledDummy(4f);
        using (plugin.Fonts.Note.Push())
        {
            Widgets.WrappedText(Theme.Muted, "House Hunt, Homes and Shopping are always there, whatever you answer. You can run this again from Settings.");
        }
    }

    /// <summary>Asks where the window should open. Every place is there whatever the player answers.</summary>
    /// <param name="width">How wide it can be, in pixels.</param>
    private void DrawOpening(float width)
    {
        var from = ImGui.GetCursorScreenPos().X;
        using (plugin.Fonts.Strong.Push())
        {
            ImGui.TextColored(Theme.Text, "Where should the window open?");
        }

        // A choice wider than its place is a menu.
        ImGui.SetCursorScreenPos(ImGui.GetCursorScreenPos() with { X = from });
        ImGuiHelpers.ScaledDummy(6f);
        ImGui.SetCursorScreenPos(ImGui.GetCursorScreenPos() with { X = from });
        if (Widgets.SegmentSwitchWidth(Openings) <= width)
        {
            Widgets.SegmentSwitch("setup-opens", Openings, ref opens);
        }
        else
        {
            using var list = Widgets.PlainCombo("##setup-opens", Openings[opens].Label);
            for (var i = 0; list && i < Openings.Length; i++)
            {
                if (ImGui.Selectable(Openings[i].Label, i == opens))
                {
                    opens = i;
                }
            }
        }

    }

    /// <summary>One thing the player may be doing: a box to tick, its name, and what it's for. All of it can be clicked.</summary>
    private void Choice(string id, string name, string about, Vector2 at, float width, ref bool on, ref float row)
    {
        const float words = 30;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        var lines = pen.Wrap(fonts.Note, about, (width / scale) - words);
        var tall = 11 + 21 + 1 + (lines.Count * 18.9f) + 11;
        row = Math.Max(row, tall * scale);
        Widgets.Rule(at, width);
        ImGui.SetCursorScreenPos(at);
        var clicked = ImGui.InvisibleButton($"##setup-{id}", new Vector2(width, tall * scale));
#if TEST_COMMANDS
        Qa.TestHook.Press($"setup.{id}", ref clicked, on);
#endif
        if (clicked)
        {
            on = !on;
        }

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
            Widgets.WrappedText(Theme.Muted, "This changes these alert switches and where the window opens. Everything else stays as it is, and you can change any of it later.");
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
        config.PriceDropAlerts |= a.PriceDrops;
        config.OpensAt = (OpensAt)opens;
        config.SetupDone = true;
        plugin.SaveConfiguration();
    }

    private void DrawDone()
    {
        Widgets.WrappedText(Theme.Text, "Settings › Notifications has a switch for every reminder, if you'd like more or fewer of them.");
        if (applied?.SuggestGoal == true)
        {
            ImGuiHelpers.ScaledDummy(4f);
            Widgets.WrappedText(Theme.Text, "Next, add a housing goal (size, districts, price) so that the plots, the chances and the plan fit what you're after.");
        }
    }
}
