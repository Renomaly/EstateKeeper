using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// The Shopping page's past runs (Renomaly approved the Daylight mock-ups, 2026-12-23): a card for every run of any
/// list, with what it bought, what it cost and how it ended. A click opens its report, and the newest interrupted run
/// can be picked up from here.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>What a run's card says.</summary>
    /// <param name="Names">The lists it shopped for, then shorter ways to say that.</param>
    /// <param name="Total">What it spent, or nothing when it only collected.</param>
    /// <param name="Got">How many pieces it got of how many.</param>
    /// <param name="Whole">Whether it ran to its end.</param>
    /// <param name="Ending">How it ended, to follow a comma.</param>
    /// <param name="Tip">All there is to say about how it ended.</param>
    /// <param name="Pieces">What it got, the dearest first.</param>
    /// <param name="Left">How many pieces it left to buy.</param>
    /// <param name="CanContinue">Whether it can be picked up again.</param>
    private sealed record PastRun(IReadOnlyList<string> Names, string Total, string Got, bool Whole, string Ending, string Tip, IReadOnlyList<(uint ItemId, string Words)> Pieces, int Left, bool CanContinue);

    // They're worked out again every second, because a purchase in doubt can still be settled.
    private readonly Dictionary<Guid, (long At, PastRun Run)> pastRuns = [];
    private (long At, string Words) pastMonth;

    private void DrawPastRuns(IReadOnlyList<ShoppingRunRecord> runs)
    {
        if (runs.Count == 0)
        {
            Widgets.Hint("No shopping runs yet. A run shows here once it ends, with its report.");
            return;
        }

        DrawScroll("##past-runs", ImGui.GetWindowPos().Y + ImGui.GetWindowHeight(), () =>
        {
            var gap = Theme.Display == DisplayOption.Immersive ? 12f : 8f;
            var offered = false;
            for (var i = 0; i < runs.Count; i++)
            {
                offered |= DrawPastRun(runs[i], i, !offered);
                ImGuiHelpers.ScaledDummy(gap);
            }

            ImGuiHelpers.ScaledDummy(16 - gap);
            using (plugin.Fonts.Note.Push())
            {
                Widgets.WrappedText(Theme.Muted, MonthOf(runs));
            }

            ImGuiHelpers.ScaledDummy(16f);
        });
    }

    /// <summary>Draws a run's card.</summary>
    /// <param name="record">The run.</param>
    /// <param name="index">Its place in the list, for its ids.</param>
    /// <param name="offer">Whether it may offer to continue: only one card does.</param>
    /// <returns>Whether it offers to.</returns>
    private bool DrawPastRun(ShoppingRunRecord record, int index, bool offer)
    {
        const float Title = 22.5f, Line = 21, Note = 18.9f;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var small = SmallPage;
        var (top, gap, picture) = Theme.Display switch
        {
            DisplayOption.Immersive => (14f, 9f, 34f),
            DisplayOption.Compact => (10f, 6f, 28f),
            _ => (8f, 3f, 0f),
        };
        var side = small ? 14f : 18f;
        var frame = new WindowFrame("past-runs", Low: small || Theme.Display != DisplayOption.Immersive);
        var button = frame.Low ? 28f : 36f;

        // In a small window the date and the ending share a line of their own, and so the pieces get theirs.
        var block = small || picture == 0 ? Math.Max(picture, button) : Line + Note;
        var second = top + Title + (small ? Note : 0) + gap;
        var wide = ImGui.GetContentRegionAvail().X / scale;
        var size = new Vector2(wide, second + block + top + 1) * scale;
        var at = ImGui.GetCursorScreenPos();
        if (!ImGui.IsRectVisible(at, at + size))
        {
            ImGui.Dummy(size);
            return offer && record.CutOff && plugin.CanContinue(record);
        }

        using var id = ImRaii.PushId(index);
        var run = PastRunOf(record);
        var clicked = ImGui.InvisibleButton("##report", size);
#if TEST_COMMANDS
        Qa.TestHook.Press($"past-runs.run-{index + 1}", ref clicked, run.Whole ? "whole" : "early");
#endif
        if (clicked)
        {
            plugin.ShowShoppingReport(record);
        }

        // The buttons on the card are drawn over it.
        ImGui.SetItemAllowOverlap();

        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + size, ImGui.GetColorU32(hovered ? Theme.Surface2 : Theme.Surface), 14 * scale);
        Widgets.Outline(at, at + size, 14 * scale);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        // The lists, when it was, and what it cost.
        var pen = new Lettering(draw, at);
        var end = wide - side;
        var costs = run.Total.Length > 0 ? pen.Right(fonts.Stat, end, top, Title, Theme.Text, run.Total) : end;
        var when = ShoppingWindow.When(record.Ended, capital: true, ", ");
        var named = pen.Write(fonts.Stat, side, top, Title, Theme.Pale, pen.Fit(fonts.Stat, run.Names, costs - side - 16 - (small ? 0 : pen.Width(fonts.Note, when) + 12)));
        if (small)
        {
            pen.Write(fonts.Note, side, top + Title, Note, Theme.Muted, pen.Fit(fonts.Note, $"{when}, {run.Ending}", end - side));
        }
        else
        {
            pen.Write(fonts.Note, named + 12, top + 1.5f, Title, Theme.Muted, when);
        }

        // The button at the right.
        var continues = offer && run.CanContinue;
        var action = continues
            ? new WindowFrame.Button($"continue-{index + 1}", $"Continue, {Figure(run.Left)} left", () => plugin.ContinueRun(record), ShoppingWindow.ContinueTip, FontAwesomeIcon.Play, Main: true, On: !plugin.Shopping.Running)
            : new WindowFrame.Button($"report-{index + 1}", "Report", () => plugin.ShowShoppingReport(record));
        var middle = second + (block / 2);
        using (Theme.OnPanel())
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, frame.ButtonPad))
        {
            end -= WindowFrame.WidthOf(action) / scale;
            ImGui.SetCursorScreenPos(pen.At(end, middle - (button / 2)));
            frame.Draw(action);
        }

        // Its pieces, as many as leave room for the words.
        var icon = run.Whole ? FontAwesomeIcon.Check : record.CutOff ? FontAwesomeIcon.PlugCircleXmark : FontAwesomeIcon.Stop;
        var ink = Theme.Of(ShoppingHistory.ToneOf(record, run.Whole));
        var words = 22 + pen.Width(fonts.Body, run.Got);
        var x = side;
        if (picture > 0)
        {
            var fit = (int)((end - side - 18 - Math.Max(words, small ? 0 : 150) - 13) / (picture + 5));
            foreach (var (itemId, piece) in run.Pieces.Take(Math.Clamp(fit, 0, 5)))
            {
                var corner = pen.At(x, middle - (picture / 2));
                Widgets.PiecePicture(IconOf(itemId), corner, picture * scale);
                if (hovered && OnRow(corner, corner + new Vector2(picture * scale)))
                {
                    Widgets.Tooltip(piece);
                    hovered = false;
                }

                x += picture + 5;
            }

            x += x > side ? 13 : 0;
        }

        var line = small || picture == 0 ? middle - (Line / 2) : second;
        pen.Icon(icon, x + 7, line + (Line / 2), 13, ink);
        var got = pen.Write(fonts.Body, x + 22, line, Line, ink, run.Got);
        if (!small)
        {
            // Beside the pieces with the least picture, else under them.
            var (from, above) = picture == 0 ? (got + 14, middle - (Note / 2) + 0.5f) : (x, line + Line);
            pen.Write(fonts.Note, from, above, Note, Theme.Muted, pen.Fit(fonts.Note, Capitalised(run.Ending), end - from - 18));
        }

        if (hovered)
        {
            Widgets.Tooltip(run.Tip);
        }

        ImGui.SetCursorScreenPos(at + new Vector2(0, size.Y));
        return continues;
    }

    private PastRun PastRunOf(ShoppingRunRecord record)
    {
        var now = Environment.TickCount64;
        if (pastRuns.TryGetValue(record.Id, out var made) && now - made.At < 1000)
        {
            return made.Run;
        }

        // "Collect now" buys nothing: what it did was for the retainers (Renomaly, 2026-12-15).
        var collected = record.Lines.Count == 0 && record.Collected.Count > 0;
        var lines = collected ? record.Collected : record.Lines;
        var got = lines.Sum(l => l.Bought);
        var wanted = collected ? record.Collected.Sum(l => l.Wanted) : record.CutOff && record.PlannedPieces.Count == 0 ? 0 : record.Wanted;
        var did = collected ? "collected" : "bought";
        var currencies = ShoppingWindow.CurrencySpent(record);
        List<string> names = record.Projects.Count > 1 ? [.. record.Projects.Select(p => p.Name)] : [record.ProjectName];
        var ending = ShoppingHistory.Ending(record);
        var tip = record.StoppedBecause is { Length: > 0 } why && why != ShoppingHistory.UnknownInterruption ? $"{Capitalised(why).TrimEnd('.')}." : $"{Capitalised(ending)}.";
        if (record.ContinuedAt is { } again)
        {
            tip += $"\nContinued {ShoppingWindow.When(again, capital: false)}.";
        }

        var run = new PastRun(
            NamesOf(names),
            record.Spent > 0 || (currencies.Count == 0 && !collected) ? Figure(record.Spent) + Lettering.Coin : string.Join(" and ", currencies.Select(c => $"{Figure(c.Spent)} {c.Currency}")),
            wanted > 0 ? $"{Figure(got)} of {Figure(Math.Max(got, wanted))} {did}" : $"{Figure(got)} piece{(got == 1 ? string.Empty : "s")} {did}",
            !record.CutOff && record.StoppedBecause is not { Length: > 0 },
            ending,
            tip,
            [.. lines.Where(l => l.ItemId != 0).GroupBy(l => l.ItemId)
                .OrderByDescending(g => g.Sum(l => l.Bought) > 0)
                .ThenByDescending(g => g.Where(l => l.Currency is null).Sum(l => l.Spent))
                .Take(5)
                .Select(g => (g.Key, $"{g.First().Name}\n{Figure(g.Sum(l => l.Bought))} {did}"))],
            record.Unresolved().Sum(m => m.Quantity),
            plugin.CanContinue(record));
        pastRuns[record.Id] = (now, run);
        return run;
    }

    /// <summary>The line under the runs, with what this month's came to.</summary>
    private string MonthOf(IReadOnlyList<ShoppingRunRecord> runs)
    {
        var now = Environment.TickCount64;
        if (pastMonth.Words is not null && now - pastMonth.At < 1000)
        {
            return pastMonth.Words;
        }

        var today = DateTimeOffset.Now;
        var month = runs.Where(r => r.Ended.ToLocalTime() is var ended && ended.Year == today.Year && ended.Month == today.Month).ToList();
        var words = runs.Any(r => r.Projects.Count > 1) ? "A run that shopped for several lists counts once. " : string.Empty;
        if (month.Count > 0)
        {
            var (pieces, gil) = (month.Sum(r => r.Bought), month.Sum(r => r.Spent));
            var spent = month.SelectMany(ShoppingWindow.CurrencySpent).GroupBy(c => c.Currency).Select(g => $"{Figure(g.Sum(c => c.Spent))} {g.Key}").ToList();
            if (gil > 0 || spent.Count == 0)
            {
                spent.Insert(0, $"{Figure(gil)} gil");
            }

            words += $"In {today.ToString("MMMM", CultureInfo.InvariantCulture)}: {month.Count} run{(month.Count == 1 ? string.Empty : "s")}, {Figure(pieces)} piece{(pieces == 1 ? string.Empty : "s")}, {string.Join(", ", spent)}.";
        }

        pastMonth = (now, words);
        return words;
    }
}
