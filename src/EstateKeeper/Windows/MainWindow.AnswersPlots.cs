using Dalamud.Interface;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>What Caretaker says about the plots for sale, the lottery, and the player's entries in it.</summary>
internal sealed partial class MainWindow
{
    private const long Million = 1_000_000;

    private static string RowKey(PlotSpot plot) => $"plot:{plot.Key.Replace('|', '/')}";

    private static string EntrantKey(ulong character) => $"hunt:{character}";

    private static GardenClock ClockNow(DateTimeOffset now) => new(now, TimeZoneInfo.Local);

    private static string AddressOf(PlotSpot plot) => HousingInfo.ShortAddress(plot.District, plot.Ward, plot.Plot);

    private static string NameOf(PlotSpot plot) => Speech.Name(AddressOf(plot), RowKey(plot));

    // As in the middle of a sentence: "the Mist", "the Goblet" or "Shirogane".
    private static string InWords(ResidentialDistrict district) =>
        district is ResidentialDistrict.Mist or ResidentialDistrict.Goblet or ResidentialDistrict.LavenderBeds ? $"the {HousingInfo.ShortName(district)}" : HousingInfo.ShortName(district);

    // The same as on the plot's row. With nobody in yet there is nothing to go by.
    private static double? ChanceOf(Opportunity? plot) => plot is null ? null : ExpectedChance(plot) ?? (plot.Plot.Entries > 0 ? plot.Outlook?.CurrentChance : null);

    // Once entries close.
    private static double? ExpectedChance(Opportunity plot) => plot.Outlook is { Count.EntriesOpen: true } outlook ? outlook.ProjectedChance : null;

    // What a question asks for, as the Plots page's own filter.
    private static PlotFilter FilterOf(Asked asked, bool entering) => new()
    {
        Districts = [.. asked.Districts],
        Sizes = [.. asked.Sizes],
        MaxPrice = asked.MaxPrice ?? 0,
        FewerThan = asked.FewerThan ?? 0,
        Buyer = asked.Company switch { true => BuyerFilter.FreeCompany, false => BuyerFilter.Personal, _ => BuyerFilter.Any },
        Cycle = asked.Next || !entering ? PlotCycle.Next : PlotCycle.This,
        Sort = asked.Cheapest ? PlotSort.Cheapest : asked.FewerThan is not null ? PlotSort.LowestCurrent : PlotSort.BestOdds,
    };

