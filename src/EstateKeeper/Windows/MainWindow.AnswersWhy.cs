using System.Text.RegularExpressions;
using Dalamud.Interface;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>
/// What Caretaker says to "Why?" (Renomaly, 2026-12-27: "All of them!"): what it saw and when, what follows from that, and
/// what's only likely. All of it comes from the records that the answers themselves come from.
/// </summary>
internal sealed partial class MainWindow
{
    private CaretakerReply WhyAnswer(Asked asked, DateTimeOffset now) => asked.About switch
    {
        AskTopic.Plots when asked is { Best: false, PlotNumber: null } && openPlot is null => new("They're the ones for sale that fit what you asked for. Players with *PaissaHouse* note down what they see at the placards, and I read it from PaissaDB.") { Chips = [Ask("Which plot has the best odds?")] },
        AskTopic.Chances or AskTopic.Plot or AskTopic.Plots or AskTopic.Watched or AskTopic.Watch => WhyPlot(asked, now),
        AskTopic.Entries => WhyEntries(now),
        AskTopic.LotteryDates or AskTopic.LotteryHow => new("That's how the game does it. Every lottery takes nine days: *five* to enter, and then *four* for the results. The next one follows at once, so I can count on for as long as you like.") { Opens = () => ShowPage(MainTab.Schedule), Chips = [Ask("When does the lottery end?")] },
        AskTopic.Ready or AskTopic.Growing or AskTopic.Water or AskTopic.FreeBeds => GardenAnswer(() => WhyCrop(asked)),
        AskTopic.Harvested => new("I wrote down every harvest I saw, with its day and its garden. What you picked while I wasn't running isn't in there.") { Opens = () => ShowPage(MainTab.Gardens) },
        AskTopic.Plans or AskTopic.Supplies or AskTopic.Grow => WhyPlan(asked, now),
        AskTopic.AboutCrop or AskTopic.CrossWith or AskTopic.HowToGet or AskTopic.WorthGrowing or AskTopic.GardenHow => new("Gardeners measured it, crop by crop, and *FFXIV Gardening* collected it all. The game doesn't tell these numbers to anybody. What things cost and sell for, I look up on the market boards.") { Chips = [Ask("How does crossbreeding work?")] },
        AskTopic.Visits or AskTopic.Homes => WhyVisits(asked, now),
        AskTopic.ToBuy when asked.GoesOn => new(WhatListsHold) { Chips = [Ask("Can I afford it?", "can i afford my shopping list")] },
        AskTopic.ToBuy => WhyShopping(now),
        AskTopic.Projects => new("I compare the pieces in your project with what stands in the house and what you own, as I last saw them. Go in once, and I'll look again.") { Chips = [Ask("What do I still need to buy?")] },
        AskTopic.Price => WhyPrice(asked),
        AskTopic.Owned => new("I remember what I saw in your bags, with your retainers and in your homes, each time you opened them. What changed after that, I'll only see next time.") { Opens = () => ShowPage(MainTab.Owned) },
        AskTopic.Goal => new("I add up the gil I last saw on your characters and with their retainers, and leave alone what you've set aside. The prices come from the plots for sale and the market boards.") { Opens = () => ShowPage(MainTab.Planner) },
        AskTopic.WhatNow => new($"First comes what can't be put right again, such as a house{(Features.Gardening ? " or a crop" : string.Empty)} you'd lose. Then what closes soonest. All the rest can wait until you have a quiet moment.") { Chips = [Ask("What should I do now?")] },
        AskTopic.Away => new($"I keep in mind how everything was when you leave, and compare it once you're back.{(plugin.Away is { } away ? $" You left {ClockNow(now).Past(away.From)}." : string.Empty)}"),
        AskTopic.Remind or AskTopic.Setting => WhySilent(now),
        AskTopic.Travel => TravelBlocked() is { } blocked ? new(Sentence(blocked)) : new("Nothing is in the way now! Where shall we go?") { Glad = true, Looks = false, Chips = [Ask("Take me home")] },
        AskTopic.Unknown or AskTopic.Chat or AskTopic.WhoAreYou when asked.GoesOn => new("I only say what I've seen, or what follows from it. That one I just know!") { Looks = false },
        AskTopic.Unknown => new("Why what? Ask me about something first, and then \"Why?\". I'll tell you what I go by.")
        {
            Looks = false,
            Unsure = true,
            Chips = [Ask("What are my chances?"), Features.Gardening ? Ask("When are my crops ready?") : Ask("When does the lottery end?")],
        },
        _ => new("I go by what I've seen on this computer while you played, and by what the game itself says."),
    };

