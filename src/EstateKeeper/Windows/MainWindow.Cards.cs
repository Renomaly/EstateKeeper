using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace EstateKeeper.Windows;

/// <summary>Cards that are as tall as what's on them.</summary>
internal sealed partial class MainWindow
{
    // Card heights measured on the previous frame, so cards fit their content without fixed sizes.
    private readonly Dictionary<string, float> cardHeights = new(StringComparer.Ordinal);

    /// <summary>A rounded card that sizes itself to its content (measured each frame, settles after one).</summary>
    /// <remarks>
    /// <paramref name="estimate"/> is the height used until the content has been measured once; <paramref name="height"/>
    /// draws the card at a given height instead (for side-by-side cards that should match), while still measuring.
    /// </remarks>
    private void AutoCard(string id, Vector4 background, Action body, float? estimate = null, float? height = null, float width = -1)
    {
        var pad = Widgets.CardPadding;
        var measured = MeasuredHeight(id, estimate);
        var drawn = height ?? measured;
        Widgets.Card(id, drawn, () =>
        {
            body();
            // Without the room that would follow the last line, so that the card's foot is as wide as its top.
            var needed = MathF.Ceiling(ImGui.GetCursorPosY() - ImGui.GetStyle().ItemSpacing.Y + (pad.Y * 2));
            if (Math.Abs(needed - measured) > 0.5f)
            {
                cardHeights[id] = needed;
            }
        }, background, scroll: false, width);
    }

    /// <summary>The content height a card needed last frame, or <paramref name="estimate"/> (200 px) before it has been drawn.</summary>
    private float MeasuredHeight(string id, float? estimate = null) =>
        cardHeights.TryGetValue(id, out var known) ? known : estimate ?? (200 * ImGuiHelpers.GlobalScale);
}
