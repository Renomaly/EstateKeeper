using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>Owned estates: Travel, demolition timers and upkeep chores.</summary>
internal sealed partial class MainWindow
{
    private static readonly (string Title, TimeSpan Every)[] ChorePresets =
    [
        ("Tend the garden", TimeSpan.FromDays(1)),
        ("Train and feed chocobos", TimeSpan.FromHours(1)),
        ("Check the mail and retainers", TimeSpan.FromDays(1)),
    ];

    private Guid? addingChoreTo;
    private string choreTitle = string.Empty;
    private int choreHours = 24;
    private string pauseCentre = string.Empty;
    private string pauseFromText = string.Empty;
    private string pauseToText = string.Empty;
    private string pauseResumeText = string.Empty;

    private void DrawYourEstates(DateTimeOffset now)
    {
        var estates = plugin.Store.Estates.All;
        Widgets.Eyebrow("Your properties");
        if (estates.Count == 0)
        {
            Widgets.Hint("Log in on a character that owns a house, apartment or private chamber and EstateKeeper finds it by itself. Each character is checked when you log in.");
            return;
        }

        Estate? remove = null;
        foreach (var estate in estates)
        {
            var focused = BeginFocus(NavTarget.EstateKey(estate.Id));
            if (DrawEstate(estate, now))
            {
                remove = estate;
            }

            EndFocus(focused);

            ImGuiHelpers.ScaledDummy(4f);
        }

        if (remove is not null)
        {
            plugin.Store.Estates.Remove(remove.Id);
            plugin.Store.Save();
        }

        if (estates.Any(e => e.CanBeDemolished))
        {
            ImGuiHelpers.ScaledDummy(6f);
            DrawDemolitionPauses(estates, now);
        }
    }

    private void DrawDemolitionPauses(IReadOnlyList<Estate> estates, DateTimeOffset now)
    {
        var book = plugin.Store.Estates;
        Widgets.Eyebrow("Auto-demolition suspensions");
        Widgets.Hint("Square Enix sometimes suspends auto-demolition for a data centre, for example after a natural disaster. "
            + "If they announce one for yours, record it here: EstateKeeper stops counting while it lasts and carries on from the time that was left, like the game does. "
            + "Until you record one, EstateKeeper assumes the timer is running.");

        DemolitionPause? remove = null;
        foreach (var pause in book.Pauses.OrderBy(p => p.From))
        {
            ImGui.AlignTextToFramePadding();
            Widgets.Dot(pause.IsActive(now) ? Theme.Results : Theme.Muted);
            ImGui.SameLine();
            var where = pause.DataCentre.Length == 0 ? "All data centres" : pause.DataCentre;
            var until = pause.Until is { } u ? $"until {LocalDay(u)}" : "until further notice";
            ImGui.TextColored(Theme.Text, $"{where}, from {LocalDay(pause.From)} {until}");
            if (pause.Until is null)
            {
                ImGui.SameLine();
                ImGui.SetNextItemWidth(110 * ImGuiHelpers.GlobalScale);
                ImGui.InputTextWithHint($"##pause-until-{pause.Id}", "YYYY-MM-DD", ref pauseResumeText, 10);
                ImGui.SameLine();
                if (Widgets.SmallButton($"Set resume date##{pause.Id}") && ParseLocalDay(pauseResumeText) is { } resume && resume > pause.From)
                {
                    pause.Until = resume;
                    pauseResumeText = string.Empty;
                    plugin.Store.Save();
                }
            }

            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
            if (Widgets.IconButton($"##remove-pause-{pause.Id}", FontAwesomeIcon.Times))
            {
                remove = pause;
            }

            ImGui.PopStyleColor();
        }

        if (remove is not null)
        {
            book.RemovePause(remove.Id);
            plugin.Store.Save();
        }

        var centres = estates.Where(e => e.CanBeDemolished).Select(e => e.DataCentre).Where(d => d.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(d => d, StringComparer.OrdinalIgnoreCase).Prepend(string.Empty).ToList();
        if (!centres.Contains(pauseCentre, StringComparer.OrdinalIgnoreCase))
        {
            pauseCentre = centres.Count > 1 ? centres[1] : string.Empty;
        }

        // Each box is as wide as the words in it need, and goes on the next line when it doesn't fit beside the last one.
        var chosen = pauseCentre.Length == 0 ? "All data centres" : pauseCentre;
        const string FromHint = "From YYYY-MM-DD";
        const string ToHint = "Resumes (optional)";
        const string Record = "Record suspension";
        var padding = ImGui.GetStyle().FramePadding.X * 2;
        var toWidth = ImGui.CalcTextSize(ToHint).X + padding;
        ImGui.SetNextItemWidth(ImGui.CalcTextSize(chosen).X + padding + ImGui.GetFrameHeight());
        using (var combo = Widgets.Combo("##pause-centre", chosen))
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

        Widgets.Beside(toWidth);
        ImGui.SetNextItemWidth(toWidth);
        ImGui.InputTextWithHint("##pause-from", FromHint, ref pauseFromText, 10);
        Widgets.Beside(toWidth);
        ImGui.SetNextItemWidth(toWidth);
        ImGui.InputTextWithHint("##pause-to", ToHint, ref pauseToText, 10);
        Widgets.Beside(Widgets.ButtonWidth(Record));
        var from = ParseLocalDay(pauseFromText);
        var to = pauseToText.Trim().Length == 0 ? null : ParseLocalDay(pauseToText);
        var valid = from is not null && (pauseToText.Trim().Length == 0 || (to is not null && to > from));
        using (ImRaii.Disabled(!valid))
        {
            if (Widgets.Button(Record) && valid)
            {
                book.AddPause(new DemolitionPause { DataCentre = pauseCentre, From = from!.Value, Until = to });
                pauseFromText = string.Empty;
                pauseToText = string.Empty;
                plugin.Store.Save();
            }
        }
    }

    private static string LocalDay(DateTimeOffset at) =>
        at.ToLocalTime().ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);

