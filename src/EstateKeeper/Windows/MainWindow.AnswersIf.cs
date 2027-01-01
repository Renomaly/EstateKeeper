using System.Globalization;
using System.Text.RegularExpressions;
using Dalamud.Interface;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>
/// What Caretaker says to "What if?" (Renomaly, 2026-12-27: "All of them!"): how the odds, the gil or the dates would change,
/// held against how they are now. It only works it out, and changes nothing.
/// </summary>
internal sealed partial class MainWindow
{
    // A plan is played through many times for each choice.
    private const float PlanPatience = 40;

    private CaretakerReply IfAnswer(Asked asked, DateTimeOffset now) => asked.If switch
    {
        { Kind: SupposedKind.MoreEntries or SupposedKind.EntriesInAll } what => IfEntries(asked, what, now),
        { Kind: SupposedKind.Characters } what => IfCharacters(asked, what, now),
        { Kind: SupposedKind.OtherPlot } => IfOtherPlot(asked, now),
        { Kind: SupposedKind.Fertilise } what => IfFertilised(asked, what),
        { Kind: SupposedKind.Away } what => IfAway(asked, what, now),
        { Kind: SupposedKind.NoWater } => GardenAnswer(() => IfNoWater(asked)),
        { Kind: SupposedKind.Craft } what => IfCrafted(asked, what),
        { Kind: SupposedKind.BuyInstead } => IfBought(asked),
        { Kind: SupposedKind.Save } what => IfSaved(asked, what, now),
        _ => new("What would you like to try out?") { Looks = false },
    };

    /// <summary>Gets a plot that takes entries with the others' entries now, or null when a question about its odds has no answer.</summary>
    private (PlotSpot At, Opportunity Offer, int Others, int Mine)? OddsWondered(Asked asked, DateTimeOffset now)
    {
        if (PlotWondered(asked with { About = AskTopic.Chances }, now) is not { } plot || plugin.Store.FindLive(plot.World, plot.District, plot.Ward, plot.Plot) is not { } live
            || plugin.Store.Clock.StateAt(now).Phase != LotteryPhase.Entry || !plugin.Store.Status(live, now).InCurrentLottery)
        {
            return null;
        }

        return OpportunitiesOf(plot.World, now).FirstOrDefault(o => PlotSpot.Of(o.Plot).Is(plot)) is { Outlook: { OthersNow: { } others } outlook } offer ? (plot, offer, others, outlook.OddsEntries) : null;
    }

    private CaretakerReply IfEntries(Asked asked, Supposed what, DateTimeOffset now)
    {
        if (OddsWondered(asked, now) is not var (plot, offer, others, mine))
        {
            // Without a plot it's only arithmetic.
            return ChancesAnswer(asked with { Count = what.Number ?? 10, PlotNumber = null, This = false }, now);
        }

        var outlook = offer.Outlook!;
        double With(int more) => LotteryOdds.Chance(others + more, mine);
        CaretakerRow Row(string title, int more) => new(title, FontAwesomeIcon.Users) { Note = HeaderWords.Counted(others + more, "other"), Value = OddsFormat.Percent(With(more)) };
        var added = what switch
        {
            { Kind: SupposedKind.EntriesInAll, Number: { } all } => Math.Max(0, all - (outlook.Hypothetical ? 0 : mine)) - others,
            { Number: { } number } => number,
            _ => 5,
        };
        var name = NameOf(plot);
        var before = OddsFormat.Percent(With(0));
        List<CaretakerRow> rows = [Row("As it is now", 0)];
        if (added != 0)
        {
            rows.Add(Row(what.Kind == SupposedKind.EntriesInAll ? "With that many" : $"With {Whole(added)} more", added));
        }

        if (what.Number is null)
        {
            rows.Add(Row("With 10 more", 10));
        }

        var expects = outlook.OthersAtClose is { } final ? $"{(final.Low == final.High ? string.Empty : $"{final.Low} to ")}{HeaderWords.Counted(final.High, "other")}" : null;
        if (expects is not null && outlook.ProjectedChance is { } likely)
        {
            rows.Add(new("What I expect", FontAwesomeIcon.ChartLine) { Note = $"{expects} by the close", Value = OddsFormat.Percent(likely) });
        }

        var words = added == 0
            ? others == 0 ? $"Then {name} is yours, if you enter and claim it. Nobody else has entered so far." : $"Then your chance for {name} stays at *{before}*.{(expects is null ? string.Empty : " People often enter late, though.")}"
            : what.Number is null ? $"Each one more takes a little of your chance for {name}, and less each time."
            : others + added < 0 ? $"{name} has {EntriesText(others)} already, and that only goes up."
            : $"Then your chance for {name} goes from today's {before} to *{OddsFormat.Percent(With(added))}*.";
        return new(words) { Opens = () => ShowPlot(plot), Rows = rows, Chips = [Ask("Why do you expect that?", $"why do you expect that for ward {plot.Ward} plot {plot.Plot} in {HousingInfo.ShortName(plot.District)}"), Ask("Which plot has the best odds?")] };
    }

