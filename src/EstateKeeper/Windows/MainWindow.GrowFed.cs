using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Windows;

/// <summary>
/// How often a plan fertilises each crop, chosen in the plan itself: "they can see the completion time estimation change as they
/// input more or less fertiliser" (Renomaly, 2026-12-27, who approved the mock-ups the same day).
/// </summary>
internal sealed partial class MainWindow
{
    private const string TimesOfDay = "times a day";

    // The ways with the choice they were shown with last, and what's worked out about another one now, beside the game.
    private (CrossFed Ways, CrossFeeding Feeds, CrossChoice Choice)? grownFed;
    private Task? growFeeding;

    // The choices whose bars are shown, and for which way.
    private (CrossFed Ways, string For, List<(CrossFeeding Feeds, CrossWay? Way)> Bars)? fedBars;

    /// <summary>Gets the ways with the player's choice about Fish Meal. While some of them are still worked out they stay as they were, or it's null for the first time.</summary>
    private CrossChoice? GrowFed(CrossFed ways, CrossFeeding feeds)
    {
        var last = grownFed is { } shown && ReferenceEquals(shown.Ways, ways) ? shown : default((CrossFed Ways, CrossFeeding Feeds, CrossChoice Choice)?);
        if (last?.Feeds == feeds)
        {
            return last.Value.Choice;
        }

        if (ways.With(feeds) is { } all)
        {
            grownFed = (ways, feeds, all);
            return all;
        }

        WorkFed(() => ways.Work(feeds));
        if (last is not { Choice: var before })
        {
            return null;
        }

        // The bars know the shown one already, so its dates and costs change at once.
        List<CrossWay> now = [.. before.All.Select(w => ways.Known(w, feeds) ?? w)];
        return before with { All = now, Best = before.Best is { } best ? now.Find(w => w.Kind == best.Kind) : null };
    }

    // One thing at a time: what's shown goes before the bars.
    private void WorkFed(Action work)
    {
        if (growFeeding is { IsCompleted: false })
        {
            return;
        }

        if (growFeeding?.Exception is { } wrong)
        {
            Plugin.Log.Warning(wrong, "Couldn't work out what Fish Meal does for a plan");
        }

        growFeeding = Task.Run(work);
    }

    /// <summary>Gets what the shown way comes to with another choice, or null while that's worked out.</summary>
    private CrossWay? GrowFedOf(CrossWay way, CrossFeeding feeds) => grown?.Ways.Known(way, feeds);

    // What each choice comes to for a way. The first ones that are worked out say how high the bars are.
    private List<(CrossFeeding Feeds, CrossWay? Way)> FedBars(CrossWay way)
    {
        var ways = grown!.Value.Ways;
        var key = $"{way.Kind}{way.Strategy.Key}";
        if (fedBars is not { } bars || !ReferenceEquals(bars.Ways, ways) || bars.For != key || bars.Bars.Exists(b => b.Way is null))
        {
            bars = (ways, key, [.. FishMeal.Choices.Select(f => (f, ways.Known(way, f)))]);
            fedBars = bars;
            CrossFeeding[] order = [CrossFeeding.None, way.Strategy.Feeds, CrossFeeding.Hourly, .. FishMeal.Choices];
            if (growing is null && order.Where(f => !ways.Knows(way, f)).Take(1).ToList() is [var next])
            {
                WorkFed(() => ways.Of(way, next));
            }
        }

        return bars.Bars;
    }

    // The player chooses how often. The way that's shown stays, whatever that costs.
    private void ChooseFeeds(CrossFeeding feeds, CrossWay way)
    {
        (plugin.Configuration.CrossFeeds, growWay) = (feeds, way.Kind);
        plugin.SaveConfigurationSoon();
    }

    /// <summary>How often each crop is fertilised, as a number of times a day or in its first hours. Returns the choice when it has changed.</summary>
    /// <param name="pen">Where it's drawn.</param>
    /// <param name="id">Its id, one of its own on the page.</param>
    /// <param name="x">Its left end.</param>
    /// <param name="middle">The height of its middle.</param>
    /// <param name="chosen">What's chosen now.</param>
    private CrossFeeding? DrawTimes(Lettering pen, string id, float x, float middle, CrossFeeding chosen)
    {
        const float Tall = 26, Gap = 9;
        var scale = ImGuiHelpers.GlobalScale;
        CrossFeeding? changed = null;
        if (FishMeal.TimesOf(chosen) is { } times)
        {
            ImGui.SetCursorScreenPos(pen.At(x, middle - (Tall / 2)));
            x += (Widgets.StepperWidth(times) / scale) + Gap;
            if (Widgets.Stepper($"{id}-times", ref times, 0, FishMeal.TimesOf(CrossFeeding.Hourly)!.Value, steps: FishMeal.Step))
            {
                changed = FishMeal.Times(times);
            }
        }

        ImGui.SetCursorScreenPos(pen.At(x, middle - (ImGui.GetFrameHeight() / scale / 2)));
        using var list = Widgets.PlainCombo($"##{id}-how", GrowPage.TimesADay(chosen));
        foreach (var (feeds, words) in list ? [(CrossFeeding.Daily, TimesOfDay), (CrossFeeding.Start, GrowPage.TimesADay(CrossFeeding.Start))] : Array.Empty<(CrossFeeding, string)>())
        {
            var on = (chosen == CrossFeeding.Start) == (feeds == CrossFeeding.Start);
            if (ImGui.Selectable(words, on) && !on)
            {
                changed = feeds;
            }
        }

        return changed;
    }

