using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>A plot's status looks the same everywhere: one icon, one colour and one set of words.</summary>
internal sealed partial class MainWindow
{
    /// <summary>Gets a status' icon and colour.</summary>
    private static (FontAwesomeIcon Icon, Vector4 Ink) LookOf(PlotStatus status) => (status.Status switch
    {
        PlotAvailabilityStatus.TakingEntries => FontAwesomeIcon.CheckCircle,
        PlotAvailabilityStatus.ForSale => FontAwesomeIcon.Key,
        PlotAvailabilityStatus.Upcoming => FontAwesomeIcon.CalendarAlt,
        PlotAvailabilityStatus.ExpectedRelist => FontAwesomeIcon.CalendarCheck,
        PlotAvailabilityStatus.AwaitingConfirmation => FontAwesomeIcon.QuestionCircle,
        PlotAvailabilityStatus.InDraw => FontAwesomeIcon.Dice,
        _ => FontAwesomeIcon.Ban,
    }, Theme.Of(status.Tone));

    /// <summary>Gets whether nobody knows if the plot is for sale at all.</summary>
    private static bool IsUnsure(Opportunity o) => o.Status is { Status: PlotAvailabilityStatus.AwaitingConfirmation };

    /// <summary>Draws the strip that says a plot's status.</summary>
    /// <param name="draw">What to draw on.</param>
    /// <param name="pen">What to write with.</param>
    /// <param name="x">Where it starts.</param>
    /// <param name="y">Its upper edge.</param>
    /// <param name="width">How wide it is.</param>
    /// <param name="status">The status.</param>
    /// <param name="others">Draws what else goes on it, between the first place and the second, and returns where that starts.</param>
    private void DrawStatusStrip(ImDrawListPtr draw, Lettering pen, float x, float y, float width, PlotStatus status, Func<float, float, float>? others = null)
    {
        var fonts = plugin.Fonts;
        var scale = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        var (text, (icon, ink)) = (status.Text, LookOf(status));
        draw.AddRectFilled(pen.At(x, y), pen.At(x + width, y + CardStrip), ImGui.GetColorU32(Theme.WithAlpha(ink, 0.12f)), 8 * scale);
        pen.Icon(icon, x + 16, y + (CardStrip / 2), 14, ink);
        var room = width - 40;
        if (others is not null)
        {
            room = others(x + 30 + pen.Width(fonts.Strong, text.Ways[0]) + 12, x + width - 4) - x - 42;
        }

        var end = pen.Write(fonts.Strong, x + 30, y, CardStrip, ink, pen.Fit(fonts.Strong, text.Ways, room));
        if (OnRow(pen.At(x, y), pen.At(end + 10, y + CardStrip)))
        {
            Widgets.Tooltip(text.About);
        }
    }

    /// <summary>Draws a line of dashes around something that isn't certain.</summary>
    private static void Dashes(ImDrawListPtr draw, Vector2 min, Vector2 max, float round, Vector4 ink, float scale)
    {
        var (dash, gap, thick) = (6 * scale, 5 * scale, 1.3f * scale);
        List<Vector2> path = [];
        void Corner(Vector2 middle, float from)
        {
            for (var i = 0; i <= 8; i++)
            {
                var a = from + (i / 8f * MathF.PI / 2);
                path.Add(middle + (new Vector2(MathF.Cos(a), MathF.Sin(a)) * round));
            }
        }

        Corner(new Vector2(max.X - round, min.Y + round), -MathF.PI / 2);
        Corner(new Vector2(max.X - round, max.Y - round), 0);
        Corner(new Vector2(min.X + round, max.Y - round), MathF.PI / 2);
        Corner(new Vector2(min.X + round, min.Y + round), MathF.PI);
        path.Add(path[0]);
        var (on, left, colour) = (true, dash, ImGui.GetColorU32(ink));
        for (var i = 1; i < path.Count; i++)
        {
            var (a, b) = (path[i - 1], path[i]);
            var whole = Vector2.Distance(a, b);
            for (var at = 0f; at < whole;)
            {
                var step = MathF.Min(left, whole - at);
                if (on)
                {
                    draw.AddLine(Vector2.Lerp(a, b, at / whole), Vector2.Lerp(a, b, (at + step) / whole), colour, thick);
                }

                at += step;
                left -= step;
                if (left <= 0.01f)
                {
                    on = !on;
                    left = on ? dash : gap;
                }
            }
        }
    }
}
