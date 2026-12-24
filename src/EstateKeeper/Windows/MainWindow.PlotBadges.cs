using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Watchlist;

namespace EstateKeeper.Windows;

/// <summary>
/// The small badges that set a plot apart for the player (Renomaly, 2026-12-24): that it fits their goal, and that it's a
/// favourite on their watchlist. The same two on cards, rows and details.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>A badge: an icon and a word or two, with more when it's pointed at.</summary>
    private readonly record struct PlotBadge(string Text, FontAwesomeIcon Icon, Vector4 IconInk, Vector4 Ink, Vector4 Fill, string About);

    /// <summary>Gets a plot's badges, the most important first.</summary>
    private List<PlotBadge> BadgesOf(PlotSpot spot, Opportunity? o)
    {
        List<PlotBadge> badges = [];
        if (o is not null && FitsGoalWords(o) is { } goal)
        {
            badges.Add(new("Goal match", FontAwesomeIcon.Bullseye, Theme.Accent, Theme.Accent, Theme.WithAlpha(Theme.Accent, 0.16f), goal));
        }

        if (WatchedAt(spot) is { Want: PlotWant.Favourite })
        {
            badges.Add(new("Favourite", FontAwesomeIcon.Heart, Theme.Accent, Theme.Text, Theme.WithAlpha(Theme.Text, 0.11f), "A favourite on your watchlist."));
        }

        return badges;
    }

    private const float BadgeIcon = 11;

    private float PlotBadgeWidth(Lettering pen, in PlotBadge badge, bool words) =>
        words ? 9 + BadgeIcon + 5 + pen.Width(plugin.Fonts.NoteMedium, badge.Text) + 10 : 22;

    /// <summary>Draws a badge and returns where it ends.</summary>
    private float DrawPlotBadge(Lettering pen, float x, float middle, in PlotBadge badge, bool words, float tall = 22)
    {
        var wide = words ? PlotBadgeWidth(pen, badge, true) : tall;
        var (from, to) = (pen.At(x, middle - (tall / 2)), pen.At(x + wide, middle + (tall / 2)));
        ImGui.GetWindowDrawList().AddRectFilled(from, to, ImGui.GetColorU32(badge.Fill), tall / 2 * ImGuiHelpers.GlobalScale);
        pen.Icon(badge.Icon, words ? x + 9 + (BadgeIcon / 2) : x + (tall / 2), middle, BadgeIcon, badge.IconInk);
        if (words)
        {
            pen.Write(plugin.Fonts.NoteMedium, x + 9 + BadgeIcon + 5, middle - 9.5f, 19, badge.Ink, badge.Text);
        }

        if (OnRow(from, to))
        {
            Widgets.Tooltip(words ? badge.About : $"{badge.Text}\n{badge.About}");
        }

        return x + wide;
    }

    /// <summary>Draws badges that end at a place: in words as long as there's room, then as icons.</summary>
    private float DrawPlotBadgesTo(Lettering pen, float from, float end, float middle, List<PlotBadge> badges)
    {
        const float Gap = 6;

        // The first ones keep their words the longest.
        var worded = badges.Count;
        float Wide(int n) => badges.Select((b, i) => PlotBadgeWidth(pen, b, i < n)).Sum() + (Gap * Math.Max(0, badges.Count - 1));
        while (worded > 0 && Wide(worded) > end - from)
        {
            worded--;
        }

        var x = end - Wide(worded);
        var start = x;
        for (var i = 0; i < badges.Count; i++)
        {
            x = DrawPlotBadge(pen, x, middle, badges[i], i < worded) + Gap;
        }

        return start;
    }
}
