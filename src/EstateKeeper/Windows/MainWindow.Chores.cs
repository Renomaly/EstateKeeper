using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>The chores of all homes and characters, on the Homes page (Renomaly, 2026-12-27: "shouldn't be locked to a home").</summary>
internal sealed partial class MainWindow
{
    private const string ChoreMenu = "##chore-menu";

    private static readonly string[] ChoreUnits = ["hours", "days", "weeks", "months"];

    // The chore whose menu is open, or null while a new one is made, and what's typed for it.
    private Guid? choreOpen;
    private string choreTitle = string.Empty;
    private int choreNumber = 1;
    private ChoreUnit choreUnit = ChoreUnit.Days;
    private bool choreReminds;
    private Guid? choreHome;
    private int choreQuests = GameDay.MostQuests;
    private List<byte> choreRoulettes = [];

    /// <summary>The chores in one list, in two columns where there's room. Returns where they end.</summary>
    private float DrawHouseholdChores(Lettering pen, float y, float width, DateTimeOffset now)
    {
        const float Gap = 36, Bar = 6;
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var chores = plugin.Store.Chores;
        var due = chores.Count(c => c.IsDue(now));
        var (top, fonts) = (y, plugin.Fonts);
        var folded = plugin.Configuration.ChoresFolded;
        y = DrawHomesHead(pen, 0, y, width, "Chores", 0, ("Add a chore", "add-chore", () => OpenChore(null)));
        var (font, line) = SmallWindow ? (fonts.Stat, 22.5f) : (fonts.Heading, 26.4f);
        var end = pen.Width(font, "Chores");
        if (chores.Count > 0)
        {
            var count = due == 0 ? "All done" : $"{chores.Count - due} of {chores.Count} done";
            pen.Stand(fonts.Body, end + 10, top + pen.Foot(font, line), Theme.Muted, count);
            end += 10 + pen.Width(fonts.Body, count);
        }

        // Its name folds it, as a place's does in the mini window.
        if (OpensPage("fold-chores", "fold-chores", pen.At(-4, top), pen.At(end + 26, top + line), 6 * scale, out var hovered))
        {
            FoldChores(!folded);
        }

        if (hovered)
        {
            Widgets.Tooltip(folded ? "Show the chores" : "Hide the chores");
        }

        pen.Icon(folded ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronUp, end + 15, top + (line / 2) + 1, 11, hovered ? Theme.Text : Theme.Muted);
        if (chores.Count == 0 && !folded)
        {
            y = DrawHomesNote(pen, 0, y, width, "Add what comes round once. EstateKeeper ticks what it can see you do, and can remind you of the rest.");
        }
        else if (chores.Count > 0)
        {
            draw.AddRectFilled(pen.At(0, y), pen.At(width, y + Bar), ImGui.GetColorU32(Theme.Surface), Bar / 2 * scale);
            if (due < chores.Count)
            {
                draw.AddRectFilled(pen.At(0, y), pen.At(width * (chores.Count - due) / chores.Count, y + Bar), ImGui.GetColorU32(Theme.Quiet(Tone.Good)), Bar / 2 * scale);
            }

            y += Bar + 5;
        }

        if (folded)
        {
            // Add a chore works as well while it's folded.
            DrawChoreMenu();
            return y;
        }

        if (chores.Count > 0)
        {
            var tall = Theme.Display switch { DisplayOption.Immersive => 52f, DisplayOption.Compact => 48f, _ => 42f };
            var across = width >= 760 ? 2 : 1;
            var rows = (chores.Count + across - 1) / across;
            var wide = (width - ((across - 1) * Gap)) / across;
            for (var i = 0; i < chores.Count; i++)
            {
                ImGui.SetCursorScreenPos(pen.At(i / rows * (wide + Gap), y + (i % rows * tall)));
                DrawChore(chores[i], now, wide, tall, first: i % rows == 0);
            }

            y += rows * tall;
        }

        y = DrawSuggestions(pen, y + 6, width);
        DrawChoreMenu();
        return y;
    }

    private void FoldChores(bool fold)
    {
        if (plugin.Configuration.ChoresFolded != fold)
        {
            plugin.Configuration.ChoresFolded = fold;
            plugin.SaveConfiguration();
        }
    }

    // A garden EstateKeeper knows reminds by itself, at the right time.
    private List<ChoreSuggestion> Suggested() =>
        [.. ChoreTicks.NotYet(plugin.Store.Chores).Where(s => !Features.Gardening || s.Work != Housework.Garden || !plugin.Store.Estates.All.Concat(plugin.Store.Estates.Shared).Any(h => h.Garden is { Any: true }))];

