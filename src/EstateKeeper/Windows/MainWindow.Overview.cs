using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>Overview tab: what to do now, this cycle's entries, the next phase and your characters.</summary>
internal sealed partial class MainWindow
{
    private void DrawOverview(DateTimeOffset now, LotteryState state)
    {
        var ledger = plugin.Store.Entries;

        DrawPlacardOffer(now, state);
        var actions = ledger.ActionItems(now);
        if (actions.Count > 0 || EstateAttentionCount(now) > 0)
        {
            Widgets.Eyebrow("Needs attention");
            foreach (var action in actions)
            {
                DrawActionRow(action, now);
            }

            DrawEstateAttention(now);

            ImGuiHelpers.ScaledDummy(4f);
        }

        Widgets.Eyebrow("Your lottery entries");
        var entries = ledger.InCycle(now);
        if (entries.Count == 0)
        {
            Widgets.Hint(state.Phase == LotteryPhase.Entry
                ? "No entries this cycle yet. Open a plot's placard in game and EstateKeeper offers to record it."
                : "No entries this cycle. The next entry period opens when results close.");
        }

        foreach (var entry in entries)
        {
            DrawEntrySummary(entry);
        }

        var odds = entries
            .Where(e => e.Outcome == EntryOutcome.Entered)
            .Select(e => plugin.Store.FindLive(e.World, e.District, e.Ward, e.Plot))
            .Where(p => p is { IsLottery: true, Entries: not null })
            .Select(p => WinOdds.Now(p!.Entries!.Value, includesYou: true))
            .ToList();
        if (odds.Count > 1)
        {
            ImGui.TextColored(Theme.Entry, $"Chance at least one wins if entries stopped now: {WinOdds.Percent(WinOdds.AtLeastOne(odds))}");
        }

        ImGuiHelpers.ScaledDummy(4f);
        ImGui.Separator();
        DrawCharacterSection(now);
    }

    private void DrawEntrySummary(LotteryEntry entry)
    {
        var character = plugin.Store.Characters.Find(entry.CharacterId);
        Widgets.IconTile(FontAwesomeIcon.Home, OutcomeColor(entry.Outcome));
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.TextColored(Theme.Text, entry.PlotLabel);
        ImGui.TextColored(Theme.Muted, $"{character?.Name ?? "Unknown character"} · {HousingInfo.Name(entry.Buyer)} · {entry.Size}");
        ImGui.TextColored(Theme.Faint, $"{Gil.Full(entry.Deposit)} deposited");
        if (LiveOddsLine(entry) is { } live)
        {
            ImGui.TextColored(Theme.Entry, live);
        }

        ImGui.EndGroup();

        var status = OutcomeLabel(entry.Outcome);
        Widgets.SameLineRight(Widgets.PillWidth(status));
        Widgets.Pill(status, OutcomeColor(entry.Outcome));
        ImGuiHelpers.ScaledDummy(2f);
    }

    private void DrawActionRow(ActionItem action, DateTimeOffset now)
    {
        var color = action.IsUrgent ? Theme.Danger : Theme.Results;
        var icon = action.Kind switch
        {
            ActionKind.ClaimPlot => FontAwesomeIcon.Gavel,
            ActionKind.CollectRefund => FontAwesomeIcon.Coins,
            _ => FontAwesomeIcon.Search,
        };

        Widgets.IconTile(icon, color);
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.TextColored(Theme.Text, action.Title);
        ImGui.TextColored(Theme.Muted, $"{action.Entry.PlotLabel} · {Gil.Short(action.Entry.Deposit)}");
        ImGui.EndGroup();

        var due = action.DueAt is { } at ? $"Due in {AlertMessages.Duration(at - now)}" : "Overdue";
        Widgets.SameLineRight(Widgets.PillWidth(due));
        Widgets.Pill(due, color);
        ImGuiHelpers.ScaledDummy(2f);
    }

    private void DrawCharacterSection(DateTimeOffset now)
    {
        var characters = plugin.Store.Characters.All;
        Widgets.Eyebrow($"Characters · {characters.Count}");
        if (characters.Count == 0)
        {
            Widgets.Hint("Log in once with each character you want to track. EstateKeeper remembers them automatically.");
            return;
        }

        var current = Plugin.PlayerState.IsLoaded ? Plugin.PlayerState.ContentId : 0UL;
        var cycleEntries = plugin.Store.Entries.InCycle(now);
        foreach (var character in characters)
        {
            var isCurrent = character.ContentId == current;
            var entered = cycleEntries.Any(e => e.CharacterId == character.ContentId);

            Widgets.Avatar(character.Name, isCurrent ? Theme.Entry : Theme.Accent);
            ImGui.SameLine();
            ImGui.BeginGroup();
            ImGui.TextColored(Theme.Text, character.Name);
            var detail = character.AccountTag is { } tag ? $"{character.HomeWorldName} · {tag}" : character.HomeWorldName;
            ImGui.TextColored(Theme.Faint, detail);
            ImGui.EndGroup();

            var status = entered ? "Entered" : isCurrent ? "Online" : AlertMessages.Ago(now - character.LastSeen);
            Widgets.SameLineRight(Widgets.PillWidth(status));
            Widgets.Pill(status, entered ? Theme.Accent : isCurrent ? Theme.Entry : Theme.Faint);
        }
    }

    private static string OutcomeLabel(EntryOutcome outcome) => outcome switch
    {
        EntryOutcome.Entered => "Entered",
        EntryOutcome.Won => "Won",
        EntryOutcome.Lost => "Lost",
        EntryOutcome.Claimed => "Claimed",
        EntryOutcome.Forfeited => "Forfeited",
        EntryOutcome.Refunded => "Refunded",
        _ => outcome.ToString(),
    };

    private static System.Numerics.Vector4 OutcomeColor(EntryOutcome outcome) => outcome switch
    {
        EntryOutcome.Entered => Theme.Accent,
        EntryOutcome.Won or EntryOutcome.Claimed => Theme.Entry,
        EntryOutcome.Lost => Theme.Results,
        EntryOutcome.Forfeited => Theme.Danger,
        _ => Theme.Faint,
    };
}
