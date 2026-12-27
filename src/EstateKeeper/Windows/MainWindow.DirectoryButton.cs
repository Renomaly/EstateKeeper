using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace EstateKeeper.Windows;

/// <summary>
/// The floating Directory button (Renomaly's approved concept, 2026-12-12). A click opens the quick Directory beside it,
/// so a friend's house is one click away without opening EstateKeeper.
/// </summary>
internal sealed partial class MainWindow
{
    private Floating? directoryFloating;
    private string quickSearch = string.Empty;

    private Floating DirectoryFloating => directoryFloating ??= new Floating(
        "directory",
        FontAwesomeIcon.AddressBook,
        () => plugin.Configuration.DirectoryButtonPosition,
        at => plugin.Configuration.DirectoryButtonPosition = at,
        () => plugin.Configuration.DirectoryButtonLocked,
        locked => plugin.Configuration.DirectoryButtonLocked = locked);

    /// <summary>Draws the floating button and, when open, the quick Directory. Hooked to the UI draw every frame.</summary>
    internal void DrawDirectoryButton()
    {
        var config = plugin.Configuration;
        var button = DirectoryFloating;
        if (!config.DirectoryButton || !RoomForButtons(config.DirectoryButtonHideInDuty))
        {
            button.Open = false;
            return;
        }

        using var theme = Theme.Push();
        List<Core.Estates.DirectoryHouse> shown = [];
        DrawFloating(button, FloatingStart(), null, null, DrawDirectoryButtonMenu, QuickDirectorySize, panel: true, null, () => DrawQuickDirectoryBody(shown, ImGuiHelpers.GlobalScale));

        Vector2 QuickDirectorySize()
        {
            ListOwnHouses(DateTimeOffset.UtcNow);
            shown = DirectoryShown(quickSearch, 0);
            var scale = ImGuiHelpers.GlobalScale;
            var style = ImGui.GetStyle();
            var line = ImGui.GetTextLineHeight();
            var frame = ImGui.GetFrameHeight();
            var groups = shown.Select(h => h.Pinned ? -1 : (int)h.Group).Distinct().Count();
            var rowHeight = (line * 2) + (6 * scale) + style.ItemSpacing.Y;
            var listHeight = shown.Count == 0
                ? (line * 4) + (style.ItemSpacing.Y * 3)
                : (shown.Count * rowHeight) + (shown.Count(h => h.Note.Length > 0 || noteEditing == h.Id) * (frame + (2 * scale)))
                    + (groups * (line + style.ItemSpacing.Y)) + ((groups - 1) * 4 * scale);
            var chrome = (style.WindowPadding.Y * 2) + frame + frame + line + (style.ItemSpacing.Y * 5) + (20 * scale);
            return new Vector2(360 * scale, chrome + listHeight);
        }
    }

    private void DrawDirectoryButtonMenu()
    {
        var button = DirectoryFloating;
        if (ImGui.MenuItem("Lock position", string.Empty, button.Locked()))
        {
            LockFloating(button);
        }

        if (ImGui.MenuItem("Open full Address Book"))
        {
            button.Open = false;
            OpenDirectory();
        }

        Widgets.Divider();
        if (ImGui.MenuItem("Hide the button"))
        {
            plugin.Configuration.DirectoryButton = false;
            button.Open = false;
            plugin.SaveConfiguration();
            Plugin.ChatGui.Print("The Address Book button is hidden. Turn it back on from the Address Book page in EstateKeeper.", "EstateKeeper");
        }
    }

    private void DrawQuickDirectoryBody(List<Core.Estates.DirectoryHouse> shown, float scale)
    {
        DrawFloatingHead(DirectoryFloating, "Address Book");
        ImGui.SetNextItemWidth(-1);
        Widgets.SearchField("##quick-directory-search", "Search", ref quickSearch, 80);
        ImGuiHelpers.ScaledDummy(2f);

        var footer = ImGui.GetTextLineHeight() + ImGui.GetStyle().ItemSpacing.Y + (16 * scale);
        using (var list = ImRaii.Child("##quick-directory-list", new Vector2(-1, -footer), false))
        {
            if (list)
            {
                if (SavedHouses.Count == 0)
                {
                    ImGui.PushTextWrapPos(0);
                    ImGui.TextColored(Theme.Muted, "No houses yet. Right-click a friend in your Friend List and choose \"Add house to Address Book\", or click the bookmark beside the address on a house placard.");
                    ImGui.PopTextWrapPos();
                }
                else if (shown.Count == 0)
                {
                    ImGui.TextColored(Theme.Muted, "No saved house matches.");
                }
                else
                {
                    DrawDirectoryList(shown, compact: true);
                }
            }
        }

        DrawDirectoryEditor(compact: true);
        Widgets.Rule(ImGui.GetCursorScreenPos(), ImGui.GetContentRegionAvail().X);

        // Centred vertically between the divider and the popup's bottom edge (Renomaly, 2026-12-12).
        var footerSpace = ImGui.GetContentRegionAvail().Y + ImGui.GetStyle().WindowPadding.Y;
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + System.Math.Max(0f, (footerSpace - ImGui.GetTextLineHeight()) / 2f));
        const string open = "Open the full Address Book";
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + System.Math.Max(0f, ImGui.GetContentRegionAvail().X - Widgets.LinkWidth(open)));
        if (Widgets.LinkText(open))
        {
            DirectoryFloating.Open = false;
            OpenDirectory();
        }
    }
}
