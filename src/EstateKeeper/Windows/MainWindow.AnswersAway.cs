using Dalamud.Interface;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>What Caretaker says to "What changed while I was away?" (Renomaly, 2026-12-27: "All of them!").</summary>
internal sealed partial class MainWindow
{
    /// <summary>One thing that changed.</summary>
    /// <param name="Rank">What matters most has the lowest.</param>
    /// <param name="Row">Its line.</param>
    /// <param name="Answer">What Caretaker says about it.</param>
    private sealed record Change(int Rank, CaretakerRow Row, Func<CaretakerReply> Answer);

    private CaretakerReply AwayAnswer(DateTimeOffset now)
    {
        if (plugin.Away is not { } away)
        {
            return new("I haven't seen you leave yet, so I can't compare. Ask me again next time you come back!") { Looks = false, Chips = [Ask("What should I do now?")] };
        }

        List<Change> all = [.. GardenChanges(away, now).Concat(LotteryChanges(away, now)).Concat(PlotChanges(away, now)).Concat(HomeChanges(away, now)).OrderBy(c => c.Rank)];
        var lead = $"You were away for *{away.Words}*";
        if (all.Count == 0)
        {
            return new($"{lead}, and nothing changed. It's all as you left it!") { Glad = true, Chips = [Ask("What should I do now?")] };
        }

        if (all is [var only])
        {
            var answer = only.Answer();
            return answer with { Says = answer.Says.After($"You were away for {away.Words}."), Glad = false };
        }

        var more = all.Count - AwayLines;
        return new($"{lead}. {HeaderWords.Capital(HeaderWords.Spelled(all.Count))} things changed.")
        {
            Rows = [.. all.Take(AwayLines).Select(c => c.Row with { Run = () => plugin.Caretaker.Tell(c.Answer(), c.Row.Title) })],
            Chips = [Ask("What should I do now?")],
            Note = more > 0 ? $"And {(more == 1 ? "one more thing" : $"{HeaderWords.Spelled(more)} more things")}, less important." : null,
        };
    }

    private const int AwayLines = 6;

    private IEnumerable<Change> GardenChanges(TimeAway away, DateTimeOffset now)
    {
        // The gardens' clock can be another one in a test world.
        var shift = now - plugin.GardenTime.Now;
        List<HomeGarden> At(DateTimeOffset time) => [.. GardensNow().Homes.Where(h => !h.Page.Garden.NotInRounds).Select(h => h with { Page = new GardenPage(h.Page.Garden, time - shift, TimeZoneInfo.Local, plugin.Crops.Name) })];
        foreach (var news in GardenNews.Between(At(away.From), At(away.To)).GroupBy(n => n.News))
        {
            var homes = news.ToList();
            var beds = homes.SelectMany(n => n.Beds).ToList();
            var keys = homes.SelectMany(n => BedKeys(n.Home, n.Beds)).ToArray();
            var same = beds.Select(b => b.Bed.Growing?.Id).Distinct().Count() == 1 && beds[0].Bed.Growing is { } crop ? Some(crop, beds.Count) : SpelledCount(beds.Count, "crop");
            var where = homes is [var one] ? Home(one.Home) : $"{HeaderWords.Spelled(homes.Count)} gardens";
            var (does, icon, tone, tells) = news.Key switch
            {
                CropNews.Died => ("probably died", FontAwesomeIcon.TintSlash, Tone.Lost, $"at {where} had no water for more than a day after wilting, so {(beds.Count == 1 ? "it" : "they")} probably died."),
                CropNews.Wilted => ("began to wilt", FontAwesomeIcon.Tint, Tone.Lost, $"at {where} began to wilt. Water {(beds.Count == 1 ? "it" : "them")} soon, or {(beds.Count == 1 ? "it dies" : "they die")}."),
                _ => ("got ready", FontAwesomeIcon.Seedling, Tone.Good, $"at {where} {(beds.Count == 1 ? "is" : "are")} ready to harvest."),
            };
            yield return new(
                news.Key == CropNews.Ripened ? 4 : (int)news.Key,
                new($"{HeaderWords.Capital(same)} {does}", icon) { Note = homes is [var only] ? HomeText.Name(only.Home) : $"{HeaderWords.Capital(HeaderWords.Spelled(homes.Count))} gardens", Tone = tone, Keys = keys },
                () => new($"{Speech.Name(HeaderWords.Capital(same), keys)} {tells}")
                {
                    Opens = () => ShowBeds(homes.Select(h => h.Home)),
                    Main = SeeTo([.. homes.Select(h => h.Home)]),
                    Chips = news.Key == CropNews.Died ? [Ask("When do crops die?", "how long until a crop dies")] : [],
                });
        }
    }

