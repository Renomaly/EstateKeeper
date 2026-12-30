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

    private readonly Plugin plugin;
    private int page;
    private bool looking;
    private bool owns;
    private bool fc;
    private bool relocating;
    private bool decorating;
    private OpensAt opens;
    private bool knownHouse;
    private bool knownApartment;
    private bool visitors;
    private bool visitorNames;

    public SetupWindow(Plugin plugin)
        : base("Set up EstateKeeper##ek-setup", WindowHeader.Flags | ImGuiWindowFlags.NoDocking)
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(380, 280) };
        BgAlpha = 1f;
        WindowOptions.NoMenu(this);
    }

    // A window that's only just opening takes the focus as it's first drawn, so this one takes it back after that.
    private FoldingWindow? opening;

    /// <summary>Keeps the wizard in front of the main window, which opens in this moment.</summary>
    /// <param name="main">The main window. It can take a few seconds to show, the first time after the plugin has loaded.</param>
    public void StayInFront(FoldingWindow main) => opening = IsOpen ? main : null;

    public override void PreDraw()
    {
        base.PreDraw();
        if (opening is { StillOpening: false })
        {
            opening = null;
            ImGui.SetNextWindowFocus();
        }
    }

    // Caretaker comes out once the window has its size: how many frames it has been drawn, or null once it came.
    private int? drawn;

    /// <summary>Gets where the window is, or null while it's closed. Caretaker introduces itself beside it.</summary>
    internal (Vector2 At, Vector2 Size)? Place => IsOpen && place.Size.X > 0 ? place : null;

    /// <summary>Gets the game's window around it, or null when it was taken out of that.</summary>
    internal (Vector2 At, Vector2 Size)? Screen { get; private set; }

    private (Vector2 At, Vector2 Size) place;

    /// <summary>Opens the wizard at its first page, starting from what EstateKeeper already knows.</summary>
    public void Open()
    {
        page = 0;
        var store = plugin.Store;
        owns = store.Estates.All.Any(e => e.Kind == Core.Estates.EstateKind.PersonalHouse);
        fc = store.Estates.All.Any(e => e.Kind == Core.Estates.EstateKind.FreeCompanyHouse);
        relocating = store.Data.Relocations.Count > 0;
        decorating = store.Data.DecorProjects.Count > 0;
        looking = store.Data.Budgets.Count > 0 || store.Data.Entries.Count > 0 || (!owns && !fc && !decorating);
        knownHouse = store.Estates.All.Any(e => e.CanBeDemolished);
        knownApartment = store.Estates.All.Any(e => !e.Shared && e.Kind == Core.Estates.EstateKind.Apartment);
        visitors = Features.VisitorAlerts && plugin.Configuration.VisitorAlerts;
        visitorNames = plugin.Configuration.VisitorChat;
        opens = plugin.Configuration.OpensAt;
        (drawn, place) = (0, default);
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
        BringCaretaker();
        var plan = page == 1 ? SetupPlan.For(Answers) : null;
        var (title, line) = plan is null ? ("Welcome", "Let's set up EstateKeeper") : ("Your setup", "What EstateKeeper will change");
        if (WindowHeader.DrawSea("setup", title, line, [WindowHeader.Close], greets: true) is not null)
        {
            IsOpen = false;
        }

        // The page scrolls; its buttons stay at the bottom, so they're visible at any window size or UI scale.
        var frame = WindowFrame.Of("setup");
        if (plan is null)
        {
            frame.Body(DrawQuestions);
            frame.Foot(
                [new WindowFrame.Button("skip", "Skip for now", () => IsOpen = false)],
                [new WindowFrame.Button("next", "Next", () => page = 1, Main: true)]);
            return;
        }

        frame.Body(() => DrawReview(plan));
        frame.Foot(
            [new WindowFrame.Button("back", "Back", () => page = 0)],
            [new WindowFrame.Button("apply", plugin.Configuration.SetupDone ? "Set it up" : $"Set up and open {Places.Name(Places.Of(plan.Start))}", () => Finish(plan), Main: true)]);
    }

    // It hops out of the picture in the header, from behind the islands (Renomaly, 2026-12-29).
    private void BringCaretaker()
    {
        var view = ImGui.GetMainViewport();
        place = (ImGui.GetWindowPos(), ImGui.GetWindowSize());
        Screen = ImGui.GetWindowViewport().ID == view.ID ? (view.WorkPos, view.WorkSize) : null;
        if (drawn is { } frames && (drawn = frames + 1) > 20)
        {
            drawn = null;
            plugin.Caretaker.Meet(place.At + new Vector2(place.Size.X * 0.72f, 64 * ImGuiHelpers.GlobalScale));
        }
    }

    private SetupAnswers Answers => new(looking, owns, fc, relocating, decorating, opens, knownHouse, knownApartment);

    // The first time, EstateKeeper opens as it's set up. From Settings the player goes back to what they were doing. There
    // was a page after this that only said it was done (Renomaly, 2026-12-25).
    private void Finish(SetupPlan plan)
    {
        var first = !plugin.Configuration.SetupDone;
        Apply(plan);
        IsOpen = false;
        if (first)
        {
            plugin.OpenMain(NavTarget.Open(plan.Start));
        }
        else
        {
            Plugin.NotificationManager.AddNotification(new Dalamud.Interface.ImGuiNotification.Notification
            {
                Title = "EstateKeeper",
                Content = "Set up as you answered",
                Type = Dalamud.Interface.ImGuiNotification.NotificationType.Success,
            });
        }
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
            Widgets.WrappedText(Theme.Muted, $"{Core.Money.GoalWords.Listed([.. Plugin.PlacesShown.Select(Places.Name)])} are always there, whatever you answer. You can run this again from Settings.");
        }
    }

    /// <summary>Asks where the window should open. Every place is there whatever the player answers.</summary>
    /// <param name="width">How wide it can be, in pixels.</param>
    private void DrawOpening(float width)
    {
        var top = ImGui.GetCursorScreenPos();
        var from = top.X;
        using (plugin.Fonts.Strong.Push())
        {
            ImGui.TextColored(Theme.Text, "Where should the window open?");
        }

        // A choice wider than its place is a menu.
        ImGui.SetCursorScreenPos(ImGui.GetCursorScreenPos() with { X = from });
        ImGuiHelpers.ScaledDummy(6f);
        ImGui.SetCursorScreenPos(ImGui.GetCursorScreenPos() with { X = from });
        var openings = Plugin.Openings;
        var chosen = Math.Max(0, openings.FindIndex(o => o.At == opens));
        Widgets.Segment[] segments = [.. openings.Select(o => new Widgets.Segment(o.Name))];
        if (Widgets.SegmentSwitchWidth(segments) <= width)
        {
            Widgets.SegmentSwitch("setup-opens", segments, ref chosen);
        }
        else
        {
            using var list = Widgets.PlainCombo("##setup-opens", openings[chosen].Name);
            for (var i = 0; list && i < openings.Count; i++)
            {
                if (ImGui.Selectable(openings[i].Name, i == chosen))
                {
                    chosen = i;
                }
            }
        }

        opens = openings[chosen].At;
        plugin.Caretaker.Light.Spot("setup:opens", top, new Vector2(from + width, ImGui.GetCursorScreenPos().Y));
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

        plugin.Caretaker.Light.Spot($"setup:{id}", at, at + new Vector2(width, tall * scale));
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

        if (OffersVisitors)
        {
            ImGuiHelpers.ScaledDummy(5f);
            DrawVisitors();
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
            Widgets.WrappedText(Theme.Muted, "This changes these alert switches and where the window opens. Everything else stays as it is. Settings › Notifications has a switch for every reminder, if you'd like more or fewer of them later.");
        }
    }

    // Only for someone with a house or an apartment (Renomaly, 2026-12-26).
    private bool OffersVisitors => Features.VisitorAlerts && Answers.OffersVisitors;

    /// <summary>Offers visitor notifications, which are off until the player ticks them here or in Settings.</summary>
    private void DrawVisitors()
    {
        var width = ImGui.GetContentRegionAvail().X;
        var tall = 0f;
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        var at = ImGui.GetCursorScreenPos();
        Choice("visitors", "Ring a doorbell when I have visitors", "While you're inside your home: a doorbell when someone arrives, and a soft chime when they leave.", at, width, ref visitors, ref tall);
        at.Y += tall;
        if (visitors)
        {
            tall = 0;
            Choice("visitorNames", "Tell me who it was", "Their name on a card and in your chat log. Only you see it.", at, width, ref visitorNames, ref tall);
            at.Y += tall;
        }

        ImGui.SetCursorScreenPos(at);
        ImGui.Dummy(Vector2.Zero);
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
        config.WarnFromFirstHouse = !a.DemolitionWarnings && !plugin.Store.Estates.All.Any(e => e.CanBeDemolished);
        config.RemindFromFirstEntry = !a.LotteryReminders && plugin.Store.Data.Entries.Count == 0;
        config.PriceDropAlerts |= a.PriceDrops;
        if (OffersVisitors)
        {
            // Turned on here, both sounds play. Someone who already chose one of them keeps that choice.
            if (visitors && !config.VisitorAlerts)
            {
                config.VisitorArrivals = config.VisitorDepartures = true;
            }

            config.VisitorAlerts = visitors;
            config.VisitorChat = visitors && visitorNames;
        }

        config.OpensAt = opens;
        config.SetupDone = true;
        plugin.SaveConfiguration();
    }
}
