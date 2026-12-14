using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Windows;

/// <summary>
/// The Estates tab's pages: your homes, and the Directory of friends', Free Company and favourite houses with one-click
/// Travel to the door through Lifestream (Renomaly's approved concept, 2026-12-12; the ward Teleport button was dropped).
/// </summary>
internal sealed partial class MainWindow
{
    private static readonly Vector4 FriendColour = new(0.71f, 0.66f, 1f, 1f);
    private static readonly Vector4 CompanyColour = new(0.42f, 0.77f, 0.94f, 1f);

    private int estatesSection;
    private int? pendingEstatesSection;
    private string directorySearch = string.Empty;
    private int directoryGroup;

    // The Edit form.
    private DirectoryHouse? editing;
    private bool openEditor;
    private bool editorCompact;

    // The note being written in place on a row.
    private static readonly Vector4 NoteColour = new(0.79f, 0.73f, 0.54f, 1f);
    private Guid? noteEditing;
    private string noteDraft = string.Empty;
    private bool noteFocus;

    private void StartNote(DirectoryHouse house)
    {
        noteEditing = house.Id;
        noteDraft = house.Note;
        noteFocus = true;
    }

    private List<DirectoryHouse> SavedHouses => plugin.Store.Data.Directory;

    private void DrawEstatesPages(DateTimeOffset now)
    {
        var section = estatesSection;
        using (var bar = ImRaii.TabBar("##estates-sections"))
        {
            if (bar)
            {
                string[] labels = ["Your homes###estates-homes", $"Address Book ({SavedHouses.Count})###estates-directory"];
                for (var i = 0; i < labels.Length; i++)
                {
                    var flags = pendingEstatesSection == i ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
                    if (ImGui.BeginTabItem(labels[i], flags))
                    {
                        section = i;
                        ImGui.EndTabItem();
                    }
                }

                pendingEstatesSection = null;
            }
        }

        estatesSection = section;
        ImGuiHelpers.ScaledDummy(4f);
        if (section == 1)
        {
            DrawDirectory(now);
        }
        else
        {
            DrawYourEstates(now);
        }
    }

    /// <summary>Opens EstateKeeper on the Directory page.</summary>
    internal void OpenDirectory()
    {
        IsOpen = true;
        tab = (int)Core.Dashboard.MainTab.Estates;
        pendingEstatesSection = 1;
    }