    private CaretakerReply IfCharacters(Asked asked, Supposed what, DateTimeOffset now)
    {
        var found = OddsWondered(asked, now);
        var count = Math.Clamp(what.Number ?? (what.All ? plugin.Store.Characters.All.Count(c => found is null || c.HomeWorldName.Equals(found.Value.At.World, StringComparison.OrdinalIgnoreCase)) : 2), 2, 24);
        var others = found is { } known ? known.Offer.Outlook!.OthersAtClose?.Likely ?? known.Others : 10;
        var odds = LotteryStrategy.Calculate(others, count);
        var (alone, one, spread) = (OddsFormat.Percent(LotteryStrategy.PlotChance(others, 1)), OddsFormat.Percent(odds.OneWin), OddsFormat.Percent(odds.SpreadWin));
        var many = HeaderWords.Capital(HeaderWords.Spelled(count));
        var there = found is { } at ? NameOf(at.At) : $"a plot with {others} others";
        var words = what.Together switch
        {
            true => $"{many} of you together win {there} with *{one}*{(found is null ? string.Empty : $", against the {HeaderWords.Counted(others, "other")} I expect")}. One of you alone has {alone}.",
            false => $"{many} of you, each on a plot of their own, win at least one with *{spread}*. That's if they're all as busy as {there}.",
            _ => $"{many} of you have better chances than one: *{spread}* spread over plots as busy as {there}, and {one} all on the same. One alone has {alone}.",
        };
        var company = found?.Offer.Plot is { AllowsFreeCompany: true, AllowsPersonal: false };
        return new(words)
        {
            Opens = found is { } plot ? () => ShowPlot(plot.At) : null,
            Rows =
            [
                new("One of you alone", FontAwesomeIcon.User) { Value = alone },
                new($"{many} on the same plot", FontAwesomeIcon.UserFriends) { Value = one },
                new($"{many}, each on another plot", FontAwesomeIcon.Users) { Value = spread },
            ],
            Note = $"{(company ? "A Free Company keeps only one plot" : "One account keeps only one private house on a world")}. If you win two, which happens in {OddsFormat.Percent(odds.SpreadTwoOrMore)} when you spread, the second one costs half its deposit.",
            Chips = [Ask("Which plot has the best odds?")],
        };
    }

    private CaretakerReply IfOtherPlot(Asked asked, DateTimeOffset now)
    {
        var goes = PlotWondered(new Asked(AskTopic.Chances, string.Empty) { About = AskTopic.Chances }, now);
        var entering = plugin.Store.Clock.StateAt(now).Phase == LotteryPhase.Entry;
        PlotSpot? other = null;
        if (asked.PlotNumber is not null || (asked.This && openPlot is not null))
        {
            other = PlotAsked(asked);
        }
        else if (PlotsWorld is { } world && plugin.Store.LiveWorld(world) is not null)
        {
            other = PlotsFor(world, FilterOf(asked with { Best = true }, entering), now).Select(p => (PlotSpot?)p.At).FirstOrDefault(p => goes is null || !p!.Value.Is(goes.Value));
        }

        if (other is not { } there || plugin.Store.FindLive(there.World, there.District, there.Ward, there.Plot) is not { } live)
        {
            return PlotAnswer(asked, now);
        }

        if (goes is not { } here || here.Is(there) || plugin.Store.FindLive(here.World, here.District, here.Ward, here.Plot) is not { } own)
        {
            return PlotAnswer(there, now);
        }

        double? Odds(PlotSpot plot) => ChanceOf(OpportunitiesOf(plot.World, now).FirstOrDefault(o => PlotSpot.Of(o.Plot).Is(plot)));
        CaretakerRow Row(PlotSpot plot, Core.Live.LivePlot sale) => new(AddressOf(plot), FontAwesomeIcon.MapMarkerAlt)
        {
            Note = $"{sale.Size}{(sale is { AllowsFreeCompany: true, AllowsPersonal: false } ? " for a Free Company" : string.Empty)}, {MillionsOf(sale.Price)}, {(sale.Entries is null ? "no count" : EntriesText(sale.Entries))}",
            Value = Odds(plot) is { } p ? OddsFormat.Percent(p) : "no odds yet",
            Keys = [RowKey(plot)],
            Run = () => ShowPlot(plot),
        };
        var (then, currently) = (Odds(there), Odds(here));
        var gil = live.Price - own.Price;
        var chance = (then, currently) switch
        {
            ({ } a, { } b) when Math.Abs(a - b) < 0.01 => $"Your chance would be about the same: *{OddsFormat.Percent(a)}* for {NameOf(there)}.",
            ({ } a, { } b) => $"Your chance would be {(a > b ? "better" : "worse")}: *{OddsFormat.Percent(a)}* for {NameOf(there)}, against {OddsFormat.Percent(b)} for {NameOf(here)}.",
            _ => $"I can't hold the odds for {NameOf(there)} and {NameOf(here)} against each other yet.",
        };
        var entered = plugin.Store.Entries.All.Any(e => e.Outcome == EntryOutcome.Entered && e.CycleStart == plugin.Store.Clock.StateAt(now).Cycle.EntryStartsAt && new PlotSpot(e.World, e.District, e.Ward, e.Plot).Is(here));
        return new($"{chance}{(gil == 0 ? " It costs the same." : $" It costs {MillionsOf(Math.Abs(gil))} {(gil > 0 ? "more" : "less")}.")}")
        {
            Opens = () => ShowPlot(there),
            Rows = [Row(there, live), Row(here, own)],
            Note = entered ? "Whoever has entered can't change to another plot in this lottery." : null,
            Chips = [Ask("Which plot has the best odds?")],
        };
    }

