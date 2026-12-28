using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;

namespace EstateKeeper.Windows;

/// <summary>
/// The shopping run while it goes (Renomaly approved the Daylight mock-ups, 2026-12-23): the world it's on, its route as
/// a string of beads, the piece it's buying, what comes next and what it spent. A purchase in doubt asks its question in
/// place of the piece.
/// </summary>
internal sealed partial class ShoppingWindow
{
    // Whether every piece still to buy is listed, not only as many as there's room for.
    private bool everythingNext;

    private void DrawRunning(ShoppingRun run)
    {
        var (current, total) = run.Steps;
        var stops = run.StopNames;
        var here = Math.Clamp(current - 1, 0, Math.Max(0, stops.Count - 1));
        var open = run.Unresolved.Count;
        var stop = $"stop {current} of {total}";
        var where = WhereOf(run);
        var next = here + 1 < stops.Count ? stops[here + 1] == "Home" ? ", then home" : $", then {stops[here + 1]}" : string.Empty;
        var (title, line, few) = open > 0 ? (open == 1 ? "One question" : $"{open} questions", $"Paused on {where}, {stop}", stop)
            : run.Paused ? (where, $"Paused at {stop}", "paused")
            : run.PausePending ? (where, "Pausing after this purchase", "pausing")
            : run.AtRetainers ? (where, run.Headline, stop)
            : run.GoingHome ? (where, "The way home", "the way home")
            : (where, total == 1 ? "The only stop" : $"Stop {current} of {total}{next}", stop);
        DrawHeader(title, line, few, run.ProjectName);

        var free = FreeSlots();
        var bought = run.Results.Sum(r => r.Bought) + (run.Now?.Bought ?? 0);
        var left = Math.Max(0, run.Planned.Pieces - bought);
        Rows(() =>
        {
            // A question comes first where there's hardly room for it.
            if (stops.Count > 1 && !(low && open > 0))
            {
                DrawRoute(stops, here);
                Gap(low ? 10 : 15);
            }

            if (open > 0)
            {
                DrawQuestions(run, "Nothing more is bought until you answer.");
            }
            else
            {
                DrawNow(run);
                if ((run.Notice ?? BagsNotice(free, left)) is { } notice)
                {
                    Say(Theme.Attention, notice);
                }

                DrawNext(run);
            }

            if (!low && open == 0)
            {
                DrawSpent(run, free, left);
            }

            DrawBought(run.Results, run.ItemOf, $"{bought:N0} of {Pieces(run.Planned.Pieces)}");
        });

        var stopButton = new WindowFrame.Button("stop", open > 0 ? "Stop the run" : "Stop", () => run.Stop(), "Ends the run. Everything bought so far stays bought.");
        if (open > 0)
        {
            frame.Foot(low ? [] : [stopButton], low ? [stopButton] : [], SpentWords(run));
            return;
        }

        var pause = run.Paused
            ? new WindowFrame.Button("resume", "Resume", run.Resume, "Carries on with the same piece.", FontAwesomeIcon.Play, Main: true)
            : new WindowFrame.Button("pause", run.PausePending ? "Pausing" : "Pause", run.Pause, "Finishes the purchase in progress, then waits where you are.", FontAwesomeIcon.Pause, Main: true, On: !run.PausePending);
        if (low)
        {
            frame.Foot([], [stopButton, pause], SpentWords(run));
        }
        else
        {
            frame.Foot([stopButton], [pause]);
        }
    }

    /// <summary>Gets where the run is, as its heading says it.</summary>
    internal static string WhereOf(ShoppingRun run)
    {
        var stops = run.StopNames;
        var here = Math.Clamp(run.Steps.Current - 1, 0, Math.Max(0, stops.Count - 1));
        return run.AtRetainers || stops.Count == 0 ? "Your retainers"
            : run.GoingHome || (here == stops.Count - 1 && stops[here] == "Home") ? run.HomeWorld
            : stops[here];
    }

