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
/// What a home itself needs (Renomaly approved the Daylight mock-ups, 2026-12-23): its visit timer and its chores, with the
/// player's notes beside them, or under them in a small window.
/// </summary>
internal sealed partial class MainWindow
{
    private const string ChoreMenu = "##chore-menu";
    private const string RemoveHome = "Remove this home?###remove-home";

    private static readonly string[] ChoreUnits = ["hours", "days", "weeks", "months"];

    // The chore whose menu is open, or null while a new one is made, and what's typed for it.
    private Guid? choreOpen;
    private string choreTitle = string.Empty;
    private int choreNumber = 1;
    private ChoreUnit choreUnit = ChoreUnit.Days;
    private bool choreReminds;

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
                DrawChores(home, now);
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
                    DrawChores(home, now);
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

    private void DrawChores(Estate home, DateTimeOffset now)
    {
        const string Add = "Add a chore";
        const float Bar = 6;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        ImGui.Dummy(new Vector2(0, 17 * scale));
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X / scale;
        DrawPartHead("Chores");
        ImGui.SetCursorScreenPos(start + new Vector2((width * scale) - Widgets.LinkWidth(Add), 1.5f * scale));
        var add = Widgets.LinkText(Add);
#if TEST_COMMANDS
        Qa.TestHook.Press("upkeep.add-chore", ref add);
#endif
        if (add)
        {
            OpenChore(null);
        }

        ImGui.SetCursorScreenPos(start + new Vector2(0, (22.5f + 6) * scale));
        var tall = (SmallPage, Theme.Display) switch
        {
            (false, DisplayOption.Immersive) => 42f,
            (false, DisplayOption.Compact) => 36f,
            (false, _) => 28f,
            (true, DisplayOption.Immersive) => 50f,
            (true, DisplayOption.Compact) => 42f,
            _ => 34f,
        };

        // One list for all of them, however they're ticked (Renomaly, 2026-12-27).
        if (home.Chores.Count > 0)
        {
            var due = home.Chores.Count(c => c.IsDue(now));
            var head = new Lettering(ImGui.GetWindowDrawList(), start);
            head.Stand(fonts.Note, head.Width(fonts.Stat, "Chores") + 11, head.Foot(fonts.Stat, 22.5f), Theme.Muted, due == 0 ? "All done" : $"{home.Chores.Count - due} of {home.Chores.Count} done");
            var bar = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled(bar.At(0, 2), bar.At(width, 2 + Bar), ImGui.GetColorU32(Theme.Surface), Bar / 2 * scale);
            if (due < home.Chores.Count)
            {
                draw.AddRectFilled(bar.At(0, 2), bar.At(width * (home.Chores.Count - due) / home.Chores.Count, 2 + Bar), ImGui.GetColorU32(Theme.Quiet(Tone.Good)), Bar / 2 * scale);
            }

            ImGui.SetCursorScreenPos(bar.At(0, Bar + 8));
        }

        var row = tall + 14;
        for (var i = 0; i < home.Chores.Count; i++)
        {
            DrawChore(home.Chores[i], now, width, row, first: i == 0);
        }

        if (home.Chores.Count > 0)
        {
            Widgets.Rule(ImGui.GetCursorScreenPos(), width * scale);
        }
        else
        {
            using var note = fonts.Note.Push();
            Widgets.WrappedText(Theme.Muted, "Add what comes round here once. EstateKeeper ticks what it can see you do, and can remind you of the rest.");
        }

        DrawSuggestedChores(home, width, tall);
        DrawChoreMenu(home);
    }