    private CaretakerReply IfFertilised(Asked asked, Supposed what)
    {
        var all = plugin.CrossPlans.All.Where(u => u is { DoneAt: null, Rests: false }).ToList();
        var named = asked.Crops.Count > 0;
        var use = (named ? null : openPlan is { } open && all.Contains(open) ? open : null) ?? all.FirstOrDefault(u => !named || asked.Crops.Contains(u.Target));
        return use is not null ? IfPlanFertilised(use, what) : IfCropFertilised(asked, what);
    }

    // The next step up that makes a difference, when only "more" was said.
    private static int TimesMore(CrossFeeding feeds) => FishMeal.TimesOf(feeds) switch { null or >= 12 => 24, >= 4 => 12, >= 1 => 4, _ => 1 };

    private static string TimesWords(CrossFeeding feeds) => FishMeal.TimesOf(feeds) switch { null => GrowPage.TimesADay(feeds), 0 => "without Fish Meal", 1 => "once a day", 2 => "twice a day", 24 => "every hour", { } times => $"{HeaderWords.Spelled(times)} times a day" };

    private CaretakerReply IfPlanFertilised(CrossUse use, Supposed what)
    {
        var now = plugin.GardenTime.Now;
        var clock = new GardenClock(now, TimeZoneInfo.Local);
        var goes = use.Strategy.Feeds;
        var then = FishMeal.Times(what.Number ?? TimesMore(goes));
        var title = Speech.Name(CrossPage.TitleOf(use, plugin.Crops.Names), PlanKey(use));
        void Open()
        {
            openPlan = use;
            ShowPage(MainTab.GardenPlans);
        }

        if (then == goes)
        {
            return new($"That's how your plan for {title} does it already: {TimesWords(goes)}.") { Opens = Open, Chips = [Ask("And every hour?", "what if i fertilise every hour"), Ask("And not at all?", "what if i don't fertilise")] };
        }

        // Both are worked out in the same way, one after the other and beside the game, so that nothing but Fish Meal differs.
        var (asIs, other) = (plugin.CrossPlans.Fed(use, goes, now), plugin.CrossPlans.Fed(use, then, now));
        var work = Task.Run(() => (Goes: asIs(), Then: other()));
        return new($"I'm still working that out for {title}. Ask me again in a moment.")
        {
            Opens = Open,
            Patience = PlanPatience,
            Unsure = true,
            Once = () => !work.IsCompleted ? null : Say(work.GetAwaiter().GetResult()),
        };

        CaretakerReply Say((CrossPlanned Goes, CrossPlanned Then) known)
        {
            var (words, better) = GrowPage.Changes(known.Then, known.Goes);
            CaretakerRow Row(string name, string? how, CrossPlanned plan, bool gain) => new(name, FontAwesomeIcon.Fish)
            {
                Note = string.Join(", ", new[] { how, plan.Costs is { } costs ? $"about {CrossPage.Near(costs)} gil in all" : null }.OfType<string>()) is { Length: > 0 } note ? HeaderWords.Capital(note) : null,
                Value = use.Keeps ? Lower(KeepPage.Pace(plan.Weekly)) : plan is { Early: { } early, Late: { } late } ? clock.Between(early, late) : "no date yet",
                Tone = gain ? Tone.Good : Tone.Plain,
            };
            var gil = known is { Then.Costs: { } more, Goes.Costs: { } less } ? more - less : 0;
            var costsMore = Math.Abs(gil) < 1_000 ? string.Empty : $", for about {CrossPage.Nearly(Math.Abs(gil))} gil {(gil > 0 ? "more" : "less")}";
            return new(words == "About as long" ? $"It would hardly change anything for {title}{costsMore}." : $"Then {title} would be done *{words}*{costsMore}.")
            {
                Glad = better,
                Rows = [Row(HeaderWords.Capital(TimesWords(then)), null, known.Then, better), Row("As it is now", TimesWords(goes), known.Goes, false)],
                Note = "Growing plans > your plan > Plan limits is where you change it.",
                Chips = [.. new[] { 4, 12, 24 }.Where(t => FishMeal.Times(t) != then && FishMeal.Times(t) != goes).Take(2).Select(t => Ask($"And {TimesWords(FishMeal.Times(t))}?", $"what if i fertilise {t} times a day"))],
            };
        }
    }