    /// <summary>Draws every stop as a bead: done, this one and those to come. A ship stands where the route changes data centre.</summary>
    private void DrawRoute(IReadOnlyList<string> stops, int here)
    {
        const float tall = 18;
        var draw = ImGui.GetWindowDrawList();
        var pen = Pen();
        var at = ImGui.GetCursorScreenPos();

        // The ring around the last stop needs room beside the scrollbar.
        var width = Room - (here == stops.Count - 1 ? 5 : 0);

        // Many stops stand closer together, on smaller beads.
        var bead = Math.Clamp(width / stops.Count * 0.42f, 3, 9);
        var now = bead + 7;
        var between = (width - now - (bead * (stops.Count - 1))) / (stops.Count - 1);
        var (done, coming) = (ImGui.GetColorU32(Theme.Good), ImGui.GetColorU32(Theme.Border));
        var centre = plugin.Worlds.DataCenterOf(plugin.Shopping.HomeWorld);
        var x = 0f;
        for (var i = 0; i < stops.Count; i++)
        {
            var name = stops[i] == "Home" ? plugin.Shopping.HomeWorld : stops[i];
            var side = i == here ? now : bead;
            var reached = i <= here;
            var across = string.Empty;
            if (i > 0)
            {
                var there = plugin.Worlds.DataCenterOf(name) is { Length: > 0 } other ? other : centre;
                across = there != centre && there.Length > 0 && centre.Length > 0 ? $", on {there}" : string.Empty;
                if (across.Length > 0 && between >= 16)
                {
                    pen.Icon(FontAwesomeIcon.Ship, x + (between / 2), tall / 2, 13, reached ? Theme.Good : Theme.Muted);
                }
                else
                {
                    draw.AddRectFilled(pen.At(x, (tall / 2) - 1), pen.At(x + between, (tall / 2) + 1), reached ? done : coming);
                }

                centre = there;
                x += between;
            }

            var middle = pen.At(x + (side / 2), tall / 2);
            if (i == here)
            {
                draw.AddCircleFilled(middle, ((side / 2) + 5) * Scale, ImGui.GetColorU32(Theme.Accent));
                draw.AddCircleFilled(middle, ((side / 2) + 3) * Scale, ImGui.GetColorU32(Theme.Background));
                draw.AddCircleFilled(middle, side / 2 * Scale, ImGui.GetColorU32(Theme.Accent));
            }
            else
            {
                draw.AddCircleFilled(middle, side / 2 * Scale, reached ? done : coming);
            }

            var reach = new Vector2(Math.Max(side, side + between) / 2, tall / 2) * Scale;
            if (ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(middle - reach, middle + reach))
            {
                Widgets.Tooltip($"Stop {i + 1} of {stops.Count}: {name}{across}{(i < here ? ", done" : i == here ? ", here now" : string.Empty)}");
            }

            x += side;
        }

        ImGui.SetCursorScreenPos(at);
        ImGui.Dummy(new Vector2(width, tall) * Scale);
    }

