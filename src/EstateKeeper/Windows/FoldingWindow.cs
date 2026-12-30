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

    // How round a window's corners are and what its edge adds, at 100% UI scale.
    private const float Corner = 16;

    private readonly FoldedPlace place = new();

    /// <summary>Gets or sets where the bars were put in their windows, for the next session, and what saves it.</summary>
    internal static (Dictionary<string, Vector2> Bars, Action Save) Settings { get; set; } = ([], () => { });

    private string SettingsKey => GetType().Name;

    // The way from the window to its bar or back, where both are, and what of the last frame was only the window itself.
    private readonly FoldMotion motion = new();
    private (Vector2 At, Vector2 Size) whole;
    private (Vector2 At, Vector2 Size) small;
    private DrawnWindow.Backdrop backdrop;

    // The last frame it was drawn in: one that just came up doesn't move.
    private int drawnIn = -2;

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

    // Whether the last click opened or minimised the window, and whether nothing on it takes a click now: another one of a
    // double-click is coming in, or it's on its way.
    private bool turned;
    private bool idle;

    /// <summary>Gets a value indicating whether the window is minimised: only its bar shows.</summary>
    public bool Folded { get; private set; }

    /// <summary>Gets a value indicating whether the window or its bar goes somewhere else in this frame, because the other was there before.</summary>
    protected bool Placed { get; private set; }

    /// <summary>Gets where the window or its bar was last drawn, and how large the window was.</summary>
    protected (Vector2 At, Vector2 Size) Bounds => (at, size);

    /// <summary>Gets where the window was last drawn, for one that opens beside it.</summary>
    internal (Vector2 At, Vector2 Size) Place => Bounds;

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

    // A window that's only just opening takes the focus as it's first drawn, so this one takes it back after that.
    private FoldingWindow? opening;

    /// <summary>Keeps the window in front of another one that opens in this moment.</summary>
    /// <param name="other">The one that opens. It can take a few seconds to show, the first time after the plugin has loaded.</param>
    public void StayInFront(FoldingWindow other) => opening = IsOpen && !Folded ? other : null;

    /// <summary>Gets a value indicating whether the window was asked to open and hasn't been drawn yet.</summary>
    internal bool StillOpening => IsOpen && ImGui.GetFrameCount() - drawnIn > 1;

    // However it's opened, it's never a bar that comes up.
    public override void OnOpen() => folds = false;

    /// <summary>Has the window come up minimised, as the player left it the last time they played.</summary>
    protected void StartFolded()
    {
        (folds, Folded, seen, onlyBar, undrawn) = (true, true, true, true, true);
        motion.Jump(true);
    }

    /// <summary>Draws the window's page, or its bar while it's minimised.</summary>
    protected abstract void DrawWindow();

    public sealed override void Draw()
    {
        backdrop = DrawnWindow.Backdrop.Now();
        try
        {
            DrawWindow();
        }
        catch (Exception ex) when (Troubles.Note(ex))
        {
            // Dalamud says that the window failed, as it does for every plugin.
        }
    }

    public override void PreDraw()
    {
        base.PreDraw();
        if (opening is { StillOpening: false })
        {
            opening = null;
            ImGui.SetNextWindowFocus();
        }

        if (!seen)
        {
            FindLeftOver();
        }

        // Where a bar was left isn't known until it has been drawn once.
        var toBar = folds || undrawn || (Folded && !CanOpen);
        var bar = toBar || Folded || lost ? WindowHeader.BarSize(title) : Vector2.Zero;
        if (toBar != motion.ToBar || lost)
        {
            FindEnds(toBar, bar * ImGuiHelpers.GlobalScale);
            motion.Go(toBar);
        }

        var frame = ImGui.GetFrameCount();
        if (Theme.Moving && !lost && !undrawn && !outside && frame - drawnIn <= 1)
        {
            motion.Step(ImGui.GetIO().DeltaTime);
        }
        else
        {
            motion.Jump(toBar);
        }

        drawnIn = frame;
        Placed = motion.Small != Folded || lost;
        if (Placed && motion.Small)
        {
            limits = SizeConstraints;
            ImGui.SetNextWindowPos(small.At);
        }
        else if (Placed)
        {
            ImGui.SetNextWindowPos(whole.At);
            ImGui.SetNextWindowSize(whole.Size);
            if (Folded)
            {
                SizeConstraints = limits;
            }
        }

        turned |= Placed;
        (Folded, lost) = (motion.Small, false);

        // Dalamud fades a closed window out in a window of the same name, as large as it was. For a bar that would become the
        // size ImGui keeps, and the window would open again as small as it can be (DalamudQA on PR 128).
        DisableFadeInFadeOut = Folded;
        if (Folded)
        {
            SizeConstraints = new WindowSizeConstraints { MinimumSize = bar, MaximumSize = bar };
            Flags |= ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoDocking;
            RespectCloseHotkey = false;

            // With clicks going through to the game there would be no way to open it again.
            Flags &= ~ImGuiWindowFlags.NoInputs;
            AllowClickthrough = IsClickthrough = false;
        }

        // What's under the mouse now wasn't meant when the first click of a double-click has opened or minimised the window.
        var clicks = ImGui.GetIO().MouseClickedLastCount[0];
        turned &= clicks > 1 || !ImGui.IsMouseClicked(ImGuiMouseButton.Left);
        var again = turned && clicks > 1 && (ImGui.IsMouseDown(ImGuiMouseButton.Left) || ImGui.IsMouseReleased(ImGuiMouseButton.Left));
        idle = again || motion.Moving;
        if (idle)
        {
            ImGui.PushStyleVar(ImGuiStyleVar.DisabledAlpha, 1);
            ImGui.BeginDisabled();
            ImGui.PopStyleVar();
        }
    }

    public override void PostDraw()
    {
        if (idle)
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
        if (motion.Moving)
        {
            DrawnWindow.Move(window, backdrop, (window.Pos, window.Size), motion.Between(whole, small), Corner * ImGuiHelpers.GlobalScale, motion.Shown, stretch: !Folded);
        }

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
        if (pressed || (!idle && CanFold && DoubleClicked(header)))
        {
            folds = !Folded;
            pressedAt = pressed ? clicked?.Middle : null;
        }
    }

    // Works out where the window and its bar are for the way ahead: one of them is where it was last drawn. One that turns
    // round before it has changed goes back to where it still is.
    private void FindEnds(bool toBar, Vector2 bar)
    {
        if (toBar && !Folded)
        {
            whole = (at, size);
            small = (place.Fold(whole, (BarAt(bar), bar), Screen), bar);

            // From the right, as a window can come up wider or narrower.
            var put = new Vector2(at.X + size.X - small.At.X, small.At.Y - at.Y) / ImGuiHelpers.GlobalScale;
            if (!Settings.Bars.TryGetValue(SettingsKey, out var before) || Vector2.Distance(before, put) >= 1)
            {
                Settings.Bars[SettingsKey] = put;
                Settings.Save();
            }
        }
        else if (!toBar && (Folded || lost))
        {
            small = (at, bar);
            size = WholeSize;

            // After the plugin was loaded again, where the bar was put in the window is in the settings, else it's its corner.
            if (onlyBar || lost)
            {
                onlyBar = false;
                var put = Settings.Bars.TryGetValue(SettingsKey, out var saved) ? saved * ImGuiHelpers.GlobalScale : new Vector2(bar.X, 0);
                place.Belongs(new Vector2(size.X - put.X, put.Y));
            }

            whole = (place.Open(at, size, Screen), size);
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
        return pressedAt is { } middle ? middle - (WindowHeader.BarButton(bar / scale) * scale) : at + new Vector2(size.X - bar.X, 0);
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