    private CaretakerReply IfCropFertilised(Asked asked, Supposed what)
    {
        var names = plugin.Crops.Names;
        var crop = CropAsked(asked) ?? Growing(asked).FirstOrDefault(g => g.Next is not null && FishMeal.Grows(g.Crop.GrowHours, FishMeal.Times(1)).Meals > 0)?.Crop ?? Crops.Find(OnionCrop)!;
        int[] times = what.Number is { } one and > 0 ? [0, one] : [0, 1, 4, 24];
        var grows = times.Select(t => (Times: t, FishMeal.Grows(crop.GrowHours, FishMeal.Times(t)).Hours, FishMeal.Grows(crop.GrowHours, FishMeal.Times(t)).Meals)).ToList();
        string Long(double hours) => hours >= 36 ? $"{(hours / 24).ToString("0.#", CultureInfo.InvariantCulture)} days" : HeaderWords.Counted((int)Math.Round(hours), "hour");
        var many = names.Several(crop);
        var kind = Speech.Name(names.Kind(crop));
        var last = grows[^1];
        var saves = grows[0].Hours - last.Hours;
        var words = last.Meals == 0 ? $"It makes no difference for {kind}: with less than a day to go, Fish Meal saves next to nothing."
            : what.Number == 0 ? $"Then {kind} simply {(many ? "take" : "takes")} {(many ? "their" : "its")} full *{Long(grows[0].Hours)}*. Fish Meal only makes {(many ? "them" : "it")} quicker."
            : $"Fertilised {TimesWords(FishMeal.Times(last.Times))}, {kind} {(many ? "are" : "is")} ready *{Long(saves)}* sooner. Each Fish Meal takes a hundredth off the time that's left.";
        return new(words)
        {
            Rows = last.Meals == 0 ? [] : [.. grows.Select(g => new CaretakerRow(HeaderWords.Capital(TimesWords(FishMeal.Times(g.Times))), FontAwesomeIcon.Fish) { Note = g.Meals > 0 ? $"{g.Meals} Fish Meal for each bed" : null, Value = Long(g.Hours), Tone = g.Times > 0 && g.Meals > 0 ? Tone.Good : Tone.Plain })],
            Chips = [Ask("How does fertiliser work?"), .. what.Number is < 24 && last.Meals > 0 ? [Ask("And every hour?", $"what if i fertilise {names.Kind(crop)} every hour")] : Array.Empty<CaretakerButton>()],
        };
    }