    private IEnumerable<Change> LotteryChanges(TimeAway away, DateTimeOffset now)
    {
        var state = plugin.Store.Clock.StateAt(away.To);
        if (state.PhaseStartedAt <= away.From)
        {
            yield break;
        }

        var clock = ClockNow(now);
        var results = state.Phase == LotteryPhase.Results ? state.PhaseStartedAt : state.Cycle.EntryStartsAt - (state.Cycle.EndsAt - state.Cycle.ResultsStartAt);
        if (results > away.From)
        {
            var mine = plugin.Store.Entries.All.Where(e => plugin.Store.Clock.CycleFrom(e.CycleStart).ResultsStartAt == results).ToList();
            yield return new(
                mine.Count > 0 ? 2 : 6,
                new("The results came out", FontAwesomeIcon.Eye) { Note = mine.Count > 0 ? $"You had {SpelledCount(mine.Count, "entry").Replace("entrys", "entries", StringComparison.Ordinal)}" : null, Value = clock.Brief(results, comma: false), Tone = mine.Count > 0 ? Tone.Attention : Tone.Plain, Keys = [.. mine.Select(e => EntrantKey(e.CharacterId))] },
                () => mine.Count > 0 ? EntriesAnswer(now) : DatesAnswer(now));
        }

        if (state.Phase == LotteryPhase.Entry)
        {
            yield return new(5, new("The lottery opened again", FontAwesomeIcon.Ticket) { Note = $"Entries close {clock.Brief(state.PhaseEndsAt, comma: false)}", Value = clock.Brief(state.PhaseStartedAt, comma: false) }, () => DatesAnswer(now));
        }
    }

    private IEnumerable<Change> PlotChanges(TimeAway away, DateTimeOffset now)
    {
        foreach (var watch in plugin.WatchesSinceAway(now).Where(w => w.Place is not null))
        {
            var place = watch.Place!;
            if (plugin.Store.Watchlist.All.FirstOrDefault(w => w.District == place.District && w.Ward == place.Ward && w.Plot == place.Plot) is not { } watched)
            {
                continue;
            }

            var plot = new PlotSpot(watched.World, watched.District, watched.Ward, watched.Plot);
            var sold = watch.Kind == SummaryRowKind.WatchSold;
            yield return new(
                sold ? 3 : 5,
                new(watch.Kind switch
                {
                    SummaryRowKind.WatchSold => $"{place.Short} was sold",
                    SummaryRowKind.WatchOpened => $"{place.Short} takes entries",
                    _ => $"{place.Short} got busier",
                },
                FontAwesomeIcon.Star)
                { Note = sold ? "You were watching it" : watch.Detail.Length > 0 ? $"It {watch.Detail} before" : "You're watching it", Value = watch.Value, Keys = [RowKey(plot)] },
                () => PlotAnswer(plot, now));
        }

        if (PlotsWorld is not { } world || plugin.Store.LiveWorld(world) is null)
        {
            yield break;
        }

        var filter = new PlotFilter { Cycle = PlotCycle.All, Sort = plugin.Store.Data.PlotFilter.Sort };
        var fresh = PlotsFor(world, filter, now).Where(p => p.Live is { } live && live.FirstSeen > away.From && live.FirstSeen <= away.To).OrderByDescending(p => p.Live!.FirstSeen).ToList();
        if (fresh.Count == 0)
        {
            yield break;
        }

        yield return new(
            7,
            new($"{HeaderWords.Capital(SpelledCount(fresh.Count, "plot"))} came up for sale", FontAwesomeIcon.MapMarkerAlt) { Note = world, Keys = [.. fresh.Select(p => RowKey(p.At))] },
            () => new($"{Speech.Name(HeaderWords.Capital(SpelledCount(fresh.Count, "plot")), [.. fresh.Take(AnswerLines).Select(p => RowKey(p.At))])} came up for sale on {world} while you were away.")
            {
                Opens = () =>
                {
                    (plotsWatching, plotsComparing, openPlot, plotSearchText) = (false, false, null, string.Empty);
                    plugin.Store.Data.PlotFilter.CopyFrom(filter);
                    plugin.Store.Save();
                    ShowPage(MainTab.Plots);
                },
                Rows = [.. fresh.Take(AnswerLines).Select(p => RowOf(p))],
                Chips = [Ask("Which plot has the best odds?")],
            });
    }

