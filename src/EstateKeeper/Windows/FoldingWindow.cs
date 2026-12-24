using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// A window that can be minimised to a small bar with the logo and its name, and opened again: with a button in the header
/// or a double-click on it. The painted headers had taken that away with the game's title bar (Renomaly, 2026-12-24: "What
/// happened to the minimise button"). ImGui only folds a window that has its own title bar, so this keeps it small instead.
/// </summary>
/// <param name="name">The window's name, as Dalamud wants it.</param>
/// <param name="title">What the bar says.</param>
/// <param name="flags">The window's flags.</param>
internal abstract class FoldingWindow(string name, string title, ImGuiWindowFlags flags = ImGuiWindowFlags.None) : ThemedWindow(name, flags)
{
    private const string MinimiseId = "minimise";
    private const string RestoreId = "restore";

    private readonly FoldedPlace place = new();

    // What the player asked for, which the next frame starts with, and the middle of the button they pressed for it.
    private bool folds;
    private Vector2? pressedAt;

    // Where the window or its bar was last drawn, and whether that's outside the game's window.
    private Vector2 at;
    private bool outside;

    // The window's size and its limits while it's open.
    private Vector2 size;
    private WindowSizeConstraints? limits;

    // Whether it was drawn since the plugin was loaded, and whether it comes up where its bar was left then.
    private bool seen;
    private bool lost;

    // Whether it came up minimised and wasn't opened since, and whether not even its bar has been drawn yet.
    private bool onlyBar;
    private bool undrawn;

    // Whether the last click opened or minimised the window, and whether another one of a double-click is coming in now.
    private bool turned;
    private bool clickedAgain;

    /// <summary>Gets a value indicating whether the window is minimised: only its bar shows.</summary>
    public bool Folded { get; private set; }

    /// <summary>Gets a value indicating whether the window or its bar goes somewhere else in this frame, because the other was there before.</summary>
    protected bool Placed { get; private set; }

    /// <summary>Gets where the window or its bar was last drawn, and how large the window was.</summary>
    protected (Vector2 At, Vector2 Size) Bounds => (at, size);

    /// <summary>Gets how large the window opens: as it was, or for one that is as tall as what it shows, what that takes now.</summary>
    protected virtual Vector2 WholeSize => size;

    /// <summary>Gets a value indicating whether what the window shows is ready. Until then its bar stays.</summary>
    protected virtual bool CanOpen => true;

    /// <summary>Gets the game's window, where both the window and its bar should show, or null for a window that was taken out of it.</summary>
    protected (Vector2 At, Vector2 Size)? Screen => outside ? null : (ImGui.GetMainViewport().WorkPos, ImGui.GetMainViewport().WorkSize);

    // It was put aside to stay there.
    protected override bool EscapeCloses => !Folded;

    /// <summary>Gets a value indicating whether the window can be minimised. One docked with others is as tall as they are.</summary>
    protected static bool CanFold => !ImGui.IsWindowDocked();

    /// <summary>Gets the header's button that minimises the window.</summary>
    protected static WindowHeader.Button MinimiseButton => new(MinimiseId, FontAwesomeIcon.Minus, "Minimise", 14);

    /// <summary>Opens the window, all of it, in front of the others.</summary>
    public void OpenWhole()
    {
        IsOpen = true;
        folds = false;
        if (!IsFocused)
        {
            BringToFront();
        }
    }

    // However it's opened, it's never a bar that comes up.
    public override void OnOpen() => folds = false;

    /// <summary>Has the window come up minimised, as the player left it the last time they played.</summary>
    protected void StartFolded() => (folds, Folded, seen, onlyBar, undrawn) = (true, true, true, true, true);

