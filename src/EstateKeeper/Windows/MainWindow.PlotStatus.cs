using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>A plot's status looks the same everywhere: one icon, one colour and one set of words.</summary>
internal sealed partial class MainWindow
{
    /// <summary>
    /// Gets a status' icon and colour. Green can be had now, light blue opens later, lilac is EstateKeeper's guess, orange
    /// needs a look, and what only has to be waited for has no colour.
    /// </summary>
    private static (FontAwesomeIcon Icon, Vector4 Ink) LookOf(PlotStatus status) => status.Status switch
    {
        PlotAvailabilityStatus.TakingEntries => (FontAwesomeIcon.CheckCircle, Theme.Good),
        PlotAvailabilityStatus.ForSale => (FontAwesomeIcon.Key, Theme.Good),
        PlotAvailabilityStatus.Upcoming => (FontAwesomeIcon.CalendarAlt, Theme.Shop),
        PlotAvailabilityStatus.ExpectedRelist => (FontAwesomeIcon.CalendarCheck, Theme.Prediction),
        PlotAvailabilityStatus.AwaitingConfirmation => (FontAwesomeIcon.QuestionCircle, Theme.Caution),
        PlotAvailabilityStatus.InDraw => (FontAwesomeIcon.Dice, Theme.Text),
        _ => (FontAwesomeIcon.Ban, Theme.Muted),
    };

    /// <summary>Gets the colour of how the connection to PaissaDB stands.</summary>
    internal static Vector4 InkOf(LivePlotService live) => live.IsConnected ? Theme.Good : live.IsFetching ? Theme.Muted : Theme.Caution;

    /// <summary>Gets whether nobody knows if the plot is for sale at all.</summary>
    private static bool IsUnsure(Opportunity o) => o.Status is { Status: PlotAvailabilityStatus.AwaitingConfirmation };

    /// <summary>Gets the goals a plot is right for, when the player can pay for it: "Fits your goal: Medium FC house".</summary>
    private static string? FitsGoalWords(Opportunity o) =>
        o.Goals.Count == 0 || o.Budget.Fits == false || o.Eligibility.Status == EligibilityStatus.Ineligible ? null
        : o.Goals.Count == 1 ? $"Fits your goal: {o.Goals[0]}"
        : $"Fits {o.Goals.Count} goals: {string.Join(", ", o.Goals)}";

    /// <summary>Gets whether the player may enter for a plot, in the words and colour every page has for it.</summary>
    private static (string Text, Vector4 Colour) EntryWords(EligibilityStatus status) => status switch
    {
        EligibilityStatus.Eligible => ("Can enter", Theme.Good),
        EligibilityStatus.Ineligible => ("Can't enter", Theme.Bad),
        _ => ("Not sure you can enter", Theme.Caution),
    };

    /// <summary>
    /// Gets whether the player has the gil for a plot, in the words and colour every page has for it. Too little is only
    /// something to do, not something lost, so it isn't red.
    /// </summary>
    private static (string Text, Vector4 Colour) GilWords(BudgetFit fit) => fit switch
    {
        { Fits: true } => ("You have the gil", Theme.Good),
        { Fits: false, Available: { } have } when fit.Cost > have => ($"Needs {Gil.Short(fit.Cost - have)} more", Theme.Caution),
        { Fits: false } => ("Not enough gil", Theme.Caution),
        _ => ("Gil not known yet", Theme.Muted),
    };

    /// <summary>Draws the strip that says a plot's status.</summary>
    private void DrawStatusStrip(ImDrawListPtr draw, Lettering pen, float x, float y, float width, PlotStatus status)
    {
        var fonts = plugin.Fonts;
        var scale = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        var (icon, tone) = LookOf(status);
        draw.AddRectFilled(pen.At(x, y), pen.At(x + width, y + CardStrip), ImGui.GetColorU32(Theme.WithAlpha(tone, 0.12f)), 8 * scale);
        pen.Icon(icon, x + 16, y + (CardStrip / 2), 14, tone);
        var end = pen.Write(fonts.Strong, x + 30, y, CardStrip, tone, pen.Width(fonts.Strong, status.Label) > width - 40 ? status.ShortLabel : status.Label);
        if (OnRow(pen.At(x, y), pen.At(end + 10, y + CardStrip)))
        {
            Widgets.Tooltip(status.Explanation);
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