    /// <summary>Gets the plot that a reason is asked for: the one named, the one a character enters for, the open one, or the best one.</summary>
    private PlotSpot? PlotWondered(Asked asked, DateTimeOffset now)
    {
        if (asked is { PlotNumber: null, About: AskTopic.Chances } && !(asked.This && openPlot is not null))
        {
            WorkOutHunt(plugin.Store.Clock.StateAt(now), now);
            if (hunt.Rows.FirstOrDefault(r => r is { Suggested: false, Step: HuntStep.ToEnter or HuntStep.Entered, Plot: not null })?.Plot is { } mine)
            {
                return new PlotSpot(mine.World, mine.District, mine.Ward, mine.Number);
            }
        }

        return PlotAsked(asked);
    }

    private CaretakerReply WhyPlot(Asked asked, DateTimeOffset now)
    {
        if (PlotWondered(asked, now) is not { } plot || plugin.Store.FindLive(plot.World, plot.District, plot.Ward, plot.Plot) is not { } live)
        {
            return asked is { PlotNumber: null, About: AskTopic.Chances } ? new("In the draw, every entry for a plot has the same chance. So the fewer enter for it, the better yours is.") { Chips = [Ask("Which plot has the best odds?")] } : PlotAnswer(asked, now);
        }

        var offer = OpportunitiesOf(plot.World, now).FirstOrDefault(o => PlotSpot.Of(o.Plot).Is(plot));
        var state = plugin.Store.Clock.StateAt(now);
        void Show() => ShowPlot(plot);
        if (offer?.Outlook is not { } outlook || !plugin.Store.Status(live, now).InCurrentLottery)
        {
            return new($"{NameOf(plot)} isn't in this lottery, so nobody can have entered yet. I only guess once there's a count.") { Opens = Show };
        }

        if (state.Phase == LotteryPhase.Results)
        {
            return outlook.OthersNow is null ? new($"Entries for {NameOf(plot)} have closed, and I never saw how many there were.") { Opens = Show }
                : new($"Entries for {NameOf(plot)} closed at *{EntriesText(live.Entries)}*, and nothing changes that now. In the draw, each of them has the same chance.") { Opens = Show, Chips = [Ask("Did I win?")] };
        }

        var chance = ChanceOf(offer);
        List<CaretakerRow> rows = [];
        if (outlook.OthersNow is not null)
        {
            rows.Add(new("Counted so far", FontAwesomeIcon.Eye) { Note = outlook.CountAge is { } age ? $"At the placard, {OddsFormat.Ago(age)}" : "At the placard", Value = EntriesText(live.Entries) });
        }

        if (outlook.Projected is { } final)
        {
            rows.Add(new("Expected at close", FontAwesomeIcon.ChartLine) { Note = outlook.Basis.TrimEnd('.') + (outlook.BasisCount is { } count ? $": {count}" : string.Empty), Whole = true, Value = final.Low == final.High ? $"{final.Likely}" : $"{final.Low} to {final.High}" });
        }

        if (outlook.Conditions.Count > 0)
        {
            rows.Add(new("What's different this time", FontAwesomeIcon.Lightbulb) { Note = outlook.Conditions[0], Whole = true });
        }

        if (outlook.Projected is not null && outlook.Confidence.Reasons.Count > 0)
        {
            rows.Add(new("How sure I am", FontAwesomeIcon.BalanceScale) { Note = outlook.Confidence.Reasons[0], Whole = true, Value = PlotOutlook.Label(outlook.Confidence.Level) });
        }

        var words = outlook switch
        {
            { OthersNow: null, Projected: null } => $"Nobody has counted the entries for {NameOf(plot)} yet, and I know too few lotteries for plots like it. So I'd rather not guess.",
            { OthersNow: null } => $"Nobody has counted the entries for {NameOf(plot)} yet. I go by how lotteries for plots like it ended before.",
            { Projected: null } => $"In the draw, every entry has the same chance. {NameOf(plot)} has *{EntriesText(live.Entries)}* now{(chance is { } p ? $", which makes it about *{OddsFormat.Percent(p)}*" : string.Empty)}. How many more will come, I can't tell yet.",
            _ => $"In the draw, every entry has the same chance, so it's all about how many there are.{(chance is { } p ? $" With what I expect at {NameOf(plot)} by the close, yours would be about *{OddsFormat.Percent(p)}*." : string.Empty)}",
        };
        return new(words) { Opens = Show, Rows = rows, Chips = [Ask("Which plot has the best odds?")] };
    }