    private IEnumerable<Change> HomeChanges(TimeAway away, DateTimeOffset now)
    {
        var estates = plugin.Store.Estates;
        foreach (var warning in estates.DueWarnings(away.From, away.To))
        {
            if (estates.Statuses(now).FirstOrDefault(s => s.Estate.Id == warning.Estate.Id) is { NeedsAttention: true } status)
            {
                yield return new(3, VisitRow(status, now) with { Title = $"{HomeText.Name(status.Estate)} needs a visit" }, () => VisitsAnswer(new Asked(AskTopic.Visits, string.Empty) { Homes = [status.Estate.Id] }, now));
            }
        }

        foreach (var chore in ChoreTicks.CameDue(plugin.Store.Chores, away.From, away.To).Where(c => c.IsDue(now)))
        {
            yield return new(6, ChoreRow(chore), () => ChoreAnswer(chore));
        }

        // The prices were looked up when the player came back.
        var cheaper = plugin.Store.Data.Wishlist.Where(w => w.PriceDrop is { } drop && drop.SeenAt > away.From && !string.IsNullOrEmpty(w.Name)).ToList();
        if (cheaper.Count > 0)
        {
            yield return new(
                7,
                new(cheaper.Count == 1 ? $"{cheaper[0].Name} got cheaper" : $"{HeaderWords.Capital(SpelledCount(cheaper.Count, "piece"))} got cheaper", FontAwesomeIcon.Coins) { Note = cheaper.Count == 1 ? "It's on your list" : "They're on your lists", Value = cheaper.Count == 1 ? Gil.Short(cheaper[0].PriceDrop!.Price) : null, Tone = Tone.Good },
                () => new(cheaper.Count == 1
                    ? $"{Speech.Name(cheaper[0].Name)} sells for *{InGil(cheaper[0].PriceDrop!.Price)}* now{(cheaper[0].PriceDrop!.World is { } there ? $" on {there}" : string.Empty)}. Your list has it at {InGil(cheaper[0].PriceDrop!.Reference)}."
                    : $"{Speech.Name(HeaderWords.Capital(SpelledCount(cheaper.Count, "piece")))} on your lists got cheaper.")
                {
                    Rows = cheaper.Count == 1 ? [] : [.. cheaper.Take(AnswerLines).Select(w => new CaretakerRow(w.Name, FontAwesomeIcon.Coins) { Note = $"{InGil(w.PriceDrop!.Reference)} before", Value = Gil.Short(w.PriceDrop!.Price), Tone = Tone.Good })],
                    Chips = [Ask("What do I still need to buy?")],
                });
        }
    }
}
