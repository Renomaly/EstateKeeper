using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace EstateKeeper.Windows;

/// <summary>
/// A window that ImGui has finished drawing, moved into other edges before it reaches the screen. ImGui itself can only
/// draw a window at its own size, and drawing the page again for every size in between would have its rows and words jump.
/// </summary>
internal static unsafe class DrawnWindow
{
    /// <summary>How much of a window's draw list is only the window: its background and its edge.</summary>
    internal readonly record struct Backdrop(int Vertices, int Indices)
    {
        /// <summary>Reads it from the window being drawn, before anything of its own is on it.</summary>
        public static Backdrop Now()
        {
            var list = ImGui.GetWindowDrawList();
            return new Backdrop(list.VtxBuffer.Size, list.IdxBuffer.Size);
        }
    }

    /// <summary>Moves a window into other edges. Its corners stay as round as they are.</summary>
    /// <param name="window">The window.</param>
    /// <param name="backdrop">What of it is only the window.</param>
    /// <param name="from">Its upper left corner and its size.</param>
    /// <param name="to">Where they go.</param>
    /// <param name="corner">How large its round corners are, in pixels.</param>
    /// <param name="shown">How much of what's on it shows, 0 to 1.</param>
    /// <param name="stretch">Whether what's on it takes the new size, or keeps its own at the upper right corner.</param>
    public static void Move(ImGuiWindowPtr window, Backdrop backdrop, (Vector2 At, Vector2 Size) from, (Vector2 At, Vector2 Size) to, float corner, float shown, bool stretch)
    {
        var size = stretch ? to.Size / Vector2.Max(from.Size, Vector2.One) : Vector2.One;
        var start = stretch ? to.At : to.At + new Vector2(to.Size.X - from.Size.X, 0);
        var list = window.DrawList;
        var points = (ImDrawVert*)list.VtxBuffer.Data;
        var own = Math.Min(backdrop.Vertices, list.VtxBuffer.Size);
        for (var i = 0; i < own; i++)
        {
            ref var at = ref points[i].Pos;
            at = new Vector2(
                Edge(at.X, from.At.X, from.Size.X, to.At.X, to.Size.X, corner),
                Edge(at.Y, from.At.Y, from.Size.Y, to.At.Y, to.Size.Y, corner));
        }

        Contents(window, own, backdrop.Indices, from.At, start, size, (uint)(Math.Clamp(shown, 0, 1) * 256));
    }

    private static void Contents(ImGuiWindowPtr window, int first, int firstIndex, Vector2 from, Vector2 to, Vector2 size, uint shown)
    {
        var list = window.DrawList;
        var points = (ImDrawVert*)list.VtxBuffer.Data;
        for (var i = first; i < list.VtxBuffer.Size; i++)
        {
            ref var point = ref points[i];
            point.Pos = to + ((point.Pos - from) * size);
            point.Col = (point.Col & 0x00FFFFFF) | ((((point.Col >> 24) * shown) >> 8) << 24);
        }

        var commands = (ImDrawCmd*)list.CmdBuffer.Data;
        for (var i = 0; i < list.CmdBuffer.Size; i++)
        {
            ref var command = ref commands[i];
            if (command.IdxOffset < firstIndex)
            {
                // The window itself has the whole screen to draw on.
                continue;
            }

            var clip = command.ClipRect;
            var (low, high) = (to + ((new Vector2(clip.X, clip.Y) - from) * size), to + ((new Vector2(clip.Z, clip.W) - from) * size));
            command.ClipRect = new Vector4(low.X, low.Y, high.X, high.Y);
        }

        // The parts that scroll are windows of their own, with a draw list each.
        ref var parts = ref window.DC.ChildWindows;
        for (var i = 0; i < parts.Size; i++)
        {
            Contents(parts[i], 0, 0, from, to, size, shown);
        }
    }

    // The two ends keep their size, and what's between them takes the rest.
    private static float Edge(float at, float from, float size, float to, float room, float corner)
    {
        var end = Math.Min(corner, Math.Min(size, room) / 2);
        var into = at - from;
        return into <= end ? to + into
            : into >= size - end ? to + room - (size - into)
            : to + end + ((into - end) * (room - (2 * end)) / Math.Max(1, size - (2 * end)));
    }
}