    /// <summary>What EstateKeeper can tick that isn't in the list yet: a click adds it.</summary>
    private float DrawSuggestions(Lettering pen, float y, float width)
    {
        const float Tall = 28, Gap = 8;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var suggested = plugin.Configuration.HideSuggestedChores ? [] : Suggested();
        if (suggested.Count == 0)
        {
            return y;
        }

        var x = pen.Write(fonts.Note, 0, y, Tall, Theme.Muted, "Suggested") + 12;
        ChoreSuggestion? add = null;
        foreach (var suggestion in suggested)
        {
            var wide = pen.Width(fonts.Note, suggestion.Title) + 40;
            if (x + wide > width)
            {
                (x, y) = (0, y + Tall + 6);
            }

            var (min, max) = (pen.At(x, y), pen.At(x + wide, y + Tall));
            if (OpensPage($"suggested-{suggestion.Work}", suggestion.Title, min, max, Tall / 2 * scale, out var hovered))
            {
                add = suggestion;
            }

            if (hovered)
            {
                Widgets.Tooltip($"Add it. It ticks itself {suggestion.When}.");
            }

            draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Surface), Tall / 2 * scale);
            pen.Icon(FontAwesomeIcon.Plus, x + 16, y + (Tall / 2), 10, Theme.Pale);
            pen.Write(fonts.Note, x + 27, y, Tall, hovered ? Theme.Plain : Theme.Text, suggestion.Title);
            x += wide + Gap;
        }

        var hideWide = Widgets.LinkWidth("Hide") / scale;
        if (x + 4 + hideWide > width)
        {
            (x, y) = (0, y + Tall + 6);
        }

        ImGui.SetCursorScreenPos(pen.At(x + 4, y + ((Tall - 21) / 2)));
        var hide = Widgets.LinkText("Hide", quiet: true);
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("You find them under Add a chore.");
        }

#if TEST_COMMANDS
        Qa.TestHook.Press("homes.hide-suggested", ref hide);
