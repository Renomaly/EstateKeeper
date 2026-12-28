// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace EstateKeeper.Qa;

/// <summary>
/// A mouse pointer that exists only while the plugin's own windows draw (<see cref="QaStage"/>): it clicks, hovers,
/// drags and scrolls there, whatever the real mouse is doing and whichever program is in front. A click goes through
/// ImGui's own hit testing, so it fails where a player's would: on something greyed out, covered, scrolled away or not
/// a button at all. It can't touch the game, other plugins or Windows.
/// </summary>
internal sealed unsafe class QaPointer
{
    // Frames of rest over the spot before pressing, so whatever reacts to the pointer has settled.
    private const int Approach = 2;
    private const int DragFrames = 8;
    private const string OnlyClosed = "a popup was open, so the click only closed it";

    private QaCommand? acting;
    private int step;
    private Vector2 from;
    private Vector2 to;
    private bool hit;
    private bool shut;
    private Vector2 at;
    private Vector2? lastAt;
    private bool present;
    private bool down;
    private bool wasDown;
    private bool right;
    private bool rightBefore;
    private bool menuOpened;
    private int menusBefore;
    private uint hovered;
    private float hoveredTimer;
    private Kept? kept;

    // What ImGui held for the real mouse, put back after the windows are drawn.
    private struct Kept
    {
        public ImGuiIO Io;
        public ImGuiWindow* Window;
        public ImGuiWindow* Under;
        public ImGuiDockNode* Dock;
        public ImGuiViewportP* Viewport;
        public uint HoveredId;
        public uint HoveredBefore;
        public float HoveredTimer;
        public byte HoveredDisabled;
        public byte HoveredOverlap;
        public int CaptureNextFrame;
    }

    /// <summary>Gets where the pointer is, for the snapshot; null while it is away.</summary>
    public object? Where => present ? new { x = at.X, y = at.Y, down } : null;

    /// <summary>Takes the pointer away and drops what it was doing.</summary>
    public void Forget()
    {
        if (down && ImGui.GetCurrentContext().ActiveId != 0)
        {
            ImGuiP.ClearActiveID();
        }

        acting = null;
        present = down = wasDown = right = rightBefore = false;
        hovered = 0;
    }

    /// <summary>Works out where the pointer is this frame and shows it to ImGui. Before the windows draw.</summary>
    /// <param name="commands">Where commands wait.</param>
    /// <param name="mine">The plugin's windows in the last frame.</param>
    /// <param name="page">What they said in the last frame, if it was read.</param>
    public void Begin(QaCommands commands, IReadOnlyList<nint> mine, QaPage? page)
    {
        if (acting is null && commands.Pointing is { } next)
        {
            Start(commands, next, mine, page);
        }

        if (acting is { } now)
        {
            step++;
            switch (now.Op)
            {
                case "click":
                    at = from;
                    down = step == Approach + 1;
                    break;
                case "rightclick":
                    at = from;
                    right = step == Approach + 1;
                    break;
                case "drag":
                    var moved = Math.Clamp(step - Approach - 1, 0, DragFrames);
                    at = Vector2.Lerp(from, to, moved / (float)DragFrames);
                    down = step > Approach && step <= Approach + DragFrames + 2;
                    break;
                default:
                    at = from;
                    break;
            }
        }

        if (!present)
        {
            return;
        }

        menusBefore = OpenedNow();
        Show();
        var over = ImGui.GetCurrentContext().HoveredWindow.Handle;
        if (acting is { } ongoing && step <= Approach + 1 && (over == null || !mine.Contains((nint)over)))
        {
            Stop(commands, ongoing, "refused", over == null ? "no window is there" : $"another window is in front there ({QaPageReader.NameOf(over)})");
            return;
        }

        if (down && !wasDown && ImGui.GetCurrentContext().OpenPopupStack.Size == 0)
        {
            // The window clicked in comes forward. That closes popups too, so while one is open it waits until the
            // windows have drawn (ClickPastPopups): until then the popup has to keep the click from what's behind it.
            ImGuiP.FocusWindow(over);
        }
    }

