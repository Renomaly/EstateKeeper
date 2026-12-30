using Dalamud.Interface;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>
/// What Caretaker says to "What should I do now?": one answer across gardens, the lottery, homes and shopping, with what
/// presses most first (Renomaly, 2026-12-27: "I love those ideas. Do all of them.").
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>One thing to do.</summary>
    /// <param name="Thing">How much it presses.</param>
    /// <param name="Row">Its line, while something else comes first.</param>
    /// <param name="Answer">What Caretaker says about it.</param>
    private sealed record Doing(NowThing Thing, CaretakerRow Row, Func<CaretakerReply> Answer);

    private CaretakerReply NowAnswer(Asked asked, DateTimeOffset now)
    {
        List<Doing> all = [];
        if (Features.Gardening && asked.About is not AskTopic.Entries)
        {
            all.AddRange(GardenDoings(now));
        }

        if (asked.About is not AskTopic.Growing)
        {
            all.AddRange(LotteryDoings(now));
        }

        if (asked.About is not (AskTopic.Growing or AskTopic.Entries))
        {
            all.AddRange(HomeDoings(now));
        }

        var order = NowThing.InOrder(all, d => d.Thing, now);
        if (order.Count == 0)
        {
            return AllDone(asked, now);
        }

        var first = order[0];
        var answer = first.Answer();
        var lead = first.Thing.Press(now) switch
        {
            NowPress.Now => "This can't wait.",
            NowPress.Today or NowPress.Soon => order.Count == 1 ? "Just one thing." : "This comes first.",
            _ => "Nothing is urgent.",
        };
        var more = order.Count - 1 - AnswerLines;
        return answer with
        {
            Says = answer.Says.After(lead),
            Glad = answer.Glad && first.Thing.Press(now) == NowPress.Anytime,
            Rows = [.. order.Skip(1).Take(AnswerLines).Select(d => d.Row with { Run = () => plugin.Caretaker.Tell(d.Answer(), d.Row.Title) })],
            Chips = [],
            Note = more > 0 ? $"And {(more == 1 ? "one more thing" : $"{HeaderWords.Spelled(more)} more things")} after that." : order.Count == 1 ? answer.Note : null,
        };
    }

    /// <summary>Says that everything is done, and what will be next.</summary>
    private CaretakerReply AllDone(Asked asked, DateTimeOffset now)
    {
        List<(DateTimeOffset At, string Words, Action Show)> next = [];
        if (asked.About is not AskTopic.Entries && GardensNow().Homes.Count > 0)
        {
            var groups = Growing(new Asked(AskTopic.Growing, string.Empty));
            if (groups.Where(g => g.Water is not null).MinBy(g => g.Water) is { } dry)
            {
                next.Add((dry.Water!.Value, $"{Bold(dry, Some(dry.Crop, dry.Beds.Count))} at {Speech.Name(HomeName(dry.Home))} will need water {dry.Page.Clock.SpokenBy(dry.Page.Clock.Due(dry.Water.Value))}", () => ShowBeds([dry.Home])));
            }

            if (groups.Where(g => g.Next is not null).MinBy(g => g.Next!.Value.At) is { Next: { } ripe } soon)
            {
                next.Add((ripe.At, $"{Bold(soon, Some(soon.Crop, soon.Beds.Count))} at {Speech.Name(HomeName(soon.Home))} will be ready {(ripe.ByThen ? soon.Page.Clock.SpokenBy(ripe.At) : soon.Page.Clock.Spoken(ripe.At))}", () => ShowBeds([soon.Home])));
            }
        }

        var data = plugin.Store.Data;
        var state = plugin.Store.Clock.StateAt(now);
        if (asked.About is not AskTopic.Growing && (data.Watchlist.Count > 0 || data.Budgets.Exists(b => b is { IsHouse: true, IsActive: true }) || plugin.Store.Entries.InCycle(now).Any()))
        {
            next.Add((state.PhaseEndsAt, state.Phase == LotteryPhase.Results ? $"the lottery opens again {ClockNow(now).Spoken(state.PhaseEndsAt)}" : $"the results are out {ClockNow(now).Spoken(state.PhaseEndsAt)}", () => ShowPage(MainTab.Overview)));
        }

        if (next.Count == 0)
        {
            return new("Nothing at all! When there's something to do, I'll know.") { Glad = true, Chips = [Ask("Show me around"), Ask("What can you do?")] };
        }

        var first = next.MinBy(n => n.At);
        return new($"Nothing at all, you're all done! Next, {first.Words}.") { Glad = true, Opens = first.Show, Chips = [Ask("What's ready next?"), Ask("When does the lottery end?")] };
    }

    // The gardens' clock can be another one in a test world, so their times are carried over to the usual one.
    private List<Doing> GardenDoings(DateTimeOffset now)
    {
        var all = GardensNow();
        var ahead = now - plugin.GardenTime.Now;
        List<HomeGarden> homes = [.. all.Homes.Where(h => !h.Page.Garden.NotInRounds && !h.Page.Garden.SkippedToday(h.Page.Clock))];
        List<Doing> doings = [];
        Asked About(AskTopic topic, IEnumerable<Estate> there) => new(topic, string.Empty) { Homes = [.. there.Select(h => h.Id)] };
        string Where(List<HomeGarden> there) => there is [var only] ? HomeText.Name(only.Home) : $"{HeaderWords.Capital(HeaderWords.Spelled(there.Count))} gardens";

        var dry = homes.Select(h => (h.Home, h.Page, Beds: h.Page.Spots.Where(s => s.Reading.ToWater).ToList())).Where(h => h.Beds.Count > 0).ToList();
        if (dry.Count > 0)
        {
            var (count, wilting) = (dry.Sum(h => h.Beds.Count), dry.Any(h => h.Beds.Exists(b => b.Reading.State == BedState.Wilting)));
            var due = dry.SelectMany(h => h.Beds).Select(b => b.Reading.State == BedState.Wilting ? b.Reading.DiesAt : b.Reading.WaterBy).Min();
            doings.Add(new(
                new NowThing(NowKind.Water, due + ahead, wilting),
                new($"Water {SpelledCount(count, "crop")}", FontAwesomeIcon.Tint)
                {
                    Note = Where([.. homes.Where(h => dry.Exists(d => d.Home == h.Home))]),
                    Value = wilting ? "Wilting" : due is { } at ? dry[0].Page.Clock.ShortestBy(dry[0].Page.Clock.Due(at)) : null,
                    Tone = wilting ? Tone.Lost : Tone.Attention,
                    Keys = [.. dry.SelectMany(h => BedKeys(h.Home, h.Beds))],
                },
                () => WaterAnswer(About(AskTopic.Water, dry.Select(h => h.Home)))));
        }

        var ripe = homes.Select(h => (h.Home, h.Page, Beds: h.Page.Spots.Where(s => s.Reading.State == BedState.Ready).ToList())).Where(h => h.Beds.Count > 0).ToList();
        if (ripe.Count > 0)
        {
            doings.Add(new(
                new NowThing(NowKind.Harvest),
                new($"Harvest {SpelledCount(ripe.Sum(h => h.Beds.Count), "crop")}", FontAwesomeIcon.Seedling)
                {
                    Note = Where([.. homes.Where(h => ripe.Exists(d => d.Home == h.Home))]),
                    Value = "Ready",
                    Tone = Tone.Good,
                    Keys = [.. ripe.SelectMany(h => BedKeys(h.Home, h.Beds))],
                },
                () => ReadyAnswer(About(AskTopic.Ready, ripe.Select(h => h.Home)))));
        }

        // What a plan grows next in a bed that's free. Beside what's planted once a crop is out, that waits for the harvest.
        var garden = plugin.GardenTime.Now;
        var plant = homes.Select(h => (h.Home, h.Page, Steps: plugin.Gardener.All(h.Home, null, garden).Where(s => s is { Job: TendJob.Plant or TendJob.Lend, Awaits: false, Bed.Growing: null }).ToList())).Where(h => h.Steps.Count > 0).ToList();
        if (plant.Count > 0)
        {
            doings.Add(new(
                new NowThing(NowKind.Plant),
                new($"Plant {SpelledCount(plant.Sum(h => h.Steps.Count), "seed")}", FontAwesomeIcon.Seedling)
                {
                    Note = Where([.. homes.Where(h => plant.Exists(d => d.Home == h.Home))]),
                    Value = "Beds free",
                    Tone = Tone.Good,
                    Keys = [.. plant.SelectMany(h => BedKeys(h.Home, h.Page.Spots.Where(s => h.Steps.Exists(p => p.Bed == s.Bed))))],
                },
                () => PlantAnswer([.. plant.Select(h => (h.Home, h.Page, h.Steps))])));
        }

        var under = plugin.CrossPlans.All.Where(u => u is { DoneAt: null, Rests: false }).ToList();
        var gets = under.Count == 0 ? [] : PlansNow(garden).ToGet.Where(g => g.Missing > 0).ToList();
        if (gets.Count > 0)
        {
            doings.Add(new(
                new NowThing(NowKind.Supplies),
                new($"Get supplies for your {(under.Count == 1 ? "plan" : "plans")}", FontAwesomeIcon.ShoppingBasket) { Note = gets is [var one] ? $"{one.Missing} {plugin.Crops.Name(one.Item)}" : $"{HeaderWords.Capital(HeaderWords.Spelled(gets.Count))} kinds", Keys = [.. under.Select(PlanKey)] },
                SuppliesAnswer));
        }

        return doings;
    }

    // "Two beds at Frostlantern are free for your plan. Plant a Krakka Root and an Azeyma Rose there."
    private CaretakerReply PlantAnswer(IReadOnlyList<(Estate Home, GardenPage Page, List<TendStep> Steps)> homes)
    {
        var count = homes.Sum(h => h.Steps.Count);
        var crops = homes.SelectMany(h => h.Steps).Where(s => s.Crop is not null).GroupBy(s => s.Crop!).OrderByDescending(g => g.Count()).ToList();
        IReadOnlyList<BedSpot> SpotsOf((Estate Home, GardenPage Page, List<TendStep> Steps) there) => [.. there.Page.Spots.Where(s => there.Steps.Exists(p => p.Bed == s.Bed))];
        var where = homes.Count == 1 ? $" at {Speech.Name(HomeName(homes[0].Home))}" : $" in {HeaderWords.Spelled(homes.Count)} gardens";
        return new($"{Speech.Name(HeaderWords.Capital(SpelledCount(count, "bed")), [.. homes.SelectMany(h => BedKeys(h.Home, SpotsOf(h)))])}{where} {(count == 1 ? "is" : "are")} free for what comes next: {GoalWords.Listed([.. crops.Take(3).Select(g => Speech.Name(Some(g.Key, g.Count())))])}{(crops.Count > 3 ? ", and more" : string.Empty)}.")
        {
            Opens = () => ShowBeds(homes.Select(h => h.Home)),
            Rows = homes.Count == 1 ? [] : [.. homes.Take(AnswerLines).Select(h => new CaretakerRow(HomeName(h.Home), FontAwesomeIcon.Seedling)
            {
                Note = h.Page.Where(SpotsOf(h)),
                Keys = BedKeys(h.Home, SpotsOf(h)),
                Run = () => OpenGarden(h.Home, SpotsOf(h)),
            })],
            Main = SeeTo([.. homes.Select(h => h.Home)]),
            Chips = [Ask("What do I still need for my plan?")],
        };
    }

    private IEnumerable<Doing> LotteryDoings(DateTimeOffset now)
    {
        var state = plugin.Store.Clock.StateAt(now);
        var clock = ClockNow(now);
        var due = plugin.Store.Entries.ActionItems(now);

        // Each won plot counts for itself. The rest is one line for each kind, however many characters it's for.
        foreach (var claim in due.Where(d => d.Kind == ActionKind.ClaimPlot))
        {
            yield return Placard(NowKind.Claim, FontAwesomeIcon.Trophy, Tone.Attention, [claim]);
        }

        foreach (var (kind, was, icon, tone) in new[] { (NowKind.Check, ActionKind.CheckResult, FontAwesomeIcon.Eye, Tone.Attention), (NowKind.Refund, ActionKind.CollectRefund, FontAwesomeIcon.Coins, Tone.Plain), (NowKind.Record, ActionKind.RecordResult, FontAwesomeIcon.Eye, Tone.Plain) })
        {
            if (due.Where(d => d.Kind == was).ToList() is { Count: > 0 } items)
            {
                yield return Placard(kind, icon, tone, items);
            }
        }

        if (state.Phase != LotteryPhase.Entry)
        {
            yield break;
        }

        WorkOutHunt(state, now);
        var rows = hunt.Rows.Where(r => r is { Step: HuntStep.ToEnter, Suggested: false }).ToList();
        var press = new NowThing(NowKind.Enter, state.PhaseEndsAt);
        var brief = clock.Brief(state.PhaseEndsAt, comma: false);
        var late = press.Press(now) is NowPress.Today or NowPress.Now ? Tone.Attention : Tone.Plain;
        if (rows.Count > 0)
        {
            yield return new(press, new("Enter the lottery", FontAwesomeIcon.Ticket) { Note = GoalWords.Listed([.. rows.Take(3).Select(r => r.First)]), Value = brief, Tone = late, Keys = [.. rows.Select(r => EntrantKey(r.CharacterId))] }, () => EnterAnswer(rows, state, now));
            yield break;
        }

        var left = ToEnterNow(state, now);
        if (left.Ready.Count > 0)
        {
            yield return new(press with { Kind = NowKind.Choose }, new("Choose a plot to enter for", FontAwesomeIcon.MapMarkerAlt) { Note = left.Ready[0].Name, Value = brief, Tone = late }, () =>
                new($"You've saved enough for {Speech.Name(left.Ready[0].Name)}, and there's no entry for it yet. Entries close {clock.Spoken(state.PhaseEndsAt)}.")
                {
                    Opens = () => ShowPage(MainTab.Overview),
                    Main = new("Find a plot", FontAwesomeIcon.Search, () => plugin.Caretaker.Ask("Which plot has the best odds?"), "find"),
                    Chips = [Ask("How close am I to my goal?")],
                });
        }
        else if (left.Watched > 0)
        {
            yield return new(press with { Kind = NowKind.Choose }, new("Choose a plot to enter for", FontAwesomeIcon.MapMarkerAlt) { Note = $"You watch {SpelledCount(left.Watched, "plot")}", Value = brief, Tone = late }, () =>
                new($"You watch {Speech.Name(SpelledCount(left.Watched, "plot"))}, and haven't entered for one. Entries close {clock.Spoken(state.PhaseEndsAt)}.")
                {
                    Opens = () => ShowPage(MainTab.Overview),
                    Main = new("Compare them", FontAwesomeIcon.Star, () => plugin.Caretaker.Ask("What am I watching?"), "watching"),
                });
        }

        Doing Placard(NowKind kind, FontAwesomeIcon icon, Tone tone, IReadOnlyList<ActionItem> items) => new(
            new NowThing(kind, items.Min(i => i.DueAt)),
            new((kind, items.Count) switch
            {
                (_, 1) => items[0].Title,
                (NowKind.Check, var n) => $"Check {HeaderWords.Spelled(n)} results",
                (NowKind.Refund, var n) => $"Collect {HeaderWords.Spelled(n)} refunds",
                (_, var n) => $"Record {HeaderWords.Spelled(n)} results",
            },
            icon)
            {
                Note = items is [var only] ? $"{FirstName(only.Entry)}, {HousingInfo.ShortAddress(only.Entry.District, only.Entry.Ward, only.Entry.Plot)}" : GoalWords.Listed([.. items.Select(i => FirstName(i.Entry)).Distinct().Take(3)]),
                Value = items.Min(i => i.DueAt) is { } at ? clock.Brief(at, comma: false) : null,
                Tone = tone,
                Keys = [.. items.Select(i => EntrantKey(i.Entry.CharacterId))],
            },
            () => PlacardAnswer(kind, items, now));
    }

    private string FirstName(LotteryEntry entry) => (NameOf(entry.CharacterId) ?? "Your character").Split(' ')[0];

    private CaretakerReply PlacardAnswer(NowKind kind, IReadOnlyList<ActionItem> items, DateTimeOffset now)
    {
        var clock = ClockNow(now);

        // The one the player is on comes first, because only that one can do it now.
        List<LotteryEntry> entries = [.. items.Select(i => i.Entry).OrderByDescending(e => e.CharacterId == LoggedInCharacter)];
        var first = entries[0];
        var who = Speech.Name(FirstName(first), EntrantKey(first.CharacterId));
        var there = Speech.Name(HousingInfo.ShortAddress(first.District, first.Ward, first.Plot));
        var deposit = entries.Sum(e => e.Deposit);
        var by = items.Min(i => i.DueAt) is { } due ? $" {clock.SpokenBy(due)}" : string.Empty;
        var words = kind switch
        {
            NowKind.Claim => $"{who} won {there}! Claim it at the placard{by}, or the plot and half the deposit are gone.",
            NowKind.Check when entries.Count == 1 => $"The results are out, but I can only see {who}'s at the placard. Go to {there}, and I'll read it for you.",
            NowKind.Check => $"The results are out for {Everyone()}. Go to each placard, and I'll read them for you.",
            NowKind.Refund when entries.Count == 1 => $"{who} can collect *{MillionsOf(deposit)}* back at {there}{(by.Length > 0 ? $",{by}" : string.Empty)}.",
            NowKind.Refund => $"{HeaderWords.Capital(HeaderWords.Spelled(entries.Count))} deposits can be collected, *{MillionsOf(deposit)}* in all{(by.Length > 0 ? $", the first{by}" : string.Empty)}.",
            _ when entries.Count == 1 => $"I never saw how {who}'s entry for {there} went. Look at the placard, or note it down yourself in House Hunt.",
            _ => $"I never saw how {HeaderWords.Spelled(entries.Count)} of your entries went. Look at the placards, or note it down yourself in House Hunt.",
        };
        var trip = Trip.For(first);
        var mine = trip?.Suits(LoggedInCharacter) ?? false;
        return new(words)
        {
            Glad = kind == NowKind.Claim,
            Opens = () => ShowPage(kind == NowKind.Record ? MainTab.Lottery : MainTab.Overview),
            Rows = entries.Count == 1 ? [] : [.. entries.Take(AnswerLines).Select(e => new CaretakerRow(NameOf(e.CharacterId) ?? "Your character", FontAwesomeIcon.User)
            {
                Note = HousingInfo.ShortAddress(e.District, e.Ward, e.Plot),
                Value = kind == NowKind.Refund ? Gil.Short(e.Deposit) : null,
                Keys = [EntrantKey(e.CharacterId)],
            })],
            Main = mine && trip is not null ? TravelTo(trip.Place, "the placard") : null,
            Note = mine || trip is null ? null : $"Only {(entries.Count == 1 ? FirstName(first) : "the character who entered")} can do that, so log in with them first.",
            Chips = kind switch
            {
                NowKind.Claim => [Ask("What happens if I don't claim it?", "what happens if i don't claim my plot")],
                NowKind.Refund => [Ask("How long do I have?", "how long can i collect my refund")],
                _ => [],
            },
        };

        string Everyone() => entries.Count <= 3 ? GoalWords.Listed([.. entries.Select(e => Speech.Name(FirstName(e), EntrantKey(e.CharacterId)))]) : Speech.Name($"{HeaderWords.Spelled(entries.Count)} entries", [.. entries.Select(e => EntrantKey(e.CharacterId))]);
    }

    private CaretakerReply EnterAnswer(IReadOnlyList<HuntRow> rows, LotteryState state, DateTimeOffset now)
    {
        var first = rows.FirstOrDefault(r => r.CharacterId == LoggedInCharacter && !r.HeldUp) ?? rows[0];
        string Who(HuntRow row) => Speech.Name(row.First, EntrantKey(row.CharacterId));
        string There(HuntRow row) => HousingInfo.ShortAddress(row.Plot!.District, row.Plot.Ward, row.Plot.Number);
        var closes = $"Entries close {ClockNow(now).Spoken(state.PhaseEndsAt)}.";
        var held = first switch
        {
            { HeldUp: false } => string.Empty,
            { Short: > 0 } => $" {first.First} needs {AboutMillions(first.Short)} more for the deposit.",
            { Collect: > 0 } => $" {first.First} has a refund to collect first.",
            _ => " That plot isn't for sale any more, so choose another.",
        };
        var mine = first.CharacterId == LoggedInCharacter;
        return new(rows.Count == 1 ? $"{Who(first)} still has to enter for {Speech.Name(There(first))}. {closes}{held}"
            : $"{(rows.Count <= 3 ? GoalWords.Listed([.. rows.Select(Who)]) : $"{HeaderWords.Capital(HeaderWords.Spelled(rows.Count))} of your characters")} still have to enter. {closes}")
        {
            Opens = () => ShowPage(MainTab.Overview),
            Rows = rows.Count == 1 ? [] : [.. rows.Take(AnswerLines).Select(r => new CaretakerRow(r.Name, FontAwesomeIcon.User) { Note = There(r), Value = r.HeldUp ? HeaderWords.Capital(HuntWords.Status(r).Brief) : null, Tone = r.HeldUp ? Tone.Attention : Tone.Plain, Keys = [EntrantKey(r.CharacterId)] })],
            Main = mine && !first.HeldUp ? TravelTo(new TravelPlace(first.Plot!.World, first.Plot.District, first.Plot.Ward, first.Plot.Number), "the placard") : null,
            Note = mine ? null : $"You're playing someone else now. Log in with {first.First} to enter.",
            Chips = [Ask("What are my chances?"), Ask("Remind me", "remind me before entries close", FontAwesomeIcon.Bell)],
        };
    }

    private IEnumerable<Doing> HomeDoings(DateTimeOffset now)
    {
        var estates = plugin.Store.Estates;
        foreach (var status in estates.Statuses(now).Where(s => s.NeedsAttention && s.State is not (DemolitionState.Suspended or DemolitionState.NoMembers) && !s.Estate.Shared))
        {
            var home = status.Estate;
            yield return new(
                new NowThing(NowKind.Visit, status.EarliestAt, status.State is DemolitionState.PastDeadline or DemolitionState.NotListed),
                VisitRow(status, now) with { Title = $"Visit {HomeText.Name(home)}" },
                () => VisitsAnswer(new Asked(AskTopic.Visits, string.Empty) { Homes = [home.Id] }, now));
        }

        foreach (var chore in plugin.Store.Chores.FindAll(c => c.Remind && c.IsDue(now)))
        {
            yield return new(new NowThing(NowKind.Chore), ChoreRow(chore), () => ChoreAnswer(chore));
        }

        if (leftToBuy.Pieces > 0)
        {
            var sources = leftToBuy.Projects + leftToBuy.Lists;
            yield return new(
                new NowThing(NowKind.Buy),
                new($"Buy {SpelledCount(leftToBuy.Pieces, "piece")}", FontAwesomeIcon.ShoppingBasket) { Note = $"For {(leftToBuy.Lists == 0 ? SpelledCount(sources, "project") : leftToBuy.Projects == 0 ? SpelledCount(sources, "list") : "your projects and lists")}", Value = leftToBuy.Gil > 0 ? Gil.Short(leftToBuy.Gil) : null },
                () => ToBuyAnswer(new(AskTopic.ToBuy, string.Empty)));
        }
    }

    // Most chores are for all homes, or for none.
    private Estate? HomeOf(Chore chore) => chore.HomeId is { } id ? plugin.Store.Estates.Find(id) : null;

    private CaretakerRow ChoreRow(Chore chore) => HomeOf(chore) is { } home
        ? new(chore.Title, FontAwesomeIcon.Broom) { Note = HomeText.Name(home), Value = "Due", Tone = Tone.Attention, Keys = [HomeKey(home.Id)] }
        : new(chore.Title, FontAwesomeIcon.Broom) { Note = HeaderWords.Capital(ChoreText.Every(chore.Every)), Value = "Due", Tone = Tone.Attention };

    private CaretakerReply ChoreAnswer(Chore chore) => new($"There's a chore due{(HomeOf(chore) is { } home ? $" at {Home(home)}" : string.Empty)}: *{Speech.Plain(chore.Title)}*. It comes round {ChoreText.Every(chore.Every)}.")
    {
        Opens = () => Navigate(NavTarget.Chores),
        Main = new("It's done", FontAwesomeIcon.Check, () =>
        {
            TickChore(chore, done: true, DateTimeOffset.UtcNow);
            plugin.Caretaker.Tell(new("Well done! I've ticked it off.") { Looks = false, Glad = true, Chips = [Ask("What should I do now?")] });
        },
        "chore"),
    };
}