    /// <summary>Draws the piece being bought, or what the run is doing between two purchases.</summary>
    private void DrawNow(ShoppingRun run)
    {
        var fonts = plugin.Fonts;
        var item = run.AtRetainers ? null : run.Now;
        var status = Plain(run.Status);
        var title = item?.Name ?? run.Headline;
        var (side, padding) = low ? (42f, new Vector2(14, 9)) : (64f, new Vector2(16, 12));
        var share = item is { Wanted: > 0 } buying ? (buying.Bought + (run.AtCounter ? 0.4f : 0)) / buying.Wanted : 0;
        ReadOnlyMemory<Lettering.Words> words = run.Paused ? new Lettering.Words[] { new(fonts.Body, Theme.Attention, "Paused") }
            : item is { } piece && run.AtCounter
                ? new Lettering.Words[]
                {
                    new(fonts.Body, Theme.Text, piece.Wanted > 1 ? $"Buying {Math.Min(piece.Bought + 1, piece.Wanted)} of {piece.Wanted}" : "Buying one"),
                    new(fonts.Note, Theme.Muted, piece.Cap is { } cap ? $", up to {Sum(cap, piece.Currency)}{(piece.Wanted > 1 ? " each" : string.Empty)}" : string.Empty),
                }
                : new Lettering.Words[] { new(fonts.Body, Theme.Muted, status.Length > 0 ? status : run.Headline) };
        var start = ImGui.GetCursorScreenPos();
        Card(padding, inner =>
        {
            var at = ImGui.GetCursorScreenPos();
            var pen = Pen();
            var x = side + 14;
            if (item is { } shown)
            {
                Widgets.PiecePicture(IconOf(shown.ItemId), at, side * Scale);
            }
            else
            {
                ImGui.GetWindowDrawList().AddRectFilled(at, at + new Vector2(side * Scale), ImGui.GetColorU32(Theme.Surface2), 11 * Scale);
                pen.Icon(run.AtRetainers ? FontAwesomeIcon.ConciergeBell : FontAwesomeIcon.Ship, side / 2, side / 2, side * 0.38f, Theme.Pale);
            }

            var names = pen.Wrap(fonts.Stat, title, inner - x);
            var about = words.Length > 1 || pen.Width(words.Span) <= inner - x ? null : pen.Wrap(fonts.Body, words.Span[0].Text, inner - x);
            var bar = item is not null;
            var block = (names.Count * 22.5f) + 1 + ((about?.Count ?? 1) * 21) + (bar ? (low ? 4 : 6) + 6 : 0);
            var tall = Math.Max(side, block);
            var top = (tall - block) / 2;
            foreach (var name in names)
            {
                pen.Write(fonts.Stat, x, top, 22.5f, Theme.Pale, name);
                top += 22.5f;
            }

            top += 1;
            if (about is null)
            {
                pen.Stand(x, top + pen.Foot(fonts.Body, 21), words.Span);
                top += 21;
            }
            else
            {
                foreach (var part in about)
                {
                    pen.Write(fonts.Body, x, top, 21, words.Span[0].Ink, part);
                    top += 21;
                }
            }

            if (bar)
            {
                top += low ? 4 : 6;
                var (from, to) = (pen.At(x, top), pen.At(inner, top + 6));
                var draw = ImGui.GetWindowDrawList();
                draw.AddRectFilled(from, to, ImGui.GetColorU32(Theme.Border), 3 * Scale);
                draw.AddRectFilled(from, to with { X = from.X + Math.Max(6 * Scale, (to.X - from.X) * Math.Clamp(share, 0, 1)) }, ImGui.GetColorU32(Theme.Accent), 3 * Scale);
            }

            ImGui.Dummy(new Vector2(inner, tall) * Scale);
        });

        if (item is { } now)
        {
            var size = ImGui.GetItemRectSize();
            var after = ImGui.GetCursorScreenPos();
            ImGui.SetCursorScreenPos(start);
            var seen = run.CheapestSeen is { } cheapest ? $"The cheapest listing seen is {cheapest:N0} gil." : null;
            Prices(now.ItemId, size, !run.AtMerchant, seen);
            ImGui.SetCursorScreenPos(after);
        }
    }

    /// <summary>Lists what the run buys after this, stop by stop, as many as there's room for.</summary>
    private void DrawNext(ShoppingRun run)
    {
        var upcoming = run.Upcoming;
        if (upcoming.Count == 0)
        {
            return;
        }

        // What it spent stays in sight under them, and so does the link to the rest.
        const float Link = 38;
        var room = (ImGui.GetContentRegionAvail().Y / Scale) - (low ? 0 : PieceShape.Row);
        var market = run.MarketItemIds;
        var here = run.Now?.Where;
        var shown = 0;
        string? place = null;
        for (; shown < upcoming.Count; shown++)
        {
            var next = upcoming[shown];
            var tall = PieceShape.Row + (next.Where == place ? 0 : GroupTall);
            if (!everythingNext && shown > 0 && tall + (shown < upcoming.Count - 1 ? Link : 0) > room)
            {
                break;
            }

            room -= tall;
            if (next.Where != place)
            {
                var pieces = upcoming.Skip(shown).TakeWhile(u => u.Where == next.Where).Sum(u => u.Quantity);
                Group((place is null, next.Where == here) switch
                {
                    (true, true) => $"Also {At(next.Where)}",
                    (true, false) => $"Next, {At(next.Where)}",
                    _ => $"Then {At(next.Where)}",
                }, Pieces(pieces));
                place = next.Where;
            }

            Piece(next.ItemId, next.Name, $"×{next.Quantity}  {Sum(next.Cost, next.Currency)}", tip: $"Pays up to {next.Cap:N0} {next.Currency ?? "gil"}{(next.Quantity > 1 ? " each" : string.Empty)}.", market: market.Contains(next.ItemId));
        }

        if (shown < upcoming.Count || everythingNext)
        {
            EndRows();
            Gap(8);
            if (Widgets.LinkText(everythingNext ? "Show fewer" : $"{upcoming.Count - shown} more after these"))
            {
                everythingNext = !everythingNext;
            }

            Gap(Link - 8 - (ImGui.GetTextLineHeight() / Scale));
        }
    }

