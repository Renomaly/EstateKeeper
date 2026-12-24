using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Estates;

namespace EstateKeeper.Windows;

/// <summary>
/// Suspensions of auto-demolition that Square Enix announced for a data centre. The player records them, because the game
/// doesn't tell plugins about them.
/// </summary>
internal sealed partial class MainWindow
{
    private const string SuspensionMenu = "##suspensions";

    private string pauseCentre = string.Empty;
    private string pauseFromText = string.Empty;
    private string pauseToText = string.Empty;
    private string pauseResumeText = string.Empty;

    /// <summary>The line under a home's visit timer that leads to the suspensions.</summary>
    private void DrawSuspension(Estate home, DateTimeOffset now)
    {
        var known = plugin.Store.Estates.Pauses.Count(p => p.Covers(home.DataCentre) && (p.Until is null || p.Until > home.LastVisitAt));
        ImGui.Dummy(new Vector2(0, 5 * ImGuiHelpers.GlobalScale));
        var words = known > 0 ? "See the recorded suspension" : "Is auto-demolition suspended?";
        var open = Widgets.LinkText(words, "Square Enix sometimes stops auto-demolition for a data centre, for example after a natural disaster. EstateKeeper can stop counting with it.", quiet: true);
#if TEST_COMMANDS
        Qa.TestHook.Press("upkeep.suspensions", ref open);
#endif
        if (open)
        {
            pauseCentre = home.DataCentre;
            ImGui.OpenPopup(SuspensionMenu);
        }

        using var menu = Widgets.Popup(SuspensionMenu);
        if (menu)
        {
            DrawSuspensions(now);
        }
    }

    private void DrawSuspensions(DateTimeOffset now)
    {
        const float Width = 380;
        var scale = ImGuiHelpers.GlobalScale;
        var book = plugin.Store.Estates;
        Widgets.GroupName("Auto-demolition suspensions");
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + (Width * scale));
        Widgets.Note("Square Enix sometimes stops auto-demolition for a data centre. Record it here when they announce one for yours: EstateKeeper stops counting while it lasts, and carries on with the time that was left, like the game does.");
        ImGui.PopTextWrapPos();

        DemolitionPause? remove = null;
        foreach (var pause in book.Pauses.OrderBy(p => p.From))
        {
            ImGui.AlignTextToFramePadding();
            var where = pause.DataCentre.Length == 0 ? "All data centres" : pause.DataCentre;
            var until = pause.Until is { } u ? $"until {LocalDay(u)}" : "until further notice";
            ImGui.TextColored(pause.IsActive(now) ? Theme.Text : Theme.Muted, $"{where}, {LocalDay(pause.From)} {until}");
            ImGui.SameLine();
            if (Widgets.IconButton($"##remove-pause-{pause.Id}", FontAwesomeIcon.Times))
            {
                remove = pause;
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Forget it");
            }

            if (pause.Until is null)
            {
                DrawResumeDate(pause);
            }
        }

        if (remove is not null)
        {
            book.RemovePause(remove.Id);
            plugin.Store.Save();
        }

        Widgets.Divider();
        DrawNewSuspension(Width);
    }

    /// <summary>The day counting starts again, once Square Enix says so.</summary>
    private void DrawResumeDate(DemolitionPause pause)
    {
        ImGui.SetNextItemWidth(130 * ImGuiHelpers.GlobalScale);
        ImGui.InputTextWithHint($"##pause-until-{pause.Id}", "YYYY-MM-DD", ref pauseResumeText, 10);
        ImGui.SameLine();
        var resume = ParseLocalDay(pauseResumeText);
        using (ImRaii.Disabled(resume is null || resume <= pause.From))
        {
            if (Widgets.Button($"Set the day it ends##{pause.Id}"))
            {
                pause.Until = resume;
                pauseResumeText = string.Empty;
                plugin.Store.Save();
            }
        }
    }

    private void DrawNewSuspension(float width)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var book = plugin.Store.Estates;
        List<string> centres =
        [
            string.Empty,
            .. book.All.Where(e => e.CanBeDemolished).Select(e => e.DataCentre).Where(d => d.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(d => d, StringComparer.OrdinalIgnoreCase),
        ];
        if (!centres.Contains(pauseCentre, StringComparer.OrdinalIgnoreCase))
        {
            pauseCentre = string.Empty;
        }

        ImGui.SetNextItemWidth(width * scale);
        using (var combo = Widgets.Combo("##pause-centre", pauseCentre.Length == 0 ? "All data centres" : pauseCentre))
        {
            if (combo)
            {
                foreach (var centre in centres)
                {
                    if (ImGui.Selectable(centre.Length == 0 ? "All data centres" : centre, centre == pauseCentre))
                    {
                        pauseCentre = centre;
                    }
                }
            }
        }

        var half = ((width * scale) - ImGui.GetStyle().ItemSpacing.X) / 2;
        ImGui.SetNextItemWidth(half);
        ImGui.InputTextWithHint("##pause-from", "From YYYY-MM-DD", ref pauseFromText, 10);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(half);
        ImGui.InputTextWithHint("##pause-to", "Until, if it's known", ref pauseToText, 10);
        var from = ParseLocalDay(pauseFromText);
        var open = pauseToText.Trim().Length == 0;
        var to = open ? null : ParseLocalDay(pauseToText);
        using (ImRaii.Disabled(from is null || (!open && (to is null || to <= from))))
        {
            if (Widgets.PrimaryButton("Record it") && from is { } start)
            {
                book.AddPause(new DemolitionPause { DataCentre = pauseCentre, From = start, Until = to });
                pauseFromText = string.Empty;
                pauseToText = string.Empty;
                plugin.Store.Save();
            }
        }
    }

    private static string LocalDay(DateTimeOffset at) => at.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    private static DateTimeOffset? ParseLocalDay(string text) =>
        DateTime.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? new DateTimeOffset(DateTime.SpecifyKind(day, DateTimeKind.Local))
            : null;
}
