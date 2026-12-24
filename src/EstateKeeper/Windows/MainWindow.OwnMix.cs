using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>
/// What opens under the ways to use the entries, on House Hunt's Plan: the player's own mix plot by plot, this goal first
/// against the next one at once, and the odds calculator. The numbers of a mix last until the game closes. What the player
/// then uses is saved as who enters where.
/// </summary>
internal sealed partial class MainWindow
{
    // The plots with the best chance that the mix lists, besides those somebody is on.
    private const int MixRows = 8;

    // How many enter on each plot in the player's own mix, by goal.
    private readonly Dictionary<Guid, Dictionary<string, int>> ownMixes = [];
    private readonly HashSet<string> entryFolds = [];

    // Whether the mix has just been started, so it comes into view.
    private bool showMix;

    // This goal first against the next one at once, worked out again with the page.
    private (long At, StrategyOutcome? First, StrategyOutcome? Straight, long Later) nextGoalOdds = (long.MinValue, null, null, 0);

    private static string KeyOf(StrategyPlot plot) => HuntPlot.Of(plot.Plot).Key;

    /// <summary>What opens under the ways. Returns where the last one ends.</summary>
    private float DrawEntryFolds(Lettering pen, EntryView view, float x, float y, float width, DateTimeOffset now, LotteryState state)
    {
        if (view.Table is { Several: true, Plots.Count: > 0 } && view.Group?.Goal is { } mixing)
        {
            if (showMix)
            {
                showMix = false;
                ImGui.SetCursorScreenPos(pen.At(x, y));
                ImGui.SetScrollHereY(0.3f);
            }

            if (EntryFold(pen, "mix", "Pick the plots yourself", $"{Figure(view.Table.Plots.Count)} {(view.Table.Plots.Count == 1 ? "plot fits" : "plots fit")}", x, ref y))
            {
                y = DrawOwnMix(pen, view, mixing, x, y, width, now) + 10;
            }
        }

        if (view.Group?.Goal is { } goal && view.Table.Entrants.Count > 0 && plugin.Store.Data.Budgets.FirstOrDefault(g => g.Id == goal.NextGoalId && g is { IsHouse: true, IsActive: true }) is { } next)
        {
            if (EntryFold(pen, "next", "This goal first, or the next one at once", next.Name, x, ref y))
            {
                y = DrawNextGoalOdds(pen, view, goal, next, x, y, width, now) + 10;
            }
        }

        if (EntryFold(pen, "calculator", "Odds calculator", "For any number of entries", x, ref y))
        {
            y = DrawOddsCalculator(pen, view.Group?.Goal, x, y, width, now, state) + 10;
        }

        Widgets.Rule(pen.At(x, y), width * ImGuiHelpers.GlobalScale);
        y += 9;
        foreach (var line in pen.Wrap(plugin.Fonts.Note, "Nothing is entered for you: enter in game as usual, and EstateKeeper records it. When it looks for plots, your favourites count double and your backups half.", width))
        {
            pen.Write(plugin.Fonts.Note, x, y, 18.9f, Theme.Muted, line);
            y += 18.9f;
        }

        return y + 20;
    }

    private bool EntryFold(Lettering pen, string id, string title, string? summary, float x, ref float y)
    {
        var tall = Theme.Display switch { DisplayOption.Immersive => 40f, DisplayOption.Compact => 34f, _ => 30f };
        ImGui.SetCursorScreenPos(pen.At(x, y));
        var open = entryFolds.Contains(id);

        // In the smallest window the title matters more than what's beside it.
        var fits = summary is not null && pen.Width(plugin.Fonts.Medium, title) + 36 + pen.Width(plugin.Fonts.Note, summary) <= ImGui.GetContentRegionAvail().X / ImGuiHelpers.GlobalScale;
        var clicked = Widgets.FoldRow(id, title, fits ? summary : null, open, tall * ImGuiHelpers.GlobalScale);
#if TEST_COMMANDS
        Qa.TestHook.Press($"plan.fold.{id}", ref clicked, open ? "open" : null);
#endif
        if (clicked)
        {
            open = !open;
            if (!entryFolds.Remove(id))
            {
                entryFolds.Add(id);
            }
        }

        y += tall + (open ? 2 : 0);
        return open;
    }

    // The player's own numbers for a goal, on the plots there are, or null before they have started a mix.
    private Dictionary<StrategyPlot, int>? OwnNumbers(Guid goal, EntryTable table) => ownMixes.TryGetValue(goal, out var mix)
        ? table.Plots.Where(p => mix.ContainsKey(KeyOf(p))).ToDictionary(p => p, p => mix[KeyOf(p)])
        : null;