    /// <summary>
    /// One chore. The box and the lines look the same however it's ticked, but only the player's own have a box to click:
    /// a click anywhere on another opens its menu, which can mark it done as well.
    /// </summary>
    private void DrawChore(Chore chore, DateTimeOffset now, float width, float tall, bool first)
    {
        const float Box = 18;
        const float NameLine = 21;
        const float AboutLine = 18;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var byHand = ChoreTicks.WorkOf(chore) == Housework.None;
        var at = ImGui.GetCursorScreenPos();
        if (!first)
        {
            Widgets.Rule(at, width * scale);
        }

        var (state, words) = ChoreText.When(chore, now, TimeZoneInfo.Local);
        var (about, asks) = ChoreText.About(chore, now, TimeZoneInfo.Local);
        var ticked = !chore.IsDue(now);
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        var box = pen.At(0, (tall - Box) / 2);
        var tick = false;
        var left = 0f;
        if (byHand)
        {
            tick = ImGui.InvisibleButton($"##chore-done-{chore.Id}", new Vector2(Box + 8, tall) * scale);
#if TEST_COMMANDS
            Qa.TestHook.Press($"upkeep.done.{chore.Title}", ref tick, ticked);
#endif
            Widgets.Tick(box, Box * scale, ticked, ImGui.IsItemHovered());
            Widgets.Outline(box, box + new Vector2(Box * scale), 5 * scale);
            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.Tooltip(ticked ? "Not done after all" : "Done");
            }

            left = Box + 8;
        }
        else
        {
            Widgets.Tick(box, Box * scale, ticked, false);
        }

        ImGui.SetCursorScreenPos(pen.At(left, 0));
        var open = ImGui.InvisibleButton($"##chore-{chore.Id}", new Vector2(width - left, tall) * scale);
#if TEST_COMMANDS
        Qa.TestHook.Press($"upkeep.chore.{chore.Title}", ref open);
#endif
        Widgets.Outline(pen.At(byHand ? Box + 11 : 0, 3), pen.At(width, tall - 3), 6 * scale);
        var hovered = ImGui.IsItemHovered();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        var from = Box + 11;
        var top = (tall - NameLine - AboutLine) / 2;
        var end = pen.Right(fonts.Note, width, 0, tall, Theme.Quiet(ChoreText.ToneOf(state)), words) - 14;
        var name = pen.Fit(fonts.Medium, chore.Title, end - from - (chore.Remind ? 20 : 0));
        var after = pen.Write(fonts.Medium, from, top, NameLine, hovered ? Theme.Plain : Theme.Text, name) + 8;
        if (chore.Remind)
        {
            pen.Icon(FontAwesomeIcon.Bell, after + 6, top + (NameLine / 2), 11, Theme.Muted);
            Tell(pen, after - 2, after + 14, tall, "EstateKeeper reminds you when it's due.");
        }

        var line = pen.Fit(fonts.Note, about, end - from);
        pen.Write(fonts.Note, from, top + NameLine, AboutLine, asks ? Theme.Pale : Theme.Muted, line);
        var cut = name != chore.Title || line != about ? $"{chore.Title}. {about}{(asks ? string.Empty : ".")}" : null;
        Tell(pen, 0, end, tall, string.Join(' ', new[] { cut, ChoreTicks.About(chore) }.OfType<string>()) is { Length: > 0 } tip ? tip : null);
        if (tick)
        {
            TickChore(chore, !ticked, now);
        }

        if (open)
        {
            OpenChore(chore);
        }