    /// <summary>Says what would become of the gardens, the homes and the lottery while the player is away. It only tells: nothing is planned or paused for it.</summary>
    private CaretakerReply IfAway(Asked asked, Supposed what, DateTimeOffset now)
    {
        if (what.From(TimeZoneInfo.ConvertTime(now, TimeZoneInfo.Local).DateTime) is not { } time || time <= TimeSpan.Zero)
        {
            return new("How long will you be away?")
            {
                Looks = false,
                Rows = [.. new[] { "Three days", "A week", "Two weeks", "A month" }.Select(t => new CaretakerRow(t, FontAwesomeIcon.PlaneDeparture) { Run = () => plugin.Caretaker.Ask($"What if I'm away for {t.ToLowerInvariant()}?") })],
                Hint = "Five days, or until Friday",
                Hears = words => LengthWords().Match(words) is { Success: true } length ? plugin.Answers.To($"what if i am away {(length.Groups["until"].Success ? words : length.Groups["alone"].Success ? $"for {words} days" : $"for {words}")}") : null,
            };
        }

        var until = now + time;
        var clock = ClockNow(now);
        List<(int Rank, CaretakerRow Row)> rows = [];
        var (dying, watered, ripe) = (new List<(Estate Home, AwayCrop Crop)>(), new List<(Estate Home, AwayCrop Crop)>(), 0);
        var shift = now - plugin.GardenTime.Now;
        foreach (var garden in GardensNow().Homes.Where(h => !h.Page.Garden.NotInRounds && (asked.Homes.Count == 0 || asked.Homes.Contains(h.Home.Id))))
        {
            var fates = GardenAway.Of(garden.Page, until - shift);
            dying.AddRange(fates.Where(f => f.Fate == AwayFate.Dies).Select(f => (garden.Home, f)));
            watered.AddRange(fates.Where(f => f.Fate == AwayFate.LivesWatered).Select(f => (garden.Home, f)));
            ripe += fates.Count(f => f.Fate == AwayFate.Ready);
        }

        var unclicked = GardensNow().Homes.Where(h => asked.Homes.Count == 0 || asked.Homes.Contains(h.Home.Id)).SelectMany(h => h.Page.Unclicked.Select(s => (h.Home, Spot: s))).ToList();
        if (unclicked.Count > 0)
        {
            rows.Add((1, new($"{HeaderWords.Capital(SpelledCount(unclicked.Count, "crop"))} not looked at", FontAwesomeIcon.Question) { Note = $"Click {(unclicked.Count == 1 ? "it" : "them")} in the game once, and I'll know how {(unclicked.Count == 1 ? "it's" : "they're")} doing", Whole = true, Keys = [.. unclicked.SelectMany(u => BedKeys(u.Home, [u.Spot]))] }));
        }

        string Where(IEnumerable<Estate> homes) => homes.Distinct().ToList() is [var one] ? $"At {HomeText.Name(one)}" : "In several gardens";
        string[] KeysOf(IEnumerable<(Estate Home, AwayCrop Crop)> crops) => [.. crops.SelectMany(c => BedKeys(c.Home, [c.Crop.Spot]))];
        if (dying.Count > 0)
        {
            var by = dying.Min(d => d.Crop.WaterBy)!.Value + shift;
            rows.Add((0, new($"{HeaderWords.Capital(SpelledCount(dying.Count, "crop"))} would die", FontAwesomeIcon.TintSlash) { Note = $"{Where(dying.Select(d => d.Home))}, unless somebody waters {(dying.Count == 1 ? "it" : "them")} by {Lead(clock.Spoken(by))}", Whole = true, Tone = Tone.Lost, Keys = KeysOf(dying) }));
        }

        if (watered.Count > 0)
        {
            rows.Add((1, new($"Water {SpelledCount(watered.Count, "crop")} before you go", FontAwesomeIcon.Tint) { Note = $"{Where(watered.Select(d => d.Home))}. Then {(watered.Count == 1 ? "it lives" : "they live")} until you're back", Whole = true, Keys = KeysOf(watered) }));
        }

        if (ripe > 0)
        {
            rows.Add((6, new($"{HeaderWords.Capital(SpelledCount(ripe, "crop"))} will be ready", FontAwesomeIcon.Seedling) { Note = $"{(ripe == 1 ? "It waits" : "They wait")} for you" }));
        }

        // A house that comes too close to its last day.
        var estates = plugin.Store.Estates;
        foreach (var home in estates.All.Where(h => asked.Homes.Count == 0 || asked.Homes.Contains(h.Id)))
        {
            var (goes, then) = (estates.Status(home, now), estates.Status(home, until));
            if (goes.EarliestAt is { } lost && lost <= until)
            {
                rows.Add((0, new($"{HomeText.Name(home)} could be demolished", FontAwesomeIcon.Home) { Note = $"From {clock.Date(lost)} on. Go inside once before you leave", Whole = true, Tone = Tone.Lost, Keys = [HomeKey(home.Id)] }));
            }
            else if (then.IsUrgent && goes.EarliestAt is { } soon)
            {
                rows.Add((2, new($"Visit {HomeText.Name(home)} before you go", FontAwesomeIcon.DoorOpen) { Note = $"Otherwise {((int)(soon - until).TotalDays is > 1 and var days ? $"only {days} days are" : "hardly a day is")} left when you're back", Whole = true, Keys = [HomeKey(home.Id)] }));
            }
        }

        rows.AddRange(LotteryWhileAway(now, until, clock));
        var ordered = rows.OrderBy(r => r.Rank).ToList();
        var first = ordered.Count > 0 ? ordered[0].Rank : 9;
        var words = $"*{HeaderWords.Capital(time == TimeSpan.FromDays(1) ? "a day" : new TimeAway(now, until, []).Words)}*? " + first switch
        {
            0 => ordered[0].Row.Tone == Tone.Lost && dying.Count > 0 ? "Then something would be lost, even if you water everything before you leave." : "Then something would be lost, unless you see to it first.",
            1 or 2 or 3 => "That works, if you do this before you leave:",
            4 or 6 => "That's fine! Nothing is lost while you're gone.",
            _ => "Off you go! Nothing here needs you until then.",
        };
        return new(words)
        {
            Glad = first >= 4,
            Opens = dying.Count > 0 || watered.Count > 0 ? () => ShowBeds(dying.Concat(watered).Select(d => d.Home).Distinct()) : null,
            Rows = [.. ordered.Take(AwayLines).Select(r => r.Row)],
            Main = watered.Count > 0 ? SeeTo([.. watered.Select(w => w.Home).Distinct()]) : null,
            Chips = dying.Count > 0 ? [Ask("Who can water for me?", "can friends water my garden")] : [],
        };
    }

    private IEnumerable<(int Rank, CaretakerRow Row)> LotteryWhileAway(DateTimeOffset now, DateTimeOffset until, GardenClock clock)
    {
        var state = plugin.Store.Clock.StateAt(now);
        var closes = state.Cycle.ResultsStartAt;
        if (state.Phase == LotteryPhase.Entry && closes <= until)
        {
            WorkOutHunt(state, now);
            var waiting = hunt.Rows.Count(r => r is { Suggested: false, Step: Core.Hunt.HuntStep.ToEnter });
            var inside = hunt.Rows.Count(r => r.Step == Core.Hunt.HuntStep.Entered);
            if (waiting > 0)
            {
                yield return (3, new("Enter the lottery before you go", FontAwesomeIcon.Ticket) { Note = $"Entries close {clock.Spoken(closes)}", Whole = true });
            }

            if (inside > 0)
            {
                yield return state.Cycle.EndsAt <= until
                    ? (3, new("You'd miss the results", FontAwesomeIcon.Eye) { Note = $"A win has to be claimed by {Lead(clock.Spoken(state.Cycle.EndsAt))}, or half its deposit is gone", Whole = true, Tone = Tone.Attention })
                    : (4, new("The results come out", FontAwesomeIcon.Eye) { Note = $"You have until {Lead(clock.Spoken(state.Cycle.EndsAt))} to claim a win", Whole = true });
            }
        }
        else if (state.Phase == LotteryPhase.Results && state.Cycle.EndsAt <= until)
        {
            WorkOutHunt(state, now);
            if (hunt.Rows.Any(r => r.Step is Core.Hunt.HuntStep.Won or Core.Hunt.HuntStep.ToCheck))
            {
                yield return (0, new("Look at your result before you go", FontAwesomeIcon.Eye) { Note = $"A win has to be claimed by {Lead(clock.Spoken(state.Cycle.EndsAt))}, or half its deposit is gone", Whole = true, Tone = Tone.Lost });
            }
        }
    }