    private CaretakerReply PlotsAnswer(Asked asked, DateTimeOffset now)
    {
        if (PlotsWorld is not { } world)
        {
            return new("I don't know any plots yet, because you haven't chosen a world to watch.") { Main = new("Add a world", FontAwesomeIcon.Plus, plugin.OpenWorldSettings, "worlds") { Ends = true } };
        }

        if (plugin.Store.LiveWorld(world) is null)
        {
            return new($"The plots on {world} haven't arrived yet. Ask me again in a moment.") { Opens = () => ShowPage(MainTab.Plots), Chips = [Ask("Try again", asked.Text)] };
        }

        // Between two lotteries, what matters are the plots of the next one.
        var state = plugin.Store.Clock.StateAt(now);
        var filter = FilterOf(asked, state.Phase == LotteryPhase.Entry);
        var rows = PlotsFor(world, filter, now);
        var later = filter.Cycle == PlotCycle.Next;
        var opens = later ? $" Entries open {ClockNow(now).Spoken(state.Cycle.EndsAt)}." : string.Empty;
        void Show()
        {
            (plotsWatching, plotsComparing, openPlot, plotSearchText) = (false, false, null, string.Empty);
            plugin.Store.Data.PlotFilter.CopyFrom(filter);
            plugin.Store.Save();
            ShowPage(MainTab.Plots);
            openPlot = asked.Best || asked.Cheapest ? rows.FirstOrDefault().At is { World: not null } first ? first : null : null;
        }

        var kind = $"{SizesOf(filter)}{(filter.Buyer == BuyerFilter.FreeCompany ? "Free Company " : filter.Buyer == BuyerFilter.Personal ? "personal " : string.Empty)}";
        var where = $"{(filter.Districts.Count == 0 ? string.Empty : $" in {GoalWords.Listed([.. filter.Districts.Select(InWords)])}")}{(filter.MaxPrice > 0 ? $" for up to {MillionsOf(filter.MaxPrice)}" : string.Empty)}";
        if (rows.Count == 0)
        {
            var has = filter.FewerThan > 0 ? $" has {(filter.FewerThan == 1 ? "no entries" : $"fewer than {filter.FewerThan} entries")}" : later ? " is coming up for the next lottery" : " is for sale";
            return new($"No {kind}plot{where}{has} on {world} at the moment.")
            {
                Opens = Show,
                Chips = [.. Wider(asked).Where(w => PlotsFor(world, FilterOf(w.Asked, !later), now).Count > 0).Take(1).Select(w => Ask(w.Words, w.Question)), Ask("Tell me when one opens", $"tell me when a {kind}plot{where} opens", FontAwesomeIcon.Bell)],
            };
        }

        if (asked is { ByDistrict: true, Districts.Count: 0 })
        {
            var places = rows.GroupBy(r => r.At.District).OrderByDescending(g => g.Count()).ToList();
            return new($"{HeaderWords.Capital(InWords(places[0].Key))} has the most: {SpelledCount(places[0].Count(), $"{kind}plot")}{(later ? " in the next lottery" : string.Empty)}. {(places.Count > 1 ? $"{HeaderWords.Capital(InWords(places[^1].Key))} has the fewest." : "The other districts have none.")}{opens}")
            {
                Opens = Show,
                Rows = [.. places.Select(g => new CaretakerRow(HousingInfo.ShortName(g.Key), FontAwesomeIcon.MapMarkerAlt)
                {
                    Note = $"The best chance is {(g.Max(r => ChanceOf(r.Offer)) is { } top ? OddsFormat.Percent(top) : "unknown")}",
                    Value = HeaderWords.Counted(g.Count(), "plot"),
                    Run = () => plugin.Caretaker.Ask($"show me {kind}plots in {HousingInfo.ShortName(g.Key)}"),
                })],
                Chips = [Ask("Which plot has the best odds?"), Ask("What's the cheapest plot?")],
            };
        }

        var best = rows[0];
        var uncounted = filter.FewerThan == 0 ? 0 : PlotsFor(world, FilterOf(asked with { FewerThan = null }, !later), now).Count(r => r.Live?.Entries is null);
        var missing = uncounted > 0 ? $" {HeaderWords.Capital(SpelledCount(uncounted, "plot"))} {(uncounted == 1 ? "has" : "have")} no count yet, so {(uncounted == 1 ? "it isn't" : "they aren't")} in the list." : string.Empty;
        var count = Speech.Name($"{HeaderWords.Capital(HeaderWords.Spelled(rows.Count))} {kind}plot{(rows.Count == 1 ? string.Empty : "s")}", [.. rows.Take(AnswerLines).Select(r => RowKey(r.At))]);
        var single = rows.Count == 1;
        string words;
        if (asked.Best && ChanceOf(best.Offer) is { } chance)
        {
            var tied = rows.TakeWhile(r => ChanceOf(r.Offer) is { } same && OddsFormat.Percent(same) == OddsFormat.Percent(chance)).Count() - 1;
            words = $"Your best chance{(kind.Length + where.Length > 0 ? $" for a {kind}plot{where}" : string.Empty)} is at {NameOf(best.At)}: about *{OddsFormat.Percent(chance)}*{(best.Live?.Entries is { } others ? $", with {(others == 0 ? "nobody else in" : EntriesText(others))} so far" : string.Empty)}.{(tied > 0 ? $" {HeaderWords.Capital(HeaderWords.Spelled(tied))} other{(tied == 1 ? " is" : "s are")} just as good." : string.Empty)}";
        }
        else if (asked.Cheapest)
        {
            words = $"The cheapest {kind}plot{where} is {NameOf(best.At)}, for *{MillionsOf(best.Price)}*{(best.Live?.Entries is { } others ? $". It has {EntriesText(others)} so far" : string.Empty)}.";
        }
        else if (filter.FewerThan > 0)
        {
            words = $"{count}{where} {(single ? "has" : "have")} {(filter.FewerThan == 1 ? "no entries yet" : $"fewer than {filter.FewerThan} entries")}.{(rows.Count > 1 && filter.FewerThan > 1 ? " Those with the fewest come first." : string.Empty)}{missing}";
        }
        else
        {
            var bySize = rows.GroupBy(r => r.Size).OrderBy(g => g.Key).ToList();
            var sizes = asked.Sizes.Count == 1 || single ? string.Empty : bySize.Count == 1 ? $", all of them {bySize[0].Key.ToString().ToLowerInvariant()}"
                : $": {GoalWords.Listed([.. bySize.Select(g => $"{HeaderWords.Spelled(g.Count())} {g.Key.ToString().ToLowerInvariant()}")])}";
            words = $"{count}{where} {(later ? "should be in the next lottery" : single ? "is open for entries" : "are open for entries")} on {world}{sizes}.{(ChanceOf(best.Offer) is { } top && !later && rows.Count > 1 ? $" The best chance is at {NameOf(best.At)}, about {OddsFormat.Percent(top)}." : string.Empty)}";
        }

        var one = asked.Best || asked.Cheapest || rows.Count == 1;
        return new(words + opens)
        {
            Glad = true,
            Opens = Show,
            Rows = rows.Count == 1 ? [] : [.. rows.Take(AnswerLines).Select(r => RowOf(r, asked.Cheapest))],
            Main = one ? TravelTo(new TravelPlace(best.At.World, best.At.District, best.At.Ward, best.At.Plot), "the plot") : null,
            Chips = one ? [Ask("Watch this plot"), Ask("What are my chances?", $"what are the chances for ward {best.At.Ward} plot {best.At.Plot} in {HousingInfo.ShortName(best.At.District)}")] : [.. Narrower(asked, rows, now, !later).Take(3)],
        };
    }

