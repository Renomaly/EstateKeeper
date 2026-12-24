using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// A project's floor plan in a small window of its own, so it can stay open while the player decorates and the main window
/// is closed. It shows one project at a time.
/// </summary>
internal sealed class LayoutWindow : ThemedWindow
{
    private static readonly Vector2 FirstSize = new(420, 640);

    private readonly Action<LayoutWindow> body;

    public LayoutWindow(Action<LayoutWindow> body)
        : base("Layout###ek-layout", WindowHeader.Flags)
    {
        this.body = body;
        Size = FirstSize;
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(320, 360) };
        BgAlpha = 1f;
        WindowOptions.NoMenu(this);
    }

    /// <summary>Gets or sets the colours of the project's home.</summary>
    public Func<Guid, Palette>? Colours { get; set; }

    /// <summary>Gets the project it shows.</summary>
    public Guid Project { get; private set; }

    /// <summary>Gets or sets the furnishing that is pointed out on the plan, or 0.</summary>
    public uint Chosen { get; set; }

    /// <summary>Gets or sets the floor that is open, or null for the yard.</summary>
    public HouseFloor? Floor { get; set; }

    /// <summary>Gets or sets whether the list has to scroll to the chosen furnishing.</summary>
    public bool Finds { get; set; }

    protected override Palette? PageColours => Colours?.Invoke(Project);

    /// <summary>
    /// Opens the window on a project's plan and brings it to the front. The first time it stands beside the window it opened
    /// from, and later where the player left it.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="chosen">A furnishing to point out, or 0.</param>
    /// <param name="floor">The floor to open, or null for the yard.</param>
    /// <param name="from">Where the window it opens from is, and its size.</param>
    public void Open(Guid project, uint chosen, HouseFloor? floor, (Vector2 At, Vector2 Size) from)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var screen = ImGui.GetMainViewport();
        Position = WindowPlace.Beside(from, FirstSize * scale, (screen.WorkPos, screen.WorkSize), 8 * scale);
        PositionCondition = ImGuiCond.FirstUseEver;
        (Project, Chosen, Floor, Finds) = (project, chosen, floor, chosen != 0);
        IsOpen = true;
        BringToFront();
    }

    public override void Draw()
    {
        using var content = Theme.PushContent();
        body(this);
    }
}
