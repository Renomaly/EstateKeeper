using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// The small buttons the player drags anywhere on screen (Renomaly's approved concept, 2026-12-12): the Address Book's and
/// the garden's. A click opens a small window beside one, kept fully on screen wherever the button sits.
/// </summary>
internal sealed partial class MainWindow
{
    private const ImGuiWindowFlags FloatingFlags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoSavedSettings
        | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoDocking;

    // How large a floating button is, and how far two of them stand apart.
    private const float FloatingSide = 40, FloatingGap = 8;

    private bool gameLeftDown;
    private bool gameRightDown;
    private (int Frame, bool Clicked) gameClick = (-1, false);

    /// <summary>One of the small buttons.</summary>
    /// <param name="Id">Its id.</param>
    /// <param name="Icon">Its icon.</param>
    /// <param name="Place">Gets where the player put it, or null for its starting place.</param>
    /// <param name="Move">Puts it somewhere, or back.</param>
    /// <param name="Locked">Gets whether it stays where it is.</param>
    /// <param name="Lock">Locks or unlocks it.</param>
    private sealed record Floating(string Id, FontAwesomeIcon Icon, Func<Vector2?> Place, Action<Vector2?> Move, Func<bool> Locked, Action<bool> Lock)
    {
        /// <summary>Gets a value indicating whether it can have a number on its corner.</summary>
        public bool Counts { get; init; }

        /// <summary>Gets or sets a value indicating whether its small window is open.</summary>
        public bool Open { get; set; }

        /// <summary>Gets or sets a value indicating whether the button was dragged since the mouse went down on it.</summary>
        public bool Dragged { get; set; }
    }

    /// <summary>What a button tells without being opened.</summary>
    /// <param name="Words">A number or a time on its corner.</param>
    /// <param name="Fill">Its ground, and the colour of the button's edge.</param>
    /// <param name="Ink">The colour of the words.</param>
    private readonly record struct FloatingBadge(string Words, Vector4 Fill, Vector4 Ink);

    // Out of the way in cutscenes always, and in duties and combat unless the player turns that off (Renomaly, 2026-12-12).
    internal static bool InCutscene() =>
        Plugin.Condition[ConditionFlag.OccupiedInCutSceneEvent] || Plugin.Condition[ConditionFlag.WatchingCutscene] || Plugin.Condition[ConditionFlag.WatchingCutscene78];

    internal static bool InDuty() =>
        Plugin.Condition[ConditionFlag.BoundByDuty] || Plugin.Condition[ConditionFlag.BoundByDuty56] || Plugin.Condition[ConditionFlag.BoundByDuty95];

    internal static bool InDutyOrCombat() => InDuty() || Plugin.Condition[ConditionFlag.InCombat];

    /// <summary>Whether the game shows anything a small button could stand beside.</summary>
    private static bool RoomForButtons(bool hideInDuty) =>
        Plugin.ClientState.IsLoggedIn && !Plugin.GameGui.GameUiHidden && !InCutscene() && !(hideInDuty && InDutyOrCombat());

    /// <summary>Gets where the Address Book's button starts. The garden's is measured from it.</summary>
    private static Vector2 FloatingStart()
    {
        var viewport = ImGui.GetMainViewport();
        var scale = ImGuiHelpers.GlobalScale;
        return new Vector2(viewport.WorkPos.X + viewport.WorkSize.X - ((FloatingSide + 80) * scale), viewport.WorkPos.Y + (viewport.WorkSize.Y * 0.3f));
    }

    /// <summary>Draws a small button and, when it's open, its window.</summary>
    /// <param name="button">The button.</param>
    /// <param name="start">Where it is until the player moves it.</param>
    /// <param name="badge">What's on its corner, or null.</param>
    /// <param name="done">How much of its work is done, for the ring around it, or null while it isn't at work.</param>
    /// <param name="menu">Draws what a right-click opens.</param>
    /// <param name="wants">Gets how large its window would like to be, in pixels.</param>
    /// <param name="panel">Whether the window has a card's background, and not a page's.</param>
    /// <param name="colours">The window's own colours, or null for the button's.</param>
    /// <param name="body">Draws what's in the window.</param>
    private void DrawFloating(Floating button, Vector2 start, FloatingBadge? badge, float? done, Action menu, Func<Vector2> wants, bool panel, Palette? colours, Action body)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var viewport = ImGui.GetMainViewport();
        var min = viewport.WorkPos;
        var max = viewport.WorkPos + viewport.WorkSize;
        var size = new Vector2(FloatingSide * scale);