    private void DrawDirectory(DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;

        // Toolbar: search and group. Houses come from the Friend List, placards and your Free Company, never typed in.
        if (Core.Estates.DirectoryBook.SyncOwned(plugin.Store.Data, now))
        {
            plugin.Store.Save();
        }

        // The floating button's switch lives here, by the list it opens (Renomaly, 2026-12-12), not in Settings.
        const string buttonLabel = "Floating button";
        var toggleWidth = ImGui.GetFrameHeight() * 0.8f * 1.8f;
        var groupWidth = 140 * scale;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        const string dutyLabel = "Hide in duties";
        var buttonWidth = ImGui.CalcTextSize(buttonLabel).X + spacing + toggleWidth
            + (plugin.Configuration.DirectoryButton ? (spacing * 2) + ImGui.CalcTextSize(dutyLabel).X + spacing + toggleWidth : 0);
        ImGui.SetNextItemWidth(Math.Max(120 * scale, ImGui.GetContentRegionAvail().X - groupWidth - buttonWidth - (spacing * 3)));
        ImGui.InputTextWithHint("##directory-search", "Search names, notes or addresses", ref directorySearch, 80);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(groupWidth);
        Choice("##directory-group", ref directoryGroup, ["All groups", "Friends", "Free Companies", "Places"]);
        ImGui.SameLine(0, spacing * 2);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, buttonLabel);
        var hint = "A small button you can drag anywhere on screen. Click it for the Address Book without opening EstateKeeper.";
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(hint);
        }

        ImGui.SameLine();
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + ((ImGui.GetFrameHeight() - (ImGui.GetFrameHeight() * 0.8f)) / 2));
        var buttonOn = plugin.Configuration.DirectoryButton;
        if (Widgets.Toggle("##directory-button-toggle", ref buttonOn))
        {
            plugin.Configuration.DirectoryButton = buttonOn;
            plugin.SaveConfiguration();
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(hint);
        }

        if (plugin.Configuration.DirectoryButton)
        {
            const string dutyHint = "Hide the floating button in duties and combat. It always hides during cutscenes.";
            ImGui.SameLine(0, spacing * 2);
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Muted, dutyLabel);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(dutyHint);
            }

            ImGui.SameLine();
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + ((ImGui.GetFrameHeight() - (ImGui.GetFrameHeight() * 0.8f)) / 2));
            var hideInDuty = plugin.Configuration.DirectoryButtonHideInDuty;
            if (Widgets.Toggle("##directory-button-duty", ref hideInDuty))
            {
                plugin.Configuration.DirectoryButtonHideInDuty = hideInDuty;
                plugin.SaveConfiguration();
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(dutyHint);
            }
        }

        ImGuiHelpers.ScaledDummy(4f);
        if (SavedHouses.Count == 0)
        {
            Widgets.Hint(DirectoryHowTo);
        }
        else
        {
            var shown = DirectoryShown(directorySearch, directoryGroup);
            if (shown.Count == 0)
            {
                Widgets.Hint("No saved house matches.");
            }
            else
            {
                AutoCard("##directory-list", Theme.Surface, () => DrawDirectoryList(shown, compact: false));
            }

            ImGuiHelpers.ScaledDummy(2f);
            ImGui.TextColored(Theme.Faint, "Travel takes you all the way to the door, using the Lifestream plugin.");
            ImGui.TextColored(Theme.Faint, DirectoryHowTo);
        }

        DrawHiddenCompanyHouses(now);
        DrawDirectoryEditor();
    }

    private const string DirectoryHowTo =
        "To add a house, right-click a friend in your Friend List and choose \"Add house to Address Book\", or click the small bookmark beside the address on any house placard. Your Free Company house is listed for you.";

    /// <summary>A quiet "add it back" line for each of your Free Company houses you removed.</summary>
    private void DrawHiddenCompanyHouses(DateTimeOffset now)
    {
        foreach (var estate in Core.Estates.DirectoryBook.Hidden(plugin.Store.Data))
        {
            ImGuiHelpers.ScaledDummy(2f);
            ImGui.TextColored(Theme.Faint, $"Your Free Company house ({HousingInfo.Name(estate.District)}, W{estate.Ward} P{estate.Plot}) is hidden.");
            ImGui.SameLine();
            ImGui.TextColored(Theme.Accent, "Add it back");
            if (ClickLastItem("List it in the Address Book again"))
            {
                Core.Estates.DirectoryBook.Restore(plugin.Store.Data, estate.Id, now);
                plugin.Store.Save();
            }
        }
    }

    /// <summary>The saved houses that match a search and group (0 = all), grouped and sorted by name.</summary>
    private List<DirectoryHouse> DirectoryShown(string search, int group) =>
        SavedHouses.Where(h => (group == 0 || (int)h.Group == group - 1) && h.Matches(search))
            .OrderBy(h => !h.Pinned).ThenBy(h => h.Group).ThenBy(h => h.Name, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Rows under group headings. Compact drops the note column and the button words (the floating Directory).</summary>
    private void DrawDirectoryList(List<DirectoryHouse> shown, bool compact)
    {
        DirectoryHouse? remove = null;
        string? heading = null;
        foreach (var house in shown)
        {
            // Pinned houses come first under their own heading (Renomaly, 2026-12-12), then the groups.
            var title = house.Pinned ? "Pinned" : DirectoryHouse.GroupName(house.Group);
            if (heading != title)
            {
                ImGuiHelpers.ScaledDummy(heading is null ? 0f : 4f);
                heading = title;
                ImGui.TextColored(Theme.Faint, title.ToUpperInvariant());
            }

            if (DrawDirectoryRow(house, compact))
            {
                remove = house;
            }
        }

        if (remove is not null)
        {
            Core.Estates.DirectoryBook.Remove(plugin.Store.Data, remove);
            plugin.Store.Save();
        }
    }

    /// <summary>One saved house. Returns true when Remove was chosen.</summary>
    private bool DrawDirectoryRow(DirectoryHouse house, bool compact)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var line = ImGui.GetTextLineHeight();
        // Two lines (name, address), plus the note as a third line when there is one or it's being written
        // (Renomaly chose this layout, 2026-12-12).
        var editingNote = noteEditing == house.Id;
        var twoLines = (line * 2) + (6 * scale);
        var noteHeight = editingNote ? ImGui.GetFrameHeight() + (2 * scale) : house.Note.Length > 0 ? line + (2 * scale) : 0;
        var height = twoLines + noteHeight;
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var removed = false;

        // Actions on the right: Travel to the door (accent, the one main button; Renomaly, 2026-12-12), then •••.
        var frame = ImGui.GetFrameHeight();
        var travelWidth = compact ? frame : ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.MapMarkerAlt, "Travel");
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var actionsWidth = travelWidth + frame + spacing;
        var buttonsY = start.Y + ((twoLines - frame) / 2);
        ImGui.SetCursorScreenPos(new Vector2(start.X + width - actionsWidth, buttonsY));
        var lifestream = LifestreamTravel.IsAvailable;
        // While EstateKeeper's trip to this house is going, the same button stops it (Renomaly, 2026-12-14).
        var travelling = lifestream && LifestreamTravel.IsTravellingTo(house.World, house.District, house.Ward, house.Plot);
        using (ImRaii.Disabled(!lifestream))
        {
            bool clicked;
            var icon = travelling ? FontAwesomeIcon.Stop : FontAwesomeIcon.MapMarkerAlt;
            var fill = travelling ? Theme.Danger : Theme.Accent;
            using (ImRaii.PushColor(ImGuiCol.Button, fill).Push(ImGuiCol.ButtonHovered, travelling ? Theme.WithAlpha(Theme.Danger, 0.85f) : Theme.AccentHover).Push(ImGuiCol.Text, Theme.OnAccent))
            {
                clicked = compact
                    ? Widgets.IconButton($"##dir-travel-{house.Id}", icon)
                    : ImGuiComponents.IconButtonWithText(icon, $"{(travelling ? "Stop" : "Travel")}##dir-travel-{house.Id}");
            }

            if (clicked && travelling)
            {
                LifestreamTravel.Abort();
                Plugin.ChatGui.Print("Travel stopped.", "EstateKeeper");
            }
            else if (clicked && LifestreamTravel.GoTo(house.World, house.District, house.Ward, house.Plot))
            {
                Plugin.ChatGui.Print($"Travelling to {house.Name} with Lifestream.", "EstateKeeper");
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip(!lifestream ? "Install Lifestream to travel in one click." : travelling ? "Stop travelling" : "Travel to the door");
        }

        ImGui.SameLine();
        using (ImRaii.PushColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0)))
        {
            if (Widgets.IconButton($"##dir-more-{house.Id}", FontAwesomeIcon.EllipsisH))
            {
                ImGui.OpenPopup($"##dir-menu-{house.Id}");
            }
        }

        using (var menu = ImRaii.Popup($"##dir-menu-{house.Id}"))
        {
            if (menu)
            {
                if (ImGui.MenuItem(house.Pinned ? "Unpin" : "Pin to top"))
                {
                    house.Pinned = !house.Pinned;
                    plugin.Store.Save();
                }

                if (ImGui.MenuItem("Rename"))
                {
                    StartEditing(house, compact);
                }

                if (ImGui.MenuItem("Show on map"))
                {
                    PlotMap.Open(house.District, house.Plot);
                }

                ImGui.Separator();
                if (ImGui.MenuItem("Remove"))
                {
                    removed = true;
                }
            }
        }

        // Left: district icon, name + tag over the address.
        var textX = start.X + (24 * scale) + (8 * scale);
        var right = start.X + width - actionsWidth - (12 * scale);
        var noteX = right;
        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + ((twoLines - (24 * scale)) / 2)));
        Widgets.DistrictIcon(house.District);
        var draw = ImGui.GetWindowDrawList();
        draw.PushClipRect(new Vector2(textX, start.Y), new Vector2(noteX - (8 * scale), start.Y + height), true);
        var y1 = start.Y + (2 * scale);
        var y2 = y1 + line + (2 * scale);
        draw.AddText(new Vector2(textX, y1), ImGui.GetColorU32(Theme.Text), house.Name);
        if (!compact)
        {
            var tag = DirectoryHouse.TagName(house.Group);
            var tagColour = house.Group switch
            {
                DirectoryGroup.Friend => FriendColour,
                DirectoryGroup.FreeCompany => CompanyColour,
                _ => Theme.Results,
            };
            draw.AddText(new Vector2(textX + ImGui.CalcTextSize(house.Name).X + (8 * scale), y1), ImGui.GetColorU32(tagColour), tag);
        }

        var home = Plugin.ObjectTable.LocalPlayer is { } player && player.HomeWorld.IsValid ? player.HomeWorld.Value.Name.ToString() : string.Empty;
        var world = string.Equals(home, house.World, StringComparison.OrdinalIgnoreCase) ? string.Empty : $" · {house.World}";
        var address = $"{HousingInfo.Name(house.District).Replace("The ", string.Empty, StringComparison.Ordinal)} · W{house.Ward} P{house.Plot}{world}";
        draw.AddText(new Vector2(textX, y2), ImGui.GetColorU32(Theme.Muted), address);
        draw.PopClipRect();

        // Clicking the address copies it, as on plot cards (Renomaly, 2026-12-12).
        var addressWidth = Math.Min(ImGui.CalcTextSize(address).X, Math.Max(1, noteX - (8 * scale) - textX));
        ImGui.SetCursorScreenPos(new Vector2(textX, y2));
        ImGui.InvisibleButton($"##dir-copy-{house.Id}", new Vector2(addressWidth, line));
        CopyAddressOnClick(house.District, house.Ward, house.Plot);

        // The note: a third line, click it to edit in place. With no note, "+ Add a note" shows beside the address on hover.
        var y3 = y2 + line + (2 * scale);
        if (editingNote)
        {
            ImGui.SetCursorScreenPos(new Vector2(textX, y3));
            ImGui.SetNextItemWidth(Math.Max(80 * scale, right - textX));
            if (noteFocus)
            {
                ImGui.SetKeyboardFocusHere();
                noteFocus = false;
            }

            var done = ImGui.InputTextWithHint($"##dir-note-{house.Id}", "Open Fri 9pm, ask for Mira", ref noteDraft, 120, ImGuiInputTextFlags.EnterReturnsTrue);
            var cancel = ImGui.IsItemActive() && ImGui.IsKeyPressed(ImGuiKey.Escape);
            if (cancel)
            {
                noteEditing = null;
            }
            else if (done || ImGui.IsItemDeactivated())
            {
                house.Note = noteDraft.Trim();
                noteEditing = null;
                plugin.Store.Save();
            }
        }
        else if (house.Note.Length > 0)
        {
            draw.PushClipRect(new Vector2(textX, y3), new Vector2(right, y3 + line), true);
            draw.AddText(new Vector2(textX, y3), ImGui.GetColorU32(NoteColour), house.Note);
            draw.PopClipRect();
            ImGui.SetCursorScreenPos(new Vector2(textX, y3));
            ImGui.InvisibleButton($"##dir-note-edit-{house.Id}", new Vector2(Math.Max(1, Math.Min(ImGui.CalcTextSize(house.Note).X, right - textX)), line));
            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.TextInput);
                Widgets.Tooltip("Click to edit the note");
            }

            if (ImGui.IsItemClicked())
            {
                StartNote(house);
            }
        }
        else if (ImGui.IsMouseHoveringRect(start, start + new Vector2(width, height)) && ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows))
        {
            const string add = "+ Add a note";
            var addX = textX + addressWidth + (10 * scale);
            var addWidth = ImGui.CalcTextSize(add).X;
            if (addX + addWidth < right)
            {
                ImGui.SetCursorScreenPos(new Vector2(addX, y2));
                ImGui.InvisibleButton($"##dir-note-add-{house.Id}", new Vector2(addWidth, line));
                var addHovered = ImGui.IsItemHovered();
                draw.AddText(new Vector2(addX, y2), ImGui.GetColorU32(addHovered ? Theme.Accent : Theme.Faint), add);
                if (addHovered)
                {
                    ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                }

                if (ImGui.IsItemClicked())
                {
                    StartNote(house);
                }
            }
        }

        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(width, height));
        return removed;
    }

    private void StartEditing(DirectoryHouse house, bool compact)
    {
        editorCompact = compact;
        editing = new DirectoryHouse
        {
            Id = house.Id,
            Name = house.Name,
            Group = house.Group,
            World = house.World,
            District = house.District,
            Ward = house.Ward,
            Plot = house.Plot,
            Note = house.Note,
            AddedAt = house.AddedAt,
            Pinned = house.Pinned,
            FriendContentId = house.FriendContentId,
            EstateId = house.EstateId,
        };
        openEditor = true;
    }

    /// <summary>The Edit form (name, group, note), as a popup over the current window. The address can't be typed in.</summary>
    private void DrawDirectoryEditor(bool compact = false)
    {
        if (openEditor && editorCompact == compact)
        {
            openEditor = false;
            ImGui.OpenPopup("##directory-editor");
        }

        using var popup = ImRaii.Popup("##directory-editor");
        if (!popup || editing is not { } draft)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var field = 220 * scale;
        ImGui.TextColored(Theme.Text, "Rename");
        ImGui.TextColored(Theme.Muted, $"{HousingInfo.Name(draft.District)}, Ward {draft.Ward}, Plot {draft.Plot} · {draft.World}");
        ImGuiHelpers.ScaledDummy(2f);

        var name = draft.Name;
        ImGui.SetNextItemWidth(field);
        if (ImGui.InputTextWithHint("Name", "Lyra's house", ref name, 60))
        {
            draft.Name = name;
        }

        ImGuiHelpers.ScaledDummy(4f);
        var valid = draft.Name.Trim().Length > 0;
        using (ImRaii.Disabled(!valid))
        {
            using (ImRaii.PushColor(ImGuiCol.Button, Theme.Accent).Push(ImGuiCol.ButtonHovered, Theme.AccentHover).Push(ImGuiCol.Text, Theme.OnAccent))
            {
                if (ImGui.Button("Save") && valid)
                {
                    draft.Name = draft.Name.Trim();
                    var index = SavedHouses.FindIndex(h => h.Id == draft.Id);
                    if (index >= 0)
                    {
                        SavedHouses[index] = draft;
                    }

                    plugin.Store.Save();
                    editing = null;
                    ImGui.CloseCurrentPopup();
                }
            }
        }

        ImGui.SameLine();
        if (ImGui.Button("Cancel"))
        {
            editing = null;
            ImGui.CloseCurrentPopup();
        }
    }
}