    private CaretakerReply WhyEntries(DateTimeOffset now)
    {
        var last = plugin.Store.Entries.All.OrderByDescending(e => e.CycleStart).ThenByDescending(e => e.CharacterId == LoggedInCharacter).ToList();
        var won = last.FirstOrDefault(e => e.Outcome is EntryOutcome.Won or EntryOutcome.Claimed);
        var lost = last.FirstOrDefault(e => e.Outcome is EntryOutcome.Lost or EntryOutcome.Refunded);
        if ((won?.CycleStart >= (lost?.CycleStart ?? default) ? won : lost) is not { } entry)
        {
            var stands = EntriesAnswer(now);
            return plugin.Store.Entries.All.Count == 0 ? stands : stands with { Says = stands.Says.After("I haven't seen you lose yet!") };
        }

        // How many were in it, when somebody saw that after entries closed.
        PlotSpot plot = new(entry.World, entry.District, entry.Ward, entry.Plot);
        var ended = plugin.Store.Data.LotteryHistory?.Outcomes.Find(o => o.ConfirmedEntries is not null && o.CycleStart == entry.CycleStart && new PlotSpot(o.World, o.District, o.Ward, o.Plot).Is(plot))?.ConfirmedEntries;
        var counted = ended ?? (plugin.Store.Clock.StateAt(now) is { Phase: LotteryPhase.Results } state && state.Cycle.EntryStartsAt == entry.CycleStart ? plugin.Store.FindLive(plot.World, plot.District, plot.Ward, plot.Plot)?.Entries : null);
        var among = counted is > 0 and { } all ? $"There were *{EntriesText(all)}* for {NameOf(plot)}, and each had the same chance: *{OddsFormat.Percent(1.0 / all)}*." : $"Every entry for {NameOf(plot)} had the same chance.";
        return entry == won
            ? new($"You were lucky! {among} The game drew yours.") { Glad = true }
            : new($"It was only luck. {among} The game draws one of them, and nothing you do changes which.")
            {
                Rows = entry.LotteryNumber is { } number ? [new("Your lottery number", FontAwesomeIcon.TicketAlt) { Value = $"{number}" }] : [],
                Chips = [Ask("Which plot has the best odds?"), Ask("When is the next lottery?")],
            };
    }