    private static string SizesOf(PlotFilter filter) => filter.Sizes.Count == 0 ? string.Empty : GoalWords.Listed([.. filter.Sizes.Order().Select(s => s.ToString().ToLowerInvariant())]).Replace(" and ", filter.Sizes.Count > 1 ? " or " : " and ", StringComparison.Ordinal) + " ";

    // "4 million gil", "3.5 million gil" or "950,000 gil".
    private static string MillionsOf(long gil) => gil >= Million ? $"{((double)gil / Million).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} million gil" : InGil(gil);

    // The plots of a filter, in its order, without those that nobody can buy or that were ruled out.
    private List<PlotLine> PlotsFor(string world, PlotFilter filter, DateTimeOffset now) =>
    [
        .. Opportunities.Order(OpportunitiesOf(world, now).Where(o => o.Eligibility.Status != EligibilityStatus.Ineligible && filter.MatchesBrowse(o.Plot, plugin.Store.Clock, now)), filter.Sort)
            .OrderBy(o => RuledOut(o.Plot.World, o.Plot.District, o.Plot.Ward, o.Plot.Plot) || IsUnsure(o) ? 1 : 0)
            .Select(o => new PlotLine(PlotSpot.Of(o.Plot), o, null)),
    ];

    private CaretakerRow RowOf(PlotLine plot, bool price = false) => new(AddressOf(plot.At), FontAwesomeIcon.MapMarkerAlt)
    {
        Note = $"{plot.Size}, {(price ? CountOf(plot) : MillionsOf(plot.Price))}{(ChanceOf(plot.Offer) is { } chance ? $", {OddsFormat.Percent(chance)} chance" : string.Empty)}",
        Value = price ? MillionsOf(plot.Price) : CountOf(plot),
        Keys = [RowKey(plot.At)],
        Run = () => ShowPlot(plot.At),
    };