    // How wide that is.
    private static float TimesWidth(CrossFeeding chosen) =>
        ((FishMeal.TimesOf(chosen) is { } times ? Widgets.StepperWidth(times) + (9 * ImGuiHelpers.GlobalScale) : 0) + Widgets.PlainComboWidth(GrowPage.TimesADay(chosen))) / ImGuiHelpers.GlobalScale;

    /// <summary>"Fertilise each crop 2 times a day", and under it how much each choice would bring. A click on a bar chooses it. Returns where that ends.</summary>
    private float DrawGrowFed(Lettering pen, CrossWay way, float y, float width)
    {
        const float Bars = 74, Head = 34, Number = 24, Foot = 38, Apart = 14, Line = 18.9f;
        const string Says = "Fertilise each crop";
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var (from, end) = (GrowPad + 1, width - GrowPad);
        var bars = FedBars(way);
        var chosen = way.Strategy.Feeds;
        Widgets.Rule(pen.At(from, y), (end - from) * scale);
        y += 13;

        // The choice goes on a line of its own where the words leave no room for it.
        var x = pen.Write(fonts.Strong, from, y, 26, Theme.Text, Says) + 11;
        var wide = TimesWidth(chosen);
        if (x + wide + 26 > end)
        {
            DrawGuideMark(pen, x + 4, y + 13, GardenChoice.Feeds);
            (x, y) = (from, y + 28);
        }
        else
        {
            DrawGuideMark(pen, x + wide + 14, y + 13, GardenChoice.Feeds);
        }

        using (Theme.OnPanel())
        {
            if (DrawTimes(pen, "grow", x, y + 13, chosen) is { } times)
            {
                ChooseFeeds(times, way);
            }
        }

        DrawGuideAnswer(GardenChoice.Feeds, GrowPage.MealsOf(way, plugin.Crops.Name(TendPlan.Fertilizer)));
        y += Head;

        // What each choice brings, held against none at all.
        var keeps = way.Dates?.Flow is not null;
        var none = bars[0].Way;
        var scaled = grown is { Ways: var ways } && ways.Knows(way, CrossFeeding.None) && ways.Knows(way, CrossFeeding.Hourly);
        List<double?> gains = [.. bars.Select(b => b.Way is null || none is null ? (double?)null : Math.Max(0, GrowPage.Gain(b.Way, none)))];
        var most = Math.Max(0.01, gains.Max() ?? 0);
        var step = (end - from - Apart) / bars.Count;
        var bar = Math.Min(38, step - 8);
        var foot = y + Number + Bars;
        pen.Write(fonts.Note, from, y - 2, Line, Theme.Muted, !scaled ? "Calculating dates…" : keeps ? "More a month" : "Days sooner");
        for (var i = 0; i < bars.Count; i++)
        {
            var feeds = bars[i].Feeds;
            var on = feeds == chosen;
            var middle = from + (step * (i + 0.5f)) + (feeds == CrossFeeding.Start ? Apart : 0);
            var tall = (float)(Bars * (gains[i] ?? 0) / most);
            var (min, max) = (pen.At(middle - (step / 2) + 2, foot - (on ? tall : Bars) - Number), pen.At(middle + (step / 2) - 2, foot + 27));
            ImGui.SetCursorScreenPos(min);
            var clicked = ImGui.InvisibleButton($"##grow-fed-{(int)feeds}", max - min);
#if TEST_COMMANDS
            Qa.TestHook.Press($"cross.fed.{(int)feeds}", ref clicked, on);
#endif
            var hovered = !on && ImGui.IsItemHovered();
            if (on || hovered)
            {
                draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.WithAlpha(Theme.Surface3, on ? 0.55f : 0.25f)), 8 * scale);
            }

            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }

            Widgets.Outline(min, max, 8 * scale);
            if (clicked && !on)
            {
                ChooseFeeds(feeds, way);
            }

            if (tall > 0.5f)
            {
                draw.AddRectFilled(pen.At(middle - (bar / 2), foot - tall), pen.At(middle + (bar / 2), foot), ImGui.GetColorU32(Theme.WithAlpha(Theme.Estimate, on ? 1 : 0.42f)), Math.Min(4, tall) * scale, ImDrawFlags.RoundCornersTop);
            }

            var font = on ? fonts.NoteStrong : fonts.Note;
            var ink = on ? Theme.Text : Theme.Muted;
            if (feeds != CrossFeeding.None && gains[i] is { } gain)
            {
                Middled(GrowPage.Tenths(gain), foot - tall - 20);
            }

            Middled(pen.Fit(font, GrowPage.ShortOf(feeds), step - 4), foot + 5);

            void Middled(string words, float top) => pen.Write(font, middle - (pen.Width(font, words) / 2), top, Line, ink, words);
        }

        Widgets.Rule(pen.At(from, foot), (end - from) * scale);
        return foot + Foot;
    }
}