        ImGui.SetCursorScreenPos(at + new Vector2(0, tall * scale));
    }

    private void TickChore(Chore chore, bool done, DateTimeOffset now)
    {
        if (done)
        {
            ChoreTicks.Tick(chore, now);
        }
        else
        {
            ChoreTicks.Untick(chore);
        }

        plugin.Store.Save();

        // The note beside Homes counts what's due.
        placeNotesAt = long.MinValue;
    }

    private void OpenChore(Chore? chore)
    {
        choreOpen = chore?.Id;
        choreTitle = chore?.Title ?? string.Empty;
        choreReminds = chore?.Remind ?? false;
        (choreNumber, choreUnit) = chore is null ? (1, ChoreUnit.Days) : ChoreText.Split(chore.Every);
        ImGui.OpenPopup(ChoreMenu);
    }

    /// <summary>What a chore is, how often it comes round and whether to say so. For a new one, a few to pick from too.</summary>
    private void DrawChoreMenu(Estate home)
    {
        using var menu = Widgets.Popup(ChoreMenu);
        if (!menu)
        {
            return;
        }

        const float Width = 260;
        var scale = ImGuiHelpers.GlobalScale;
        var chore = home.Chores.Find(c => c.Id == choreOpen);
        ImGui.TextColored(Theme.Muted, chore is null ? "What needs doing here?" : "Chore");
        if (chore is null && ImGui.IsWindowAppearing())
        {
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(Width * scale);
        var enter = ImGui.InputTextWithHint("##chore-title", "Water the garden patch", ref choreTitle, 60, ImGuiInputTextFlags.EnterReturnsTrue);
#if TEST_COMMANDS
        Qa.TestHook.Text("chore.title", ref choreTitle, ref enter, 60);
#endif
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Every");
        ImGui.SameLine();
        Widgets.Stepper("chore-number", ref choreNumber, 1, choreUnit == ChoreUnit.Hours ? 72 : 90, inForm: true);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(110 * scale);
        using (var units = Widgets.Combo("##chore-unit", ChoreUnits[(int)choreUnit]))
        {
            if (units)
            {
                for (var i = 0; i < ChoreUnits.Length; i++)
                {
                    if (ImGui.Selectable(ChoreUnits[i], i == (int)choreUnit))
                    {
                        choreUnit = (ChoreUnit)i;
                    }
                }
            }
        }

        Widgets.Checkbox("Remind me when it's due", ref choreReminds);
        if (chore is not null && ChoreTicks.About(chore) is { } itself)
        {
            using var note = plugin.Fonts.Note.Push();
            using var wrap = ImRaii.TextWrapPos(ImGui.GetCursorPosX() + (Width * scale));
            ImGui.TextColored(Theme.Muted, itself);
        }

        // For what EstateKeeper didn't see, such as a round on another computer.
        if (chore is not null && ChoreTicks.WorkOf(chore) != Housework.None
            && chore.IsDue(DateTimeOffset.UtcNow) && Widgets.LinkText("I've done it already", quiet: true))
        {
            TickChore(chore, true, DateTimeOffset.UtcNow);
            ImGui.CloseCurrentPopup();
        }

        using (ImRaii.Disabled(choreTitle.Trim().Length == 0))
        {
            enter |= Widgets.PrimaryButton(chore is null ? "Add" : "Save");
#if TEST_COMMANDS
            Qa.TestHook.Press("chore.save", ref enter);
#endif
        }

        if (enter && choreTitle.Trim().Length > 0)
        {
            if (chore is null)
            {
                chore = new Chore();
                home.Chores.Add(chore);
            }
            else if (ChoreTicks.WorkOf(chore) is var work && work != Housework.None)
            {
                // It keeps ticking itself under another name.
                chore.TicksOn = work;
            }

            (chore.Title, chore.Every, chore.Remind) = (choreTitle.Trim(), ChoreText.Round(choreNumber, choreUnit), choreReminds);
            plugin.Store.Save();
            ImGui.CloseCurrentPopup();
            return;
        }

        if (chore is not null)
        {
            ImGui.SameLine();
            if (Widgets.Button("Delete chore"))
            {
                home.Chores.Remove(chore);
                plugin.Store.Save();
                ImGui.CloseCurrentPopup();
            }

            return;
        }

        // The page has them too, unless the player hid them there.
        var suggested = ChoreTicks.NotYet(home);
        if (suggested.Count == 0 || !plugin.Configuration.HideSuggestedChores)
        {
            return;
        }

        Widgets.Divider();
        ImGui.TextColored(Theme.Muted, "These tick themselves");
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(10, 7) * scale);
        foreach (var suggestion in suggested)
        {
            if (ImGui.Selectable($"{suggestion.Title}, {ChoreText.Every(suggestion.Every)}"))
            {
                AddSuggested(home, suggestion);
            }
        }
    }

    private void AddSuggested(Estate home, ChoreSuggestion suggestion)
    {
        home.Chores.Add(suggestion.ToChore());
        plugin.Store.Save();
        placeNotesAt = long.MinValue;
    }

    /// <summary>Chores that tick themselves, under the player's own, until each is added or the player hides them.</summary>
    private void DrawSuggestedChores(Estate home, float width, float tall)
    {
        const string Hide = "Hide";
        const float Line = 18.9f;
        var suggested = plugin.Configuration.HideSuggestedChores ? [] : ChoreTicks.NotYet(home);
        if (suggested.Count == 0)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        ImGui.Dummy(new Vector2(0, 12 * scale));
        var start = ImGui.GetCursorScreenPos();
        var head = new Lettering(ImGui.GetWindowDrawList(), start);
        head.Write(fonts.Note, 0, 0, Line, Theme.Muted, head.Fit(fonts.Note, "Suggested. These tick themselves.", width - 50));
        ImGui.SetCursorScreenPos(start + new Vector2((width * scale) - Widgets.LinkWidth(Hide), -1.5f * scale));
        var hide = Widgets.LinkText(Hide, quiet: true);
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("You find them under Add a chore.");
        }