    private static string CountOf(PlotLine plot) => plot.Live?.Entries is { } entries ? EntriesText(entries) : "no count";

    private void ShowPlot(PlotSpot plot) => Navigate(NavTarget.Plot(plot.World, plot.District, plot.Ward, plot.Plot));

    // What makes a list shorter without emptying it.
    private IEnumerable<CaretakerButton> Narrower(Asked asked, List<PlotLine> rows, DateTimeOffset now, bool entering)
    {
        var world = PlotsWorld!;
        bool Helps(Asked other) => PlotsFor(world, FilterOf(other, entering), now).Count is var left and > 0 && left < rows.Count;
        if (asked.Sizes.Count == 0 && Helps(asked with { Sizes = [PlotSize.Medium, PlotSize.Large] }))
        {
            yield return Ask("Only medium and large");
        }

        if (asked.MaxPrice is null && Array.Find([4, 10, 20], m => Helps(asked with { MaxPrice = m * Million })) is > 0 and var most)
        {
            yield return Ask($"Under {most} million");
        }

        // The district with the most of them.
        if (asked.Districts.Count == 0 && rows.GroupBy(r => r.At.District).OrderByDescending(g => g.Count()).First().Key is var district && Helps(asked with { Districts = [district] }))
        {
            yield return Ask($"In {InWords(district)}");
        }

        if (asked.FewerThan is null && Array.Find([3, 5, 10], m => Helps(asked with { FewerThan = m })) is > 0 and var few)
        {
            yield return Ask($"Fewer than {few} entries");
        }

        if (asked.Company is null && Helps(asked with { Company = true }))
        {
            yield return Ask("For a Free Company");
        }
    }

    // What to leave out of a question that finds nothing.
    private static IEnumerable<(Asked Asked, string Words, string Question)> Wider(Asked asked)
    {
        var sizes = asked.Sizes.Count > 0 ? $"{asked.Sizes[0].ToString().ToLowerInvariant()} " : string.Empty;
        if (asked.FewerThan is not null)
        {
            yield return (asked with { FewerThan = null }, "With any number of entries", $"show me {sizes}plots");
        }

        if (asked.Districts.Count > 0)
        {
            yield return (asked with { Districts = [], FewerThan = null, MaxPrice = null }, "In any district", $"show me {sizes}plots");
        }

        yield return (asked with { Districts = [], FewerThan = null, MaxPrice = null, Sizes = [], Company = null }, "Show all plots", "show me all plots");
    }

    // The plot a question names, or the one that's open, or the one spoken of last.
    private PlotSpot? PlotAsked(Asked asked)
    {
        if (asked is not { Ward: { } ward, PlotNumber: { } number })
        {
            return openPlot ?? (page == MainTab.Plots && PlotsWorld is not null ? ListPlots(DateTimeOffset.UtcNow).Rows.Select(r => (PlotSpot?)r.At).FirstOrDefault() : null);
        }

        var world = PlotsWorld ?? plugin.Store.Characters.All.Select(c => c.HomeWorldName).FirstOrDefault(w => w.Length > 0) ?? string.Empty;
        var places = asked.Districts.Count > 0 ? asked.Districts : AllDistricts;
        var spots = places.Select(d => new PlotSpot(world, d, ward, number)).ToList();
        return spots.Select(s => (PlotSpot?)s).FirstOrDefault(s => plugin.Store.FindLive(s!.Value.World, s.Value.District, ward, number) is not null) ?? (asked.Districts.Count > 0 ? spots[0] : null);
    }