    /// <summary>Starts the player's own mix with the plan they have, or else the best there is.</summary>
    private void StartMix()
    {
        if (entryView is not { Group.Goal: { } goal } view)
        {
            return;
        }

        if (view.Base is { } plan)
        {
            ownMixes[goal.Id] = plan.Plots.ToDictionary(KeyOf, plan.EntriesOn);
        }

        entryFolds.Add("mix");
        showMix = true;
        huntAt = long.MinValue;
    }

    /// <summary>The plots, with a number for how many enter on each. Returns where it ends.</summary>
    private float DrawOwnMix(Lettering pen, EntryView view, Budget goal, float x, float y, float width, DateTimeOffset now)
    {
        var plan = view.Base ?? LotteryStrategy.Evaluate([], view.FreeCompany);
        var table = view.Table;

        // A plot stays where it is while its number changes: the best ones and those somebody is on, the best first.
        var order = table.Plots.Where(p => table.Entrants.Any(e => e.World.Equals(p.Plot.World, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(p => p.Others / Math.Max(0.01, p.Weight))
            .ThenBy(p => p.Plot.Price)
            .ThenBy(KeyOf, StringComparer.Ordinal)
            .ToList();
        var shown = order.Take(MixRows).Concat(plan.Plots).ToHashSet();
        var rows = new MixTable(plugin.Fonts, pen, x, width, view.Preview);
        y = rows.Headings(y);
        foreach (var plot in order.Where(shown.Contains))
        {
            y = DrawMixRow(pen, rows, view, plan, plot, goal, x, y, width, now);
        }

        Widgets.Rule(pen.At(x, y), width * ImGuiHelpers.GlobalScale);
        var form = new FormRows(pen, "plan.mix", x, y + 9, width);
        if (view.LeftOut.Count > 0)
        {
            form.Text($"Left out, for a must-have that's missing: {GoalWords.Listed(view.LeftOut)}.", null, Theme.Muted);
        }

        var own = view.Ways.FirstOrDefault(w => w.Own);
        if (ownMixes.ContainsKey(goal.Id))
        {
            var words = own?.Plan is not { Assignments.Count: > 0 } mine ? "Nobody is on a plot yet."
                : $"{(mine.Plots.Any(p => IsRoughGuess(p, view.Preview, now)) ? "About " : string.Empty)}{OddsFormat.Percent(mine.Win)} that one of these entries wins.";
            var usable = own is { Yours: false, SameAsYours: false, Plan.Assignments.Count: > 0 };
            if (form.Text(words, usable ? "Use this mix" : null))
            {
                UseWay(own!.Plan!, now);
            }

            if (form.Text(usable ? "Until you do, your characters keep their plots." : "Your characters are down for this.", "Start over", Theme.Muted))
            {
                ownMixes.Remove(goal.Id);
                huntAt = long.MinValue;
            }
        }

        var free = table.Entrants.Count - plan.Assignments.Count;
        if (table.Entrants.All(e => e.Entered is not null))
        {
            form.Text("Everyone has entered, so this is how it stays.", null, Theme.Muted);
        }
        else if (free == 0)
        {
            form.Text("Everyone has a plot. Lower one number to raise another.", null, Theme.Muted);
        }
        else
        {
            form.Text($"{(free == 1 ? "One entry isn't" : $"{Figure(free)} entries aren't")} on a plot yet.", null, Theme.Muted);
        }

        return form.Y;
    }

    /// <summary>One plot: where it is, its entries, how many of the player's go there, and their chance. Returns where it ends.</summary>
    private float DrawMixRow(Lettering pen, MixTable rows, EntryView view, StrategyOutcome plan, StrategyPlot plot, Budget goal, float x, float y, float width, DateTimeOffset now)
    {
        var live = plot.Plot;
        var there = plan.On(plot);
        var outlook = view.Preview ? null : OutlookOf(live, now);
        var close = view.Preview ? Figure((int)Math.Round(Math.Min(plot.Others, 9999)))
            : outlook is { Count.EntriesOpen: true, Projected: { } final } ? (final.Low == final.High ? Figure(final.Likely) : $"{Figure(final.Low)} to {Figure(final.High)}")
            : "–";
        var count = view.Preview || live.Entries is not { } entries ? null : Figure(entries);
        var tall = rows.Row(y, HousingInfo.ShortAddress(live.District, live.Ward, live.Plot), Gil.Short(live.Price), plot.Weight > 1, count, close, there.Count > 0 ? WayWords.Who(there) : "–", there.Count > 0);
        double? chance = there.Count > 0 ? plan.ChanceOn(plot) : null;
        var read = new HuntRead(string.Empty, [], HuntTone.Plain, chance, chance, chance is not null && IsRoughGuess(plot, view.Preview, now), null);
        DrawHuntChance(pen, plugin.Fonts.Strong, x + width, y, tall, read, HuntAlign.Right);
        if (OnRow(rows.At(0, y), rows.At(rows.StepperAt - 8, y + tall)))
        {
            Widgets.Tooltip($"{HousingInfo.Address(live.District, live.Ward, live.Plot)}, {live.World}. {live.Size}.{(plot.Weight > 1 ? " A favourite on your watchlist." : string.Empty)}"
                + (there.Count > 0 ? $"\n{WayWords.Who(there)} {(there.Count == 1 ? "enters" : "enter")} here." : string.Empty)
                + (count is not null && live.LastUpdated != default ? $"\nIts entries were observed {OddsFormat.Ago(now - live.LastUpdated)}." : string.Empty));
        }

        var number = there.Count;
        ImGui.SetCursorScreenPos(rows.At(rows.StepperAt, y + ((tall - 26) / 2)));
        var (least, most) = (there.Count(e => e.Entered is not null), there.Count + EntryWays.Room(view.Table.Entrants, plan, plot));
        var changed = Widgets.Stepper($"mix-{KeyOf(plot)}", ref number, least, most);
#if TEST_COMMANDS
        var typed = number;
        Qa.TestHook.Number($"plan.mix.{HousingInfo.ShortAddress(live.District, live.Ward, live.Plot)}", ref typed);
        changed |= typed != number;
        number = Math.Clamp(typed, least, Math.Max(least, most));
#endif
        if (changed)
        {
            var numbers = plan.Plots.ToDictionary(KeyOf, plan.EntriesOn);
            numbers[KeyOf(plot)] = number;
            ownMixes[goal.Id] = numbers;
            huntAt = long.MinValue;
        }

        return y + tall;
    }

    /// <summary>The chance of winning this goal's plot first, against going for the next goal's at once. Returns where it ends.</summary>
    private float DrawNextGoalOdds(Lettering pen, EntryView view, Budget goal, Budget next, float x, float y, float width, DateTimeOffset now)
    {
        if (nextGoalOdds.At != huntAt && huntFrom is { } from)
        {
            // What if nobody had entered or chosen a plot yet.
            List<StrategyEntrant> anew = [.. view.Table.Entrants.Select(e => e with { Entered = null, Chosen = null })];
            StrategyOutcome? Best(IReadOnlyList<StrategyPlot> plots, Budget wanted) => EntryWays.Compare(anew, plots, wanted.Buyer == BuyerType.FreeCompany)
                .Select(w => w.Plan).OfType<StrategyOutcome>().Where(p => p.Assignments.Count > 0).MaxBy(p => p.Win);
            List<StrategyPlot> larger = [];
            foreach (var plot in PlotsFitting(next, from, view.Preview, now).Where(p => !RuledOut(p.World, p.District, p.Ward, p.Plot)))
            {
                if (OthersOn(plot, view.Preview, now) is { } others)
                {
                    larger.Add(new StrategyPlot(plot, others, from.Weight(plot)));
                }
            }

            var smaller = Best(view.Table.Plots, goal);
            var back = GoalPathMath.Moves(next, goal) && smaller is not null ? GoalPathMath.RelocationCredit((long)smaller.Assignments.Average(a => a.Plot.Plot.Price)) : 0;
            var price = larger.Count > 0 ? larger.Select(p => p.Plot.Price).Order().ElementAt(larger.Count / 2) : next.GoalGil;
            nextGoalOdds = (huntAt, smaller, Best(larger, next), Math.Max(0, price - back));
        }

        var (_, first, straight, later) = nextGoalOdds;
        y = Line(y, $"{goal.Name} first", first, $", then about {Gil.Short(later)} for the next one");
        y = Line(y, $"{next.Name} at once", straight, string.Empty);
        if (first is { Win: > 0 } && straight is { Win: > 0 } && (first.Win / straight.Win is >= 1.1 or <= 0.9))
        {
            var (likelier, times) = first.Win > straight.Win ? (goal.Name, first.Win / straight.Win) : (next.Name, straight.Win / first.Win);
            var form = new FormRows(pen, "plan.next", x, y + 6, width);
            form.Text($"{likelier} is {times.ToString(times < 9.95 ? "0.#" : "0", CultureInfo.InvariantCulture)} times as likely.", null, Theme.Muted);
            y = form.Y;
        }

        return y;

        float Line(float top, string name, StrategyOutcome? plan, string after)
        {
            var fonts = plugin.Fonts;
            var left = DrawHuntChance(pen, fonts.Stat, x + width, top, 46, plan is null ? null : ReadPlan(plan, view.Preview, now), HuntAlign.Right) - 14;
            pen.Write(fonts.Strong, x, top + 3, 21, Theme.Text, pen.Fit(fonts.Strong, name, left - x));
            pen.Write(fonts.Note, x, top + 23.5f, 18.9f, Theme.Muted, pen.Fit(fonts.Note, plan is null ? "No plot for it takes entries now" : $"{Gil.Short(plan.Deposits)} in deposits{after}", left - x));
            return top + 46;
        }
    }

    /// <summary>The columns of the player's own mix, or two lines a row where they don't fit.</summary>
    private sealed class MixTable(Fonts fonts, Lettering pen, float x, float width, bool preview)
    {
        private const float Chance = 60, Stepper = 78;
        private readonly bool wide = width >= 600;
        private readonly bool names = width >= 720;

        // Where the entries now and at the close end, and where who enters starts.
        private const float Now = 330, Close = 420, Who = 540;

        /// <summary>Gets where the numbers to change start.</summary>
        public float StepperAt => wide ? names ? Who - 22 - Stepper : width - Chance - 14 - Stepper : width - Chance - Stepper;

        public Vector2 At(float left, float top) => pen.At(x + left, top);

        public float Headings(float y)
        {
            if (!wide)
            {
                return y;
            }

            const float Line = 24;
            void End(float at, string words) => pen.Right(fonts.Note, x + at, y, Line, Theme.Muted, words);
            pen.Write(fonts.Note, x, y, Line, Theme.Muted, "Plot");
            if (!preview)
            {
                End(Now, "Entries now");
            }

            End(Close, preview ? "Expected" : "At close");
            pen.Write(fonts.Note, x + StepperAt + 22, y, Line, Theme.Muted, "Yours");
            if (names)
            {
                pen.Write(fonts.Note, x + Who, y, Line, Theme.Muted, "Who enters");
            }

            End(width, "Chance");
            return y + Line;
        }

        /// <summary>Draws a row without its number and its chance, and returns its height.</summary>
        public float Row(float y, string address, string price, bool favourite, string? count, string close, string who, bool used)
        {
            var tall = (wide, Theme.Display) switch
            {
                (true, DisplayOption.Immersive) => 40f,
                (true, DisplayOption.Compact) => 35f,
                (true, _) => 31f,
                (false, DisplayOption.Immersive) => 50f,
                (false, DisplayOption.Compact) => 45f,
                _ => 42f,
            };
            var ink = used ? Theme.Text : Theme.Muted;
            var line = wide ? tall : 21;
            var top = wide ? y : y + ((tall - 40) / 2);
            Widgets.Rule(pen.At(x, y), width * ImGuiHelpers.GlobalScale);
            var end = pen.Write(fonts.Strong, x, top, line, ink, address);
            if (favourite)
            {
                pen.Icon(Dalamud.Interface.FontAwesomeIcon.Heart, end + 13, top + (line / 2), 11, Theme.Accent);
                end += 18;
            }

            pen.Write(fonts.Body, end + 10, top, line, Theme.Muted, price);
            if (!wide)
            {
                var words = count is null ? $"{close} expected" : close == "–" ? $"{count} entries" : $"{count} entries, {close} at close";
                pen.Write(fonts.Note, x, top + 20.5f, 18.9f, Theme.Muted, pen.Fit(fonts.Note, words, StepperAt - 10));
                return tall;
            }

            if (!preview)
            {
                pen.Right(fonts.Body, x + Now, y, tall, ink, count ?? "–");
            }

            pen.Right(fonts.Body, x + Close, y, tall, Theme.Muted, close);
            if (names)
            {
                pen.Write(fonts.Body, x + Who, y, tall, ink, pen.Fit(fonts.Body, who, width - Chance - Who));
            }

            return tall;
        }
    }
}