    /// <summary>Notes what the pointer did. After the windows drew.</summary>
    public void End(QaCommands commands, IReadOnlyList<nint> mine)
    {
        if (!present)
        {
            return;
        }

        var context = ImGui.GetCurrentContext();
        hovered = context.HoveredId;
        hoveredTimer = context.HoveredIdTimer;
        if (acting is not { } now)
        {
            return;
        }

        var active = context.ActiveId != 0 && context.ActiveIdWindow.Handle != null && mine.Contains((nint)context.ActiveIdWindow.Handle);
        if (down && !wasDown)
        {
            hit = active;
            shut = ClickPastPopups();
        }

        if (now.Op == "rightclick" && step > Approach)
        {
            // A menu opens as the button goes down or as it comes up, whichever its code waits for. It may take the place
            // of one that was open, so it's the new ones that count.
            menuOpened |= OpenedNow() > menusBefore;
            if (right && !rightBefore && context.ActiveId == 0 && context.HoveredId == 0
                && (context.NavWindow.Handle == null || !context.NavWindow.Appearing))
            {
                // As ImGui does for a real one beside every control: menus over the window close, and it stays where it is.
                var open = context.OpenPopupStack.Size;
                ImGuiP.ClosePopupsOverWindow(context.HoveredWindow, true);
                shut = context.OpenPopupStack.Size < open;
            }
        }

        switch (now.Op)
        {
            case "rightclick" when !right && rightBefore:
                Stop(commands, now, menuOpened ? "done" : "refused", menuOpened ? null
                    : shut ? OnlyClosed
                    : "nothing there opens a menu");
                break;
            case "hover" when step > Approach:
                // It stays there, so what it brings up can be read or captured, until the next command.
                acting = null;
                commands.FinishPointer(now, "done", null);
                break;
            case "scroll" when step > Approach:
                var moved = Scroll(context.HoveredWindow.Handle, now.Dy ?? 0);
                Stop(commands, now, moved ? "done" : "refused", moved ? null : "nothing there scrolls any further that way");
                break;
            case "click" or "drag" when !down && wasDown:
                Stop(commands, now, hit ? "done" : "refused", hit ? null
                    : shut ? OnlyClosed
                    : "nothing there takes a click");
                break;
        }

        wasDown = down;
        rightBefore = right;
    }

    /// <summary>Gives ImGui the real mouse back.</summary>
    public void PutBack()
    {
        if (kept is not { } was)
        {
            return;
        }

        kept = null;
        var io = ImGui.GetIO().Handle;
        CopyMouse(&was.Io, io);
        io->WantCaptureMouse = was.Io.WantCaptureMouse;
        io->WantCaptureMouseUnlessPopupClose = was.Io.WantCaptureMouseUnlessPopupClose;
        io->WantCaptureKeyboard = was.Io.WantCaptureKeyboard;
        io->WantTextInput = was.Io.WantTextInput;
        var context = ImGui.GetCurrentContext().Handle;
        context->HoveredWindow = was.Window;
        context->HoveredWindowUnderMovingWindow = was.Under;
        context->HoveredDockNode = was.Dock;
        context->MouseViewport = was.Viewport;
        context->HoveredId = was.HoveredId;
        context->HoveredIdPreviousFrame = was.HoveredBefore;
        context->HoveredIdTimer = was.HoveredTimer;
        context->HoveredIdDisabled = was.HoveredDisabled;
        context->HoveredIdAllowOverlap = was.HoveredOverlap;
        context->WantCaptureMouseNextFrame = was.CaptureNextFrame;
    }

    private void Start(QaCommands commands, QaCommand next, IReadOnlyList<nint> mine, QaPage? page)
    {
        if (next.Op == "leave")
        {
            commands.TakePointer(next);
            Forget();
            commands.FinishPointer(next, "done", null);
            return;
        }

        if (!Aim(next, mine, page, out var spot, out var problem))
        {
            if (problem is not null)
            {
                commands.TakePointer(next);
                commands.FinishPointer(next, "refused", problem);
            }

            return; // Not on screen yet: it waits, and is dropped if it doesn't come.
        }

        commands.TakePointer(next);
        acting = next;
        step = 0;
        hit = shut = false;
        from = spot;
        to = spot + new Vector2(next.Dx ?? 0, next.Dy ?? 0);
        present = true;
        down = wasDown = right = rightBefore = menuOpened = false;
    }

    // How many popups were opened in this frame.
    private static int OpenedNow()
    {
        var context = ImGui.GetCurrentContext().Handle;
        var opened = 0;
        for (var i = 0; i < context->OpenPopupStack.Size; i++)
        {
            opened += context->OpenPopupStack.Data[i].OpenFrameCount == context->FrameCount ? 1 : 0;
        }

        return opened;
    }