    private CaretakerReply PlotAnswer(Asked asked, DateTimeOffset now)
    {
        if (PlotAsked(asked) is not { } plot)
        {
            return asked.PlotNumber is null
                ? new("Which plot do you mean? Open one, or tell me its address, such as \"Goblet, ward 5, plot 30\".") { Opens = () => ShowPage(MainTab.Plots), Unsure = true, Looks = false }
                : new($"No plot {asked.PlotNumber} in ward {asked.Ward} is for sale{(PlotsWorld is { } here ? $" on {here}" : string.Empty)} at the moment.") { Opens = () => ShowPage(MainTab.Plots), Chips = [Ask("Which plot has the best odds?")] };
        }

        return PlotAnswer(plot, now);
    }

    private CaretakerReply PlotAnswer(PlotSpot plot, DateTimeOffset now)
    {
        var watched = WatchedAt(plot);
        if (plugin.Store.FindLive(plot.World, plot.District, plot.Ward, plot.Plot) is not { } live)
        {
            return new($"{Speech.Name(AddressOf(plot))} isn't for sale at the moment.{(watched is null ? string.Empty : " You're watching it, so I'll tell you when it is.")}")
            {
                Chips = [watched is null ? Ask("Tell me when it is", $"watch ward {plot.Ward} plot {plot.Plot} in {HousingInfo.ShortName(plot.District)}", FontAwesomeIcon.Star) : Ask("What am I watching?"), Ask("Which plot has the best odds?")],
            };
        }

        var offer = OpportunitiesOf(plot.World, now).FirstOrDefault(o => PlotSpot.Of(o.Plot).Is(plot));
        var status = plugin.Store.Status(live, now);
        var state = plugin.Store.Clock.StateAt(now);
        var entering = status.InCurrentLottery && state.Phase == LotteryPhase.Entry;
        var buyers = live is { AllowsPersonal: true, AllowsFreeCompany: true } ? string.Empty : live.AllowsFreeCompany ? " for a Free Company" : " for a player of their own";
        var chance = ChanceOf(offer);
        var stands = !entering ? $" It should be in the next lottery, {ClockNow(now).Spoken(state.Phase == LotteryPhase.Entry ? state.Cycle.EndsAt : state.PhaseEndsAt)}."
            : live.Entries is null ? " Nobody has counted its entries yet."
            : live.Entries == 0 ? " Nobody has entered yet, so you'd be the only one so far."
            : $" It has *{EntriesText(live.Entries)}* so far{(chance is { } p ? $", and your chance is about *{OddsFormat.Percent(p)}*" : string.Empty)}.";
        var cannot = offer?.Eligibility.Status == EligibilityStatus.Ineligible ? " None of your characters can buy it, though." : string.Empty;
        List<CaretakerRow> rows = [];
        if (offer?.Outlook?.Projected is { } final && entering)
        {
            rows.Add(new("Expected at close", FontAwesomeIcon.ChartLine) { Value = final.Low == final.High ? $"{final.Likely} entries" : $"{final.Low} to {final.High} entries", Tone = Tone.Plain });
        }

        if (entering)
        {
            rows.Add(new("Entries close", FontAwesomeIcon.Clock) { Value = ClockNow(now).Brief(state.PhaseEndsAt) });
        }

        // Where the numbers come from is worth a question only where there are some.
        CaretakerButton[] why = entering && live.Entries > 0 ? [Ask("Why?", $"why do you expect that for ward {plot.Ward} plot {plot.Plot} in {HousingInfo.ShortName(plot.District)}")] : [];
        return new($"{NameOf(plot)} is a {live.Size.ToString().ToLowerInvariant()} plot{buyers}, for *{MillionsOf(live.Price)}*.{stands}{cannot}")
        {
            Opens = () => ShowPlot(plot),
            Rows = rows,
            Main = TravelTo(new TravelPlace(plot.World, plot.District, plot.Ward, plot.Plot), "the plot"),
            Chips = [watched is null ? Ask("Watch this plot", $"watch ward {plot.Ward} plot {plot.Plot} in {HousingInfo.ShortName(plot.District)}", FontAwesomeIcon.Star) : Ask("What am I watching?"), Ask("Which plot has the best odds?"), .. why],
        };
    }

