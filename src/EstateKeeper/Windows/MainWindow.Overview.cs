using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>Overview helpers: entry outcome labels and colours.</summary>
internal sealed partial class MainWindow
{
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