    /// <summary>Says when a crop is ready or needs water by what was seen in its bed, and what wasn't.</summary>
    private CaretakerReply WhyCrop(Asked asked)
    {
        var named = CropAsked(asked);
        var water = asked.About == AskTopic.Water;
        var groups = Growing(asked, named is null ? null : c => c == named);
        var beds = groups.SelectMany(g => g.Beds.Select(b => (Group: g, Bed: b))).ToList();
        var chosen = water ? beds.Where(b => b.Bed.Reading.WaterBy is not null).OrderBy(b => b.Bed.Reading.WaterBy).ToList()
            : [.. beds.Where(b => b.Bed.Reading.State == BedState.Ready), .. beds.Where(b => b.Bed.Reading is { State: not BedState.Ready, ReadyAt: not null }).OrderBy(b => b.Bed.Reading.ReadyAt)];
        if (named is not null && beds.Count == 0)
        {
            return new($"I looked through every bed I know, and saw no {Speech.Name(plugin.Crops.Names.Kind(named))} in them. If you've planted some since, go near them once.") { Opens = () => ShowPage(MainTab.Gardens), Chips = [Ask("What's growing?")] };
        }

        if (chosen.Count == 0 && groups.Exists(g => g.Unclicked.Count > 0))
        {
            return new($"I see what grows in your beds when you're near them, but the game only tells how a crop is doing when it's clicked. Click {UnclickedWords(groups)} once, and I'll know more.") { Opens = () => ShowPage(MainTab.Gardens), Chips = [Ask("What's growing?")] };
        }

        if (chosen.Count == 0)
        {
            return new("I remember every bed as I last saw it, and count on from there. Go near your garden, and I'll look again.") { Opens = () => ShowPage(MainTab.Gardens), Chips = [Ask("What's growing?")] };
        }

        var (group, bed) = chosen[0];
        var (page, crop, names) = (group.Page, group.Crop, plugin.Crops.Names);
        var many = names.Several(crop);
        var kind = Speech.Name(names.Kind(crop), BedKeys(group.Home, [bed]));
        var facts = page.FactsOf(bed).ToDictionary(f => f.Name, f => f.Text);
        string Seen(string fact) => facts.TryGetValue(fact, out var known) ? known.Brief : string.Empty;
        var words = water ? WaterWords() : ReadyWords();
        FontAwesomeIcon IconOf(string fact) => fact switch
        {
            "Water" or "Last watered" => FontAwesomeIcon.Tint,
            "Ready" => FontAwesomeIcon.Check,
            "Fertilised" => FontAwesomeIcon.Fish,
            "Last seen" => FontAwesomeIcon.Eye,
            _ => FontAwesomeIcon.Seedling,
        };
        string[] shown = water ? ["Last watered", "Last seen", "Water"] : ["Planted", "Fertilised", "Last seen", "Ready"];
        return new(words)
        {
            Opens = () => ShowBeds([group.Home]),
            Rows = [.. shown.Where(facts.ContainsKey).Select(f => new CaretakerRow(f, IconOf(f)) { Value = FirstCapital(facts[f].Brief), Tone = facts[f].Tone })],
            Note = beds.Count > 1 ? $"That's what I know of {page.Where([bed])} at {HomeText.Name(group.Home)}." : null,
            Chips = [water ? Ask("How often do they need water?", "how often do i need to water") : Ask("What if I fertilise more?")],
        };

        string ReadyWords()
        {
            var takes = $"{kind} {(many ? "take" : "takes")} *{CrossPage.Days(crop.Grows)}* to grow";
            return bed.Reading.ReadyByThen || Seen("Planted") is "not seen" ? $"{takes}. I didn't see {(many ? "them" : "it")} planted, so I can only say when {(many ? "they're" : "it's")} ready at the latest."
                : $"{takes}, and I saw {(many ? "them" : "it")} planted.{(facts.ContainsKey("Fertilised") ? $" Fish Meal made {(many ? "them" : "it")} quicker." : string.Empty)} The rest is counting, and up to an hour until the game shows it.";
        }

        string WaterWords()
        {
            var last = LastWatering.Of(bed.Bed);
            var wilts = crop.WiltHours is { } hours ? $"{kind} {(many ? "wilt" : "wilts")} *{hours} hours* after the last water, and about a day later {(many ? "they die" : "it dies")}." : $"{kind} {(many ? "are" : "is")} ready before {(many ? "they need" : "it needs")} water.";
            return last.How == Certainty.Seen ? $"{wilts} I saw when that was, and tell you *six hours* before. The game can take up to an hour to notice, so I count that in." : $"{wilts} I didn't see when that was, so I tell you sooner rather than too late.";
        }
    }