    private static DateTimeOffset? ParseLocalDay(string text) =>
        DateTime.TryParseExact(text.Trim(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day)
            ? new DateTimeOffset(DateTime.SpecifyKind(day, DateTimeKind.Local))
            : null;

    /// <summary>Draws an estate card. Returns true when its remove button was clicked.</summary>
    private bool DrawEstate(Estate estate, DateTimeOffset now)
    {
        var removed = false;
        var owner = plugin.Store.Characters.Find(estate.OwnerCharacterId)?.Name ?? "Unknown character";
        var status = plugin.Store.Estates.Status(estate, now);
        var caveat = DemolitionText.Caveat(status, TimeZoneInfo.Local, owner);
        var lines = 3.4f + NotesLines + (estate.Chores.Count * 1.25f) + (addingChoreTo == estate.Id ? 1.4f : 1.2f) + (estate.CanBeDemolished ? 1.1f : 0f) + CaveatLines(caveat);
        var height = Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * lines);

        // As high as its content: in a narrow window the address and the caveat wrap.
        AutoCard($"##estate-{estate.Id}", Theme.Surface, () =>
        {
            var color = DemolitionColor(status);
            Widgets.IconTile(estate.Kind is EstateKind.Apartment or EstateKind.PrivateChamber ? FontAwesomeIcon.Building : FontAwesomeIcon.Home, color);
            ImGui.SameLine();

            // Travel and remove on the right. Travel is its icon alone, on every card, when the word would push one of the
            // addresses onto a second line.
            var trip = Trip.For(estate);
            var spacing = ImGui.GetStyle().ItemSpacing.X;
            var remove = ImGui.GetFrameHeight();
            var room = ImGui.GetContentRegionAvail().X - remove - spacing;
            var widest = plugin.Store.Estates.All.Max(e => Widgets.NameWidth(e.Label));
            var look = widest <= room - TravelWidth(TravelLook.Filled) - spacing ? TravelLook.Filled : TravelLook.FilledIcon;
            var travel = trip is null ? 0 : TravelWidth(look) + spacing;
            ImGui.BeginGroup();
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + room - travel);
            Widgets.Name(estate.Label);
            ImGui.TextColored(Theme.Muted, $"{Estate.KindName(estate.Kind)} on {estate.World}, {(estate.Kind == EstateKind.FreeCompanyHouse ? MembersText(estate) : owner)}");
            ImGui.PopTextWrapPos();
            ImGui.EndGroup();

            Widgets.SameLineRight(travel + remove);
            if (trip is not null)
            {
                DrawTravel(trip.Place, $"##home-travel-{estate.Id}", look);
                ImGui.SameLine();
            }

            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
            if (Widgets.IconButton($"##remove-estate-{estate.Id}", FontAwesomeIcon.TrashAlt))
            {
                removed = true;
            }

            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Remove from EstateKeeper (it comes back if the game still lists it)");
            }

            if (estate.CanBeDemolished)
            {
                Widgets.WrappedText(color, DemolitionText.Summary(status, now, TimeZoneInfo.Local, owner));
                Widgets.ProgressLine((float)Math.Clamp(status.Days / Estate.DemolitionAfter.TotalDays, 0, 1), color);
            }
            else
            {
                ImGui.TextColored(Theme.Faint, DemolitionText.Summary(status, now, TimeZoneInfo.Local, owner));
            }

            if (caveat is not null)
            {
                ImGui.PushTextWrapPos(0);
                ImGui.TextColored(Theme.Faint, caveat);
                ImGui.PopTextWrapPos();
            }

            ImGuiHelpers.ScaledDummy(2f);
            DrawChores(estate, now);
            DrawHomeNotes(estate, now);
        }, estimate: height);

        return removed;
    }

    // The notes box: its label line, the box itself and a little space.
    private const float NotesLines = 5.4f;

    private bool notesChanged;

    /// <summary>
    /// The home's notes (Renomaly's approved concept, 2026-12-12): free text, kept as typed and saved when you click away.
    /// </summary>
    private void DrawHomeNotes(Estate estate, DateTimeOffset now)
    {
        ImGuiHelpers.ScaledDummy(4f);
        Widgets.GroupName("Notes");
        if (estate.NotesEditedAt is { } edited)
        {
            var when = $"Saved, edited {LocalDay(edited)}";
            Widgets.SameLineRight(ImGui.CalcTextSize(when).X);
            ImGui.TextColored(Theme.Faint, when);
        }

        var notes = estate.Notes;
        var size = new Vector2(-1, ImGui.GetTextLineHeight() * 3.6f);
        using (ImRaii.PushColor(ImGuiCol.FrameBg, Theme.Background))
        {
            if (ImGui.InputTextMultiline($"##notes-{estate.Id}", ref notes, 4000, size))
            {
                estate.Notes = notes;
                estate.NotesEditedAt = now;
                notesChanged = true;
            }
        }

        if (notes.Length == 0 && !ImGui.IsItemActive())
        {
            ImGui.GetWindowDrawList().AddText(ImGui.GetItemRectMin() + ImGui.GetStyle().FramePadding, ImGui.GetColorU32(Theme.Faint), "Anything you want to remember about this home...");
        }

        if (ImGui.IsItemDeactivated() && notesChanged)
        {
            notesChanged = false;
            plugin.Store.Save();
        }
    }

    private void DrawChores(Estate estate, DateTimeOffset now)
    {
        Chore? delete = null;
        foreach (var chore in estate.Chores)
        {
            var due = chore.IsDue(now);
            ImGui.AlignTextToFramePadding();
            Widgets.Dot(due ? Theme.Results : Theme.Entry, besideButton: true);
            ImGui.SameLine();

            // In a narrow window the due time is shortened first, then the title, so the buttons stay in view.
            var (when, whenShort) = !due ? ($"due in {AlertMessages.Duration(chore.DueAt(now) - now)}", $"in {AlertMessages.Duration(chore.DueAt(now) - now)}")
                : chore.LastDoneAt is null ? ("not done yet", "not done yet")
                : ($"due since {AlertMessages.Ago(now - chore.DueAt(now))}", "due now");
            var buttons = Widgets.SmallButtonWidth("Done") + (ImGui.GetFrameHeight() * 2) + (ImGui.GetStyle().ItemSpacing.X * 2);
            var room = ImGui.GetContentRegionAvail().X - buttons - (ImGui.GetStyle().ItemSpacing.X * 2);
            if (ImGui.CalcTextSize(chore.Title).X + ImGui.CalcTextSize(when).X > room)
            {
                when = whenShort;
            }

            var title = FitText(chore.Title, room - ImGui.CalcTextSize(when).X);
            ImGui.TextColored(Theme.Text, title);
            if (title != chore.Title && ImGui.IsItemHovered())
            {
                Widgets.Tooltip(chore.Title);
            }

            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, when);

            Widgets.SameLineRight(buttons);
            if (Widgets.SmallButton($"Done##{chore.Id}"))
            {
                chore.LastDoneAt = now;
                plugin.Store.Save();
            }

            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
            if (Widgets.IconButton($"##remind-{chore.Id}", chore.Remind ? FontAwesomeIcon.Bell : FontAwesomeIcon.BellSlash))
            {
                chore.Remind = !chore.Remind;
                plugin.Store.Save();
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(chore.Remind ? "Reminders on" : "Reminders off");
            }

            ImGui.SameLine();
            if (Widgets.IconButton($"##delete-chore-{chore.Id}", FontAwesomeIcon.Times))
            {
                delete = chore;
            }

            ImGui.PopStyleColor();
        }

        if (delete is not null)
        {
            estate.Chores.Remove(delete);
            plugin.Store.Save();
        }

        if (addingChoreTo != estate.Id)
        {
            Widgets.SmallButtonLine();
            if (Widgets.SmallButton($"+ Add a chore##{estate.Id}"))
            {
                addingChoreTo = estate.Id;
                choreTitle = string.Empty;
                choreHours = 24;
            }

            foreach (var (title, every) in ChorePresets.Where(p => estate.Chores.All(c => c.Title != p.Title)))
            {
                Widgets.BesideSmallButton(title);
                ImGui.PushStyleColor(ImGuiCol.Text, Theme.Muted);
                if (Widgets.SmallButton($"{title}##{estate.Id}"))
                {
                    estate.Chores.Add(new Chore { Title = title, Every = every });
                    plugin.Store.Save();
                }

                ImGui.PopStyleColor();
            }

            return;
        }

        // In a small window the words get a line of their own.
        var scale = ImGuiHelpers.GlobalScale;
        var free = ImGui.GetContentRegionAvail().X;
        var rest = (100 * scale) + ImGui.CalcTextSize("hours").X + Widgets.ButtonWidth("Add") + Widgets.ButtonWidth("Cancel") + (4 * ImGui.GetStyle().ItemSpacing.X);
        var beside = free - rest >= 180 * scale;
        ImGui.SetNextItemWidth(beside ? Math.Min(free * 0.45f, free - rest) : -1);
        ImGui.InputTextWithHint($"##chore-title-{estate.Id}", "What needs doing", ref choreTitle, 60);
        if (beside)
        {
            ImGui.SameLine();
        }

        Widgets.Stepper($"chore-hours-{estate.Id}", ref choreHours, 1, 24 * 90, inForm: true);
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("hours");
        ImGui.SameLine();
        if (Widgets.PrimaryButton($"Add##chore-add-{estate.Id}") && choreTitle.Trim().Length > 0)
        {
            estate.Chores.Add(new Chore { Title = choreTitle.Trim(), Every = TimeSpan.FromHours(choreHours) });
            plugin.Store.Save();
            addingChoreTo = null;
        }

        ImGui.SameLine();
        if (Widgets.Button($"Cancel##chore-cancel-{estate.Id}"))
        {
            addingChoreTo = null;
        }
    }

    private static System.Numerics.Vector4 DemolitionColor(DemolitionStatus status) => status.State switch
    {
        DemolitionState.Exempt => Theme.Plain,
        _ when status.IsUrgent => Theme.Danger,
        DemolitionState.Counting => Theme.Entry,
        DemolitionState.Suspended when !status.NeedsAttention => Theme.Muted,
        _ => Theme.Results,
    };

    private string MembersText(Estate estate)
    {
        if (estate.Members.Count == 0)
        {
            return "none of your characters is a member now";
        }

        var names = estate.Members.Select(id => plugin.Store.Characters.Find(id)?.Name).OfType<string>().ToList();
        return names.Count == 0 ? "shared by the company" : $"members: {string.Join(", ", names)}";
    }

    /// <summary>Estimates how many wrapped lines a caveat takes on a card.</summary>
    private static float CaveatLines(string? caveat)
    {
        if (caveat is null)
        {
            return 0f;
        }

        var width = Math.Max(100f, ImGui.GetContentRegionAvail().X * 0.9f);
        return (float)Math.Ceiling(ImGui.CalcTextSize(caveat).X / width) * 1.0f;
    }

    /// <summary>Gets how many estate items need attention.</summary>
    private int EstateAttentionCount(DateTimeOffset now) =>
        plugin.Store.Estates.Statuses(now).Count(s => s.NeedsAttention)
        + plugin.Store.Estates.All.Sum(e => e.Chores.Count(c => c.Remind && c.IsDue(now)));
}