        // Always fully on screen: it may have shrunk since the button was placed.
        var over = button.Counts ? 8 * scale : 0;
        var place = FloatingPlace.Of(button.Place() ?? start, size, over, min, max);
        var pos = place.Button;
        var buttonHovered = false;
        ImGui.SetNextWindowPos(place.From, ImGuiCond.Always);
        ImGui.SetNextWindowSize(place.To - place.From, ImGuiCond.Always);
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero).Push(ImGuiStyleVar.WindowBorderSize, 0f).Push(ImGuiStyleVar.WindowMinSize, Vector2.One))
        {
            if (ImGui.Begin($"##estatekeeper-{button.Id}-button", FloatingFlags | ImGuiWindowFlags.NoBackground))
            {
                // Its menu has the same space around its words as in EstateKeeper's windows.
                using var content = Theme.PushContent();
                ImGui.SetCursorScreenPos(pos);
                buttonHovered = DrawFloatingButton(button, place, size, badge, done, menu);
            }

            ImGui.End();
        }

        var windowHovered = false;
        if (button.Open)
        {
            using var look = colours is null ? null : Theme.Push(colours);
            windowHovered = DrawFloatingWindow(button, pos, size, min, max, wants(), panel, body);
        }

        // A click anywhere else closes the window, unless one of its menus is open: on another plugin window (ImGui sees
        // it) or on the game itself (only Windows sees it, see GameClicked) (Renomaly, 2026-12-20).
        var gameClicked = GameClicked();
        if (button.Open && !buttonHovered && !windowHovered && !ImGui.IsPopupOpen(string.Empty, ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel)
            && (gameClicked || ImGui.IsMouseClicked(ImGuiMouseButton.Left) || ImGui.IsMouseClicked(ImGuiMouseButton.Right)))
        {
            button.Open = false;
        }
    }

    /// <summary>
    /// Whether a mouse button went down this frame while the game is the active window. Dalamud only passes a click on
    /// to ImGui when the mouse is over a plugin window, so a click on the game world or the game's own UI never shows up
    /// in <see cref="ImGui.IsMouseClicked(ImGuiMouseButton)"/>. Read the buttons from Windows instead. Call every frame.
    /// </summary>
    private bool GameClicked()
    {
        var frame = ImGui.GetFrameCount();
        if (gameClick.Frame == frame)
        {
            return gameClick.Clicked;
        }

        var left = (GetAsyncKeyState(VkLButton) & 0x8000) != 0;
        var right = (GetAsyncKeyState(VkRButton) & 0x8000) != 0;
        var pressed = (left && !gameLeftDown) || (right && !gameRightDown);
        gameLeftDown = left;
        gameRightDown = right;
        gameClick = (frame, pressed && GameIsForeground());
        return gameClick.Clicked;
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

    /// <summary>
    /// The button itself: drag to move, click to open, right-click for its menu. It has no tooltip (Renomaly, 2026-12-24).
    /// Returns whether it's hovered.
    /// </summary>
    private bool DrawFloatingButton(Floating button, FloatingPlace place, Vector2 size, FloatingBadge? badge, float? done, Action menu)
    {
        var pos = place.Button;
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.InvisibleButton($"##{button.Id}-button", size);
        var hovered = ImGui.IsItemHovered();
        if (ImGui.IsItemActivated())
        {
            button.Dragged = false;
        }

        if (!button.Locked() && ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 3 * scale))
        {
            button.Dragged = true;
            button.Move(pos + ImGui.GetIO().MouseDelta);
        }

        if (ImGui.IsItemDeactivated())
        {
            if (button.Dragged)
            {
                plugin.SaveConfiguration();
            }
            else if (hovered)
            {
                button.Open = !button.Open;
            }
        }

        var name = $"##{button.Id}-button-menu";
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
        {
            ImGui.OpenPopup(name);
        }

        var draw = ImGui.GetWindowDrawList();
        var rounding = 12 * scale;
        var active = button.Open || hovered;
        draw.AddRectFilled(pos, pos + size, ImGui.GetColorU32(active ? Theme.Surface2 : Theme.Surface), rounding);
        draw.AddRect(pos, pos + size, ImGui.GetColorU32(active && done is null ? Theme.Accent : badge?.Fill ?? Theme.Border), rounding, ImDrawFlags.None, 1.5f * scale);
        if (done is { } part)
        {
            DrawRing(draw, pos, pos + size, rounding, part, ImGui.GetColorU32(Theme.Accent), 2.5f * scale);
        }

        Widgets.DrawIcon(button.Icon, pos + (size / 2), size.Y * 0.45f, ImGui.GetColorU32(Theme.Accent));
        if (badge is var (words, fill, ink))
        {
            var badgeSize = Widgets.BadgeSize(words);
            var corner = place.Badge(new Vector2(pos.X + size.X + (8 * scale) - badgeSize.X, pos.Y + (2.5f * scale) - (badgeSize.Y / 2)), badgeSize);
            Widgets.Badge(draw, corner + new Vector2(0, badgeSize.Y / 2), words, fill, ink);
        }

        using (var items = Widgets.Popup(name))
        {
            if (items)
            {
                menu();
            }
        }

        return hovered;
    }

    private void LockFloating(Floating button)
    {
        button.Lock(!button.Locked());
        plugin.SaveConfiguration();
    }

    /// <summary>Draws a part of a tile's edge, clockwise from the middle of its top.</summary>
    private static void DrawRing(ImDrawListPtr draw, Vector2 min, Vector2 max, float round, float part, uint colour, float thick)
    {
        var way = EdgeOf(min, max, round);
        way.Insert(0, new Vector2((min.X + max.X) / 2, min.Y));
        way.Add(way[0]);
        var left = way.Zip(way.Skip(1), Vector2.Distance).Sum() * Math.Clamp(part, 0, 1);
        draw.PathLineTo(way[0]);
        for (var i = 1; i < way.Count && left > 0; i++)
        {
            var step = Vector2.Distance(way[i - 1], way[i]);
            if (step > 0)
            {
                draw.PathLineTo(Vector2.Lerp(way[i - 1], way[i], Math.Min(1, left / step)));
                left -= step;
            }
        }

        draw.PathStroke(colour, ImDrawFlags.None, thick);
    }

    /// <summary>
    /// The small window beside a button: below it, or above when there's no room, and pushed inside the screen's edges so
    /// it is never cut off. Returns whether the mouse is over it.
    /// </summary>
    private static bool DrawFloatingWindow(Floating button, Vector2 pos, Vector2 size, Vector2 min, Vector2 max, Vector2 wants, bool panel, Action body)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var screen = max - min;
        var width = Math.Min(wants.X, screen.X);
        var height = Math.Min(wants.Y, Math.Max(ImGui.GetFrameHeight() * 6, screen.Y * 0.7f));
        var gap = 6 * scale;

        // Below the button, right edges lined up; above it when it won't fit below; then nudged inside the screen.
        var x = pos.X + size.X - width;
        if (x < min.X)
        {
            x = pos.X;
        }

        var y = pos.Y + size.Y + gap;
        if (y + height > max.Y && pos.Y - gap - height >= min.Y)
        {
            y = pos.Y - gap - height;
        }

        var at = Vector2.Clamp(new Vector2(x, y), min, Vector2.Max(min, max - new Vector2(width, height)));

        var hovered = false;
        ImGui.SetNextWindowPos(at, ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(width, height), ImGuiCond.Always);
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowRounding, 14 * scale).Push(ImGuiStyleVar.WindowBorderSize, scale).Push(ImGuiStyleVar.WindowPadding, new Vector2(14, 11) * scale))
        using (ImRaii.PushColor(ImGuiCol.WindowBg, panel ? Theme.Surface : Theme.Background))
        using (Theme.OnPanel(panel))
        {
            if (ImGui.Begin($"##estatekeeper-quick-{button.Id}", FloatingFlags))
            {
                if (ImGui.IsWindowAppearing())
                {
                    // In front of EstateKeeper's own window where they overlap (DalamudQA, 2026-12-24).
                    ImGui.SetWindowFocus();
                }

                hovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows);
                using (Theme.PushContent())
                {
                    body();
                }
            }

            ImGui.End();
        }

        return hovered;
    }

    /// <summary>
    /// The small window's name, with its buttons at the right. Lock and Reset position live here, beside close (Renomaly,
    /// 2026-12-12), not only in Settings.
    /// </summary>
    private void DrawFloatingHead(Floating button, string name)
    {
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var tall = ImGui.GetFrameHeight();
        var scale = ImGuiHelpers.GlobalScale;
        var buttons = (tall * 3) + (ImGui.GetStyle().ItemSpacing.X * 2);
        var shown = pen.Fit(plugin.Fonts.Stat, name, ((ImGui.GetContentRegionAvail().X - buttons) / scale) - 8);
        pen.Write(plugin.Fonts.Stat, 0, 0, tall / scale, Theme.Pale, shown);
        ImGui.Dummy(new Vector2(pen.Width(plugin.Fonts.Stat, shown) * scale, tall));
        Widgets.SameLineRight(buttons);
        using (ImRaii.PushColor(ImGuiCol.Text, button.Locked() ? Theme.Text : Theme.Muted))
        {
            if (Widgets.IconButton($"##quick-{button.Id}-lock", button.Locked() ? FontAwesomeIcon.Lock : FontAwesomeIcon.LockOpen))
            {
                LockFloating(button);
            }
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(button.Locked() ? "Position locked. Click to unlock." : "Lock the button's position");
        }

        ImGui.SameLine();
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.Muted))
        using (ImRaii.Disabled(button.Place() is null))
        {
            if (Widgets.IconButton($"##quick-{button.Id}-reset", FontAwesomeIcon.Undo))
            {
                button.Move(null);
                plugin.SaveConfiguration();
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip("Reset the button's position");
        }

        ImGui.SameLine();
        if (Widgets.IconButton($"##quick-{button.Id}-close", FontAwesomeIcon.Times))
        {
            button.Open = false;
        }
    }
}
