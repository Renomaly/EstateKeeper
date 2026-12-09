using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>The main EstateKeeper window: a lottery status card, the schedule and your characters.</summary>
internal sealed class MainWindow : Window
{
    private const int ScheduleEvents = 6;
    private readonly Plugin plugin;

    public MainWindow(Plugin plugin)
        : base("EstateKeeper###EstateKeeperMain")
    {
        this.plugin = plugin;
        Size = new Vector2(460, 520);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(380, 380),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    public override void Draw()
    {
        var now = DateTimeOffset.UtcNow;

        DrawHeader();
        DrawStatusCard(now);
        ImGuiHelpers.ScaledDummy(6f);

        using var tabs = ImRaii.TabBar("##main-tabs");
        if (!tabs)
        {
            return;
        }

        using (var tab = ImRaii.TabItem("Schedule"))
        {
            if (tab)
            {
                DrawSchedule(now);
            }
        }

        using (var tab = ImRaii.TabItem("Characters"))
        {
            if (tab)
            {
                DrawCharacters(now);
            }
        }
    }

    private void DrawHeader()
    {
        var worlds = plugin.Configuration.WatchedWorlds;
        var label = worlds.Count == 0 ? "No worlds watched yet" : string.Join(", ", worlds);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, label);

        Theme.SameLineRight(ImGui.GetFrameHeight());
        if (ImGuiComponents.IconButton("##settings", FontAwesomeIcon.Cog))
        {
            plugin.ToggleConfigUi();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Settings");
        }
    }

    private void DrawStatusCard(DateTimeOffset now)
    {
        var state = plugin.Store.Clock.StateAt(now);
        var color = Theme.PhaseColor(state.Phase);
        var isEntry = state.Phase == LotteryPhase.Entry;

        using var card = ImRaii.Child("##status", new Vector2(-1, 150 * ImGuiHelpers.GlobalScale), true);
        if (!card)
        {
            return;
        }

        ImGuiHelpers.ScaledDummy(2f);
        ImGui.TextColored(color, isEntry ? "ENTRY PERIOD" : "RESULTS PERIOD");

        Theme.Large(AlertMessages.Countdown(state.Remaining), Theme.Text);

        var until = isEntry ? "until entries close" : "until results close";
        ImGui.TextColored(Theme.Muted, $"{until}  ·  {Theme.LocalDate(state.PhaseEndsAt)}");

        ImGuiHelpers.ScaledDummy(4f);
        using (ImRaii.PushColor(ImGuiCol.PlotHistogram, color))
        {
            ImGui.ProgressBar(state.Progress, new Vector2(-1, 6 * ImGuiHelpers.GlobalScale), string.Empty);
        }

        ImGuiHelpers.ScaledDummy(2f);
        Theme.Hint(isEntry
            ? "Each character can place one entry this cycle. The full plot price is held as a deposit."
            : "Winners must claim their plot before results close. Losing entries can be refunded at the placard for 90 days.");
    }

    private void DrawSchedule(DateTimeOffset now)
    {
        ImGuiHelpers.ScaledDummy(2f);
        using var table = ImRaii.Table("##schedule", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX);
        if (!table)
        {
            return;
        }

        ImGui.TableSetupColumn("Event", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("When", ImGuiTableColumnFlags.WidthFixed, 110 * ImGuiHelpers.GlobalScale);

        foreach (var ev in plugin.Store.Clock.UpcomingEvents(now, ScheduleEvents))
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            var color = ev.Kind == LotteryEventKind.EntryCloses ? Theme.Results : Theme.Entry;
            ImGui.TextColored(color, ev.Title);
            ImGui.TextColored(Theme.Muted, Theme.LocalDate(ev.At));

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.Text($"in {AlertMessages.Duration(ev.At - now)}");
        }
    }

    private void DrawCharacters(DateTimeOffset now)
    {
        var characters = plugin.Store.Characters.All;
        ImGuiHelpers.ScaledDummy(2f);

        if (characters.Count == 0)
        {
            ImGuiHelpers.ScaledDummy(12f);
            ImGui.TextColored(Theme.Accent, "No characters yet");
            Theme.Hint("Log in once with each character you want to track. EstateKeeper remembers them automatically.");
            return;
        }

        var watched = plugin.Configuration.WatchedWorlds;
        var current = Plugin.PlayerState.IsLoaded ? Plugin.PlayerState.ContentId : 0UL;

        foreach (var group in characters.GroupBy(c => c.AccountTag))
        {
            var title = group.Key is null ? "No account label" : group.Key;
            if (!ImGui.CollapsingHeader($"{title} ({group.Count()})###acct-{title}", ImGuiTreeNodeFlags.DefaultOpen))
            {
                continue;
            }

            foreach (var character in group)
            {
                DrawCharacterRow(character, current, watched, now);
            }
        }

        ImGuiHelpers.ScaledDummy(4f);
        Theme.Hint("Add account labels in Settings so EstateKeeper knows which characters share a service account.");
    }

    private static void DrawCharacterRow(TrackedCharacter character, ulong current, List<string> watched, DateTimeOffset now)
    {
        var isCurrent = character.ContentId == current;
        var onWatched = watched.Contains(character.HomeWorldName, StringComparer.OrdinalIgnoreCase);

        ImGui.Indent();
        ImGui.TextColored(isCurrent ? Theme.Entry : Theme.Text, character.Name);
        ImGui.SameLine();
        ImGui.TextColored(onWatched ? Theme.Muted : Theme.Faint, character.HomeWorldName);

        var status = isCurrent ? "online now" : $"seen {AlertMessages.Ago(now - character.LastSeen)}";
        Theme.SameLineRight(ImGui.CalcTextSize(status).X);
        ImGui.TextColored(Theme.Faint, status);
        ImGui.Unindent();
    }
}
