using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>The main EstateKeeper window: a lottery hero card, then the schedule or your characters.</summary>
internal sealed class MainWindow : Window
{
    private const int ScheduleEvents = 6;
    private static readonly string[] Views = ["Schedule", "Characters"];

    private readonly Plugin plugin;
    private IDisposable? style;
    private int view;

    public MainWindow(Plugin plugin)
        : base("EstateKeeper###EstateKeeperMain")
    {
        this.plugin = plugin;
        BgAlpha = 0.98f;
        Size = new Vector2(440, 560);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(380, 420),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    public override void PreDraw() => style = Theme.Push();

    public override void PostDraw()
    {
        style?.Dispose();
        style = null;
    }

    public override void Draw()
    {
        var now = DateTimeOffset.UtcNow;

        DrawHeader();
        ImGuiHelpers.ScaledDummy(2f);
        DrawHero(now);
        ImGuiHelpers.ScaledDummy(6f);
        Widgets.Segmented("view", Views, ref view);
        ImGuiHelpers.ScaledDummy(4f);

        if (view == 0)
        {
            DrawSchedule(now);
        }
        else
        {
            DrawCharacters(now);
        }
    }

    private void DrawHeader()
    {
        using (plugin.Fonts.Title.Push())
        {
            ImGui.TextColored(Theme.Text, "Housing Lottery");
        }

        Widgets.SameLineRight(ImGui.GetFrameHeight());
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
        if (ImGuiComponents.IconButton("##settings", FontAwesomeIcon.Cog))
        {
            plugin.ToggleConfigUi();
        }

        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Settings");
        }

        var worlds = plugin.Configuration.WatchedWorlds;
        if (worlds.Count == 0)
        {
            ImGui.TextColored(Theme.Faint, "No worlds watched. Add one in Settings.");
            return;
        }

        for (var i = 0; i < worlds.Count; i++)
        {
            if (i > 0)
            {
                ImGui.SameLine(0, 6 * ImGuiHelpers.GlobalScale);
            }

            Widgets.Pill(worlds[i], Theme.Accent);
        }
    }

    private void DrawHero(DateTimeOffset now)
    {
        var state = plugin.Store.Clock.StateAt(now);
        var color = Theme.PhaseColor(state.Phase);
        var isEntry = state.Phase == LotteryPhase.Entry;

        Widgets.Card("##hero", 196 * ImGuiHelpers.GlobalScale, () => DrawHeroBody(state, color, isEntry));
    }

    private void DrawHeroBody(LotteryState state, Vector4 color, bool isEntry)
    {
        Widgets.Pill(isEntry ? "Entry period" : "Results period", color);

        using (plugin.Fonts.Display.Push())
        {
            ImGui.TextColored(Theme.Text, AlertMessages.Countdown(state.Remaining));
        }

        ImGui.TextColored(Theme.Muted, isEntry ? "until entries close" : "until results close");
        ImGui.SameLine();
        ImGui.TextColored(Theme.Faint, Theme.LocalDate(state.PhaseEndsAt));

        ImGuiHelpers.ScaledDummy(2f);
        Widgets.ProgressLine(state.Progress, color);
        ImGuiHelpers.ScaledDummy(2f);

        Widgets.Hint(isEntry
            ? "One entry per character this cycle. The plot price is held as a deposit."
            : "Winners claim before results close. Losing entries refund at the placard for 90 days.");
    }

    private void DrawSchedule(DateTimeOffset now)
    {
        var events = plugin.Store.Clock.UpcomingEvents(now, ScheduleEvents);
        Widgets.Eyebrow("Coming up");

        foreach (var ev in events)
        {
            var color = ev.Kind == LotteryEventKind.EntryCloses ? Theme.Results : Theme.Entry;
            var when = $"in {AlertMessages.Duration(ev.At - now)}";

            Widgets.Dot(color);
            ImGui.SameLine();
            ImGui.BeginGroup();
            ImGui.TextColored(Theme.Text, ev.Title);
            ImGui.TextColored(Theme.Faint, Theme.LocalDate(ev.At));
            ImGui.EndGroup();

            Widgets.SameLineRight(Widgets.PillWidth(when));
            Widgets.Pill(when, Theme.Muted);
            ImGuiHelpers.ScaledDummy(2f);
        }
    }

    private void DrawCharacters(DateTimeOffset now)
    {
        var characters = plugin.Store.Characters.All;
        if (characters.Count == 0)
        {
            ImGuiHelpers.ScaledDummy(16f);
            ImGui.TextColored(Theme.Text, "No characters yet");
            Widgets.Hint("Log in once with each character you want to track. EstateKeeper remembers them automatically.");
            return;
        }

        var watched = plugin.Configuration.WatchedWorlds;
        var current = Plugin.PlayerState.IsLoaded ? Plugin.PlayerState.ContentId : 0UL;

        foreach (var group in characters.GroupBy(c => c.AccountTag))
        {
            Widgets.Eyebrow($"{group.Key ?? "No account label"}  ·  {group.Count()}");
            foreach (var character in group)
            {
                DrawCharacterRow(character, current, watched, now);
            }

            ImGuiHelpers.ScaledDummy(4f);
        }

        if (characters.Any(c => c.AccountTag is null))
        {
            Widgets.Hint("Tip: add account labels in Settings so EstateKeeper knows which characters share a service account.");
        }
    }

    private static void DrawCharacterRow(TrackedCharacter character, ulong current, List<string> watched, DateTimeOffset now)
    {
        var isCurrent = character.ContentId == current;
        var onWatched = watched.Contains(character.HomeWorldName, StringComparer.OrdinalIgnoreCase);

        Widgets.Avatar(character.Name, isCurrent ? Theme.Entry : Theme.Accent);
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.TextColored(Theme.Text, character.Name);
        ImGui.TextColored(onWatched ? Theme.Muted : Theme.Faint, character.HomeWorldName);
        ImGui.EndGroup();

        var status = isCurrent ? "Online" : AlertMessages.Ago(now - character.LastSeen);
        Widgets.SameLineRight(Widgets.PillWidth(status));
        Widgets.Pill(status, isCurrent ? Theme.Entry : Theme.Faint);
    }
}