    public override void PreDraw()
    {
        base.PreDraw();
        if (!seen)
        {
            FindLeftOver();
        }

        // Where a bar was left isn't known until it has been drawn once.
        var small = folds || undrawn || (Folded && !CanOpen);
        var bar = small ? WindowHeader.BarSize(title) : Vector2.Zero;
        Placed = small != Folded || lost;
        if (small && !Folded)
        {
            limits = SizeConstraints;
            ImGui.SetNextWindowPos(place.Fold((at, size), (BarAt(bar), bar * ImGuiHelpers.GlobalScale), Screen));
        }
        else if (Placed)
        {
            size = WholeSize;
            if (onlyBar)
            {
                onlyBar = false;
                place.Belongs(new Vector2(size.X - (WindowHeader.BarSize(title).X * ImGuiHelpers.GlobalScale), 0));
            }

            ImGui.SetNextWindowPos(place.Open(at, size, Screen));
            if (Folded)
            {
                SizeConstraints = limits;
            }
        }

        turned |= small != Folded;
        (Folded, lost) = (small, false);
        if (Folded)
        {
            SizeConstraints = new WindowSizeConstraints { MinimumSize = bar, MaximumSize = bar };
            Flags |= ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoDocking;
            RespectCloseHotkey = false;
        }

        // What's under the mouse now wasn't meant when the first click of a double-click has opened or minimised the window.
        var clicks = ImGui.GetIO().MouseClickedLastCount[0];
        turned &= clicks > 1 || !ImGui.IsMouseClicked(ImGuiMouseButton.Left);
        clickedAgain = turned && clicks > 1 && (ImGui.IsMouseDown(ImGuiMouseButton.Left) || ImGui.IsMouseReleased(ImGuiMouseButton.Left));
        if (clickedAgain)
        {
            ImGui.PushStyleVar(ImGuiStyleVar.DisabledAlpha, 1);
            ImGui.BeginDisabled();
            ImGui.PopStyleVar();
        }
    }

    public override void PostDraw()
    {
        if (clickedAgain)
        {
            ImGui.EndDisabled();
        }

        base.PostDraw();
        var window = ImGuiP.FindWindowByName(WindowName);
        if (window.IsNull)
        {
            return;
        }

        (at, outside, undrawn) = (window.Pos, window.ViewportOwned, false);
        if (Folded)
        {
            // ImGui opens the window this large, and saves both for the next session.
            window.SizeFull = size;
            window.Collapsed = true;
            return;
        }

        size = window.Size;
        WindowHeader.PrepareBar();
        if (!seen)
        {
            seen = true;
            var saved = ImGuiP.FindWindowSettings(window.ID);
            lost = !saved.IsNull && saved.Collapsed;
        }
    }

    /// <summary>Draws all there is of the minimised window.</summary>
    /// <param name="id">What DalamudQA calls the window.</param>
    /// <param name="night">Whether it's night on the window's pages.</param>
    protected void DrawBar(string id, bool night = false)
    {
        var clicked = WindowHeader.DrawBar(id, title, night, [new(RestoreId, FontAwesomeIcon.WindowMaximize, "Open again", 13), WindowHeader.Close]);
        if (clicked?.Id == WindowHeader.Close.Id)
        {
            IsOpen = false;
        }

        FoldOn(clicked, ImGui.GetCursorPosY() / ImGuiHelpers.GlobalScale);
    }

    /// <summary>Minimises the window, or opens it again, when its button or its header was used.</summary>
    /// <param name="clicked">The header's button that was clicked, or null.</param>
    /// <param name="header">The header's height, at 100% UI scale.</param>
    protected void FoldOn(WindowHeader.Click? clicked, float header)
    {
        var pressed = clicked is { Id: MinimiseId or RestoreId };
        if (pressed || (!clickedAgain && CanFold && DoubleClicked(header)))
        {
            folds = !Folded;
            pressedAt = pressed ? clicked?.Middle : null;
        }
    }

    // ImGui keeps its windows when the plugin is loaded again, so this one can be as small as it was left.
    private void FindLeftOver()
    {
        var window = ImGuiP.FindWindowByName(WindowName);
        if (window.IsNull)
        {
            return;
        }

        seen = true;
        if (window.Collapsed)
        {
            (at, size, outside, lost) = (window.Pos, window.SizeFull, window.ViewportOwned, true);
        }
    }

    // The bar goes into the window's upper right corner, so that the mouse that just pressed Minimise is on "Open again".
    private Vector2 BarAt(Vector2 bar)
    {
        var scale = ImGuiHelpers.GlobalScale;
        return pressedAt is { } middle ? middle - (WindowHeader.BarButton(bar) * scale) : at + new Vector2(size.X - (bar.X * scale), 0);
    }

    // A double-click on an empty part of the header, as on a title bar. It counts when the mouse is let go: until then ImGui
    // holds the window to drag it.
    private static bool DoubleClicked(float header) =>
        ImGui.IsMouseReleased(ImGuiMouseButton.Left)
        && ImGui.GetIO().MouseClickedLastCount[0] == 2
        && !ImGuiP.IsMouseDragPastThreshold(ImGuiMouseButton.Left)
        && !ImGui.IsAnyItemHovered()
        && ImGui.IsWindowHovered()
        && ImGui.GetMousePos().Y < ImGui.GetWindowPos().Y + (header * ImGuiHelpers.GlobalScale);
}