    [GeneratedRegex(@"^\s*(?<alone>\d{1,3})\s*$|(?<until>\b(until|till|til)\b)|\b(days?|weeks?|months?|hours?|weekend)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LengthWords();

    /// <summary>Says which crops would go first without water, and when.</summary>
    private CaretakerReply IfNoWater(Asked asked)
    {
        var named = CropAsked(asked);
        var groups = Growing(asked, named is null ? null : c => c == named).Select(g => (Group: g, Beds: g.Beds.Where(b => b.Reading.DiesAt is not null).OrderBy(b => b.Reading.DiesAt).ToList())).Where(g => g.Beds.Count > 0).OrderBy(g => g.Beds[0].Reading.DiesAt).ToList();
        if (groups.Count == 0 && Growing(asked, named is null ? null : c => c == named) is var all && all.Exists(g => g.Unclicked.Count > 0))
        {
            return new(ClickedFirst(all)) { Opens = () => ShowPage(MainTab.Gardens) };
        }

        if (groups.Count == 0)
        {
            return new("Then nothing happens. What grows there now is ready before it could dry out.") { Glad = true, Opens = () => ShowPage(MainTab.Gardens), Chips = [Ask("What's ready to harvest?")] };
        }

        var (first, beds) = groups[0];
        var clock = first.Page.Clock;
        var count = groups.Sum(g => g.Beds.Count);
        var dies = beds[0].Reading.DiesAt!.Value;
        return new($"Then {Bold(first, Some(first.Crop, beds.Count), beds)} at {Speech.Name(HomeName(first.Home))} would {(dies <= clock.Now ? "die any moment" : $"die first, {clock.Spoken(clock.Due(dies))}")}.{(count > beds.Count ? $" In all, {SpelledCount(count, "crop")} would be lost." : string.Empty)} Wilting doesn't hurt them yet, but a day later it's over.")
        {
            Opens = () => ShowBeds([.. groups.Select(g => g.Group.Home).Distinct()]),
            Rows = groups.Count == 1 ? [] : [.. groups.Take(AnswerLines).Select(g => new CaretakerRow(HeaderWords.Capital(Some(g.Group.Crop, g.Beds.Count)), FontAwesomeIcon.TintSlash)
            {
                Picture = plugin.Crops.Icon(g.Group.Crop),
                Note = HomeName(g.Group.Home),
                Value = g.Beds[0].Reading.DiesAt!.Value <= clock.Now ? "Any moment" : clock.Brief(clock.Due(g.Beds[0].Reading.DiesAt!.Value), comma: false),
                Tone = Tone.Lost,
                Keys = BedKeys(g.Group.Home, g.Beds),
            })],
            Chips = [Ask("Remind me to water", "remind me to water my garden", FontAwesomeIcon.Bell)],
        };
    }

    /// <summary>Holds crafting something against buying it: one item, or all that's still on the lists.</summary>
    private CaretakerReply IfCrafted(Asked asked, Supposed what)
    {
        if (!plugin.CatalogsReady)
        {
            return StillReading;
        }

        if (!what.All && asked.Rest.Trim() is { Length: > 2 } name)
        {
            var (like, sure) = ItemsLike(name);
            if (!sure)
            {
                return NoSuchItem(name, like, n => $"what if i craft a {n}");
            }

            var item = like.OrderByDescending(i => plugin.Furniture.Find(i.ItemId) is not null).First();
            return Priced([item.ItemId], () => CraftOne(item));
        }

        // The pieces that are still missing, whichever way they're to be got now.
        var missing = plugin.Store.Data.Wishlist.Where(i => i.ItemId != 0).Select(i => (Item: i, Count: plugin.Plans.LineAlone(i).Availability.Missing)).Where(i => i.Count > 0)
            .GroupBy(i => i.Item.ItemId).Select(g => (Id: g.Key, g.First().Item.Name, Count: g.Sum(i => i.Count))).ToList();
        return missing.Count == 0 ? new("There's nothing left on your lists to craft.") { Opens = () => ShowPage(MainTab.Shopping) } : Priced([.. missing.Select(m => m.Id)], () => CraftAll(missing));
    }

    // Prices that have to be looked up first, for so many seconds at most. Shortly before that it does without what it costs to craft.
    private CaretakerReply Priced(uint[] ids, Func<CaretakerReply> says, float patience = 12, bool crafts = true)
    {
        var late = Environment.TickCount64 + (long)((patience - 0.5f) * 1000);
        return says() with
        {
            Patience = patience,
            Once = () => browsePrices.Ask(ids, !crafts || Environment.TickCount64 >= late) == PriceWait.Wait ? null : says(),
        };
    }

    private CaretakerReply CraftOne(MarketCatalog.MarketItem item)
    {
        var price = browsePrices.Sure(item.ItemId);
        var (cost, from) = OfferOf(item);
        var name = Speech.Name(item.Name);
        List<CaretakerRow> rows = [];
        if (price.ToCraft is { } craft)
        {
            rows.Add(new("Crafting it", FontAwesomeIcon.Hammer) { Note = "What its materials cost", Value = InGil(craft), Tone = craft < cost ? Tone.Good : Tone.Plain });
        }

        if (cost is { } buy)
        {
            rows.Add(new("Buying it", FontAwesomeIcon.Store) { Note = from ?? (price.World is { } on ? $"On {on}" : "On the market board"), Value = InGil(buy), Tone = buy < price.ToCraft ? Tone.Good : Tone.Plain });
        }

        var words = (price.ToCraft, cost) switch
        {
            ({ } a, { } b) when a < b => $"Crafting {name} saves you *{InGil(b - a)}*, if you or a friend can make it.",
            ({ } a, { } b) when a > b => $"Buying {name} is cheaper, by *{InGil(a - b)}*.",
            ({ }, { }) => $"It costs the same, crafted or bought.",
            ({ } a, null) => $"Nobody sells {name} for gil at the moment. Its materials cost *{InGil(a)}*.",
            _ => $"{name} can't be crafted, or some of its materials have no price.",
        };
        return new(words) { Rows = rows, Chips = [Ask("Put one on my list", $"add a {item.Name} to my shopping list", FontAwesomeIcon.ShoppingBasket)] };
    }

    private CaretakerReply CraftAll(List<(uint Id, string Name, int Count)> missing)
    {
        var both = missing.Select(m => (m.Id, m.Name, m.Count, Price: browsePrices.Sure(m.Id))).Where(m => m.Price is { ToBuy: not null, ToCraft: not null }).Select(m => (m.Id, m.Name, m.Count, Buy: m.Price.ToBuy!.Value * m.Count, Craft: m.Price.ToCraft!.Value * m.Count)).ToList();
        if (both.Count == 0)
        {
            return new("None of what's left on your lists has a price both ways, crafted and bought. So I can't hold them against each other.") { Unsure = true, Opens = () => ShowPage(MainTab.Shopping) };
        }

        var cheaper = both.Where(b => b.Craft < b.Buy).OrderByDescending(b => b.Buy - b.Craft).ToList();
        var (buy, craft) = (both.Sum(b => b.Buy), both.Sum(b => b.Craft));
        var pieces = both.Sum(b => b.Count);
        var saves = cheaper.Sum(b => b.Buy - b.Craft);
        var words = cheaper.Count == 0 ? $"Buying is cheaper for all of it. Crafting the {SpelledCount(pieces, "piece")} would cost {AboutGil(craft - buy)} more."
            : cheaper.Count == both.Count ? $"Crafting the {SpelledCount(pieces, "piece")} saves you *{AboutGil(saves)}*."
            : $"Not everything is worth it. Craft the {SpelledCount(cheaper.Sum(c => c.Count), "piece")} where it's cheaper, and you save *{AboutGil(saves)}*.";
        return new(words)
        {
            Opens = () => ShowPage(MainTab.Shopping),
            Rows =
            [
                new("Buying it all", FontAwesomeIcon.Store) { Note = HeaderWords.Counted(pieces, "piece"), Value = InGil(buy) },
                new("Crafting it all", FontAwesomeIcon.Hammer) { Note = "What the materials cost", Value = InGil(craft) },
                .. cheaper.Take(2).Select(c => new CaretakerRow(c.Name, FontAwesomeIcon.Hammer) { Picture = PictureOf(c.Id), Note = $"Craft {(c.Count == 1 ? "it" : $"all {c.Count}")}", Value = $"{InGil(c.Buy - c.Craft)} less", Tone = Tone.Good }),
            ],
            Chips = [Ask("What do I still need to buy?")],
        };
    }

    /// <summary>Holds buying a crop against growing it.</summary>
    private CaretakerReply IfBought(Asked asked)
    {
        var plans = plugin.CrossPlans.All.Where(u => u.DoneAt is null).ToList();
        var use = plans.Find(u => asked.Crops.Contains(u.Target)) ?? (asked.Crops.Count == 0 ? openPlan is { } open && plans.Contains(open) ? open : plans.FirstOrDefault() : null);
        var names = plugin.Crops.Names;
        var crop = use is not null ? Crops.Find(use.Target)! : CropAsked(asked);
        if (crop is null)
        {
            return new("Buy which crop? Tell me its name, such as \"What if I buy the onions instead?\"") { Unsure = true, Looks = false };
        }

        return BuyOrGrow(crop, use, asked) with
        {
            Patience = 12,
            Once = () =>
            {
                plugin.CrossPlans.CropPrices.Want([crop.Item]);
                return plugin.CrossPlans.CropPrices.Of(crop.Item).Known ? BuyOrGrow(crop, use, asked) : null;
            },
        };
    }

    private CaretakerReply BuyOrGrow(Crop crop, CrossUse? use, Asked asked)
    {
        var names = plugin.Crops.Names;
        var count = asked.Count ?? (use is { Keeps: false } ? use.Wanted : 1);
        var price = plugin.CrossPlans.CropPrices.Of(crop.Item);
        var some = Speech.Name(Some(crop, count));
        if (price.ToBuy is not { } each)
        {
            return new(price.Known ? $"Nobody sells {Speech.Name(names.Kind(crop))} at the moment, so growing {(names.Several(crop) ? "them" : "it")} is the only way." : $"I couldn't look up the price of {Speech.Name(names.Kind(crop))} just now. Ask me again in a moment.");
        }

        var buys = each * count;
        List<CaretakerRow> rows = [new("Buying", FontAwesomeIcon.Store) { Note = count > 1 ? $"{InGil(each)} each" : "On the market board", Value = $"{Gil.Short(buys)}" }];
        if (use is { Costs: { } costs })
        {
            var clock = new GardenClock(plugin.GardenTime.Now, TimeZoneInfo.Local);
            rows.Add(new("Growing", FontAwesomeIcon.Seedling) { Note = use is { Keeps: false, Early: { } early, Late: { } late } ? $"Ready {clock.Between(early, late)}" : "With your plan", Value = Gil.Short(costs), Tone = costs < buys ? Tone.Good : Tone.Plain });
            return new($"Buying {some} costs {AboutGil(buys)}. {(costs < buys ? $"With your plan {(count == 1 ? "it comes" : "they come")} to about {CrossPage.Near(costs)}, so growing saves *{AboutGil(buys - costs)}*, but it takes its time." : $"Your plan costs {AboutGil(costs)}, so buying is even cheaper.")}")
            {
                Rows = rows,
                Note = count > 3 ? "The cheapest offers may not be enough for all of them." : null,
                Chips = [Ask("How is my plan going?")],
            };
        }

        if (SeedPrice(crop) is { } seed)
        {
            rows.Add(new("A seed", FontAwesomeIcon.Seedling) { Note = $"Gives {(crop.Yields[0] == crop.Yields[^1] ? $"{crop.Yields[0]}" : $"{crop.Yields[0]} to {crop.Yields[^1]}")} in {CrossPage.Days(crop.Grows)}", Value = InGil(seed), Tone = seed < buys ? Tone.Good : Tone.Plain });
        }

        return new($"Buying {some} costs {AboutGil(buys)}.{(SeedPrice(crop) is { } from ? from < each ? $" A seed costs {AboutGil(from)}, so growing is cheaper if you can wait {CrossPage.Days(crop.Grows)}." : " A seed costs more than that, so growing doesn't pay." : string.Empty)}")
        {
            Rows = rows,
            Main = crop.PotOnly ? null : NewPlan(crop),
        };
    }

    /// <summary>Says when a goal is reached with so much gil put aside again and again.</summary>
    private CaretakerReply IfSaved(Asked asked, Supposed what, DateTimeOffset now)
    {
        var state = plugin.Store.Clock.StateAt(now);
        WorkOutHunt(state, now);
        var goals = SavingFor(hunt, now).Goals.Where(g => g.Goal.IsActive).ToList();
        void Show() => ShowPage(MainTab.Planner);
        if (goals.Count == 0 || asked.MaxPrice is not { } gil || gil <= 0 || what.Time is not { } each)
        {
            return new("You aren't saving for anything yet. Add a goal, and I'll work out when you'd get there.") { Opens = Show };
        }

        // The goals wait for each other: what's put aside goes to the first one until it's there.
        var clock = ClockNow(now);
        var every = each.TotalDays switch { 1 => "a day", 7 => "a week", _ => "a month" };
        double days = 0;
        List<(GoalStand Goal, DateTimeOffset At)> done = [];
        foreach (var goal in goals.Where(g => g is { State: GoalState.ToGo, ToGo: > 0 }))
        {
            days += Math.Ceiling((double)goal.ToGo / gil) * each.TotalDays;
            done.Add((goal, now.AddDays(Math.Min(days, 3650))));
        }

        if (done.Count == 0)
        {
            return new("You don't have to! All the gil for your goals is there already.") { Glad = true, Opens = Show, Chips = [Ask("How close am I to my goal?")] };
        }

        var (first, at) = done[0];
        return new($"With {MillionsRound(gil)} {every}, you'd have the missing {MillionsRound(first.ToGo)} for {Speech.Name(first.Goal.Name, GoalKey(first.Goal.Id))} in *{new TimeAway(now, at, []).Words}*, around {clock.Date(at)}.")
        {
            Opens = Show,
            Rows = done.Count == 1 ? [] : [.. done.Take(AnswerLines).Select(d => new CaretakerRow(d.Goal.Goal.Name, FontAwesomeIcon.Bullseye) { Note = $"{MillionsRound(d.Goal.ToGo)} to go", Value = clock.Date(d.At), Keys = [GoalKey(d.Goal.Goal.Id)] })],
            Chips = [Ask("How close am I to my goal?"), Ask("Show me what fits", "show me plots i can afford")],
        };
    }
}