    /// <summary>Gets what the run spent, of what it set out to spend.</summary>
    private Lettering.Words[] SpentWords(ShoppingRun run)
    {
        var fonts = plugin.Fonts;
        List<Lettering.Words> words = [];
        if (run.Planned.Gil > 0 || run.PlannedCurrency.Count == 0)
        {
            words.Add(new(fonts.Strong, Theme.Text, $"{run.SpentThisRun:N0}"));
            words.Add(new(fonts.Note, Theme.Muted, $" of {Sum(run.Planned.Gil)}"));
        }

        // Poetics and scrips stand beside the gil (DalamudQA recheck of PR 58).
        foreach (var (currency, planned) in run.PlannedCurrency)
        {
            words.Add(new(fonts.Strong, Theme.Text, $"{(words.Count > 0 ? ", " : string.Empty)}{run.CurrencySpentThisRun.GetValueOrDefault(currency):N0}"));
            words.Add(new(fonts.Note, Theme.Muted, $" of {planned:N0} {currency}"));
        }

        return [.. words];
    }

    private void DrawSpent(ShoppingRun run, int? free, int left)
    {
        var fonts = plugin.Fonts;
        var pen = Pen();
        var width = Room;
        var tall = PieceShape.Row;
        Widgets.Rule(ImGui.GetCursorScreenPos(), width * Scale);
        rowOpen = false;
        var words = SpentWords(run);
        var foot = pen.Foot(fonts.Body, tall);
        pen.Stand(0, foot, words);
        if (free is { } slots)
        {
            var bags = $"{slots} bag slot{(slots == 1 ? string.Empty : "s")} free";
            if (pen.Width(words) + 16 + pen.Width(fonts.Note, bags) <= width)
            {
                pen.Stand(fonts.Note, width - pen.Width(fonts.Note, bags), foot, slots < left ? Theme.Attention : Theme.Muted, bags);
            }
        }

        ImGui.Dummy(new Vector2(width, tall) * Scale);
        if (ImGui.IsItemHovered())
        {
            var limit = run.SpendLimit is > 0 and < long.MaxValue ? $"This run may spend up to {run.SpendLimit:N0} gil." : null;
            var have = InventoryGil() is { } gil ? $"You have {gil:N0} gil." : null;
            Widgets.Tooltip(string.Join("\n", new[] { limit, have, left > 0 ? $"{Pieces(left)} to go. Furnishings take one bag slot each." : null }.Where(t => t is not null)));
        }
    }

    /// <summary>Lists what was bought or given up on so far, the last first.</summary>
    private void DrawBought(IReadOnlyList<ShoppingResult> results, Func<ShoppingResult, uint> itemOf, string note)
    {
        if (results.Count == 0)
        {
            return;
        }

        Group("So far", note);
        foreach (var line in results.Reverse())
        {
            var all = line.Bought >= line.Wanted;
            var paid = line.Spent > 0 ? $"{At(line.Where)} for {Sum(line.Spent, line.Currency)}" : At(line.Where);
            Piece(
                itemOf(line),
                line.Name,
                all ? $"{line.Bought} bought" : $"{line.Bought} of {line.Wanted}",
                all ? Theme.Good : Theme.Attention,
                all ? FontAwesomeIcon.Check : FontAwesomeIcon.Minus,
                [(Capital(paid), Theme.Muted), (Capital(line.Problem ?? string.Empty), Theme.Attention)]);
        }

        EndRows();
    }

    /// <summary>Says when the bags are too full for what's left, or null.</summary>
    private string? BagsNotice(int? free, int left)
    {
        if (free is not { } room || room >= left)
        {
            return null;
        }

        var retainers = plugin.Configuration.ShoppingUseRetainers;
        return room == 0
            ? retainers
                ? "Your bags are full. The run will take its purchases to your retainers before the next buy."
                : "Your bags are full. The run will stop at the next buy."
            : $"Only {room} free bag slot{(room == 1 ? string.Empty : "s")} for the {Pieces(left)} left. "
                + (retainers ? "The run will take its purchases to your retainers when the bags are full." : "The run will stop when the bags are full.");
    }

