using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// The mini window: what's next in each place, beside the game while the player plays (Renomaly, 2026-12-24: "Add optional
/// compact mode for players who keep EstateKeeper open while actively playing"). It's as tall as what it shows.
/// </summary>
internal sealed class MiniWindow : ThemedWindow
{
    /// <summary>How wide it is, at 100% UI scale.</summary>
    public const float Wide = 312;

    private readonly Action<MiniWindow> body;

    public MiniWindow(Action<MiniWindow> body)
        : base("EstateKeeper###ek-mini", WindowHeader.Flags | ImGuiWindowFlags.NoResize)
    {
        this.body = body;
        BgAlpha = 1f;
        WindowOptions.NoMenu(this);
    }

    /// <summary>Gets or sets the colours of House Hunt's pages, which turn to night while results are out.</summary>
    public Func<Palette>? Colours { get; set; }

    /// <summary>Gets or sets how tall it is, at 100% UI scale.</summary>
    public float Tall { get; set; } = 320;

    protected override Palette? PageColours => Colours?.Invoke();

    public override void PreDraw()
    {
        base.PreDraw();
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(Wide, Tall), MaximumSize = new Vector2(Wide, Tall) };
    }

    public override void Draw()
    {
        using var content = Theme.PushContent();
        body(this);
    }
}