    private CaretakerReply DatesAnswer(DateTimeOffset now)
    {
        var clock = ClockNow(now);
        var state = plugin.Store.Clock.StateAt(now);
        var (entry, end) = (state.Phase == LotteryPhase.Entry, state.PhaseEndsAt);
        return new(entry
            ? $"Entries are open, and close *{clock.Spoken(end)}*. Then the results are out, until {Lead(clock.Spoken(state.Cycle.EndsAt))}."
            : $"The results are out until *{Lead(clock.Spoken(end))}*. You can enter again from then on, for five days.")
        {
            Opens = () => ShowPage(MainTab.Schedule),
            Rows =
            [
                new(entry ? "Entries close" : "Next lottery opens", FontAwesomeIcon.CalendarAlt) { Value = LeftOf(end - now) },
                new(entry ? "Next lottery opens" : "Its entries close", FontAwesomeIcon.CalendarAlt) { Value = clock.Date(entry ? state.Cycle.EndsAt : plugin.Store.Clock.CycleAt(end.AddMinutes(1)).ResultsStartAt) },
            ],
            Chips = [Ask("Remind me", entry ? "remind me before entries close" : "remind me when the lottery opens", FontAwesomeIcon.Bell), entry ? Ask("What did I enter?") : Ask("Did I win?")],
        };
    }

    // "Until on Friday" is "until Friday".
    private static string Lead(string spoken) => spoken.StartsWith("on ", StringComparison.Ordinal) ? spoken[3..] : spoken;

    // "In 2 days", "in 5 hours" or "in 20 minutes".
    private static string LeftOf(TimeSpan left) =>
        left.TotalDays >= 2 ? $"in {(int)Math.Round(left.TotalDays)} days" : left.TotalHours >= 2 ? $"in {(int)Math.Round(left.TotalHours)} hours" : $"in {Math.Max(1, (int)left.TotalMinutes)} minutes";