    /// <summary>Says what a crop died of, or null when none did or that isn't asked: "Why did my plants die?" is about the player's own ones first.</summary>
    private CaretakerReply? WhyDead(Asked asked)
    {
        if (!DeathWords().IsMatch(asked.Text))
        {
            return null;
        }

        var dead = GardensNow().Homes.Where(h => asked.Homes.Count == 0 || asked.Homes.Contains(h.Home.Id))
            .SelectMany(h => h.Page.Spots.Where(s => s.Reading.State == BedState.Dead && s.Bed.Growing is { } crop && (asked.Crops.Count == 0 || asked.Crops.Contains(crop.Id))).Select(s => (Garden: h, Spot: s)))
            .GroupBy(s => (s.Garden, Crop: s.Spot.Bed.Growing!)).OrderByDescending(g => g.Count()).FirstOrDefault();
        if (dead is null)
        {
            return null;
        }

        var now = plugin.GardenTime.Now;
        var ((garden, crop), spots) = (dead.Key, dead.Select(d => d.Spot).ToList());
        var (names, one) = (plugin.Crops.Names, spots.Count == 1);
        var watered = LastWatering.Of(spots[0].Bed) is { How: Certainty.Seen, At: { } at } && at + crop.Wilts < (spots[0].Bed.LookedAt ?? now) ? $"The last watering I saw was {garden.Page.Clock.Past(spots[0].Planter.Really(at))}." : "I didn't see anybody water them in time.";
        var needs = crop.WiltHours is { } hours ? $" {HeaderWords.Capital(names.Kind(crop))} {(names.Several(crop) ? "want" : "wants")} some every *{hours} hours*, and a day after that it's too late." : string.Empty;
        return new($"{FirstCapital(Speech.Name(Some(crop, spots.Count), BedKeys(garden.Home, spots)))} at {Speech.Name(HomeName(garden.Home))} {(spots.TrueForAll(s => s.Reading.Seen) ? "went" : "may have gone")} without water for too long. {(one ? watered.Replace(" them ", " it ", StringComparison.Ordinal) : watered)}{needs}")
        {
            Opens = () => ShowBeds([garden.Home]),
            Chips = [Ask("Remind me to water", "remind me to water my garden", FontAwesomeIcon.Bell), Ask("How often do they need water?", "how often do i need to water")],
        };
    }