    // What ImGui does at the end of a frame with a real click that no control took (UpdateMouseMovingWindowEndFrame):
    // the window clicked in comes forward, and the popups over it close. Returns whether any did.
    private static bool ClickPastPopups()
    {
        var context = ImGui.GetCurrentContext().Handle;
        var over = context->HoveredWindow;
        var open = context->OpenPopupStack.Size;
        if (open == 0 || over == null || context->ActiveId != 0 || context->HoveredId != 0
            || (context->NavWindow != null && context->NavWindow->Appearing != 0))
        {
            return false;
        }

        // A popup that closed itself in this frame no longer counts as over its parents, so they would close too.
        var root = over->RootWindow;
        if ((root->Flags & ImGuiWindowFlags.Popup) != 0 && !ImGuiP.IsPopupOpen(root->PopupId, ImGuiPopupFlags.AnyPopupLevel))
        {
            return false;
        }

        ImGuiP.FocusWindow(over);
        return context->OpenPopupStack.Size < open;
    }

    private void Stop(QaCommands commands, QaCommand command, string status, string? reason)
    {
        acting = null;
        present = down = wasDown = right = rightBefore = false;
        hovered = 0;
        commands.FinishPointer(command, status, reason);
    }

    // Where the command points: at the words named, a marker, or a place in a window.
    private static bool Aim(QaCommand command, IReadOnlyList<nint> mine, QaPage? page, out Vector2 spot, out string? problem)
    {
        spot = default;
        problem = null;
        if (command.Text is { } words)
        {
            if (page is null)
            {
                return false;
            }

            var found = page.Text.Where(t => string.Equals(t.T, words, StringComparison.Ordinal)
                && (command.Window is null || page.Windows[t.Win].Name.Contains(command.Window, StringComparison.Ordinal))).ToList();
            if (found.Count == 0)
            {
                return false;
            }

            if (command.Nth is null && found.Count > 1)
            {
                problem = $"{found.Count} places say that; say which with nth";
                return false;
            }

            if ((command.Nth ?? 1) > found.Count)
            {
                problem = $"only {found.Count} say that";
                return false;
            }

            var text = found[(command.Nth ?? 1) - 1];
            spot = new Vector2(text.X + (text.W / 2), text.Y + (text.H / 2));
            return true;
        }

        if (command.Id.Length > 0)
        {
            if (QaProbe.Find(command.Id) is not { } marker)
            {
                return false;
            }

            if (!marker.Visible)
            {
                problem = "it's scrolled out of view";
                return false;
            }

            spot = new Vector2(marker.X + (marker.W / 2), marker.Y + (marker.H / 2));
            return true;
        }

        foreach (var at in mine)
        {
            var window = (ImGuiWindow*)at;
            if (command.Window is { } name && QaPageReader.NameOf(window).Contains(name, StringComparison.Ordinal))
            {
                // Below zero counts from the right or bottom edge.
                var (x, y) = (command.X ?? 0, command.Y ?? 0);
                spot = window->Pos + new Vector2(x < 0 ? window->Size.X + x : x, y < 0 ? window->Size.Y + y : y);
                return true;
            }
        }

        return false;
    }

    private void Show()
    {
        var context = ImGui.GetCurrentContext().Handle;
        var io = ImGui.GetIO().Handle;
        kept = new Kept
        {
            Io = *io,
            Window = context->HoveredWindow,
            Under = context->HoveredWindowUnderMovingWindow,
            Dock = context->HoveredDockNode,
            Viewport = context->MouseViewport,
            HoveredId = context->HoveredId,
            HoveredBefore = context->HoveredIdPreviousFrame,
            HoveredTimer = context->HoveredIdTimer,
            HoveredDisabled = context->HoveredIdDisabled,
            HoveredOverlap = context->HoveredIdAllowOverlap,
            CaptureNextFrame = context->WantCaptureMouseNextFrame,
        };

        var nothing = default(ImGuiIO);
        CopyMouse(&nothing, io);
        io->MouseDelta = lastAt is { } before ? at - before : Vector2.Zero;
        io->MousePosPrev = lastAt ?? at;
        io->MousePos = at;
        lastAt = at;
        io->MouseDown_0 = down;
        io->MouseClicked_0 = down && !wasDown;
        io->MouseReleased_0 = !down && wasDown;
        io->MouseDownOwned_0 = down;
        io->MouseDownOwnedUnlessPopupClose_0 = down;
        io->MouseClickedCount_0 = (ushort)(down && !wasDown ? 1 : 0);
        io->MouseClickedLastCount_0 = 1;
        io->MouseClickedPos_0 = from;
        io->MouseClickedTime_0 = context->Time;
        io->MouseDownDuration_0 = down ? wasDown ? (step - Approach) * io->DeltaTime : 0 : -1;
        io->MouseDownDurationPrev_0 = wasDown ? Math.Max(0, (step - Approach - 1) * io->DeltaTime) : -1;
        io->MouseDown_1 = right;
        io->MouseClicked_1 = right && !rightBefore;
        io->MouseReleased_1 = !right && rightBefore;
        io->MouseDownOwned_1 = right;
        io->MouseDownOwnedUnlessPopupClose_1 = right;
        io->MouseClickedCount_1 = (ushort)(right && !rightBefore ? 1 : 0);
        io->MouseClickedPos_1 = from;
        io->MouseDownDuration_1 = right ? 0 : -1;
        io->MouseDownDurationPrev_1 = rightBefore ? 0 : -1;
        io->MouseDragMaxDistanceSqr_0 = down ? Vector2.DistanceSquared(from, at) : 0;

        // The windows are held inside the game's own window, so that is where the pointer is.
        context->MouseViewport = (ImGuiViewportP*)ImGui.GetMainViewport().Handle;
        FindWindow();
        context->HoveredId = 0;
        context->HoveredIdPreviousFrame = hovered;
        context->HoveredIdTimer = hovered == 0 ? 0 : hoveredTimer + io->DeltaTime;
        context->HoveredIdDisabled = 0;
        context->HoveredIdAllowOverlap = 0;
    }

