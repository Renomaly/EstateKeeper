using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// The view at the foot of a page with little on it (Renomaly, 2026-12-24: "Allow the layout to adapt when there is little
/// content"): the page's own landscape in the evening, quiet enough to be looked past. It takes only what the page leaves
/// free, so nothing moves when it comes and goes.
/// </summary>
internal sealed partial class MainWindow
{
    private static Action<Vector2, Vector2>? footView;

    private void SetFootView(PageHeader header, float night) => footView = Theme.Display == DisplayOption.Minimal ? null : (from, to) =>
    {
        const float Most = 210, Clear = 22;
        var isles = header.Backdrop is not (Backdrop.Home or Backdrop.Place);
        var scale = ImGuiHelpers.GlobalScale;
        var free = ((to.Y - from.Y) / scale) - Clear;
        if (free < (isles ? 76 : 100))
        {
            return;
        }

        var (wide, tall) = ((to.X - from.X) / scale, Math.Min(free, Most));
        var draw = ImGui.GetWindowDrawList();
        var at = new Vector2(from.X, to.Y - (tall * scale));
        ImGui.PushClipRect(at, to, false);
        var land = new Landscape(draw, at, wide, tall) { Corner = 0 };
        switch (header.Backdrop)
        {
            case Backdrop.Home when header.District is { } home:
                land.View(Picture.Home(home, night: true), 0.6f, new Vector4(0.8f, 0.8f, 0.85f, 1));
                break;
            case Backdrop.Home or Backdrop.Place:
                land.View(header.Picture, 0.5f, new Vector4(0.42f, 0.5f, 0.62f, 1));
                break;
            default:
                land.View(null, 0.6f, new Vector4(0.8f, 0.85f, 0.95f, 1));
                break;
        }

        ImGui.PopClipRect();
    };
}
