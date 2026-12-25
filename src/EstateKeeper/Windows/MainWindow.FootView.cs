using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// The view at the foot of a page with little on it (Renomaly, 2026-12-24: "Allow the layout to adapt when there is little
/// content"): the page's own landscape in the evening, quiet enough to be looked past. It takes only what the page leaves
/// free, so nothing moves when it comes and goes.
/// </summary>
internal sealed partial class MainWindow
{
    // What the header shows in this frame.
    private PageHeader? footOf;

    /// <summary>Draws the view under what the current window or part of one shows, unless that scrolls.</summary>
    private void DrawFootView()
    {
        if (ImGui.GetScrollMaxY() <= 0)
        {
            var corner = ImGui.GetWindowPos();
            DrawFootView(corner with { Y = ImGui.GetCursorScreenPos().Y }, corner + ImGui.GetWindowSize());
        }
    }

    /// <summary>Draws the view, if there's enough room for it.</summary>
    /// <param name="from">The upper left corner of what's free.</param>
    /// <param name="to">The lower right corner.</param>
    private void DrawFootView(Vector2 from, Vector2 to)
    {
        // It never comes close to the last line, and more of it would be a picture instead of a view.
        const float Clear = 22, Most = 210;
        var scale = ImGuiHelpers.GlobalScale;
        var free = ((to.Y - from.Y) / scale) - Clear;
        if (footOf is not { } header || Theme.Display == DisplayOption.Minimal)
        {
            return;
        }

        // A home has a painting of its evening. The other paintings only get the light of one.
        var (painting, strength, light) = header.Backdrop switch
        {
            Backdrop.Home when header.District is { } home => (Picture.Home(home, night: true), 0.6f, new Vector4(0.8f, 0.8f, 0.85f, 1)),
            Backdrop.Home or Backdrop.Place => (header.Picture, 0.5f, new Vector4(0.42f, 0.5f, 0.62f, 1)),
            _ => ((Picture?)null, 0.6f, new Vector4(0.8f, 0.85f, 0.95f, 1)),
        };
        if (free < (painting is null ? 76 : 100))
        {
            return;
        }

        var tall = Math.Min(free, Most);
        var at = to with { X = from.X, Y = to.Y - (tall * scale) };
        ImGui.PushClipRect(at, to, false);
        new Landscape(ImGui.GetWindowDrawList(), at, (to.X - from.X) / scale, tall).FootView(painting, strength, light, CornersAt(from.X, to));
        ImGui.PopClipRect();
    }

    // The window's own round corners that a part of it reaches with its foot.
    private static ImDrawFlags CornersAt(float left, Vector2 to)
    {
        var window = ImGuiP.GetCurrentWindow().RootWindow;
        var end = window.Pos + window.Size;
        return to.Y < end.Y - 1 ? ImDrawFlags.None
            : (left <= window.Pos.X + 1 ? ImDrawFlags.RoundCornersBottomLeft : ImDrawFlags.None)
            | (to.X >= end.X - 1 ? ImDrawFlags.RoundCornersBottomRight : ImDrawFlags.None);
    }
}
