using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// What a home itself needs (Renomaly approved the Daylight mock-ups, 2026-12-23): its visit timer, with the player's
/// notes beside it, or under it in a small window.
/// </summary>
internal sealed partial class MainWindow
{
    private const string RemoveHome = "Remove this home?###remove-home";

    // The home waiting for the player to confirm that it goes.
    private Guid? removingHome;

    private void DrawUpkeep(Estate home, DateTimeOffset now)
    {
        const float Gap = 36;
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X / scale;
        var bottom = ImGui.GetWindowPos().Y + ImGui.GetWindowHeight();
        if (SmallPage)
        {
            DrawScroll("##upkeep", bottom, () =>
            {
                DrawVisitTimer(home, now);
                ImGui.Dummy(new Vector2(0, 14 * scale));
                DrawNotes(home.Id, home.Notes, home.NotesEditedAt, 180, text => (home.Notes, home.NotesEditedAt) = (text, now));
                DrawRemoveHome(home);
            });
        }
        else
        {
            var left = MathF.Round((width - Gap) * 1.35f / 2.35f);
            DrawScroll(
                "##upkeep",
                bottom,
                () =>
                {
                    DrawVisitTimer(home, now);
                        DrawRemoveHome(home);
                },
                left * scale);
            ImGui.SetCursorScreenPos(at + new Vector2((left + Gap) * scale, 0));
            var tall = ((bottom - at.Y) / scale) - 16;
            DrawNotes(home.Id, home.Notes, home.NotesEditedAt, tall, text => (home.Notes, home.NotesEditedAt) = (text, now));
        }

        DrawRemoveHomeQuestion();
    }

    /// <summary>The notes of a project that has no home yet.</summary>
    private void DrawProjectNotes(DecorProject project, DateTimeOffset now)
    {
        var tall = ((ImGui.GetWindowPos().Y + ImGui.GetWindowHeight() - ImGui.GetCursorScreenPos().Y) / ImGuiHelpers.GlobalScale) - 16;
        DrawNotes(project.Id, project.Notes ?? string.Empty, project.NotesEditedAt, tall, text => (project.Notes, project.NotesEditedAt) = (text.Length > 0 ? text : null, now));
    }

    /// <summary>A part's name with something at the line's other end. Returns the room its line takes.</summary>
    private float DrawPartHead(string name, string? right = null, Vector4 ink = default)
    {
        const float Line = 22.5f;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        pen.Write(fonts.Stat, 0, 0, Line, Theme.Pale, name);
        if (right is not null)
        {
            var width = ImGui.GetContentRegionAvail().X / ImGuiHelpers.GlobalScale;
            pen.Stand(fonts.Strong, width - pen.Width(fonts.Strong, right), pen.Foot(fonts.Stat, Line), ink, right);
        }

        return Line;
    }

    private void DrawVisitTimer(Estate home, DateTimeOffset now)
    {
        const float Bar = 10;
        var scale = ImGuiHelpers.GlobalScale;
        var status = plugin.Store.Estates.Status(home, now);
        var timer = HomeText.Timer(status, now, TimeZoneInfo.Local, NameOf);
        var ink = home.CanBeDemolished ? Theme.Quiet(status.Tone) : Theme.Muted;
        var focused = BeginFocus(NavTarget.EstateKey(home.Id));
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X / scale;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, start);
        var y = DrawPartHead(home.CanBeDemolished ? "Last visit" : "Visits", timer.Left, status.State == DemolitionState.Counting ? Theme.Text : ink);
        if (timer.Passed is { } passed)
        {
            y += 9;
            draw.AddRectFilled(pen.At(0, y), pen.At(width, y + Bar), ImGui.GetColorU32(Theme.Surface), Bar / 2 * scale);
            draw.AddRectFilled(pen.At(0, y), pen.At(Math.Max(Bar, width * passed), y + Bar), ImGui.GetColorU32(ink), Bar / 2 * scale);
            y += Bar;
        }

        y += 7;
        var top = y;
        foreach (var line in pen.Wrap(plugin.Fonts.Note, timer.About, width))
        {
            pen.Write(plugin.Fonts.Note, 0, y, 18.9f, Theme.Muted, line);
            y += 18.9f;
        }

        if (timer.More is not null && OnRow(pen.At(0, 0), pen.At(width, y)))
        {
            Widgets.Tooltip(timer.More);
        }

        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(width, y) * scale);
        EndFocus(focused);
        if (home.CanBeDemolished)
        {
            DrawSuspension(home, now);
        }
    }

    /// <summary>The way to take a home off the list. At the very end, because it's hardly ever needed.</summary>
    private void DrawRemoveHome(Estate home)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.Dummy(new Vector2(0, 18 * scale));

        // The game has stopped listing it, so it's the thing to do.
        var gone = home.NotListedSince is not null;
        var remove = gone ? Widgets.Button("Remove it from the list") : Widgets.LinkText("Remove this home from EstateKeeper", quiet: true);
#if TEST_COMMANDS
        Qa.TestHook.Press("upkeep.remove", ref remove);
#endif
        if (remove)
        {
            removingHome = home.Id;
        }

        ImGui.Dummy(new Vector2(0, 14 * scale));
    }

    private void DrawRemoveHomeQuestion()
    {
        var book = plugin.Store.Estates;
        var home = removingHome is { } id ? book.Find(id) : null;
        if (home is null)
        {
            removingHome = null;
            return;
        }

        if (!Question.IsOpen(RemoveHome))
        {
            Question.Open(RemoveHome);
        }

        var open = true;
        using var question = Question.Ask(RemoveHome, $"Remove {HomeText.Name(home)}?", 420, ref open);
        if (!question)
        {
            if (!open)
            {
                removingHome = null;
            }

            return;
        }

        var projects = ProjectsOf(home).Count;
        Question.Tell(plugin.Store.Chores.Exists(c => c.HomeId == home.Id) ? "Its visit timer, notes and own chores go with it." : "Its visit timer and notes go with it.");
        Question.Explain($"{(projects == 0 ? string.Empty : projects == 1 ? "Its project stays, without a home. " : "Its projects stay, without a home. ")}If the game still lists this home for you, it comes back at your next login, without them.");
        if (Question.Answers(("Cancel", Answer.Plain), ("Remove", Answer.Stop)) is not { } answer)
        {
            return;
        }

        if (answer == 1)
        {
            book.Remove(home.Id);
            plugin.Store.Chores.RemoveAll(c => c.HomeId == home.Id);
            plugin.Store.Save();
            plugin.Planner.Invalidate();
            OpenPage(MainTab.Estates);
        }

        removingHome = null;
        Question.Close();
    }
}