    [GeneratedRegex(@"\b(why|what (killed|happened to))\b.*\b(die|died|dead|dying|wither(ed)?|killed|plants?|crops?)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DeathWords();

    /// <summary>Says what a plan's dates come from: how often its crosses take, how long its crops grow, and what's only luck.</summary>
    private CaretakerReply WhyPlan(Asked asked, DateTimeOffset now)
    {
        var all = plugin.CrossPlans.All;
        var use = all.FirstOrDefault(u => asked.Crops.Contains(u.Target)) ?? (openPlan is { } open && all.Contains(open) ? open : null) ?? all.FirstOrDefault(u => u is { DoneAt: null, Rests: false }) ?? all.FirstOrDefault();
        if (use is null || Crops.Find(use.Target) is not { } target)
        {
            return PlansAnswer(asked);
        }

        if (use.DoneAt is not null)
        {
            return PlanAnswer(use, opens: true);
        }

        var names = plugin.Crops.Names;
        var clock = new GardenClock(plugin.GardenTime.Now, TimeZoneInfo.Local);
        var progress = PlansNow(clock.Now).Plans.First(p => p.Use == use).Progress;
        var what = Speech.Name(CrossPage.Thing(use.Aim, names), PlanKey(use));
        List<CaretakerRow> rows = [];
        foreach (var (gives, rule) in use.Strategy.Crosses.OrderByDescending(c => c.Key == use.Target).Take(2))
        {
            if (Crops.Find(gives) is { } crop && Crops.Find(rule.One) is { } one && Crops.Find(rule.Other) is { } other)
            {
                rows.Add(new(names.Seeds(crop), FontAwesomeIcon.Random)
                {
                    Picture = plugin.Crops.Icon(crop),
                    Note = $"A cross of {names.One(one)} and {names.One(other)}",
                    Whole = true,
                    Value = $"{Math.Round(CrossOutlook.Even(rule.Pair, rule.Soil, gives) * 100):0} in 100",
                });
            }
        }

        rows.Add(new($"{HeaderWords.Capital(names.Kind(target))} grow", FontAwesomeIcon.Seedling) { Picture = plugin.Crops.Icon(target), Note = use.Feeds == CrossFeeding.None ? "Without Fish Meal" : "Fish Meal makes it a little less", Value = FirstCapital(CrossPage.Days(target.Grows)) });
        if (progress.Later.Count is > 0 and var later && !use.Keeps)
        {
            rows.Add(new("Plantings still to come", FontAwesomeIcon.CalendarAlt) { Value = $"{later}" });
        }

        if (progress.Behind.TotalDays >= 1)
        {
            rows.Add(new("Waited for you", FontAwesomeIcon.HourglassHalf) { Note = "Each day a ripe bed waits moves the rest on", Whole = true, Value = FirstCapital(CrossPage.Days(progress.Behind)), Tone = Tone.Attention });
        }

        var crosses = use.Strategy.Crosses.Count > 0;
        var words = !crosses ? $"Nothing has to be crossed for your {what}, so the days are only what they need to grow in the beds you have."
            : use is { Keeps: false, Early: { } early, Late: { } late } ? $"New seeds take luck. So I played your plan for {what} through many times, with good luck and with bad. *Half of the time* it was done {Likely(early + progress.Behind, late + progress.Behind, clock)}."
            : $"New seeds take luck. So I played your plan for {what} through many times, with good luck and with bad, and tell you what's likely.";
        return new(words)
        {
            Opens = () =>
            {
                openPlan = use;
                ShowPage(MainTab.GardenPlans);
            },
            Rows = rows,
            Chips = [Ask("How does crossbreeding work?"), Ask("What if I fertilise more?")],
        };
    }

    private CaretakerReply WhyVisits(Asked asked, DateTimeOffset now)
    {
        var estates = plugin.Store.Estates;
        var homes = HomesAsked(asked) is { Count: > 0 } named ? named : estates.All;
        var status = homes.Where(h => !h.Shared).Select(h => estates.Status(h, now)).Where(s => s.State != DemolitionState.Exempt).OrderBy(s => s.Rank).ThenBy(s => s.Remaining).FirstOrDefault();
        if (status is null)
        {
            return VisitsAnswer(asked, now);
        }

        var clock = ClockNow(now);
        var home = status.Estate;
        var days = (int)Estate.DemolitionAfter.TotalDays;
        var words = status switch
        {
            { Official: true } => $"The game says so itself: it wrote to you about {Home(home)}, and I go by its date.",
            { State: DemolitionState.Suspended } => $"Square Enix has stopped demolition for now, so the days don't count at {Home(home)}.",
            _ when home.LastVisitSource == VisitSource.Assumed => $"I haven't seen anybody visit {Home(home)} yet. So I count the *{days} days* from when I first heard of it, to be on the safe side. One visit, and I know better.",
            _ when home.LastVisitSource == VisitSource.Game => $"The game told me how long it is since the last visit to {Home(home)}, and after *{days} days* without one a house is demolished.",
            _ => $"I saw the last visit to {Home(home)} myself, and after *{days} days* without one a house is demolished.",
        };
        List<CaretakerRow> rows = [];
        if (status is { Official: false } && home.LastVisitAt != default)
        {
            rows.Add(new(home.LastVisitSource == VisitSource.Assumed ? "Counted from" : "Last visit", FontAwesomeIcon.DoorOpen) { Value = clock.Date(home.LastVisitAt) });
        }

        if (status.EarliestAt is { } at)
        {
            rows.Add(new(status.Official ? "The game's date" : $"{days} days later", FontAwesomeIcon.CalendarAlt) { Value = clock.Date(at), Tone = status.NeedsAttention ? Tone.Attention : Tone.Plain });
        }

        return new(words) { Opens = () => ShowPage(MainTab.Estates), Rows = rows, Chips = [Ask("Who can visit for me?", "who can reset the demolition timer")] };
    }

    private const string WhatListsHold = "Your lists and projects say what you want. I leave out what you have already, as far as I've seen it, and take the cheapest offers I know.";

    private CaretakerReply WhyShopping(DateTimeOffset now)
    {
        if (plugin.Store.Data.ShoppingHistory.MaxBy(r => r.Ended) is not { } record)
        {
            return new($"I haven't seen a trip of yours yet. {WhatListsHold}") { Chips = [Ask("What do I still need to buy?")] };
        }

        var ending = ShoppingHistory.Ending(record);
        var when = ClockNow(now).Past(record.Ended);
        var words = record.CutOff || record.StoppedBecause is { Length: > 0 }
            ? $"Your last trip, {when}, {(record.CutOff ? "was cut short" : "stopped early")}. {FirstCapital(Sentence(ending.StartsWith("interrupted: ", StringComparison.Ordinal) ? ending["interrupted: ".Length..] : ending))}"
            : record.Unresolved().Count > 0 ? $"Your last trip, {when}, didn't bring everything. {FirstCapital(Sentence(ending))}"
            : $"Your last trip, {when}, went through to the end, and I brought everything.";
        return new(words)
        {
            Rows = record.Wanted > 0 ? [new("Bought", FontAwesomeIcon.ShoppingBasket) { Value = $"{record.Bought} of {record.Wanted}" }, new("Spent", FontAwesomeIcon.Coins) { Value = InGil(record.Spent) }] : [],
            Chips = [Ask("Show me past trips", "show me past trips", FontAwesomeIcon.History), Ask("What do I still need to buy?")],
        };
    }

    private CaretakerReply WhyPrice(Asked asked)
    {
        const string From = "That's what players ask for it now. I look for the cheapest one on every world you can reach, with tax. The board's numbers come from *Universalis*.";
        if (asked.Rest.Trim() is not { Length: > 0 } name || !plugin.CatalogsReady)
        {
            return new(From);
        }

        if (ItemsLike(name) is not ({ Count: > 0 } items, true))
        {
            return new("I only find things by the name the game gives them, and that one I don't know.") { Unsure = true };
        }

        var price = browsePrices.Sure(items[0].ItemId);
        List<CaretakerRow> rows = [];
        if (price.ToCraft is { } craft and > 0)
        {
            rows.Add(new("Its materials cost", FontAwesomeIcon.Hammer) { Value = InGil(craft) });
        }

        if (price.SoldFor is { } sold and > 0)
        {
            rows.Add(new("Sold for lately", FontAwesomeIcon.ChartLine) { Note = "On average", Value = InGil(sold) });
        }

        if (price.SoldADay is { } often)
        {
            rows.Add(new("Sold in a day", FontAwesomeIcon.Store) { Value = often >= 1 ? $"{Math.Round(often):0}" : "Less than one" });
        }

        return new(From) { Rows = rows, Chips = [Ask("How much is it now?", $"how much is a {items[0].Name}")] };
    }

    /// <summary>Says why a reminder may not have come: what's switched off, and when it's quiet.</summary>
    private CaretakerReply WhySilent(DateTimeOffset now)
    {
        var settings = plugin.Configuration;
        List<(string Name, bool On)> all =
        [
            ("Entries close", settings.AlertEntryCloseDay || settings.AlertEntryCloseHour), ("Results are out", settings.AlertResultsOpen), ("A house needs a visit", settings.DemolitionWarnings),
            .. Features.Gardening ? new[] { ("A crop needs water", settings.GardenBeforeWilting || settings.GardenBeforeDying), ("A crop is ready", settings.GardenHarvest != HarvestReminder.Off) } : [],
        ];
        var off = all.Count(r => !r.On);
        var words = !settings.AlertsReachPlayer ? "All my reminders are switched off: in the chat, on the screen and as a sound. So you couldn't hear from me."
            : plugin.Quiet.IsQuiet(now) ? "It's your quiet hours now. I keep what comes up, and tell you when they're over."
            : off > 0 ? $"{(off == 1 ? "One of my reminders is" : $"{HeaderWords.Capital(HeaderWords.Spelled(off))} of my reminders are")} switched off. The others only reach you while the game is running."
            : "They're all switched on. But I can only reach you while the game is running and you're logged in.";
        return new(words)
        {
            Rows = [.. all.Select(r => new CaretakerRow(r.Name, FontAwesomeIcon.Bell) { Value = r.On ? "On" : "Off", Tone = r.On ? Tone.Good : Tone.Plain })],
            Note = settings.QuietHours && !plugin.Quiet.IsQuiet(now) ? "In your quiet hours I stay silent, and tell you afterwards." : null,
            Main = new("Change my reminders", FontAwesomeIcon.Cog, () => plugin.OpenNotificationSettings(0), "reminders"),
        };
    }
}
