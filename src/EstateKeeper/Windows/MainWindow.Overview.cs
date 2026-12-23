using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>
/// Words and colours shared by the Overview, Lottery and Planner tabs (consistency pass, 2026-12-23): entry outcomes,
/// how far to trust a chance, and a goal's funding state. Each tab uses these rather than its own wording.
/// </summary>
internal sealed partial class MainWindow
{
    private static string OutcomeLabel(EntryOutcome outcome) => outcome switch
    {
        EntryOutcome.Entered => "Entered",
        EntryOutcome.Won => "Won",
        EntryOutcome.Lost => "Not won",
        EntryOutcome.Claimed => "Claimed",
        EntryOutcome.Forfeited => "Not claimed",
        EntryOutcome.Refunded => "✓ Refunded",
        _ => outcome.ToString(),
    };

    private static System.Numerics.Vector4 OutcomeColor(EntryOutcome outcome) => outcome switch
    {
        EntryOutcome.Entered => Theme.Accent,
        EntryOutcome.Won or EntryOutcome.Claimed => Theme.Entry,
        EntryOutcome.Lost => Theme.Muted,
        EntryOutcome.Forfeited => Theme.Danger,
        _ => Theme.Faint,
    };

    /// <summary>How far to trust a chance, in words with its dot colour: the same on the Overview and the Lottery tab.</summary>
    private static (string Label, System.Numerics.Vector4 Dot) ConfidenceWords(Core.Prediction.ConfidenceLevel? level, LotteryPhase phase) => level switch
    {
        Core.Prediction.ConfidenceLevel.High => ("High confidence", Theme.Good),
        Core.Prediction.ConfidenceLevel.Moderate => ("Moderate confidence", Theme.Accent),
        Core.Prediction.ConfidenceLevel.Low or Core.Prediction.ConfidenceLevel.InsufficientData => ("Rough estimate", Theme.Caution),
        _ => (phase == LotteryPhase.Entry ? "Estimate" : "At the final count", Theme.Faint),
    };
}
