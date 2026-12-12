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
/// Teleport (to the ward) and Travel (to the door) through Lifestream (Renomaly's approved concept, 2026-12-12).
/// </summary>
internal sealed partial class MainWindow
{
    private static readonly Vector4 FriendColour = new(0.71f, 0.66f, 1f, 1f);
    private static readonly Vector4 CompanyColour = new(0.42f, 0.77f, 0.94f, 1f);

    private static readonly ResidentialDistrict[] Districts =
        [ResidentialDistrict.Mist, ResidentialDistrict.LavenderBeds, ResidentialDistrict.Goblet, ResidentialDistrict.Shirogane, ResidentialDistrict.Empyreum];

    private int estatesSection;
    private int? pendingEstatesSection;
    private string directorySearch = string.Empty;
    private int directoryGroup;

    // The Add / Edit form.
    private DirectoryHouse? editing;
    private bool editingIsNew;
    private bool openEditor;

    private List<DirectoryHouse> SavedHouses => plugin.Store.Data.Directory;

    private void DrawEstatesPages(DateTimeOffset now)
    {
        var section = estatesSection;
        using (var bar = ImRaii.TabBar("##estates-sections"))
        {
            if (bar)
            {
                string[] labels = ["Your homes###estates-homes", $"Directory ({SavedHouses.Count})###estates-directory"];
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

        // Toolbar: search, group, Add a house.
        var addLabel = "Add a house";
        var addWidth = ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.Plus, addLabel);
        var groupWidth = 140 * scale;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        ImGui.SetNextItemWidth(Math.Max(120 * scale, ImGui.GetContentRegionAvail().X - addWidth - groupWidth - (spacing * 2)));
        ImGui.InputTextWithHint("##directory-search", "Search names, notes or addresses", ref directorySearch, 80);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(groupWidth);
        Choice("##directory-group", ref directoryGroup, ["All groups", "Friends", "Free Companies", "Favourites"]);
        ImGui.SameLine();
        bool add;
        using (ImRaii.PushColor(ImGuiCol.Button, Theme.Accent).Push(ImGuiCol.ButtonHovered, Theme.AccentHover).Push(ImGuiCol.Text, Theme.OnAccent))
        {
            add = ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, addLabel);
        }

        if (add)
        {
            StartAdding(now);
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Save a house by its address. Inside a house, or just after reading its placard, the address is filled in for you.");
        }

        ImGuiHelpers.ScaledDummy(4f);
        if (SavedHouses.Count == 0)
        {
            Widgets.Hint("Save friends', Free Company and favourite houses here, then Teleport to their ward or Travel to the door in one click. Teleport and Travel use the Lifestream plugin. Everything stays on your PC.");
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
            ImGui.TextColored(Theme.Faint, "Teleport takes you to the house's ward. Travel goes all the way to the door. Both use Lifestream.");
        }

        DrawDirectoryEditor(now);
    }