    /// <summary>
    /// Asks about each purchase whose outcome the run couldn't see (plan Phase 5). Nothing more is bought until every one
    /// is answered.
    /// </summary>
    private void DrawQuestions(ShoppingRun run, string then)
    {
        var fonts = plugin.Fonts;
        foreach (var entry in run.Unresolved.ToList())
        {
            var (side, padding) = low ? (42f, new Vector2(12, 9)) : (64f, new Vector2(18, 15));
            Card(padding, inner =>
            {
                var pen = Pen();
                var x = side + 14;
                Widgets.PiecePicture(IconOf(entry.ItemId), ImGui.GetCursorScreenPos(), side * Scale);
                var name = pen.Wrap(fonts.Body, $"{entry.Name} ×{entry.Quantity}, {Sum(entry.Price, entry.CurrencyName)}", inner - x);
                var tall = Math.Max(side, 28 + (name.Count * 21));
                var top = (tall - 28 - (name.Count * 21)) / 2;
                pen.Write(fonts.Heading, x, top, 26.4f, Theme.Pale, "Was this bought?");
                top += 28;
                foreach (var line in name)
                {
                    pen.Write(fonts.Body, x, top, 21, Theme.Text, line);
                    top += 21;
                }

                ImGui.Dummy(new Vector2(inner, tall) * Scale);
                Gap(low ? 7 : 10);
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + (inner * Scale));
                ImGui.TextColored(Theme.Muted, low ? $"You had {entry.CountBefore:N0} before: check your bags." : $"EstateKeeper sent the order{(run.Running ? string.Empty : $" {At(entry.Where)}")} but didn't see it arrive. You had {entry.CountBefore:N0} before: check your bags. {then}");
                ImGui.PopTextWrapPos();
                Gap(low ? 7 : 13);
                using var shape = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, frame.ButtonPad);
                var bought = Widgets.PrimaryButton($"Yes, it's in my bags##yes-{entry.Id}", default, FontAwesomeIcon.Check);
#if TEST_COMMANDS
                Qa.TestHook.Press("shopping-run.yes", ref bought);
#endif
                if (bought)
                {
                    run.Resolve(entry, true);
                }

                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip("Counts the pieces and their price as bought.");
                }

                var no = run.Running ? "No, buy it again" : "No, it isn't";
                ImGui.SameLine();
                if (ImGui.GetItemRectMax().X + (10 * Scale) + Widgets.ButtonWidth(no) > pen.At(inner, 0).X)
                {
                    ImGui.NewLine();
                    Gap(6);
                }

                bool missing;
                using (ImRaii.PushColor(ImGuiCol.Button, Theme.Background).Push(ImGuiCol.ButtonHovered, Theme.Surface2).Push(ImGuiCol.ButtonActive, Theme.Surface2))
                {
                    missing = Widgets.Button($"{no}##no-{entry.Id}");
                }

#if TEST_COMMANDS
                Qa.TestHook.Press("shopping-run.no", ref missing);
#endif
                if (missing)
                {
                    run.Resolve(entry, false);
                }

                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip(run.Running ? "It isn't in your bags. The run buys it again." : "It isn't in your bags. Nothing was paid for it.");
                }
            });
            Gap(low ? 0 : 12);
        }
    }

    /// <summary>
    /// A run that ended with a purchase in doubt, after a crash, a reload or Stop: the question first, then what the run
    /// is known to have bought.
    /// </summary>
    private void DrawCutOff(ShoppingRun run)
    {
        var open = run.Unresolved.Count;
        DrawHeader(open == 1 ? "One question" : $"{open} questions", "Your last run ended with a purchase in doubt", string.Empty, run.ProjectName);
        var done = run.Ledger?.Entries.Where(e => e.State == PurchaseState.Confirmed).ToList() ?? [];
        Rows(() =>
        {
            DrawQuestions(run, "A new run can't start until you answer.");
            if (done.Count > 0)
            {
                Group("Bought before that", Pieces(done.Sum(e => e.Got)));
                foreach (var entry in done.AsEnumerable().Reverse())
                {
                    Piece(entry.ItemId, entry.Name, $"×{entry.Got}  {Sum(entry.Paid, entry.CurrencyName)}", under: [(Capital(At(entry.Where)), Theme.Muted)]);
                }

                EndRows();
            }
        });
        var spent = done.Where(e => e.Currency == 0).Sum(e => e.Paid);
        frame.Foot(
            [new WindowFrame.Button("close", "Close", () => IsOpen = false)],
            [],
            new Lettering.Words(plugin.Fonts.Strong, Theme.Text, Paid(spent, done.Where(e => e.Currency != 0).GroupBy(e => e.CurrencyName ?? "currency").Select(g => (g.Key, g.Sum(e => e.Paid))))),
            new Lettering.Words(plugin.Fonts.Note, Theme.Muted, " spent"));
    }

    // What the run says it's doing, without the marks it puts between two parts of it.
    internal static string Plain(string? status) => (status ?? string.Empty).Replace("Paused · ", string.Empty, StringComparison.Ordinal).Replace(" · ", ", ", StringComparison.Ordinal);

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
