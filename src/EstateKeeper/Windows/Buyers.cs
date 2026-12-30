using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using EstateKeeper.Core.Live;

namespace EstateKeeper.Windows;

/// <summary>
/// Who can buy a plot, as icons instead of words (Renomaly, 2026-12-24): one person for a personal house, two for a Free
/// Company's. They're as tall as each other, stand on one line, and say it in words when they're pointed at.
/// </summary>
internal static class Buyers
{
    /// <summary>The marks that stand for the icons among a line's words. No text has these characters.</summary>
    public const char Personal = '\uFDD0';

    /// <inheritdoc cref="Personal"/>
    public const char Company = '\uFDD1';

    /// <inheritdoc cref="Personal"/>
    public const char Both = '\uFDD2';

    // How wide the two icons are when they're this tall, and the space between them.
    private const float Tall = 13;
    private const float PersonWide = 11.4f;
    private const float CompanyWide = 16.3f;
    private const float Gap = 9;

    /// <summary>Gets the mark for who can buy a plot, to write after its price, or nothing when that isn't known.</summary>
    public static string MarkOf(LivePlot plot) => (plot.AllowsPersonal, plot.AllowsFreeCompany) switch
    {
        (true, true) => $"{Both}",
        (true, false) => $"{Personal}",
        (false, true) => $"{Company}",
        _ => string.Empty,
    };

    /// <summary>Gets how wide the icons are, at 100% UI scale.</summary>
    public static float Width(bool personal, bool company) =>
        (personal ? PersonWide : 0) + (company ? CompanyWide : 0) + (personal && company ? Gap : 0);

    /// <inheritdoc cref="Width(bool, bool)"/>
    public static float Width(char mark) => Width(mark != Company, mark != Personal);

    /// <summary>Draws the icons, and returns where they end.</summary>
    /// <param name="pen">What to draw with.</param>
    /// <param name="x">Where they start.</param>
    /// <param name="middle">The height of their middle.</param>
    /// <param name="personal">Whether a character can buy the plot.</param>
    /// <param name="company">Whether a Free Company can.</param>
    /// <param name="ink">Their colour.</param>
    public static float Draw(Lettering pen, float x, float middle, bool personal, bool company, Vector4 ink)
    {
        var wide = Width(personal, company);
        if (wide <= 0)
        {
            return x;
        }

        if (personal)
        {
            pen.Icon(FontAwesomeIcon.User, x + (PersonWide / 2), middle, Tall, ink);
        }

        if (company)
        {
            pen.Icon(FontAwesomeIcon.UserFriends, x + wide - (CompanyWide / 2), middle, Tall, ink);
        }

        if (ImGui.IsMouseHoveringRect(pen.At(x - 3, middle - 9), pen.At(x + wide + 3, middle + 9)) && ImGui.IsWindowHovered() && CaretakerLight.TipIsAbout(pen.At(x - 3, middle - 9), pen.At(x + wide + 3, middle + 9)))
        {
            Widgets.Tooltip((personal, company) switch
            {
                (true, true) => "Personal and Free Company",
                (true, false) => "Personal only",
                _ => "Free Company only",
            });
        }

        return x + wide;
    }

    /// <inheritdoc cref="Draw(Lettering, float, float, bool, bool, Vector4)"/>
    public static float Draw(Lettering pen, float x, float middle, LivePlot plot, Vector4 ink) =>
        Draw(pen, x, middle, plot.AllowsPersonal, plot.AllowsFreeCompany, ink);

    /// <inheritdoc cref="Draw(Lettering, float, float, bool, bool, Vector4)"/>
    public static float Draw(Lettering pen, float x, float middle, char mark, Vector4 ink) =>
        Draw(pen, x, middle, mark != Company, mark != Personal, ink);
}