    /// <summary>The saved houses that match a search and group (0 = all), grouped and sorted by name.</summary>
    private List<DirectoryHouse> DirectoryShown(string search, int group) =>
        SavedHouses.Where(h => (group == 0 || (int)h.Group == group - 1) && h.Matches(search))
            .OrderBy(h => h.Group).ThenBy(h => h.Name, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Rows under group headings. Compact drops the note column and the button words (the floating Directory).</summary>
    private void DrawDirectoryList(List<DirectoryHouse> shown, bool compact)
    {
        DirectoryHouse? remove = null;
        DirectoryGroup? heading = null;
        foreach (var house in shown)
        {
            if (heading != house.Group)
            {
                heading = house.Group;
                ImGuiHelpers.ScaledDummy(heading == shown[0].Group ? 0f : 4f);
                ImGui.TextColored(Theme.Faint, DirectoryHouse.GroupName(house.Group).ToUpperInvariant());
            }

            if (DrawDirectoryRow(house, compact))
            {
                remove = house;
            }
        }

        if (remove is not null)
        {
            SavedHouses.Remove(remove);
            plugin.Store.Save();
        }
    }

    /// <summary>One saved house. Returns true when Remove was chosen.</summary>
    private bool DrawDirectoryRow(DirectoryHouse house, bool compact)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var line = ImGui.GetTextLineHeight();
        var height = (line * 2) + (6 * scale);
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var removed = false;

        // Actions on the right: Teleport (accent), Travel, •••.
        var frame = ImGui.GetFrameHeight();
        var teleportWidth = compact ? frame : ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.PaperPlane, "Teleport");
        var travelWidth = compact ? frame : ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.MapMarkerAlt, "Travel");
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var actionsWidth = teleportWidth + travelWidth + frame + (spacing * 2);
        var buttonsY = start.Y + ((height - frame) / 2);
        ImGui.SetCursorScreenPos(new Vector2(start.X + width - actionsWidth, buttonsY));
        var lifestream = LifestreamTravel.IsAvailable;
        using (ImRaii.Disabled(!lifestream))
        {
            bool teleport;
            using (ImRaii.PushColor(ImGuiCol.Button, Theme.Accent).Push(ImGuiCol.ButtonHovered, Theme.AccentHover).Push(ImGuiCol.Text, Theme.OnAccent))
            {
                teleport = compact
                    ? Widgets.IconButton($"##dir-teleport-{house.Id}", FontAwesomeIcon.PaperPlane)
                    : ImGuiComponents.IconButtonWithText(FontAwesomeIcon.PaperPlane, $"Teleport##dir-teleport-{house.Id}");
            }

            if (teleport && LifestreamTravel.GoToWard(house.World, house.District, house.Ward))
            {
                Plugin.ChatGui.Print($"Teleporting to {HousingInfo.Name(house.District)}, Ward {house.Ward} for {house.Name} with Lifestream.", "EstateKeeper");
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip(lifestream ? $"Teleport to Ward {house.Ward}" : "Install Lifestream to teleport in one click.");
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(!lifestream))
        {
            var travel = compact
                ? Widgets.IconButton($"##dir-travel-{house.Id}", FontAwesomeIcon.MapMarkerAlt)
                : ImGuiComponents.IconButtonWithText(FontAwesomeIcon.MapMarkerAlt, $"Travel##dir-travel-{house.Id}");
            if (travel && LifestreamTravel.GoTo(house.World, house.District, house.Ward, house.Plot))
            {
                Plugin.ChatGui.Print($"Travelling to {house.Name} with Lifestream.", "EstateKeeper");
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip(lifestream ? "Travel all the way to the door" : "Install Lifestream to travel in one click.");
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
                if (ImGui.MenuItem("Edit"))
                {
                    StartEditing(house);
                }

                if (ImGui.MenuItem("Copy address"))
                {
                    CopyAddress(house.District, house.Ward, house.Plot);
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
        var noteX = compact ? right : start.X + (width * 0.5f);
        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + ((height - (24 * scale)) / 2)));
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

        // Middle: the short note.
        if (!compact && house.Note.Length > 0)
        {
            draw.PushClipRect(new Vector2(noteX, start.Y), new Vector2(right, start.Y + height), true);
            draw.AddText(new Vector2(noteX, start.Y + ((height - line) / 2)), ImGui.GetColorU32(Theme.Muted), house.Note);
            draw.PopClipRect();
        }

        if (compact && house.Note.Length > 0 && ImGui.IsMouseHoveringRect(start, new Vector2(right, start.Y + height)) && ImGui.IsWindowHovered())
        {
            Widgets.Tooltip(house.Note);
        }

        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(width, height));
        return removed;
    }

    /// <summary>The house the player is in, or whose placard they just read: what "Add this house" fills in.</summary>
    private (string World, ResidentialDistrict District, int Ward, int Plot)? HereHouse(DateTimeOffset now)
    {
        if (EstateTracker.HouseInside() is { } inside)
        {
            return inside;
        }

        return plugin.Placards.Last is { } seen && now - seen.SeenAt < TimeSpan.FromMinutes(15)
            ? (seen.World, seen.Info.District, seen.Info.Ward, seen.Info.Plot)
            : null;
    }

    /// <summary>Opens the form for a new house, filled in with where the player is when it can be.</summary>
    private void StartAdding(DateTimeOffset now)
    {
        var world = Plugin.ObjectTable.LocalPlayer is { } player && player.CurrentWorld.IsValid ? player.CurrentWorld.Value.Name.ToString() : string.Empty;
        editing = new DirectoryHouse { World = world, AddedAt = now };
        if (HereHouse(now) is { } here)
        {
            editing.World = here.World;
            editing.District = here.District;
            editing.Ward = here.Ward;
            editing.Plot = here.Plot;
        }

        editingIsNew = true;
        openEditor = true;
    }

    private void StartEditing(DirectoryHouse house)
    {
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
        };
        editingIsNew = false;
        openEditor = true;
    }

    /// <summary>The Add / Edit form, as a popup over the current window.</summary>
    private void DrawDirectoryEditor(DateTimeOffset now)
    {
        if (openEditor)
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
        ImGui.TextColored(Theme.Text, editingIsNew ? "Add a house" : "Edit house");
        ImGuiHelpers.ScaledDummy(2f);

        var name = draft.Name;
        ImGui.SetNextItemWidth(field);
        if (ImGui.InputTextWithHint("Name", "Lyra's house", ref name, 60))
        {
            draft.Name = name;
        }

        var group = (int)draft.Group;
        ImGui.SetNextItemWidth(field);
        if (Choice("Group", ref group, ["Friend", "Free Company", "Favourite"]))
        {
            draft.Group = (DirectoryGroup)group;
        }

        var world = draft.World;
        ImGui.SetNextItemWidth(field);
        if (ImGui.InputTextWithHint("World", "Adamantoise", ref world, 30))
        {
            draft.World = world.Trim();
        }

        var district = Math.Max(0, Array.IndexOf(Districts, draft.District));
        ImGui.SetNextItemWidth(field);
        if (Choice("District", ref district, Districts.Select(HousingInfo.Name).ToArray()))
        {
            draft.District = Districts[district];
        }

        var ward = draft.Ward;
        ImGui.SetNextItemWidth(field);
        if (ImGui.InputInt("Ward", ref ward))
        {
            draft.Ward = Math.Clamp(ward, 1, HousingInfo.Wards);
        }

        var plot = draft.Plot;
        ImGui.SetNextItemWidth(field);
        if (ImGui.InputInt("Plot", ref plot))
        {
            draft.Plot = Math.Clamp(plot, 1, HousingInfo.PlotsPerWard);
        }

        var note = draft.Note;
        ImGui.SetNextItemWidth(field);
        if (ImGui.InputTextWithHint("Note", "Open Fri 9pm", ref note, 80))
        {
            draft.Note = note;
        }

        if (editingIsNew && HereHouse(now) is { } here && ImGui.SmallButton("Use the house I'm at"))
        {
            draft.World = here.World;
            draft.District = here.District;
            draft.Ward = here.Ward;
            draft.Plot = here.Plot;
        }

        ImGuiHelpers.ScaledDummy(4f);
        var valid = draft.Name.Trim().Length > 0 && draft.World.Length > 0;
        using (ImRaii.Disabled(!valid))
        {
            using (ImRaii.PushColor(ImGuiCol.Button, Theme.Accent).Push(ImGuiCol.ButtonHovered, Theme.AccentHover).Push(ImGuiCol.Text, Theme.OnAccent))
            {
                if (ImGui.Button(editingIsNew ? "Add" : "Save") && valid)
                {
                    draft.Name = draft.Name.Trim();
                    draft.Note = draft.Note.Trim();
                    var index = SavedHouses.FindIndex(h => h.Id == draft.Id);
                    if (index >= 0)
                    {
                        SavedHouses[index] = draft;
                    }
                    else
                    {
                        SavedHouses.Add(draft);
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
