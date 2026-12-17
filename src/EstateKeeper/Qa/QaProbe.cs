// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using System.Text.Json;
using Dalamud.Bindings.ImGui;

namespace EstateKeeper.Qa;

/// <summary>One widget marker: where a stable-ID widget was drawn on the last complete frame, in screen pixels.</summary>
/// <param name="Id">Stable ID, e.g. "tabs.Lottery".</param>
/// <param name="X">Left edge (screen pixels).</param>
/// <param name="Y">Top edge (screen pixels).</param>
/// <param name="W">Width.</param>
/// <param name="H">Height.</param>
/// <param name="WindowX">Left edge of the ImGui window the widget is in.</param>
/// <param name="WindowY">Top edge of that window.</param>
/// <param name="Value">Optional value the widget shows or holds, e.g. "selected".</param>
internal sealed record QaMarker(string Id, float X, float Y, float W, float H, float WindowX, float WindowY, string? Value);

/// <summary>
/// Read-only test hooks for DalamudQA (Phase 3b): widgets report a stable ID, rectangle and value while they draw, and
/// <see cref="Snapshot"/> returns the last complete frame's markers plus a state object as JSON. Nothing here changes
/// plugin state or sends input; it only records what was drawn.
/// </summary>
internal static class QaProbe
{
    private static readonly object Gate = new();
    // Nulls are written (not skipped), so a test can assert that a value is null rather than missing.
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static Dictionary<string, QaMarker> current = new(StringComparer.Ordinal);
    private static Dictionary<string, QaMarker> last = new(StringComparer.Ordinal);
    private static long frame;

    /// <summary>Called once at the start of each frame, before any window draws.</summary>
    public static void BeginFrame()
    {
        lock (Gate)
        {
            last = current;
            current = new Dictionary<string, QaMarker>(StringComparer.Ordinal);
            frame++;
        }
    }

    /// <summary>Marks the ImGui item just drawn. A repeated ID in the same frame gets "#2", "#3" and so on.</summary>
    /// <param name="id">Stable ID.</param>
    /// <param name="value">Optional value.</param>
    public static void MarkItem(string id, string? value = null)
    {
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var window = ImGui.GetWindowPos();
        lock (Gate)
        {
            var key = id;
            for (var n = 2; current.ContainsKey(key); n++)
            {
                key = $"{id}#{n}";
            }

            current[key] = new QaMarker(key, min.X, min.Y, max.X - min.X, max.Y - min.Y, window.X, window.Y, value);
        }
    }

    /// <summary>The last complete frame's markers and the given state, as JSON.</summary>
    /// <param name="state">Plugin state to include (read-only values only).</param>
    /// <returns>JSON text.</returns>
    public static string Snapshot(object state)
    {
        QaMarker[] markers;
        long at;
        lock (Gate)
        {
            markers = [.. last.Values.OrderBy(m => m.Id, StringComparer.Ordinal)];
            at = frame - 1;
        }

        return JsonSerializer.Serialize(new { schema = 1, frame = at, utc = DateTimeOffset.UtcNow, markers, state }, Json);
    }
}
#endif
