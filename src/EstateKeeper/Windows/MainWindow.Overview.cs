using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>Overview helpers: action rows and entry outcome labels and colours.</summary>
internal sealed partial class MainWindow
{
    private void DrawActionRow(ActionItem action, DateTimeOffset now)
    {
        var row = RowStart();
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
        if (RowClicked(row, "Open this entry in the Lottery tab"))
        {
            Navigate(NavTarget.For(action));
        }

        ImGuiHelpers.ScaledDummy(2f);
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
