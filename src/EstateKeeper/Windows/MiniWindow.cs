using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// The mini window: what's next in each place, beside the game while the player plays (Renomaly, 2026-12-24: "Add optional
/// compact mode for players who keep EstateKeeper open while actively playing"). It stays until the player closes it or
/// opens the main window. It's as tall as what it shows.
/// </summary>
internal sealed class MiniWindow : FoldingWindow
{
    /// <summary>How wide it is, at 100% UI scale.</summary>
    public const float Wide = 312;

    private const string Id = "mini";
    private const string Title = "EstateKeeper";
    private const string WholeId = "whole";
    private const float HeaderTall = 44;

    // How much of the screen's height it leaves free, for a player with a low screen and a lot to do.
    private const float ScreenLeft = 24;

    // It comes back while the player is playing, so it doesn't take the keyboard then.
    private const ImGuiWindowFlags BaseFlags = WindowHeader.Flags | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoFocusOnAppearing;

    private readonly Plugin plugin;
    private readonly MainWindow main;
    private readonly GrowingPlace place = new();

    // The middle of the button that opened it, and the frame it was last drawn in.
    private Vector2? pressed;
    private int drawnAt = -2;

    public MiniWindow(Plugin plugin, MainWindow main)
        : base($"{Title}###EstateKeeperMini", Title, BaseFlags)
    {
        this.plugin = plugin;
        this.main = main;
        DisableWindowSounds = true;
        WindowOptions.NoMenu(this);
        IsOpen = Config.MiniWindow;
        if (IsOpen && Config.MiniMinimised)
        {
            StartFolded();
        }
    }

    /// <summary>Gets a value indicating whether it shows now. While it's on it can step aside.</summary>
    public bool Shows => ImGui.GetFrameCount() - drawnAt <= 1;

    protected override Palette? PageColours => main.HuntPalette();

    // ImGui cuts a window's size to whole pixels.
    protected override Vector2 WholeSize => Vector2.Truncate(new Vector2(Wide, Tall) * ImGuiHelpers.GlobalScale);

    // It was put beside the game to stay there.
    protected override bool EscapeCloses => false;

    protected override bool CanOpen => main.PrepareMini();

    private Configuration Config => plugin.Configuration;

    private float Tall => Math.Min(HeaderTall + main.MiniTall, MostTall);

    private static float MostTall => (ImGui.GetMainViewport().WorkSize.Y / ImGuiHelpers.GlobalScale) - ScreenLeft;

    /// <summary>Opens it, all of it, where the player left it.</summary>
    /// <param name="from">The middle of the button that was pressed for it. The first time ever it opens with its own button for the main window there.</param>
    public void Open(Vector2? from = null)
    {
        pressed = from;
        OpenWhole();
    }

    // It's on for as long as it's open, also after the game was closed. The main window takes its place: closing that one
    // closes EstateKeeper, and brings this one back only for a player who chose that.
    public override void PreOpenCheck()
    {
        IsOpen &= !main.IsOpen || Config.MiniComesBack;
        if (Config.MiniWindow != IsOpen)
        {
            Config.MiniWindow = IsOpen;
            plugin.SaveConfigurationSoon();
        }
    }

    public override bool DrawConditions() =>
        base.DrawConditions() && !main.IsOpen && Plugin.ClientState.IsLoggedIn && !MainWindow.InCutscene()
        && (Config.MiniInDuties || !MainWindow.InDuty()) && (Folded || main.PrepareMini());

    // Without the base's: this one does come up as a bar when the player left it like that.
    public override void OnOpen() => plugin.Live.Resume(DateTimeOffset.UtcNow);

    public override void OnClose() => Config.MiniMinimised = false;

    public override void PreDraw()
    {
        WindowOptions.Apply(this, BaseFlags, Config.MiniLocked, Config.MiniClickThrough, Config.MiniOpacity);
        base.PreDraw();
        if (Config.MiniMinimised != Folded)
        {
            Config.MiniMinimised = Folded;
            plugin.SaveConfigurationSoon();
        }

        if (Folded)
        {
            return;
        }

        var size = new Vector2(Wide, Tall);
        SizeConstraints = new WindowSizeConstraints { MinimumSize = size, MaximumSize = size };
        if (!Placed && NextPlace() is { } at)
        {
            ImGui.SetNextWindowPos(at);
        }
    }

    protected override void DrawWindow()
    {
        drawnAt = ImGui.GetFrameCount();
        using var content = Theme.PushContent();
        if (Folded)
        {
            DrawBar(Id, main.HuntNight);
            return;
        }

        var clicked = WindowHeader.DrawBar(
            Id, Title, main.HuntNight, [new(WholeId, FontAwesomeIcon.ExpandAlt, "Open the whole window", 13), MinimiseButton, WindowHeader.Close], HeaderTall);
        if (clicked?.Id == WholeId)
        {
            plugin.OpenMainUi();
        }
        else if (clicked?.Id == WindowHeader.Close.Id)
        {
            IsOpen = false;
        }

        FoldOn(clicked, HeaderTall);

        // On a low screen, or with a lot to do, what's under the header scrolls.
        var under = new Vector2(0, HeaderTall * ImGuiHelpers.GlobalScale);
        var scrolls = HeaderTall + main.MiniTall > MostTall;
        ImGui.SetCursorPos(under);
        using var body = ImRaii.Child("##mini-places", ImGui.GetWindowSize() - under, false, scrolls ? ImGuiWindowFlags.None : ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        if (body)
        {
            main.DrawMini(Bounds);
        }
    }

    // Where it goes in this frame, or null when it stays where it is.
    private Vector2? NextPlace()
    {
        var window = ImGuiP.FindWindowByName(WindowName);
        if (!window.IsNull)
        {
            var next = place.For((window.Pos, window.Size), WholeSize.Y, Screen);
            return next == window.Pos ? null : next;
        }

        // It opens where it was left the last time the player played, and there may be more to show now.
        var left = ImGuiP.FindWindowSettings(ImGuiP.ImHashStr(WindowName));
        if (left.IsNull)
        {
            return FirstPlace();
        }

        return left is { ViewportId: 0, Collapsed: false }
            ? place.For((ImGui.GetMainViewport().Pos + new Vector2(left.Pos.X, left.Pos.Y), new Vector2(left.Size.X, left.Size.Y)), WholeSize.Y, Screen)
            : null;
    }

    // Where it goes until the player has moved it: with the button for the main window where the one for this was, so that
    // the next click goes back.
    private Vector2 FirstPlace()
    {
        var (at, size) = (ImGui.GetMainViewport().WorkPos, ImGui.GetMainViewport().WorkSize);
        var corner = pressed is { } middle
            ? middle - (WindowHeader.BarButton(new Vector2(Wide, HeaderTall), fromEnd: 3) * ImGuiHelpers.GlobalScale)
            : at + ((size - WholeSize) / 2);
        return WindowPlace.OnScreen((corner, WholeSize), (at, size));
    }
}