#endif
        if (hide)
        {
            plugin.Configuration.HideSuggestedChores = true;
            plugin.SaveConfiguration();
        }

        if (add is not null)
        {
            AddSuggested(add);
        }

        return y + Tall;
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
        if (GameDay.Progress(chore, plugin.Today, now) is { } progress)
        {
            (state, words, about) = ChoreText.Counted(progress, now, TimeZoneInfo.Local);
        }

        // Without room for all of it the home's name stays: when it was done is at the row's end as well.
        List<string> shorter = [];
        if (!asks && chore.HomeId is { } only && plugin.Store.Estates.Find(only) is { } place)
        {
            var home = HomeText.Name(place);
            shorter = byHand ? [home] : [$"Automatic, {home}", home];
            about += $", {home}";
        }

        var ticked = !chore.IsDue(now);
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        var box = pen.At(0, (tall - Box) / 2);
        var tick = false;
        var left = 0f;
        if (byHand)
        {
            tick = ImGui.InvisibleButton($"##chore-done-{chore.Id}", new Vector2(Box + 8, tall) * scale);
#if TEST_COMMANDS
            Qa.TestHook.Press($"homes.done.{chore.Title}", ref tick, ticked);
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
        Qa.TestHook.Press($"homes.chore.{chore.Title}", ref open);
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

        var line = shorter.Prepend(about).FirstOrDefault(w => pen.Width(fonts.Note, w) <= end - from) ?? pen.Fit(fonts.Note, shorter.LastOrDefault() ?? about, end - from);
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
        plugin.Toasts.Refresh();

        // The note beside Homes counts what's due.
        placeNotesAt = long.MinValue;
    }

    private void OpenChore(Chore? chore)
    {
        choreOpen = chore?.Id;
        choreTitle = chore?.Title ?? string.Empty;
        choreReminds = chore?.Remind ?? false;
        (choreNumber, choreUnit) = chore is null ? (1, ChoreUnit.Days) : ChoreText.Split(chore.Every);
        (choreHome, choreQuests, choreRoulettes) = (chore?.HomeId, chore?.Quests ?? GameDay.MostQuests, [.. chore?.Roulettes ?? []]);
        ImGui.OpenPopup(ChoreMenu);
    }

    /// <summary>What a chore is, how often it comes round and whether to say so. For a new one, a few to pick from too.</summary>
    private void DrawChoreMenu()
    {
        using var menu = Widgets.Popup(ChoreMenu);
        if (!menu)
        {
            return;
        }

        const float Width = 260;
        var scale = ImGuiHelpers.GlobalScale;
        var chore = plugin.Store.Chores.Find(c => c.Id == choreOpen);
        ImGui.TextColored(Theme.Muted, chore is null ? "What needs doing?" : "Chore");
        if (chore is null && ImGui.IsWindowAppearing())
        {
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(Width * scale);
        var enter = ImGui.InputTextWithHint("##chore-title", "Collect the submarines", ref choreTitle, 60, ImGuiInputTextFlags.EnterReturnsTrue);
#if TEST_COMMANDS
        Qa.TestHook.Text("chore.title", ref choreTitle, ref enter, 60);
#endif
        var work = chore is null ? Housework.None : ChoreTicks.WorkOf(chore);
        switch (work)
        {
            case Housework.Roulettes:
                DrawRoulettes(Width);
                break;
            case Housework.SocietyQuests:
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(Theme.Muted, "Quests a day");
                ImGui.SameLine();
                Widgets.Stepper("chore-quests", ref choreQuests, 1, GameDay.MostQuests, inForm: true);
                break;
            default:
                DrawRound();
                break;
        }

        if (chore is null || ChoreTicks.CanHaveHome(chore))
        {
            DrawChoreHome(Width);
        }

        Widgets.Checkbox("Remind me when it's due", ref choreReminds);
        if (chore is not null && ChoreTicks.About(chore) is { } itself)
        {
            using var note = plugin.Fonts.Note.Push();
            using var wrap = ImRaii.TextWrapPos(ImGui.GetCursorPosX() + (Width * scale));
            ImGui.TextColored(Theme.Muted, itself);
        }

        // For what EstateKeeper didn't see, such as a round on another computer.
        if (chore is not null && work != Housework.None && !GameDay.Counts(work)
            && chore.IsDue(DateTimeOffset.UtcNow) && Widgets.LinkText("I've done it already", quiet: true))
        {
            TickChore(chore, true, DateTimeOffset.UtcNow);
            ImGui.CloseCurrentPopup();
        }

        // Roulettes without one picked would never be done.
        var ready = choreTitle.Trim().Length > 0 && (work != Housework.Roulettes || choreRoulettes.Count > 0);
        using (ImRaii.Disabled(!ready))
        {
            enter |= Widgets.PrimaryButton(chore is null ? "Add" : "Save");
#if TEST_COMMANDS
            Qa.TestHook.Press("chore.save", ref enter);
#endif
        }

        if (enter && ready)
        {
            if (chore is null)
            {
                chore = new Chore();
                plugin.Store.Chores.Add(chore);
            }
            else if (work != Housework.None)
            {
                // It keeps ticking itself under another name.
                chore.TicksOn = work;
            }

            (chore.Title, chore.Every, chore.Remind) = (choreTitle.Trim(), ChoreText.Round(choreNumber, choreUnit), choreReminds);
            chore.HomeId = choreHome;
            if (GameDay.Counts(work))
            {
                chore.Roulettes = work == Housework.Roulettes ? [.. choreRoulettes] : null;
                chore.Quests = work == Housework.SocietyQuests && choreQuests < GameDay.MostQuests ? choreQuests : null;
                if (plugin.Today is { } count)
                {
                    ChoreTicks.Counted([chore], count, DateTimeOffset.UtcNow);
                }
            }

            placeNotesAt = long.MinValue;
            plugin.Store.Save();
            ImGui.CloseCurrentPopup();
            return;
        }

        if (chore is not null)
        {
            ImGui.SameLine();
            if (Widgets.Button("Delete chore"))
            {
                plugin.Store.Chores.Remove(chore);
                plugin.Store.Save();
                plugin.Toasts.Refresh();
                ImGui.CloseCurrentPopup();
            }

            return;
        }

        // The page has them too, unless the player hid them there.
        var suggested = Suggested();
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
                AddSuggested(suggestion);
            }
        }
    }

    private void AddSuggested(ChoreSuggestion suggestion)
    {
        var chore = suggestion.ToChore();
        plugin.Store.Chores.Add(chore);
        if (plugin.Today is { } count)
        {
            ChoreTicks.Counted([chore], count, DateTimeOffset.UtcNow);
        }

        plugin.Store.Save();
        placeNotesAt = long.MinValue;
    }

    private void DrawRound()
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Every");
        ImGui.SameLine();
        Widgets.Stepper("chore-number", ref choreNumber, 1, choreUnit == ChoreUnit.Hours ? 72 : 90, inForm: true);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(110 * ImGuiHelpers.GlobalScale);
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
    }

    /// <summary>Which roulettes make up the chore, in two columns.</summary>
    private void DrawRoulettes(float width)
    {
        var from = ImGui.GetCursorPosX();
        for (var i = 0; i < GameDay.Roulettes.Count; i++)
        {
            var (id, name) = GameDay.Roulettes[i];
            if (i % 2 == 1)
            {
                ImGui.SameLine(from + (width / 2 * ImGuiHelpers.GlobalScale));
            }

            var picked = choreRoulettes.Contains(id);
            if (Widgets.Checkbox($"{name}##roulette-{id}", ref picked) && !choreRoulettes.Remove(id))
            {
                choreRoulettes.Add(id);
            }
        }
    }

    /// <summary>Whether the chore is for one home or for all of them. Only asked with more than one.</summary>
    private void DrawChoreHome(float width)
    {
        List<Estate> homes = [.. plugin.Store.Estates.All, .. plugin.Store.Estates.Shared];
        if (homes.Count < 2 && choreHome is null)
        {
            return;
        }

        ImGui.SetNextItemWidth(width * ImGuiHelpers.GlobalScale);
        using var list = Widgets.Combo("##chore-home", homes.Find(h => h.Id == choreHome) is { } only ? $"At {HomeText.Name(only)}" : "For all homes");
        if (!list)
        {
            return;
        }

        if (ImGui.Selectable("For all homes", choreHome is null))
        {
            choreHome = null;
        }

        foreach (var home in homes)
        {
            if (ImGui.Selectable($"At {HomeText.Name(home)}##{home.Id}", choreHome == home.Id))
            {
                choreHome = home.Id;
            }
        }
    }
}
