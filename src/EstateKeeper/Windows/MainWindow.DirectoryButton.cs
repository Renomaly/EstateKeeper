using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace EstateKeeper.Windows;

/// <summary>
/// The floating Directory button (Renomaly's approved concept, 2026-12-12): a small button the player drags anywhere on
/// screen. A click opens the quick Directory beside it, kept fully on screen wherever the button sits, so a friend's
/// house is one click away without opening EstateKeeper.
/// </summary>
internal sealed partial class MainWindow
{
    private const ImGuiWindowFlags FloatingFlags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoSavedSettings
        | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoDocking;

    private bool quickOpen;
    private bool buttonDragged;
    private string quickSearch = string.Empty;
    private bool gameLeftDown;
    private bool gameRightDown;

    // Out of the way in cutscenes always, and in duties and combat unless the player turns that off (Renomaly, 2026-12-12).
    private static bool InCutscene() =>
        Plugin.Condition[ConditionFlag.OccupiedInCutSceneEvent] || Plugin.Condition[ConditionFlag.WatchingCutscene] || Plugin.Condition[ConditionFlag.WatchingCutscene78];

    private static bool InDutyOrCombat() =>
        Plugin.Condition[ConditionFlag.BoundByDuty] || Plugin.Condition[ConditionFlag.BoundByDuty56] || Plugin.Condition[ConditionFlag.BoundByDuty95]
        || Plugin.Condition[ConditionFlag.InCombat];

