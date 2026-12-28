using System.Globalization;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Dashboard;

namespace EstateKeeper.Windows;

/// <summary>
/// How Caretaker helps with a bug report: it asks what went wrong, adds what EstateKeeper knows about itself, shows all of
/// it, and copies it for Discord. It sends nothing itself (Renomaly, 2026-12-27: "All of them!").
/// </summary>
internal sealed partial class MainWindow
{
    // The version that's tested has a channel of its own.
    private static string BugChannel => Features.TestingBuild ? "#testing-bug-reports" : "#bug-reports";

    private CaretakerReply BugAnswer(string words)
    {
        if (BugReport.WordsOf(words) is { } already)
        {
            return ReportOf(already);
        }

        return new("Oh no! What went wrong? Write it down here, and I'll make a report of it for our *Discord*.")
        {
            Looks = false,
            Unsure = true,
            Hint = "What went wrong?",
            Hears = told => told.TrimEnd().EndsWith('?') ? null : ReportOf(told),
            Other = new("Never mind", FontAwesomeIcon.Times, () => plugin.Caretaker.Tell(new("All right. Tell me if it happens again.") { Looks = false }), "never-mind"),
        };
    }

    /// <summary>Gets what Caretaker says when something went wrong in EstateKeeper while it was busy with a question.</summary>
    internal CaretakerReply WentWrong() => new("Oh dear, something went wrong there. That's a bug! Shall I make a report of it for our *Discord*?")
    {
        Looks = false,
        Unsure = true,
        Main = new("Make a report", FontAwesomeIcon.Bug, () => plugin.Caretaker.Tell(BugAnswer(string.Empty), "Report a bug"), "report-bug"),
        Chips = [Ask("What should I do now?")],
    };

    private CaretakerReply ReportOf(string words)
    {
        var report = new BugReport(words, [.. BugFacts()]);
        return new($"This is the whole report. Is that right? It goes to *{BugChannel}* on Discord once you paste it there.")
        {
            Rows =
            [
                new("What went wrong", FontAwesomeIcon.Bug) { Note = report.Words, Whole = true },
                .. report.Facts.Select(f => new CaretakerRow(f.Name, FactIcon(f.Name)) { Note = f.Value, Whole = true }),
            ],
            Main = new("Copy it", FontAwesomeIcon.Copy, () =>
            {
                ImGui.SetClipboardText(report.Text);
                plugin.Caretaker.Tell(
                    new($"It's copied! Paste it in *{BugChannel}*, and a screenshot helps too. Thank you!")
                    {
                        Looks = false,
                        Glad = true,
                        Main = new("Open Discord", FontAwesomeIcon.Comments, () => Dalamud.Utility.Util.OpenLink(ConfigWindow.DiscordUrl)),
                    },
                    "Report a bug");
            }),
            Other = new("Write it again", FontAwesomeIcon.Pen, () => plugin.Caretaker.Tell(BugAnswer(string.Empty), "Report a bug"), "again"),
        };
    }

    // Nothing in here names a character, a home or a world.
    private IEnumerable<(string Name, string Value)> BugFacts()
    {
        yield return ("Version", $"{Plugin.PluginInterface.Manifest.AssemblyVersion} ({(Features.TestingBuild ? "testing" : "stable")}), Dalamud {Plugin.PluginInterface.GetDalamudVersion().Version}");
        var size = Place.Size / Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        yield return ("Page", $"{Places.Name(page)}, {plugin.Configuration.Display}, {size.X:F0} x {size.Y:F0} at {(100 * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale).ToString("F0", CultureInfo.InvariantCulture)}%");
        List<string> others = [.. new[] { ("Lifestream", LifestreamTravel.IsAvailable), ("vnavmesh", NavmeshWalker.IsAvailable) }.Where(o => o.Item2).Select(o => o.Item1), plugin.Live.IsConnected ? "PaissaDB connected" : "PaissaDB not connected"];
        yield return ("Other plugins", string.Join(", ", others));
        yield return ("Last error", Troubles.Last is { } last
            ? $"{last.What}, {AlertToasts.Ago(DateTimeOffset.UtcNow - last.At)}{(last.Times > 1 ? $", {last.Times} times" : string.Empty)}"
            : "None since EstateKeeper started");
    }

    private static FontAwesomeIcon FactIcon(string fact) => fact switch
    {
        "Version" => FontAwesomeIcon.InfoCircle,
        "Page" => FontAwesomeIcon.WindowMaximize,
        "Other plugins" => FontAwesomeIcon.Plug,
        _ => FontAwesomeIcon.ExclamationTriangle,
    };
}