#if TEST_COMMANDS
        Qa.TestHook.Press("upkeep.hide-suggested", ref hide);
#endif
        ImGui.SetCursorScreenPos(start + new Vector2(0, (Line + 5) * scale));
        ChoreSuggestion? add = null;
        foreach (var suggestion in suggested)
        {
            var at = ImGui.GetCursorScreenPos();
            Widgets.Rule(at, width * scale);
            var press = ImGui.InvisibleButton($"##suggested-{suggestion.Work}", new Vector2(width, tall) * scale);
#if TEST_COMMANDS
            Qa.TestHook.Press($"upkeep.suggested.{suggestion.Title}", ref press);
#endif
            var pen = new Lettering(ImGui.GetWindowDrawList(), at);
            Widgets.Outline(pen.At(0, 3), pen.At(width, tall - 3), 6 * scale);
            var hovered = ImGui.IsItemHovered();
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.Tooltip($"Add it. It ticks itself {suggestion.When}.");
            }

            pen.Icon(FontAwesomeIcon.Plus, 9, tall / 2, 12, hovered ? Theme.Plain : Theme.Pale);
            var after = pen.Write(fonts.Medium, 29, 0, tall, hovered ? Theme.Plain : Theme.Text, pen.Fit(fonts.Medium, suggestion.Title, width - 29)) + 11;
            if (after + pen.Width(fonts.Note, suggestion.When) <= width)
            {
                pen.Right(fonts.Note, width, 0, tall, Theme.Muted, suggestion.When);
            }

            if (press)
            {
                add = suggestion;
            }

            ImGui.SetCursorScreenPos(at + new Vector2(0, tall * scale));
        }

        Widgets.Rule(ImGui.GetCursorScreenPos(), width * scale);
        if (add is not null)
        {
            AddSuggested(home, add);
        }

        if (hide)
        {
            plugin.Configuration.HideSuggestedChores = true;
            plugin.SaveConfiguration();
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
        Question.Tell("Its visit timer, chores and notes go with it.");
        Question.Explain($"{(projects == 0 ? string.Empty : projects == 1 ? "Its project stays, without a home. " : "Its projects stay, without a home. ")}If the game still lists this home for you, it comes back at your next login, without them.");
        if (Question.Answers(("Cancel", Answer.Plain), ("Remove", Answer.Stop)) is not { } answer)
        {
            return;
        }

        if (answer == 1)
        {
            book.Remove(home.Id);
            plugin.Store.Save();
            plugin.Planner.Invalidate();
            OpenPage(MainTab.Estates);
        }

        removingHome = null;
        Question.Close();
    }
}