    /// <summary>Draws the floating button and, when open, the quick Directory. Hooked to the UI draw every frame.</summary>
    internal void DrawDirectoryButton()
    {
        var config = plugin.Configuration;
        if (!config.DirectoryButton || !Plugin.ClientState.IsLoggedIn || Plugin.GameGui.GameUiHidden || InCutscene() || (config.DirectoryButtonHideInDuty && InDutyOrCombat()))
        {
            quickOpen = false;
            return;
        }

        using var theme = Theme.Push();
        var scale = ImGuiHelpers.GlobalScale;
        var viewport = ImGui.GetMainViewport();
        var min = viewport.WorkPos;
        var max = viewport.WorkPos + viewport.WorkSize;
        var size = new Vector2(40 * scale);

        // Where the button sits, always fully on screen (the screen may have shrunk since it was placed).
        var pos = config.DirectoryButtonPosition ?? new Vector2(max.X - size.X - (80 * scale), min.Y + (viewport.WorkSize.Y * 0.3f));
        pos = Vector2.Clamp(pos, min, Vector2.Max(min, max - size));

        var buttonHovered = false;
        ImGui.SetNextWindowPos(pos, ImGuiCond.Always);
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero).Push(ImGuiStyleVar.WindowBorderSize, 0f).Push(ImGuiStyleVar.WindowMinSize, Vector2.One))
        {
            if (ImGui.Begin("##estatekeeper-directory-button", FloatingFlags | ImGuiWindowFlags.NoBackground))
            {
                buttonHovered = DrawFloatingButton(pos, size, scale);
            }

            ImGui.End();
        }

        var quickHovered = false;
        if (quickOpen)
        {
            quickHovered = DrawQuickDirectory(pos, size, min, max, scale);
        }

        // A click anywhere else closes the quick Address Book, unless one of its menus is open: on another plugin window
        // (ImGui sees it) or on the game itself (only Windows sees it, see GameClicked) (Renomaly, 2026-12-20).
        var gameClicked = GameClicked();
        if (quickOpen && !buttonHovered && !quickHovered && !ImGui.IsPopupOpen(string.Empty, ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel)
            && (gameClicked || ImGui.IsMouseClicked(ImGuiMouseButton.Left) || ImGui.IsMouseClicked(ImGuiMouseButton.Right)))
        {
            quickOpen = false;
        }
    }

    /// <summary>
    /// Whether a mouse button went down this frame while the game is the active window. Dalamud only passes a click on
    /// to ImGui when the mouse is over a plugin window, so a click on the game world or the game's own UI never shows up
    /// in <see cref="ImGui.IsMouseClicked(ImGuiMouseButton)"/>. Read the buttons from Windows instead. Call every frame.
    /// </summary>
    private bool GameClicked()
    {
        var left = (GetAsyncKeyState(VkLButton) & 0x8000) != 0;
        var right = (GetAsyncKeyState(VkRButton) & 0x8000) != 0;
        var pressed = (left && !gameLeftDown) || (right && !gameRightDown);
        gameLeftDown = left;
        gameRightDown = right;
        return pressed && GameIsForeground();
    }

    private static bool GameIsForeground()
    {
        var window = GetForegroundWindow();
        return window != nint.Zero && GetWindowThreadProcessId(window, out var process) != 0 && process == (uint)Environment.ProcessId;
    }

    private const int VkLButton = 0x01;
    private const int VkRButton = 0x02;

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint processId);

    /// <summary>The button itself: drag to move, click to open, right-click for Lock and Hide. Returns whether it's hovered.</summary>
    private bool DrawFloatingButton(Vector2 pos, Vector2 size, float scale)
    {
        var config = plugin.Configuration;
        ImGui.InvisibleButton("##directory-button", size);
        var hovered = ImGui.IsItemHovered();
        if (ImGui.IsItemActivated())
        {
            buttonDragged = false;
        }

        if (!config.DirectoryButtonLocked && ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 3 * scale))
        {
            buttonDragged = true;
            config.DirectoryButtonPosition = pos + ImGui.GetIO().MouseDelta;
        }

        if (ImGui.IsItemDeactivated())
        {
            if (buttonDragged)
            {
                plugin.SaveConfiguration();
            }
            else if (hovered)
            {
                quickOpen = !quickOpen;
            }
        }

        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
        {
            ImGui.OpenPopup("##directory-button-menu");
        }

        var draw = ImGui.GetWindowDrawList();
        var rounding = 9 * scale;
        var active = quickOpen || hovered;
        draw.AddRectFilled(pos, pos + size, ImGui.GetColorU32(active ? Theme.Surface2 : Theme.Surface), rounding);
        draw.AddRect(pos, pos + size, ImGui.GetColorU32(active ? Theme.Accent : Theme.Border), rounding, ImDrawFlags.None, 1.5f * scale);
        var icon = FontAwesomeIcon.AddressBook.ToIconString();
        var iconSize = size.Y * 0.45f;
        Vector2 glyph;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            glyph = ImGui.CalcTextSize(icon) * (iconSize / ImGui.GetFontSize());
        }

        draw.AddText(UiBuilder.IconFont, iconSize, pos + ((size - glyph) / 2), ImGui.GetColorU32(Theme.Accent), icon);

        if (hovered && !buttonDragged && !quickOpen)
        {
            Widgets.Tooltip(config.DirectoryButtonLocked
                ? "Address Book\nRight-click: Unlock position · Hide"
                : "Address Book\nDrag to move it anywhere.\nRight-click: Lock position · Hide");
        }

        using (var menu = ImRaii.Popup("##directory-button-menu"))
        {
            if (menu)
            {
                if (ImGui.MenuItem("Lock position", string.Empty, config.DirectoryButtonLocked))
                {
                    config.DirectoryButtonLocked = !config.DirectoryButtonLocked;
                    plugin.SaveConfiguration();
                }

                if (ImGui.MenuItem("Open full Address Book"))
                {
                    quickOpen = false;
                    OpenDirectory();
                }

                ImGui.Separator();
                if (ImGui.MenuItem("Hide the button"))
                {
                    config.DirectoryButton = false;
                    quickOpen = false;
                    plugin.SaveConfiguration();
                    Plugin.ChatGui.Print("The Address Book button is hidden. Turn it back on from the Address Book page in EstateKeeper.", "EstateKeeper");
                }
            }
        }

        return hovered;
    }

    /// <summary>
    /// The quick Directory beside the button: below it, or above when there's no room, and pushed inside the screen's
    /// edges so it is never cut off. Returns whether the mouse is over it.
    /// </summary>
    private bool DrawQuickDirectory(Vector2 button, Vector2 buttonSize, Vector2 min, Vector2 max, float scale)
    {
        var now = DateTimeOffset.UtcNow;
        if (Core.Estates.DirectoryBook.SyncOwned(plugin.Store.Data, now))
        {
            plugin.Store.Save();
        }

        var style = ImGui.GetStyle();
        var line = ImGui.GetTextLineHeight();
        var frame = ImGui.GetFrameHeight();
        var shown = DirectoryShown(quickSearch, 0);
        var groups = shown.Select(h => h.Pinned ? -1 : (int)h.Group).Distinct().Count();
        var rowHeight = (line * 2) + (6 * scale) + style.ItemSpacing.Y;
        var listHeight = shown.Count == 0
            ? (line * 4) + (style.ItemSpacing.Y * 3)
            : (shown.Count * rowHeight) + (shown.Count(h => h.Note.Length > 0 || noteEditing == h.Id) * (frame + (2 * scale)))
                + (groups * (line + style.ItemSpacing.Y)) + ((groups - 1) * 4 * scale);
        var chrome = (style.WindowPadding.Y * 2) + frame + frame + line + (style.ItemSpacing.Y * 5) + (20 * scale);
        var screen = max - min;
        var width = Math.Min(360 * scale, screen.X);
        var height = Math.Min(chrome + listHeight, Math.Max(frame * 6, screen.Y * 0.7f));
        var gap = 6 * scale;

        // Below the button, right edges lined up; above it when it won't fit below; then nudged inside the screen.
        var x = button.X + buttonSize.X - width;
        if (x < min.X)
        {
            x = button.X;
        }

        var y = button.Y + buttonSize.Y + gap;
        if (y + height > max.Y && button.Y - gap - height >= min.Y)
        {
            y = button.Y - gap - height;
        }

        var at = Vector2.Clamp(new Vector2(x, y), min, Vector2.Max(min, max - new Vector2(width, height)));

        var hovered = false;
        ImGui.SetNextWindowPos(at, ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(width, height), ImGuiCond.Always);
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowRounding, 10 * scale).Push(ImGuiStyleVar.WindowBorderSize, 1f).Push(ImGuiStyleVar.WindowPadding, new Vector2(12 * scale, 10 * scale)))
        using (ImRaii.PushColor(ImGuiCol.WindowBg, Theme.Surface).Push(ImGuiCol.Border, Theme.Border))
        {
            if (ImGui.Begin("##estatekeeper-quick-directory", FloatingFlags))
            {
                hovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows);
                using (Theme.PushContent())
                {
                    DrawQuickDirectoryBody(shown, scale);
                }
            }

            ImGui.End();
        }

        return hovered;
    }

    private void DrawQuickDirectoryBody(List<Core.Estates.DirectoryHouse> shown, float scale)
    {
        // Title row: icon + Directory, close on the right.
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Accent, FontAwesomeIcon.AddressBook.ToIconString());
        }

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Text, "Address Book");
        // Lock and Reset position live here, beside close (Renomaly, 2026-12-12), not only in Settings.
        var config = plugin.Configuration;
        var frame = ImGui.GetFrameHeight();
        Widgets.SameLineRight((frame * 3) + (ImGui.GetStyle().ItemSpacing.X * 2));
        using (ImRaii.PushColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0)))
        {
            using (ImRaii.PushColor(ImGuiCol.Text, config.DirectoryButtonLocked ? Theme.Accent : Theme.Muted))
            {
                if (Widgets.IconButton("##quick-directory-lock", config.DirectoryButtonLocked ? FontAwesomeIcon.Lock : FontAwesomeIcon.LockOpen))
                {
                    config.DirectoryButtonLocked = !config.DirectoryButtonLocked;
                    plugin.SaveConfiguration();
                }
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(config.DirectoryButtonLocked ? "Position locked. Click to unlock." : "Lock the button's position");
            }

            ImGui.SameLine();
            using (ImRaii.PushColor(ImGuiCol.Text, Theme.Muted))
            using (ImRaii.Disabled(config.DirectoryButtonPosition is null))
            {
                if (Widgets.IconButton("##quick-directory-reset", FontAwesomeIcon.Undo))
                {
                    config.DirectoryButtonPosition = null;
                    plugin.SaveConfiguration();
                }
            }

            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                Widgets.Tooltip("Reset the button's position");
            }

            ImGui.SameLine();
            if (Widgets.IconButton("##quick-directory-close", FontAwesomeIcon.Times))
            {
                quickOpen = false;
            }
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##quick-directory-search", "Search", ref quickSearch, 80);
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
        var rule = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddLine(rule, rule + new Vector2(ImGui.GetContentRegionAvail().X, 0), ImGui.GetColorU32(Theme.Border), 1f);

        // Centred vertically between the divider and the popup's bottom edge (Renomaly, 2026-12-12).
        var footerSpace = ImGui.GetContentRegionAvail().Y + ImGui.GetStyle().WindowPadding.Y;
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + System.Math.Max(0f, (footerSpace - ImGui.GetTextLineHeight()) / 2f));
        const string open = "Open full Address Book ›";
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + System.Math.Max(0f, ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(open).X));
        ImGui.TextColored(Theme.Accent, open);
        var openHovered = ImGui.IsItemHovered();
        var openClicked = ImGui.IsItemClicked();
        if (openHovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        if (openClicked)
        {
            quickOpen = false;
            OpenDirectory();
        }
    }
}
