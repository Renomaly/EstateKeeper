using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace EstateKeeper.Windows;

/// <summary>
/// What's under the pointer while Caretaker is carried around: "carry it to something you don't understand: drop it there
/// and it explains it" (approved by Renomaly, 2026-12-27). Everything with a tooltip can be explained, and everything the
/// lantern can light.
/// </summary>
internal sealed partial class CaretakerLight
{
    // The light of the Caretaker that's being carried, for tooltips, which know no plugin.
    private static CaretakerLight? seeking;

    private (int Frame, string Key, Vector2 From, Vector2 To) thing = (-1, string.Empty, default, default);
    private (int Frame, string Text, Vector2 From, Vector2 To) tip = (-1, string.Empty, default, default);

    // Where the pointer was when Caretaker was last let go.
    private static Vector2? dropped;

    private (int Frame, Vector2 From, Vector2 To)? part;

    /// <summary>Starts or stops looking for what's under the pointer.</summary>
    /// <param name="on">Whether Caretaker is carried.</param>
    public void Seek(bool on)
    {
        if (!on && seeking == this)
        {
            dropped = ImGui.GetMousePos();
        }

        seeking = on ? this : seeking == this ? null : seeking;
    }

    /// <summary>Lets go of whoever is being carried. Called when the plugin unloads.</summary>
    public static void Shutdown() => seeking = null;

    /// <summary>Gets what was under the pointer in this frame, or null for nothing that can be explained.</summary>
    public CaretakerFind? Found()
    {
        var frame = ImGui.GetFrameCount();
        var (words, key) = (tip.Frame == frame ? tip.Text : null, thing.Frame == frame ? thing.Key : null);
        return words is null && key is null ? null : words is not null ? new CaretakerFind(words, key, tip.From, tip.To) : new CaretakerFind(null, key, thing.From, thing.To);
    }

    /// <summary>Takes a tooltip's words while Caretaker is carried, so they don't open under the pointer.</summary>
    /// <param name="text">The words, or null for a tooltip that shows a picture.</param>
    /// <returns>Whether it took them.</returns>
    public static bool Takes(string? text)
    {
        if (seeking is not { } light)
        {
            // Where it was just dropped, Caretaker says it. The tooltip comes back once the pointer moves.
            return dropped is { } at && Vector2.DistanceSquared(at, ImGui.GetMousePos()) < 16 || (dropped = null) is not null;
        }

        if (!string.IsNullOrWhiteSpace(text))
        {
            // It's about the last thing that was drawn, when the pointer is on that.
            var frame = ImGui.GetFrameCount();
            var mouse = ImGui.GetMousePos();
            var (from, to) = light.part is { } part && part.Frame == frame ? (part.From, part.To) : (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
            var near = new Vector2(16) * ImGuiHelpers.GlobalScale;
            light.tip = Holds(from, to, mouse) ? (frame, text, from, to) : (frame, text, mouse - near, mouse + near);
        }

        light.part = null;
        return true;
    }

    /// <summary>Says which part of a row the next tooltip is about, when the row itself takes the pointer.</summary>
    /// <param name="from">The part's upper left corner on the screen.</param>
    /// <param name="to">Its lower right corner.</param>
    /// <returns>True, to stand at the end of the question whether the pointer is on it.</returns>
    public static bool TipIsAbout(Vector2 from, Vector2 to)
    {
        if (seeking is { } light)
        {
            light.part = (ImGui.GetFrameCount(), from, to);
        }

        return true;
    }

    private void Seek(string key, Vector2 from, Vector2 to)
    {
        var draw = ImGui.GetWindowDrawList();
        (from, to) = (Vector2.Max(from, draw.GetClipRectMin()), Vector2.Min(to, draw.GetClipRectMax()));
        if (!Holds(from, to, ImGui.GetMousePos()) || !ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows))
        {
            return;
        }

        // The smallest thing there is what's meant: a bed rather than its garden.
        var frame = ImGui.GetFrameCount();
        if (thing.Frame != frame || (to.X - from.X) * (to.Y - from.Y) < (thing.To.X - thing.From.X) * (thing.To.Y - thing.From.Y))
        {
            thing = (frame, key, from, to);
        }
    }

    private static bool Holds(Vector2 from, Vector2 to, Vector2 point) => point.X >= from.X && point.Y >= from.Y && point.X < to.X && point.Y < to.Y;
}

/// <summary>Something that Caretaker can explain.</summary>
/// <param name="Tip">What its tooltip says, or null without one.</param>
/// <param name="Key">What the page calls it, such as "home:…", or null.</param>
/// <param name="From">Its upper left corner on the screen.</param>
/// <param name="To">Its lower right corner.</param>
internal sealed record CaretakerFind(string? Tip, string? Key, Vector2 From, Vector2 To);
