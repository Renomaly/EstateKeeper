// Compiled only into QA and Dev builds, which are never published. See EstateKeeper.csproj.
#if TEST_COMMANDS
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
/// <param name="Disabled">Whether it was greyed out.</param>
/// <param name="Visible">Whether any of it was inside its window's visible area.</param>
/// <param name="Usable">Whether a test may press it or type in it by command, rather than only read it.</param>
internal sealed record QaMarker(string Id, float X, float Y, float W, float H, float WindowX, float WindowY, string? Value, bool Disabled, bool Visible, bool Usable);

/// <summary>
/// Test hooks for DalamudQA: widgets report a stable ID, rectangle and value while they draw, and
/// <see cref="Snapshot"/> returns the last complete frame's markers plus a state object as JSON (Phase 3b). A widget
/// marked as usable also asks here whether a test command is waiting for it (<see cref="Commands"/>), and then acts as
/// it does for a click. Nothing here sends input to Windows or the game.
/// </summary>
internal static class QaProbe
{
    private static readonly object Gate = new();
    // Nulls are written (not skipped), so a test can assert that a value is null rather than missing.
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static Dictionary<string, QaMarker> current = new(StringComparer.Ordinal);
    private static Dictionary<string, QaMarker> last = new(StringComparer.Ordinal);
    private static long frame;

    /// <summary>Gets the test commands waiting for a widget.</summary>
    public static QaCommands Commands { get; } = new(() => Environment.TickCount64);

    /// <summary>Gets how many times a test has typed in a field, to notice that one just did.</summary>
    public static long TypedCount { get; private set; }

    /// <summary>Called once at the start of each frame, before any window draws.</summary>
    public static void BeginFrame()
    {
        lock (Gate)
        {
            last = current;
            current = new Dictionary<string, QaMarker>(StringComparer.Ordinal);
            frame++;
        }

        Commands.BeginFrame();
    }

    /// <summary>Marks the ImGui item just drawn. A repeated ID in the same frame gets "#2", "#3" and so on.</summary>
    /// <param name="id">Stable ID.</param>
    /// <param name="value">Optional value.</param>
    public static void MarkItem(string id, string? value = null) => Mark(id, value, usable: false);

    /// <summary>Marks the item just drawn as one that can be pressed. Returns true when a test presses it.</summary>
    /// <param name="id">Stable ID.</param>
    /// <param name="value">Optional value.</param>
    public static bool Pressed(string id, string? value = null) => Asked(Mark(id, value, usable: true), field: false) is not null;

    /// <summary>Marks the field just drawn. Returns the text a test types in it, or null.</summary>
    /// <param name="id">Stable ID.</param>
    /// <param name="value">What it holds.</param>
    /// <param name="submit">Whether Enter follows.</param>
    public static string? Typed(string id, string value, out bool submit)
    {
        var command = Asked(Mark(id, value, usable: true), field: true);
        submit = command?.Submit ?? false;
        if (command is null)
        {
            return null;
        }

        LeaveField();
        return command.Text;
    }

    /// <summary>Marks the number field just drawn. Returns the number a test types in it, or the one it holds.</summary>
    /// <param name="id">Stable ID.</param>
    /// <param name="value">What it holds.</param>
    public static int TypedNumber(string id, int value)
    {
        var command = Asked(Mark(id, value.ToString(System.Globalization.CultureInfo.InvariantCulture), usable: true), field: true);
        if (command is null)
        {
            return value;
        }

        if (!QaCommands.TryNumber(command.Text, out var number))
        {
            Commands.Reject(command, "it takes a whole number");
            return value;
        }

        LeaveField();
        return number;
    }

    // A field the cursor is in keeps showing its own copy of the text, so step out of it.
    private static void LeaveField()
    {
        TypedCount++;
        if (ImGui.IsItemActive())
        {
            ImGuiP.ClearActiveID();
        }
    }

    private static QaCommand? Asked(string key, bool field)
    {
        var answer = Commands.Offer(key, field, Seen, out var command);
        if (answer == CommandAnswer.Show)
        {
            ImGui.SetScrollHereY();
        }

        return answer == CommandAnswer.Act ? command : null;
    }

    // Read straight after the widget is drawn, so "last item" is that widget.
    private static WidgetSeen Seen()
    {
        var context = ImGui.GetCurrentContext();
        return new WidgetSeen(
            (context.LastItemData.InFlags & ImGuiItemFlags.Disabled) != 0,
            ImGui.IsItemVisible(),
            context.OpenPopupStack.Size > context.BeginPopupStack.Size || Windows.Question.Covers(ImGuiP.GetCurrentWindow().RootWindow.ID));
    }

    private static string Mark(string id, string? value, bool usable)
    {
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var window = ImGui.GetWindowPos();
        var seen = Seen();
        lock (Gate)
        {
            var key = id;
            for (var n = 2; current.ContainsKey(key); n++)
            {
                key = $"{id}#{n}";
            }

            current[key] = new QaMarker(key, min.X, min.Y, max.X - min.X, max.Y - min.Y, window.X, window.Y, value, seen.Disabled, seen.Visible, usable);
            return key;
        }
    }

    /// <summary>A marker as it was in the last complete frame, or null when it wasn't drawn.</summary>
    /// <param name="id">Its stable ID.</param>
    public static QaMarker? Find(string id)
    {
        lock (Gate)
        {
            return last.GetValueOrDefault(id);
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

        return JsonSerializer.Serialize(new { schema = 1, frame = at, utc = DateTimeOffset.UtcNow, background = Commands.Background, command = Commands.Outcome, markers, state }, Json);
    }
}
#endif