    private CaretakerReply EntriesAnswer(DateTimeOffset now)
    {
        var state = plugin.Store.Clock.StateAt(now);
        WorkOutHunt(state, now);
        var rows = hunt.Rows.Where(r => r.Entry is not null || state.Phase == LotteryPhase.Entry).ToList();
        void Show() => ShowPage(MainTab.Overview);
        List<CaretakerRow> Lines(IEnumerable<HuntRow> all) => [.. all.Take(AnswerLines).Select(r => new CaretakerRow(r.Name, FontAwesomeIcon.User)
        {
            Note = r.Plot is { } p ? r.Suggested ? "no plot chosen yet" : HousingInfo.ShortAddress(p.District, p.Ward, p.Number) : HuntWords.NoPlot(r, forGoal: false),
            Value = HeaderWords.Capital(HuntWords.Status(r).Brief),
            Tone = HuntWords.Status(r).Tone,
            Keys = [EntrantKey(r.CharacterId)],
        })];
        string Who(HuntRow row) => Speech.Name(row.First, EntrantKey(row.CharacterId));
        string There(HuntRow row) => row.Plot is { } p ? Speech.Name(HousingInfo.ShortAddress(p.District, p.Ward, p.Number)) : "a plot";
        CaretakerButton? Go(HuntRow row) => row.Entry is { } entry && Trip.For(entry) is { } trip && trip.Suits(LoggedInCharacter) ? TravelTo(trip.Place, "the placard") : null;

        if (rows.FirstOrDefault(r => r.Step == HuntStep.Won) is { } won)
        {
            return new($"Yes! {Who(won)} won {There(won)}! {(won.DueAt is { } due ? $"Claim it at the placard {ClockNow(now).SpokenBy(due)}." : "Claim it at the placard.")}") { Glad = true, Opens = Show, Rows = rows.Count > 1 ? Lines(rows) : [], Main = Go(won), Chips = [Ask("What happens if I don't claim it?", "what happens if i don't claim my plot")] };
        }

        if (state.Phase == LotteryPhase.Results && rows.FirstOrDefault(r => r.Step == HuntStep.ToCheck) is { } check)
        {
            return new($"The results are out, but I can only see yours at the placard. Go to {There(check)} with {Who(check)}, and I'll read it for you.") { Opens = Show, Rows = rows.Count > 1 ? Lines(rows) : [], Main = Go(check), Chips = [Ask("When does the lottery end?")] };
        }

        if (rows.Count == 0)
        {
            return new(plugin.Store.Entries.All.Count > 0 ? "You have no entry in this lottery." : "I haven't seen an entry of yours yet. When you enter at a placard, I'll note it down by myself.") { Opens = Show, Chips = [Ask("Which plot has the best odds?"), Ask("When does the lottery end?")] };
        }

        if (rows.FirstOrDefault(r => r.Step == HuntStep.NotWon) is { } lost)
        {
            return new($"Not this time, I'm sorry. {Who(lost)} can collect the {MillionsOf(lost.Entry?.Deposit ?? 0)} back at {There(lost)}.") { Opens = Show, Rows = rows.Count > 1 ? Lines(rows) : [], Main = Go(lost), Chips = [Ask("When is the next lottery?")] };
        }

        var inside = rows.Where(r => r.Step == HuntStep.Entered).ToList();
        var draw = state.Phase == LotteryPhase.Entry ? $" The results are out {ClockNow(now).Spoken(state.PhaseEndsAt)}." : string.Empty;
        return new(inside.Count switch
        {
            0 => $"Nobody has entered yet. Entries close {ClockNow(now).Spoken(state.PhaseEndsAt)}.",
            1 => $"{Who(inside[0])} has entered for {There(inside[0])}.{(rows.Count == 1 ? string.Empty : rows.Count == 2 ? $" {Who(rows.First(r => r != inside[0]))} hasn't entered yet." : " The others haven't entered yet.")}{draw}",
            _ when inside.Count == rows.Count => $"All {HeaderWords.Spelled(rows.Count)} of your characters have entered.{draw}",
            _ => $"{HeaderWords.Capital(HeaderWords.Spelled(inside.Count))} of your {HeaderWords.Spelled(rows.Count)} characters have entered.{draw}",
        })
        {
            Opens = Show,
            Rows = Lines(rows),
            Chips = inside.Count > 0 ? [Ask("What are my chances?"), Ask("When are the results?")] : [Ask("Which plot has the best odds?"), Ask("How do I enter the lottery?")],
        };
    }

