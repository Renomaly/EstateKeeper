using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Watchlist;

namespace EstateKeeper.Windows;

/// <summary>
/// The small badges that set a plot apart for the player (Renomaly, 2026-12-24): who goes for it, that nobody of theirs can
/// enter, that it fits their goal, and that it's a favourite on their watchlist. The same on cards, rows and details. Only
/// the first can be gold, so that it still means something where many plots match.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>A badge: an icon and a word or two, with more when it's pointed at.</summary>
    private readonly record struct PlotBadge(StatusText Text, FontAwesomeIcon Icon)
    {
        public Vector4 Ink => Text.Tone == Tone.Plain ? Theme.Text : Theme.Of(Text.Tone);

        public Vector4 Fill => Theme.WithAlpha(Ink, Text.Tone == Tone.Plain ? 0.11f : 0.16f);
    }

    /// <summary>Gets the badges of a plot, the most important first.</summary>
    private List<PlotBadge> BadgesOf(PlotSpot spot, Opportunity? o)
    {
        List<PlotBadge> badges = [];
        if (o?.GoalMatch is { } goal)
        {
            badges.Add(new(goal, FontAwesomeIcon.Bullseye));
        }

        if (WatchedAt(spot) is { Want: PlotWant.Favourite } && WatchedPlot.RatingOf(PlotWant.Favourite) is { } rating)
        {
            badges.Add(new(rating, FontAwesomeIcon.Heart));
        }

        return badges;
    }

    /// <summary>Gets those of a card, which has no line for who goes for the plot and whether they can enter.</summary>
    private List<PlotBadge> CardBadgesOf(PlotSpot spot, Opportunity? o)
    {
        List<PlotBadge> badges = [.. TiesOf(spot)];
        if (o?.Eligibility is { Status: EligibilityStatus.Ineligible } closed)
        {
            badges.Add(new(closed.Text, TagIcon(PlotTagKind.CantEnter)));
        }

        return [.. badges, .. BadgesOf(spot, o)];
    }

    /// <summary>Gets who of the player's characters goes for a plot, the firmest first.</summary>
    private IEnumerable<PlotBadge> TiesOf(PlotSpot spot) =>
        HuntWords.Tags(plotTies.GetValueOrDefault(spot.HuntKey) ?? []).Select(t => new PlotBadge(t.Text, t.Tie == PlotTie.Suggested ? FontAwesomeIcon.Lightbulb : FontAwesomeIcon.CheckCircle));

    /// <summary>Gets whether a plot is one to go for, which few are: a card has a gold edge then.</summary>
    private bool IsPick(PlotSpot spot) => TiesOf(spot).Any(t => t.Text.Tone == Tone.Pick);

    // What a status says when it's pointed at: its words first where they aren't there to read.
    private static void AboutTip(in StatusText text, bool worded) =>
        Widgets.Tooltip(worded && text.About.Length > 0 ? text.About : text.About.Length > 0 ? $"{text.Words}\n{text.About}" : text.Words);

    private const float BadgeIcon = 11;

    private float PlotBadgeWidth(Lettering pen, in PlotBadge badge, bool words) =>
        words ? 9 + BadgeIcon + 5 + pen.Width(plugin.Fonts.NoteMedium, badge.Text.Words) + 10 : 22;

    /// <summary>Draws a badge and returns where it ends.</summary>
    private float DrawPlotBadge(Lettering pen, float x, float middle, in PlotBadge badge, bool words, float tall = 22)
    {
        var wide = words ? PlotBadgeWidth(pen, badge, true) : tall;
        var (from, to) = (pen.At(x, middle - (tall / 2)), pen.At(x + wide, middle + (tall / 2)));
        ImGui.GetWindowDrawList().AddRectFilled(from, to, ImGui.GetColorU32(badge.Fill), tall / 2 * ImGuiHelpers.GlobalScale);
        pen.Icon(badge.Icon, words ? x + 9 + (BadgeIcon / 2) : x + (tall / 2), middle, BadgeIcon, badge.Ink);
        if (words)
        {
            pen.Write(plugin.Fonts.NoteMedium, x + 9 + BadgeIcon + 5, middle - 9.5f, 19, badge.Ink, badge.Text.Words);
        }

        if (OnRow(from, to))
        {
            AboutTip(badge.Text, words);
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