    // ImGui looks for the window under the mouse at the start of a frame, before it marks every window as not drawn yet.
    // By now it has, so for this one look they count as they did then.
    private static void FindWindow()
    {
        var windows = ImGui.GetCurrentContext().Windows;
        var active = stackalloc byte[windows.Size];
        for (var i = 0; i < windows.Size; i++)
        {
            var window = windows.Data[i].Handle;
            active[i] = window->Active;
            window->Active = window->WasActive;
        }

        ImGuiP.UpdateHoveredWindowAndCaptureFlags();
        for (var i = 0; i < windows.Size; i++)
        {
            windows.Data[i].Handle->Active = active[i];
        }
    }

    private static void CopyMouse(ImGuiIO* source, ImGuiIO* target)
    {
        target->MousePos = source->MousePos;
        target->MousePosPrev = source->MousePosPrev;
        target->MouseDelta = source->MouseDelta;
        target->MouseWheel = source->MouseWheel;
        target->MouseDown_0 = source->MouseDown_0;
        target->MouseClicked_0 = source->MouseClicked_0;
        target->MouseDoubleClicked_0 = source->MouseDoubleClicked_0;
        target->MouseReleased_0 = source->MouseReleased_0;
        target->MouseDownOwned_0 = source->MouseDownOwned_0;
        target->MouseDownOwnedUnlessPopupClose_0 = source->MouseDownOwnedUnlessPopupClose_0;
        target->MouseClickedCount_0 = source->MouseClickedCount_0;
        target->MouseClickedLastCount_0 = source->MouseClickedLastCount_0;
        target->MouseClickedPos_0 = source->MouseClickedPos_0;
        target->MouseClickedTime_0 = source->MouseClickedTime_0;
        target->MouseDownDuration_0 = source->MouseDownDuration_0;
        target->MouseDownDurationPrev_0 = source->MouseDownDurationPrev_0;
        target->MouseDragMaxDistanceSqr_0 = source->MouseDragMaxDistanceSqr_0;
        target->MouseDown_1 = source->MouseDown_1;
        target->MouseClicked_1 = source->MouseClicked_1;
        target->MouseReleased_1 = source->MouseReleased_1;
        target->MouseDownOwned_1 = source->MouseDownOwned_1;
        target->MouseDownOwnedUnlessPopupClose_1 = source->MouseDownOwnedUnlessPopupClose_1;
        target->MouseClickedCount_1 = source->MouseClickedCount_1;
        target->MouseClickedPos_1 = source->MouseClickedPos_1;
        target->MouseDownDuration_1 = source->MouseDownDuration_1;
        target->MouseDownDurationPrev_1 = source->MouseDownDurationPrev_1;
    }

    // Like the wheel: the nearest window around the pointer that can still move that way.
    private static bool Scroll(ImGuiWindow* window, float by)
    {
        for (; window != null; window = window->ParentWindow)
        {
            var target = Math.Clamp(window->Scroll.Y + by, 0, window->ScrollMax.Y);
            if (Math.Abs(target - window->Scroll.Y) >= 1)
            {
                ImGuiP.SetScrollY(window, target);
                return true;
            }

            if ((window->Flags & ImGuiWindowFlags.ChildWindow) == 0)
            {
                break;
            }
        }

        return false;
    }
}
#endif
