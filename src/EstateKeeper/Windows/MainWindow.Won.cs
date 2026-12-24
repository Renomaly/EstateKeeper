using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>
/// The screen that celebrates a win, with fireworks over the new home's district and what to do next (Renomaly approved the
/// Daylight mock-ups, 2026-12-23). It takes This cycle's place once for every win, until the player puts it away. Every size
/// here is at 100% UI scale.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>What's under the picture: the things to do, and how tall the panel with them is.</summary>
    /// <param name="Steps">Each thing to do, its left edge, and its note on as many lines as it needs.</param>
    /// <param name="Tall">The panel's height.</param>
    /// <param name="Numbered">Whether they have a number in front, as they have next to each other.</param>
    /// <param name="Under">Whether the buttons are under the words, and not beside them.</param>
    private readonly record struct WinFoot(IReadOnlyList<(float X, string Title, IReadOnlyList<string> Lines)> Steps, float Tall, bool Numbered, bool Under);

    // The win on the screen. It counts as seen from when it came up, and stays until it's put away or the window closes.
    private Guid? celebrating;

    // When its fireworks began, in seconds on ImGui's clock.
    private double celebratingSince;

    /// <summary>Gets the win to show in place of the page, if there's one.</summary>
    private HuntRow? WinToShow(DateTimeOffset now)
    {
        if (page != MainTab.Overview)
        {
            return null;
        }

        if (celebrating is { } id)
        {
            if (hunt.Rows.FirstOrDefault(r => r.Step == HuntStep.Won && r.Entry?.Id == id) is { } same)
            {
                return same;
            }

            // It was claimed in the meantime.
            celebrating = null;
        }

        if (hunt.NewWin is not { Entry: { } entry } win)
        {
            return null;
        }

        Celebrate(entry, now);
        return win;
    }

    private void Celebrate(LotteryEntry entry, DateTimeOffset now)
    {
        celebrating = entry.Id;
        celebratingSince = ImGui.GetTime();
        entry.WinSeenAt = now;
        plugin.Store.Save();
    }

    /// <summary>Draws a win over the whole window.</summary>
    private void DrawWin(HuntRow win, DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var (width, height) = (mainWindow.X, mainWindow.Y);
        var narrow = SmallWindow;
        var side = narrow ? 18f : 32f;
        var at = ImGui.GetWindowPos();
        var draw = ImGui.GetWindowDrawList();
        ImGui.PushClipRect(at, at + ImGui.GetWindowSize(), false);
        var pen = new Lettering(draw, at) { Written = [] };
        var plot = win.Plot!;

        // The words, smaller where there's little room between them and the panel.
        var large = !narrow && height >= 640;
        var (title, titleLine, top) = large ? (fonts.Banner, 83.6f, 66f) : (fonts.Display, 54.9f, narrow ? 58f : 40f);
        var (place, placeLine, gap) = large ? (fonts.Hero, 31.4f, 10f) : (fonts.Stat, 22.5f, 6f);
        var placeAt = top + titleLine + gap;
        var winnerAt = placeAt + placeLine + 4;

        // On two lines where one would run into the fireworks beside it.
        var (who, which) = WinWords.Winner(win, EntriesAtClose(win));
        var both = which.Length == 0 ? who : which.StartsWith("with", StringComparison.Ordinal) ? $"{who} {which}" : $"{who}, {which}";
        IReadOnlyList<string> winner = which.Length == 0 || pen.Width(fonts.Body, both) <= width * (narrow ? 0.52f : 0.6f) ? [both] : [who, which];

        using var look = new Widgets.Buttons(tall: 36);
        var trip = Trip.For(win.Entry!);
        var claim = trip is null ? string.Empty : trip.Suits(LoggedInCharacter) ? "Travel to claim" : LogInNote(trip, brief: width < 980);
        var travels = trip?.Suits(LoggedInCharacter) == true;
        var claimWidth = travels ? Widgets.TravelButtonWidth(TravelIcon, claim) / scale : pen.Width(fonts.Note, claim);
        var laterWidth = Widgets.ButtonWidth("Later") / scale;
        var foot = WinFootFor(pen, win, now, width, side, claimWidth + 10 + laterWidth);
        var footTop = height - foot.Tall;

        var picture = Picture.Win(plot.District);
        var wordsEnd = winnerAt + (21 * winner.Count);
        var (sea, size) = WinPicture.Fit(width, height, wordsEnd, footTop, picture.Above ?? 0);
        var land = new Landscape(draw, at, width, height) { Whole = true };
        land.Won(plot.District, sea, size, wordsEnd, Theme.Moving ? ImGui.GetTime() - celebratingSince : null);

        var white = Theme.Text;
        var soft = Theme.Of(Rgb.Parse("#D3E3EA"));
        pen.Write(fonts.Stat, side, narrow ? 11 : 15, 21.6f, white, "House Hunt");
        var (shape, margin) = WindowButtons(narrow);
        var close = WindowHeader.Close with { Size = narrow ? 15 : 16 };
        WindowHeader.Button[] buttons = CanFold ? [MinimiseButton, close] : [close];
        var clicked = WindowHeader.Buttons(pen, "won", width - margin - shape.WidthOf(buttons.Length), narrow ? 9 : 15, shape, white, 1, flat: true, buttons);
        if (clicked?.Id == close.Id)
        {
            IsOpen = false;
        }

        FoldOn(clicked, narrow ? 44 : 60);

        // The s belongs under the apostrophe. ImGui doesn't know the typeface's spacing, which shows at this size.
        var tuck = large ? 8.8f : 5.6f;
        var (first, rest) = ("It’", "s yours");
        var start = (width - pen.Width(title, first) - pen.Width(title, rest) + tuck) / 2;
        pen.Write(title, pen.Write(title, start, top, titleLine, white, first) - tuck, top, titleLine, white, rest);
        Middle(place, placeAt, placeLine, white, plot.Address);
        for (var i = 0; i < winner.Count; i++)
        {
            Middle(fonts.Body, winnerAt + (21 * i), 21, soft, winner[i]);
        }

        // The panel, and the first thing to do in yellow.
        draw.AddRectFilled(pen.At(0, footTop), pen.At(width, height), ImGui.GetColorU32(Theme.Of(Rgb.Parse("#0B2436"), 0.9f)), 12 * scale, ImDrawFlags.RoundCornersBottom);
        var y = footTop + (foot.Numbered ? 20 : 16);
        for (var i = 0; i < foot.Steps.Count; i++)
        {
            var (x, name, lines) = foot.Steps[i];
            if (foot.Numbered)
            {
                WinNumber(pen, x, y, i + 1);
                x += 42;
            }

            var line = foot.Numbered ? 21 : 22.5f;
            pen.Write(foot.Numbered ? fonts.Strong : fonts.Stat, x, y, line, white, name);
            for (var l = 0; l < lines.Count; l++)
            {
                pen.Write(fonts.Note, x, y + line + (l * 21), 21, soft, lines[l]);
            }
        }

        var middle = foot.Under ? height - 16 - 18 : footTop + (foot.Numbered ? 20 + ((foot.Tall - 42) / 2) : foot.Tall / 2);
        var from = foot.Under ? side : width - side - claimWidth - 10 - laterWidth;
        ImGui.SetCursorScreenPos(pen.At(from, middle - 18));
        if (travels)
        {
            DrawTravel(trip!.Place, "##won-travel", TravelLook.Filled, PlotTip, words: claim);
#if QA_BUILD
            Qa.QaProbe.MarkItem("won.travel");
#endif
        }
        else
        {
            pen.Write(fonts.Note, from, middle - 18, 36, soft, claim);
        }

        ImGui.SetCursorScreenPos(pen.At(from + claimWidth + 10, middle - 18));
        var later = Widgets.Button("Later##won");
#if TEST_COMMANDS
        Qa.TestHook.Press("won.later", ref later);
#endif
        if (later)
        {
            celebrating = null;
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("It stays on This cycle until it's claimed.");
        }

        land.KeepClear(pen);
        ImGui.PopClipRect();

        void Middle(Dalamud.Interface.ManagedFontAtlas.IFontHandle font, float from, float line, Vector4 ink, string text)
        {
            text = pen.Fit(font, text, width - (2 * side));
            pen.Write(font, (width - pen.Width(font, text)) / 2, from, line, ink, text);
        }
    }

    // The number of a thing to do, in a circle: filled for the first one, which comes next.
    private void WinNumber(Lettering pen, float x, float y, int number)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var middle = pen.At(x + 15, y + 15);
        if (number == 1)
        {
            draw.AddCircleFilled(middle, 15 * scale, ImGui.GetColorU32(Theme.Accent));
        }
        else
        {
            draw.AddCircle(middle, 14.25f * scale, ImGui.GetColorU32(Theme.Muted), 0, 1.5f * scale);
        }

        var words = Figure(number);
        pen.Write(plugin.Fonts.Stat, x + 15 - (pen.Width(plugin.Fonts.Stat, words) / 2), y, 30, number == 1 ? Theme.OnAccent : Theme.Text, words);
    }

    /// <summary>Lays out what there's to do: three things next to each other, or only the claim in a small window.</summary>
    /// <param name="pen">What measures the words.</param>
    /// <param name="win">The win.</param>
    /// <param name="now">The time.</param>
    /// <param name="width">The window's width.</param>
    /// <param name="side">The margin.</param>
    /// <param name="buttons">How wide the buttons are together.</param>
    private WinFoot WinFootFor(Lettering pen, HuntRow win, DateTimeOffset now, float width, float side, float buttons)
    {
        const float gap = 34;
        const float number = 42;
        var fonts = plugin.Fonts;
        if (!SmallWindow)
        {
            var data = plugin.Store.Data;
            var goal = hunt.Groups.FirstOrDefault(g => g.Rows.Any(r => r.CharacterId == win.CharacterId))?.Goal;
            List<WinStep> steps =
            [
                WinWords.Claim(win, now, TimeZoneInfo.Local, brief: false),
                WinWords.House(win, goal, data.Budgets, plugin.Store.Estates.All, data.Relocations),
                WinWords.Project(goal, data.DecorProjects),
            ];
            for (; steps.Count > 1; steps.RemoveAt(steps.Count - 1))
            {
                // Each gets as much room as its words need, or its share of what there is.
                var room = width - (2 * side) - buttons - (steps.Count * (gap + number));
                var natural = steps.ConvertAll(s => Math.Max(pen.Width(fonts.Strong, s.Title), pen.Width(fonts.Note, s.Note)));
                var share = Math.Min(1, room / natural.Sum());
                var x = side;
                List<(float X, string Title, IReadOnlyList<string> Lines)> laid = [];
                for (var i = 0; i < steps.Count; i++)
                {
                    var wide = natural[i] * share;
                    if (pen.Width(fonts.Strong, steps[i].Title) > wide + 0.5f)
                    {
                        break;
                    }

                    laid.Add((x, steps[i].Title, pen.Wrap(fonts.Note, steps[i].Note, wide + 0.5f)));
                    x += number + wide + gap;
                }

                if (laid.Count == steps.Count && laid.TrueForAll(s => s.Lines.Count <= 2))
                {
                    return new WinFoot(laid, 42 + (21 * (1 + laid.Max(s => s.Lines.Count))), Numbered: true, Under: false);
                }
            }
        }

        var claim = WinWords.Claim(win, now, TimeZoneInfo.Local, brief: true);
        var under = SmallWindow;
        var lines = pen.Wrap(fonts.Note, claim.Note, width - (2 * side) - (under ? 0 : buttons + gap));
        return new WinFoot([(side, claim.Title, lines)], 32 + 22.5f + (21 * lines.Count) + (under ? 14 + 36 : 0), Numbered: false, Under: under);
    }

    /// <summary>Gets how many entries the won plot had in the end, from a count that was read after they closed.</summary>
    private int? EntriesAtClose(HuntRow win) =>
        win is { Plot.Live: { IsLottery: true } live, Entry: { } entry } && live.LastUpdated >= plugin.Store.Entries.CycleOf(entry).ResultsStartAt ? live.Entries : null;
}
