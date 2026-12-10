using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>Owned estates: demolition timers and upkeep chores.</summary>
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

    private void DrawYourEstates(DateTimeOffset now)
    {
        var estates = plugin.Store.Estates.All;
        Widgets.Eyebrow($"Your estates · {estates.Count}");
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
    }

    /// <summary>Draws an estate card. Returns true when its remove button was clicked.</summary>
    private bool DrawEstate(Estate estate, DateTimeOffset now)
    {
        var removed = false;
        var owner = plugin.Store.Characters.Find(estate.OwnerCharacterId)?.Name ?? "Unknown character";
        var lines = 3.4f + (estate.Chores.Count * 1.25f) + (addingChoreTo == estate.Id ? 1.4f : 1.2f) + (estate.CanBeDemolished ? 1.1f : 0f);
        var height = Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * lines);

        Widgets.Card($"##estate-{estate.Id}", height, () =>
        {
            var color = DemolitionColor(estate, now);
            Widgets.IconTile(estate.Kind is EstateKind.Apartment or EstateKind.PrivateChamber ? FontAwesomeIcon.Building : FontAwesomeIcon.Home, color);
            ImGui.SameLine();
            ImGui.BeginGroup();
            ImGui.TextColored(Theme.Text, estate.Label);
            ImGui.TextColored(Theme.Muted, $"{Estate.KindName(estate.Kind)} · {estate.World} · {(estate.AnyCharacterCounts ? "shared by the company" : owner)}");
            ImGui.EndGroup();

            Widgets.SameLineRight(ImGui.GetFrameHeight());
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
            if (Widgets.IconButton($"##remove-estate-{estate.Id}", FontAwesomeIcon.TrashAlt))
            {
                removed = true;
            }

            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip("Remove from EstateKeeper (it comes back if the game still lists it)");
            }

            if (estate.CanBeDemolished)
            {
                var days = (now - estate.LastVisitAt).TotalDays;
                var left = estate.DemolitionAt - now;
                var text = left <= TimeSpan.Zero
                    ? "Past 45 days. Visit now if it's still standing."
                    : $"Last visit {AlertMessages.Ago(now - estate.LastVisitAt)} · demolished in {AlertMessages.Duration(left)} without a visit";
                ImGui.TextColored(color, text);
                Widgets.ProgressLine((float)Math.Clamp(days / Estate.DemolitionAfter.TotalDays, 0, 1), color);
            }
            else
            {
                ImGui.TextColored(Theme.Faint, "Never demolished for staying away.");
            }

            ImGuiHelpers.ScaledDummy(2f);
            DrawChores(estate, now);
        });

        return removed;
    }

    private void DrawChores(Estate estate, DateTimeOffset now)
    {
        Chore? delete = null;
        foreach (var chore in estate.Chores)
        {
            var due = chore.IsDue(now);
            ImGui.AlignTextToFramePadding();
            Widgets.Dot(due ? Theme.Results : Theme.Entry);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Text, chore.Title);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, due
                ? chore.LastDoneAt is null ? "not done yet" : $"due since {AlertMessages.Ago(now - chore.DueAt(now))}"
                : $"due in {AlertMessages.Duration(chore.DueAt(now) - now)}");

            Widgets.SameLineRight(ImGui.CalcTextSize("Done").X + (ImGui.GetStyle().FramePadding.X * 2) + (ImGui.GetFrameHeight() * 2) + (ImGui.GetStyle().ItemSpacing.X * 2));
            if (ImGui.SmallButton($"Done##{chore.Id}"))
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
                ImGui.SetTooltip(chore.Remind ? "Reminders on" : "Reminders off");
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
            if (ImGui.SmallButton($"+ Add a chore##{estate.Id}"))
            {
                addingChoreTo = estate.Id;
                choreTitle = string.Empty;
                choreHours = 24;
            }

            foreach (var (title, every) in ChorePresets.Where(p => estate.Chores.All(c => c.Title != p.Title)))
            {
                ImGui.SameLine();
                ImGui.PushStyleColor(ImGuiCol.Text, Theme.Muted);
                if (ImGui.SmallButton($"{title}##{estate.Id}"))
                {
                    estate.Chores.Add(new Chore { Title = title, Every = every });
                    plugin.Store.Save();
                }

                ImGui.PopStyleColor();
            }

            return;
        }

        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.45f);
        ImGui.InputTextWithHint($"##chore-title-{estate.Id}", "What needs doing", ref choreTitle, 60);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(100 * ImGuiHelpers.GlobalScale);
        ImGui.InputInt($"hours##chore-hours-{estate.Id}", ref choreHours, 1, 24);
        choreHours = Math.Clamp(choreHours, 1, 24 * 90);
        ImGui.SameLine();
        if (Widgets.PrimaryButton($"Add##chore-add-{estate.Id}") && choreTitle.Trim().Length > 0)
        {
            estate.Chores.Add(new Chore { Title = choreTitle.Trim(), Every = TimeSpan.FromHours(choreHours) });
            plugin.Store.Save();
            addingChoreTo = null;
        }

        ImGui.SameLine();
        if (ImGui.Button($"Cancel##chore-cancel-{estate.Id}"))
        {
            addingChoreTo = null;
        }
    }

    private static System.Numerics.Vector4 DemolitionColor(Estate estate, DateTimeOffset now)
    {
        if (!estate.CanBeDemolished)
        {
            return Theme.Accent;
        }

        var days = (now - estate.LastVisitAt).TotalDays;
        return days >= 40 ? Theme.Danger : days >= 30 ? Theme.Results : Theme.Entry;
    }

    /// <summary>Estates and chores that need attention, for the Overview.</summary>
    private void DrawEstateAttention(DateTimeOffset now)
    {
        foreach (var estate in plugin.Store.Estates.All.Where(e => e.CanBeDemolished && (now - e.LastVisitAt).TotalDays >= EstateBook.WarningDays[0]))
        {
            var row = RowStart();
            var color = DemolitionColor(estate, now);
            Widgets.IconTile(FontAwesomeIcon.Home, color);
            ImGui.SameLine();
            ImGui.BeginGroup();
            ImGui.TextColored(Theme.Text, "Visit your house");
            ImGui.TextColored(Theme.Muted, $"{estate.Label} · last visit {AlertMessages.Ago(now - estate.LastVisitAt)}");
            ImGui.EndGroup();
            var when = estate.DemolitionAt > now ? $"{AlertMessages.Duration(estate.DemolitionAt - now)} left" : "Overdue";
            Widgets.SameLineRight(ImGui.CalcTextSize(when).X);
            ImGui.TextColored(color, when);
            if (RowClicked(row, "Open this estate in the Estates tab"))
            {
                Navigate(NavTarget.Estate(estate.Id));
            }

            ImGuiHelpers.ScaledDummy(2f);
        }

        foreach (var estate in plugin.Store.Estates.All)
        {
            foreach (var chore in estate.Chores.Where(c => c.Remind && c.IsDue(now)))
            {
                var row = RowStart();
                Widgets.IconTile(FontAwesomeIcon.Tasks, Theme.Results);
                ImGui.SameLine();
                ImGui.BeginGroup();
                ImGui.TextColored(Theme.Text, chore.Title);
                ImGui.TextColored(Theme.Muted, estate.Label);
                ImGui.EndGroup();
                Widgets.SameLineRight(ImGui.CalcTextSize("Done").X + (ImGui.GetStyle().FramePadding.X * 2));
                if (ImGui.SmallButton($"Done##ov-{chore.Id}"))
                {
                    chore.LastDoneAt = now;
                    plugin.Store.Save();
                }

                if (RowClicked(row, "Open this estate in the Estates tab"))
                {
                    Navigate(NavTarget.Estate(estate.Id));
                }

                ImGuiHelpers.ScaledDummy(2f);
            }
        }
    }

    /// <summary>Gets how many estate items need attention.</summary>
    private int EstateAttentionCount(DateTimeOffset now) =>
        plugin.Store.Estates.All.Count(e => e.CanBeDemolished && (now - e.LastVisitAt).TotalDays >= EstateBook.WarningDays[0])
        + plugin.Store.Estates.All.Sum(e => e.Chores.Count(c => c.Remind && c.IsDue(now)));
}