    private CaretakerReply ChancesAnswer(Asked asked, DateTimeOffset now)
    {
        // "What's my chance with 12 entries?", which are those of the others.
        if ((asked.Count ?? asked.FewerThan - 1) is { } others and >= 0 && asked.PlotNumber is null)
        {
            return new(others == 0 ? "Without any other entry, the plot is *yours*, if you enter and claim it."
                : $"With {EntriesText(others)} and yours, it's *1 in {others + 1}*, so about *{OddsFormat.Percent(1.0 / (others + 1))}*. Every entry has the same chance.") { Chips = [Ask("Which plot has the best odds?")] };
        }

        if (asked.PlotNumber is not null || (asked.This && openPlot is not null))
        {
            return PlotAnswer(asked, now);
        }

        var state = plugin.Store.Clock.StateAt(now);
        WorkOutHunt(state, now);
        if (state.Phase == LotteryPhase.Results)
        {
            return new($"This lottery has been drawn, and its results are out until {Lead(ClockNow(now).Spoken(state.PhaseEndsAt))}. Your chances in the next one show as soon as entries open.") { Chips = [Ask("Did I win?"), Ask("Which plots come next?", "show me the plots of the next lottery")] };
        }

        var known = hunt.Rows.Where(r => r is { Suggested: false, Step: HuntStep.ToEnter or HuntStep.Entered, Plot: not null } && huntReads.GetValueOrDefault(r.CharacterId)?.Chance is not null).Select(r => (Row: r, Read: huntReads[r.CharacterId])).ToList();
        if (known.Count == 0)
        {
            return PlotsAnswer(asked with { Best = true }, now);
        }

        var together = 1 - known.Aggregate(1.0, (none, k) => none * (1 - k.Read.Chance!.Value));
        var first = known[0];
        string There(HuntRow row) => HousingInfo.ShortAddress(row.Plot!.District, row.Plot.Ward, row.Plot.Number);
        return new(known.Count == 1
            ? $"{Speech.Name(first.Row.First, EntrantKey(first.Row.CharacterId))} has a chance of about *{OddsFormat.Percent(first.Read.Chance!.Value)}* for {Speech.Name(There(first.Row))}, with {first.Read.Count} so far.{(first.Read.Rough ? " That's a rough guess, because there's little data on it." : string.Empty)}"
            : known.Select(k => k.Row.Plot!.Key).Distinct().Count() == known.Count ? $"With your {HeaderWords.Spelled(known.Count)} characters together, the chance to win at least one plot is about *{OddsFormat.Percent(together)}*."
            : $"Your {HeaderWords.Spelled(known.Count)} characters each have a chance of their own. On the same plot they share it.")
        {
            Opens = () => ShowPage(MainTab.Overview),
            Rows = known.Count == 1 ? [] : [.. known.Take(AnswerLines).Select(k => new CaretakerRow(k.Row.Name, FontAwesomeIcon.User) { Note = $"{There(k.Row)}, {k.Read.Count}", Value = OddsFormat.Percent(k.Read.Chance!.Value), Keys = [EntrantKey(k.Row.CharacterId)] })],
            Chips = [Ask("Why?", "why are my chances like that"), Ask("Which plot has the best odds?"), Ask("When are the results?")],
        };
    }

    private CaretakerReply WatchedAnswer(DateTimeOffset now)
    {
        var state = plugin.Store.Clock.StateAt(now);
        WorkOutHunt(state, now);
        var all = WatchedNow(now);
        void Show()
        {
            (plotsWatching, plotsComparing, openPlot, plotSearchText) = (true, false, null, string.Empty);
            Navigate(NavTarget.Open(MainTab.Plots));
            plotsWatching = true;
        }

        if (all.Count == 0)
        {
            return new("You don't watch any plots yet. Click the star of a plot, and I'll tell you when something happens to it.") { Opens = () => ShowPage(MainTab.Plots), Chips = [Ask("Which plot has the best odds?")] };
        }

        var sale = all.Count(w => w.Read is not null);
        var best = all.Where(w => w.Read?.Chance is not null).MaxBy(w => w.Read!.Chance);
        return new($"You watch {Speech.Name(SpelledCount(all.Count, "plot"), [.. all.Take(AnswerLines).Select(w => RowKey(PlotSpot.Of(w.Plot)))])}{(sale == all.Count ? all.Count == 1 ? ", and it's for sale" : ", and all of them are for sale" : sale == 0 ? $", and {(all.Count == 1 ? "it isn't" : "none of them is")} for sale at the moment" : $", and {HeaderWords.Spelled(sale)} of them {(sale == 1 ? "is" : "are")} for sale")}.{(best is not null && sale > 1 ? $" The best chance is at {NameOf(PlotSpot.Of(best.Plot))}, about {OddsFormat.Percent(best.Read!.Chance!.Value)}." : string.Empty)}")
        {
            Opens = Show,
            Rows = [.. all.OrderByDescending(w => w.Read is not null).Take(AnswerLines).Select(w => new CaretakerRow(AddressOf(PlotSpot.Of(w.Plot)), FontAwesomeIcon.Star)
            {
                Note = w.Size + w.Note,
                Value = w.Read?.Chance is { } chance ? OddsFormat.Percent(chance) : null,
                Keys = [RowKey(PlotSpot.Of(w.Plot))],
                Run = () => ShowPlot(PlotSpot.Of(w.Plot)),
            })],
            Chips = [Ask("When does the lottery end?")],
        };
    }
}
