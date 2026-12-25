using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;
using EstateKeeper.Core.Watchlist;

namespace EstateKeeper.Windows;

/// <summary>
/// House Hunt's first page, This cycle (Renomaly approved the Daylight mock-ups, 2026-12-23): every goal with the characters
/// who enter for it and the next thing to do for each, then what changed on the watchlist. Once results are out it's a to-do
/// list by character. Every size here is at 100% UI scale.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>An island on the header's picture that stands for a character.</summary>
    /// <param name="District">The district of their plot.</param>
    /// <param name="Share">Where its middle is, as a share of the window's width.</param>
    /// <param name="Name">What's on the tag over it.</param>
    /// <param name="Fill">The tag's colour.</param>
    /// <param name="Ink">The colour of its letters.</param>
    /// <param name="Done">Whether the tag has a tick.</param>
    /// <param name="Won">Whether they have won the plot, and still have to claim it.</param>
    private readonly record struct HuntIsle(ResidentialDistrict District, float Share, string Name, Vector4 Fill, Vector4 Ink, bool Done, bool Won = false);

    /// <summary>A character's place on the page: a column in a large window, a row in a smaller one.</summary>
    /// <param name="Group">The goal they enter for.</param>
    /// <param name="Row">The character, or null when nobody enters for the goal.</param>
    /// <param name="Note">The line at the end of the goal's heading.</param>
    /// <param name="Brief">A shorter one.</param>
    private sealed record HuntCell(HuntGroup Group, HuntRow? Row, string Note, string Brief);

    /// <summary>What is known about a plot's lottery, for one of the player's characters.</summary>
    /// <param name="Count">Its entries, such as "5 entries", or why there's no count.</param>
    /// <param name="Age">When somebody saw it, such as "observed 18m ago", in fewer and fewer words, or nothing.</param>
    /// <param name="Chance">The character's own chance to win it, if it's known.</param>
    /// <param name="Any">The chance that one of the player's characters wins it, if it's known.</param>
    /// <param name="Rough">Whether the chance is only a rough one, with little data behind it so far.</param>
    /// <param name="About">What there is to say about the chance when it's pointed at.</param>
    private sealed record HuntRead(string Count, IReadOnlyList<string> Age, double? Chance, double? Any, bool Rough, string? About)
    {
        /// <summary>Gets what the count means for the player, when it's how the plot stands that is said in its place.</summary>
        public Tone CountTone { get; init; }

        /// <summary>Gets whether that was too long ago to rely on.</summary>
        public Tone AgeTone { get; init; }
    }

    /// <summary>A plot the player follows, on the strip under the goals.</summary>
    /// <param name="Plot">The plot.</param>
    /// <param name="Size">Its size and a comma, for where there's room.</param>
    /// <param name="Note">What there is to say about it, such as "9 entries, 2 more today".</param>
    /// <param name="Read">What is known about its lottery, or null when it isn't for sale.</param>
    private sealed record HuntWatch(WatchedPlot Plot, string Size, string Note, HuntRead? Read);

    /// <summary>A plot to enter for instead.</summary>
    /// <param name="Plot">The plot.</param>
    /// <param name="Read">What is known about its lottery.</param>
    private readonly record struct HuntOption(HuntPlot Plot, HuntRead Read);

    // How often the page is worked out again. An action on it does that at once.
    private const long HuntRefreshMs = 1_000;

    // The fixed line at the foot, with the way to past lotteries and the dates.
    private const float HuntFootTall = 30;

    private HuntBoard hunt = HuntBoard.Empty;
    private HuntSources? huntFrom;

    // Who won, entered for or picked each plot, for the list of plots and a plot's own details.
    private IReadOnlyDictionary<string, IReadOnlyList<PlotEntrant>> plotTies = new Dictionary<string, IReadOnlyList<PlotEntrant>>();
    private IReadOnlyList<HuntCell> huntCells = [];
    private IReadOnlyList<HuntCell> huntEarlier = [];
    private IReadOnlyList<HuntWatch> huntWatching = [];
    private readonly Dictionary<ulong, HuntRead> huntReads = [];
    private long huntAt = long.MinValue;

    // What fills the page while there's one character on it, or nobody. Null until it has room for them.
    private IReadOnlyList<HuntOption>? huntOptions;

    // Whose islands the header shows: the plots of the player's characters, else those they watch.
    private IReadOnlyList<ResidentialDistrict> huntDistricts = AllDistricts;

    // Whether a yellow Travel has been drawn: a page has one main button.
    private bool huntLed;

    /// <summary>Works out who enters for what again, once a second while a page shows it.</summary>
    private void RefreshHunt(LotteryState state, DateTimeOffset now)
    {
        if ((page is MainTab.Overview or MainTab.Plots or MainTab.Planner || Details.IsOpen) && Environment.TickCount64 >= huntAt + HuntRefreshMs)
        {
            WorkOutHunt(state, now);
        }
    }

    private void WorkOutHunt(LotteryState state, DateTimeOffset now)
    {
        huntAt = Environment.TickCount64;
        var store = plugin.Store;
        var entering = state.Phase == LotteryPhase.Entry;
        huntFrom = HuntSourcesFor(state, now) with
        {
            Plots = !entering ? [] :
            [
                .. store.Characters.All.Select(c => c.HomeWorldName).Where(w => w.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
                    .SelectMany(w => OpportunitiesOf(w, now))
                    .Where(o => !RuledOut(o.Plot.World, o.Plot.District, o.Plot.Ward, o.Plot.Plot)),
            ],
        };
        hunt = HuntBoard.Build(huntFrom);
        plotTies = PlotEntrants.ByPlot(huntFrom, hunt);

        huntReads.Clear();
        foreach (var row in entering ? hunt.Rows : [])
        {
            if (row.Plot is { } plot)
            {
                huntReads[row.CharacterId] = ReadHunt(plot, row.CharacterId, row.Suggested, now);
            }
        }

        List<HuntCell> cells = [];
        foreach (var group in hunt.Groups)
        {
            var together = entering
                ? HuntWords.Together(group, p => group.Rows.Where(r => !r.Suggested && r.Plot?.Key == p.Key).Select(r => huntReads.GetValueOrDefault(r.CharacterId)?.Any).FirstOrDefault())
                : null;
            var (note, brief) = (HuntWords.Note(group, together, brief: false), HuntWords.Note(group, together, brief: true));
            cells.AddRange(group.Rows.Count == 0 ? [new HuntCell(group, null, note, brief)] : group.Rows.Select(r => new HuntCell(group, r, note, brief)));
        }

        huntCells = cells;
        var earlier = new HuntGroup(null, hunt.Earlier, []);
        huntEarlier = [.. hunt.Earlier.Select(r => new HuntCell(earlier, r, string.Empty, string.Empty))];
        huntWatching = entering ? WatchedNow(now) : [];
        huntOptions = entering ? null : [];
        huntDistricts = DistrictsOf(hunt.Rows.Select(r => r.Plot).OfType<HuntPlot>().Select(p => p.District))
            ?? DistrictsOf(store.Watchlist.All.Select(w => w.District))
            ?? AllDistricts;
    }

    /// <summary>Gets what the board is made from, without any plots to suggest.</summary>
    private HuntSources HuntSourcesFor(LotteryState state, DateTimeOffset now)
    {
        var store = plugin.Store;
        var characters = store.Characters.All;
        return new HuntSources
        {
            Now = state,
            Goals = store.Data.Budgets,
            Characters = characters,
            Entries = store.Entries,
            Choices = store.Choices,
            Homes = store.Estates.All,
            Gil = store.Data.Gil,
            Weight = p => WatchedPlot.WeightOf(store.Watchlist.Find(p.World, ToPlacard(p))?.Want ?? PlotWant.Normal),
            Find = store.FindLive,
            News = PlotNewsOf,
            Playing = LoggedInCharacter,
            Reached = GoalWins.Before(state.Cycle.EntryStartsAt, store.Data.Budgets, store.Entries, characters, now),
        };
    }

    /// <summary>Gets whether the plots for sale on a world are known.</summary>
    private PlotNews PlotNewsOf(string world) =>
        world.Length == 0 || plugin.Store.LiveWorld(world) is not null ? PlotNews.Known
            : plugin.Configuration.WatchedWorlds.Contains(world, StringComparer.OrdinalIgnoreCase) ? PlotNews.Awaited
            : PlotNews.NotWatched;

    /// <summary>Has the page worked out again, because the player changed something on it.</summary>
    private void HuntChanged()
    {
        plugin.Store.Save();
        huntAt = long.MinValue;
        placeNotesAt = long.MinValue;
        watchCacheAt = default;
    }

    /// <summary>Reads what is known about a plot's lottery.</summary>
    /// <param name="plot">The plot.</param>
    /// <param name="who">The content id of the character it's for, or 0 for a plot nobody enters for.</param>
    /// <param name="idea">Whether they haven't chosen it, so it isn't counted among the player's entries yet.</param>
    /// <param name="now">The time.</param>
    private HuntRead ReadHunt(HuntPlot plot, ulong who, bool idea, DateTimeOffset now)
    {
        if (plot.Live is not { } live)
        {
            return new HuntRead("no count", [], null, null, false, null);
        }

        var outlook = OutlookOf(live, now);
        var status = plugin.Store.Status(live, now);
        var reading = PlotReading.Of(live, status, outlook);
        var (count, tone) = ("no count yet", Tone.Plain);
        IReadOnlyList<string> age = [];
        if ((outlook?.Count.Reported ?? (outlook is null ? live.Entries : null)) is { } entries)
        {
            count = EntriesText(entries);
            age = outlook?.CountAge is { } old ? OddsFormat.Observed(old) : [];
        }
        else if (!status.InCurrentLottery)
        {
            (count, tone) = (reading.Status.Brief.ToLowerInvariant(), reading.Status.Tone);
            age = status.ObservedAt is { } seen ? OddsFormat.Observed(now - seen, last: true) : [];
        }

        // The chance is for every entry of the player's on the plot, and each of them has an equal share of it. A character
        // who has only been suggested the plot would come on top of those.
        var open = outlook is { Count.EntriesOpen: true, ProjectedChance: not null };
        var any = open ? outlook!.ProjectedChance : outlook?.CurrentChance;
        var beside = hunt.Rows.Where(r => r.CharacterId != who && r.Plot?.Key == plot.Key).ToList();
        var counted = outlook is null or { Hypothetical: true } ? 0 : outlook.OddsEntries - (idea ? 0 : 1);
        var others = Math.Max(beside.Count(r => !r.Suggested), counted) + (idea && who != 0 ? beside.Count(r => r.Suggested) : 0);
        double? Own(double? chance) => chance is not { } p ? null : p <= 0 ? 0 : 1 / ((outlook!.OddsEntries * (1 - p) / p) + others + 1);

        List<string> about = [];
        var rough = open && outlook!.Confidence.Level is ConfidenceLevel.Low or ConfidenceLevel.InsufficientData && any is not null;
        if (open)
        {
            if (Own(outlook!.ProjectedChanceLow) is { } low && Own(outlook.ProjectedChanceHigh) is { } high)
            {
                about.Add($"Likely {OddsFormat.Between(low, high)}");
            }

            if (outlook.Projected is { } final)
            {
                about.Add(final.Low == final.High ? $"{final.Likely} entries expected at close" : $"{final.Low} to {final.High} entries expected at close");
            }
        }

        if (rough)
        {
            about.Add("A rough estimate, little data so far");
        }

        return new HuntRead(count, age, Own(any), any, rough, about.Count == 0 ? null : string.Join('\n', about))
        {
            CountTone = tone,
            AgeTone = reading.Doubt?.Tone ?? Tone.Plain,
        };
    }

    private static string EntriesText(int? entries) => entries is { } n ? $"{n} {(n == 1 ? "entry" : "entries")}" : "no count yet";

    private IReadOnlyList<WatchStatus> watchCache = [];
    private DateTimeOffset watchCacheAt;
    private int watchCacheCount = -1;

    /// <summary>
    /// The watchlist, those worth a look first (WatchlistPriority), worked out at most every 30 seconds: the day-ago entry
    /// counts come from the lottery history, which is too big to scan every frame.
    /// </summary>
    private IReadOnlyList<WatchStatus> WatchStatuses(DateTimeOffset now)
    {
        var watched = plugin.Store.Watchlist.All;
        if (watched.Count == watchCacheCount && now - watchCacheAt < TimeSpan.FromSeconds(30))
        {
            return watchCache;
        }

        var goals = plugin.Store.Profile().Goals;
        var observations = plugin.Store.History.Data.Observations;
        var statuses = new List<WatchStatus>(watched.Count);
        foreach (var plot in watched)
        {
            var opportunity = OpportunitiesOf(plot.World, now)
                .FirstOrDefault(o => o.Plot.District == plot.District && o.Plot.Ward == plot.Ward && o.Plot.Plot == plot.Plot);
            var live = opportunity?.Plot;
            var fits = live is not null && goals.Any(g => HousingGoals.Wants(g, live));
            var isNew = live is not null && now - live.FirstSeen < WatchlistPriority.Window;
            var added = live is { IsLottery: true }
                ? WatchlistPriority.EntriesAdded(observations, plot.World, plot.District, plot.Ward, plot.Plot, plugin.Store.Clock.CycleAt(now).EntryStartsAt, live.Entries, now)
                : null;
            statuses.Add(new WatchStatus(plot, live is not null, fits, live?.Entries, isNew, added));
        }

        watchCache = WatchlistPriority.Order(statuses);
        watchCacheAt = now;
        watchCacheCount = watched.Count;
        return watchCache;
    }

    /// <summary>The plots on the watchlist, those worth a look first, then those a character already has.</summary>
    private List<HuntWatch> WatchedNow(DateTimeOffset now)
    {
        List<HuntWatch> plain = [], ours = [];
        var home = plugin.Store.Characters.Find(LoggedInCharacter)?.HomeWorldName ?? plugin.Configuration.WatchedWorlds.FirstOrDefault();
        foreach (var status in WatchStatuses(now))
        {
            var plot = status.Plot;
            var live = plugin.Store.FindLive(plot.World, plot.District, plot.Ward, plot.Plot);
            var size = $"{live?.Size ?? plot.Size}, ";
            var elsewhere = home is null || home.Equals(plot.World, StringComparison.OrdinalIgnoreCase) ? string.Empty : $", {plot.World}";
            if (live is null || !status.ForSale)
            {
                var why = PlotNewsOf(plot.World) switch
                {
                    PlotNews.Awaited => "waiting for PaissaDB",
                    PlotNews.NotWatched => "world not watched",
                    _ => "not for sale now",
                };
                plain.Add(new HuntWatch(plot, size, why + elsewhere, null));
                continue;
            }

            var at = HuntPlot.Of(live);
            var on = hunt.Rows.FirstOrDefault(r => !r.Suggested && r.Plot?.Key == at.Key);
            var read = ReadHunt(at, on?.CharacterId ?? 0, on is null, now);
            var change = on is not null ? on.Step == HuntStep.Entered ? $", {on.First} entered" : $", {on.First}'s choice"
                : status.EntriesAdded is > 0 and var more ? $", {more} more today"
                : status.NewlyForSale ? ", new today"
                : string.Empty;
            (on is null ? plain : ours).Add(new HuntWatch(plot, size, read.Count + change + elsewhere, read));
        }

        return [.. plain, .. ours];
    }

    /// <summary>
    /// Gets a few more plots for a page with little on it, the best chance first: for the only character, while they have one
    /// to choose, those the list behind Choose begins with, and without anybody the best there are.
    /// </summary>
    private IReadOnlyList<HuntOption> OptionsNow(DateTimeOffset now)
    {
        const int Most = 4;
        var (who, plots) = (0ul, Enumerable.Empty<HuntPlot>());
        if (huntCells is [{ Row: { Step: HuntStep.NoPlot or HuntStep.ToEnter, Plot: { } own } row, Group.Goal: var goal }] && huntFrom is { } from)
        {
            (who, plots) = (row.CharacterId, hunt.PlotsFor(from, goal, row.CharacterId).Where(p => p.Key != own.Key));
        }
        else if (huntCells.Count == 0 && huntEarlier.Count == 0)
        {
            var open = OpportunitiesOf(PlotsWorld ?? string.Empty, now)
                .Where(o => o.Open && o.Eligibility.Status != EligibilityStatus.Ineligible && !RuledOut(o.Plot.World, o.Plot.District, o.Plot.Ward, o.Plot.Plot));
            plots = Opportunities.Order(open, PlotSort.BestOdds).Select(o => HuntPlot.Of(o.Plot));
        }

        return [.. plots.Take(Most).Select(p => new HuntOption(p, ReadHunt(p, who, idea: true, now))).OrderByDescending(o => o.Read.Chance ?? -1)];
    }

    // The options stand beside the character in a large window only.
    private const float OptionsFrom = 1000;

    // How much of the page's width the character has then.
    private const float OptionsStart = 0.46f;

    private IReadOnlyList<HuntOption> HuntOptions => huntOptions ??= OptionsNow(DateTimeOffset.UtcNow);

    private IReadOnlyList<HuntOption> OptionsBeside =>
        huntCells.Count == 1 && mainWindow.X >= OptionsFrom && HuntHeader(mainWindow.X, mainWindow.Y) == HeaderKind.Islands ? HuntOptions : [];

    /// <summary>Gets what the page's header holds in a window of a size.</summary>
    private HeaderKind HuntHeader(float width, float height) =>
        HeaderShape.ForHunt(Theme.Display, width, height, hunt.Rows.Any() ? huntCells.Count : 0, huntEarlier.Count > 0);

    /// <summary>Gets the first names of who has won and still has to claim it.</summary>
    private IReadOnlyList<string> HuntWinners() => [.. hunt.Rows.Where(r => r.Step == HuntStep.Won).Select(r => r.First)];

    /// <summary>Gets the islands of everyone who has a plot, each with a name tag that says how they stand.</summary>
    private IReadOnlyList<HuntIsle> HuntIsles()
    {
        var light = Theme.Of(Palette.Mist.OnBright);
        var dark = HuntNight ? Theme.Of(Rgb.Parse("#0B2436")) : light;
        List<HuntIsle> isles = [];
        var options = OptionsBeside;
        if (options.Count > 0)
        {
            // Over the plots beside the character stands the island of the first. It's nobody's, so it has no tag.
            isles.Add(new HuntIsle(options[0].Plot.District, (OptionsStart + 1) / 2, string.Empty, default, default, false));
        }

        for (var i = 0; i < huntCells.Count; i++)
        {
            if (huntCells[i].Row is not { Plot: { } plot } row)
            {
                continue;
            }

            var isle = new HuntIsle(plot.District, options.Count > 0 ? OptionsStart / 2 : (i + 0.5f) / huntCells.Count, row.First, Theme.Text, light, false);
            isles.Add(row.Step switch
            {
                HuntStep.Won => isle with { Name = $"{row.First} won", Fill = Theme.Accent, Won = true },
                HuntStep.Entered or HuntStep.Claimed => isle with { Done = true },
                HuntStep.ToEnter => isle,
                HuntStep.NoPlot or HuntStep.ToCheck => isle with { Name = $"{row.First}?", Fill = dark, Ink = Theme.Text },
                _ => isle with { Fill = dark, Ink = Theme.Text },
            });
        }

        return isles;
    }

    /// <summary>Draws the page over the window's full width.</summary>
    private void DrawHunt(DateTimeOffset now, LotteryState state)
    {
        RefreshHunt(state, now);
        huntLed = false;
        var scale = ImGuiHelpers.GlobalScale;
        var window = ImGui.GetWindowSize();
        var top = ImGui.GetCursorPosY() <= ImGui.GetCursorStartPos().Y + 1 ? 0 : ImGui.GetCursorPosY();
        var at = ImGui.GetWindowPos() + new Vector2(0, top);
        var room = new Vector2(window.X, window.Y - top);
        var width = room.X / scale;
        var side = HuntSide(width);
        ImGui.PushClipRect(at, at + room, false);
        ImGui.SetCursorScreenPos(at);
        var more = false;
        ImGui.SetNextWindowContentSize(new Vector2(room.X - (side * scale), 0));
        using (var content = ImRaii.Child("##hunt", new Vector2(room.X, room.Y - (HuntFootTall * scale)), false))
        {
            if (content)
            {
                DrawHuntNotices(side, now, state);
                using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
                if (huntCells.Count == 0 && huntEarlier.Count == 0)
                {
                    DrawNoHunt(width, side, state);
                }
                else if (HuntHeader(mainWindow.X, mainWindow.Y) == HeaderKind.Islands)
                {
                    DrawHuntColumns(width, state, now);
                }
                else
                {
                    DrawHuntRows(width, state, now);
                }

                DrawHuntStrip(width, side, state);
                more = ImGui.GetScrollY() < ImGui.GetScrollMaxY() - 1;
            }
        }

        DrawHuntFoot(new Lettering(ImGui.GetWindowDrawList(), at + new Vector2(0, room.Y - (HuntFootTall * scale))), width, side, state, more);
        ImGui.PopClipRect();
    }

    private static float HuntSide(float width) => width < 700 ? 18 : 32;

    /// <summary>What isn't working for the player, and the entry being recorded, over the goals.</summary>
    private void DrawHuntNotices(float side, DateTimeOffset now, LotteryState state)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var start = ImGui.GetCursorPosY();
        var from = start + (12 * scale);
        ImGui.SetCursorPosY(from);
        ImGui.Indent(side * scale);
        DrawNotices(now);
        DrawPlacardOffer(now, state);
        if (draft is not null)
        {
            DrawEntryForm(now);
            ImGuiHelpers.ScaledDummy(4f);
        }

        ImGui.Unindent(side * scale);
        if (ImGui.GetCursorPosY() <= from + 1)
        {
            ImGui.SetCursorPosY(start);
        }
    }

    /// <summary>What the page says while there's nobody to enter: where to start, or that this lottery went by.</summary>
    private void DrawNoHunt(float width, float side, LotteryState state)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var start = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        var entering = state.Phase == LotteryPhase.Entry;
        var starting = entering || plugin.Store.Data.Budgets.Count == 0;
        var (title, words) = starting
            ? ("What are you looking for?", "Set a goal, such as a small house of your own or a larger plot for your Free Company. EstateKeeper then finds the plot with the best chance for each of your characters.")
            : ("Nobody entered this time", "Your characters and what is left to do for them show here once they have entered.");
        pen.Write(fonts.Heading, side, 18, 26.4f, Theme.Pale, title);
        var y = 18 + 26.4f + 5;

        // In a large window the best plots there are now stand beside it.
        var (right, options) = (width - side, 0f);
        if (width >= OptionsFrom && HuntOptions.Count > 0)
        {
            var left = right - 480;
            pen.Write(fonts.Heading, left, 18, 26.4f, Theme.Pale, BestWords);
            options = DrawHuntOptions(pen, left, right, 52, 33, goal: null) + 12;
            right = left - 40;
        }

        foreach (var line in pen.Wrap(fonts.Body, words, Math.Min(560, right - side)))
        {
            pen.Write(fonts.Body, side, y, 21, Theme.Text, line);
            y += 21;
        }

        y += 14;
        if (starting)
        {
            using var shape = new Widgets.Buttons(tall: 36);
            ImGui.SetCursorScreenPos(pen.At(side, y));
            var add = Widgets.PrimaryButton("New goal##hunt");
#if TEST_COMMANDS
            Qa.TestHook.Press("hunt.new-goal", ref add);
#endif
            if (add)
            {
                ImGui.OpenPopup("##new-goal");
            }

            ImGui.SetCursorScreenPos(new Vector2(ImGui.GetItemRectMax().X + (10 * scale), pen.At(0, y).Y));
            if (Widgets.Button("Browse plots##hunt"))
            {
                OpenAllPlots();
            }

            y += 36 + 20;
        }

        y = Math.Max(y, options);
        DrawNewGoalMenu(plugin.Store.Data.Budgets);
        ImGui.SetCursorScreenPos(start + new Vector2(0, y * scale));
    }

    /// <summary>Opens the Plots page as the player left it, on the plots for one lottery.</summary>
    /// <param name="next">Whether that's the next one.</param>
    private void OpenAllPlots(bool next = false)
    {
        plugin.Store.Data.PlotFilter.Cycle = next ? PlotCycle.Next : PlotCycle.This;
        plotsShown = default;
        Navigate(NavTarget.Open(MainTab.Plots));
    }

    /// <summary>
    /// The strip under the goals, down to the page's foot: the plots the player follows, or while results are out what the
    /// next lottery brings.
    /// </summary>
    private void DrawHuntStrip(float width, float side, LotteryState state)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var start = ImGui.GetCursorScreenPos();
        var rest = (ImGui.GetWindowHeight() - ImGui.GetCursorPosY()) / scale;
        var draw = ImGui.GetWindowDrawList();
        var beside = width >= BesideFrom && (state.Phase == LotteryPhase.Results || HuntHeader(mainWindow.X, mainWindow.Y) == HeaderKind.Islands);
        const float heading = 42;

        // A little less for each plot where that shows a second one in the smallest window.
        var line = Theme.Display == DisplayOption.Minimal ? 28f : rest - heading is >= 58 and < 66 ? 29f : 33f;
        var fits = (int)((rest - heading) / line);
        var rows = Math.Min(huntWatching.Count, fits >= 1 ? fits : 3);
        var needed = beside ? 76
            : state.Phase == LotteryPhase.Results ? heading + 52
            : heading + (Math.Max(1, rows) * line);
        var tall = Math.Max(rest, needed);
        draw.AddRectFilled(start, start + (new Vector2(width, tall) * scale), ImGui.GetColorU32(Theme.Surface));
        var pen = new Lettering(draw, start);
        if (state.Phase == LotteryPhase.Results)
        {
            DrawNextSunrise(pen, width, side, beside ? Math.Min(tall, HuntHeader(mainWindow.X, mainWindow.Y) == HeaderKind.Islands ? tall : 76) : 0, state);
        }
        else if (beside)
        {
            DrawWatchingLine(pen, width, side, tall);
        }
        else
        {
            DrawWatchingRows(pen, width, side, rows, line);
        }

        if (!beside)
        {
            DrawFootView(pen.At(0, needed), pen.At(width, tall));
        }

        ImGui.SetCursorScreenPos(start + new Vector2(0, tall * scale));
    }

    private const string BestWords = "Best chances now";

    /// <summary>More plots to enter for, one on each line. A click on one opens its details. Returns where they end.</summary>
    /// <param name="pen">What to write with.</param>
    /// <param name="left">Where the lines start.</param>
    /// <param name="right">Where they end.</param>
    /// <param name="y">Where the first one is.</param>
    /// <param name="line">How tall each is.</param>
    /// <param name="goal">The goal they fit, or null when who can buy them isn't settled.</param>
    private float DrawHuntOptions(Lettering pen, float left, float right, float y, float line, Budget? goal)
    {
        const float Out = 8, Wide = 40, Tall = 25;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        foreach (var (plot, read) in HuntOptions)
        {
            if (y > 0)
            {
                Widgets.Rule(pen.At(left, y), (right - left) * scale);
            }

            var address = HousingInfo.ShortAddress(plot.District, plot.Ward, plot.Number);
            ImGui.SetCursorScreenPos(pen.At(left - Out, y));
            var clicked = ImGui.InvisibleButton($"##hunt-option-{plot.Key}", new Vector2(right - left + (2 * Out), line) * scale);
#if TEST_COMMANDS
            Qa.TestHook.Press($"hunt.option.{address}", ref clicked);
#endif
            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.LightRow(pen.At(left, y), pen.At(right, y + line));
            }

            Widgets.Outline(pen.At(left - Out, y), pen.At(right + Out, y + line), 8 * scale);
            var chance = DrawHuntChance(pen, fonts.Stat, right, y, line, read, HuntAlign.Right);
            DrawRowPicture(plot.District, pen.At(left, y + ((line - Tall) / 2)), new Vector2(Wide, Tall));
            var after = pen.Write(fonts.Strong, left + Wide + 10, y, line, Theme.Text, address) + 11;
            AddressTip(pen.At(left, y), pen.At(after, y + line), plot.District, plot.Ward, plot.Number);
            var buyers = goal is null && plot.Live is { } live ? Buyers.MarkOf(live) : string.Empty;
            pen.Write(fonts.Note, after, y + 0.5f, line, Theme.Muted, pen.Fit(fonts.Note, $"{plot.Size}{buyers}, {read.Count}", chance - 12 - after));
            if (clicked)
            {
                Navigate(NavTarget.Plot(plot.World, plot.District, plot.Ward, plot.Number));
            }

            y += line;
        }

        return y;
    }

    /// <summary>The strip's name, and the link at its other end. Returns where the link starts.</summary>
    private float DrawStripName(Lettering pen, float width, float side, float middle, string name, string link, string id, Action open)
    {
        var fonts = plugin.Fonts;
        pen.Write(fonts.Stat, side, middle - 11.25f, 22.5f, Theme.Pale, name);
        var left = width - side - pen.Width(fonts.Medium, link);
        ImGui.SetCursorScreenPos(new Vector2(pen.At(left, 0).X, pen.At(0, middle).Y - (ImGui.GetTextLineHeight() / 2)));
        var clicked = Widgets.LinkText($"{link}##{id}");
#if TEST_COMMANDS
        Qa.TestHook.Press($"hunt.{id}", ref clicked);
#endif
        if (clicked)
        {
            open();
        }

        return left;
    }

    private string AllPlotsWords => openPlots is > 1 and var open ? $"All {Figure(open)} plots" : "All plots";

    private void DrawWatchingRows(Lettering pen, float width, float side, int rows, float line)
    {
        var fonts = plugin.Fonts;
        DrawStripName(pen, width, side, 19.5f, "Watching", AllPlotsWords, "all-plots", () => OpenAllPlots());
        if (huntWatching.Count == 0)
        {
            pen.Write(fonts.Note, side, 32, line, Theme.Muted, pen.Fit(fonts.Note, "Star a plot in Plots to follow it here.", width - (2 * side)));
            return;
        }

        var y = 32f;
        foreach (var watch in huntWatching.Take(rows).OrderByDescending(w => w.Read?.Chance ?? -1))
        {
            var (from, to) = (pen.At(0, y), pen.At(width, y + line));
            var hovered = HuntHovered(from, to);
            if (hovered)
            {
                ImGui.GetWindowDrawList().AddRectFilled(from, to, ImGui.GetColorU32(Theme.WithAlpha(Theme.Surface2, 0.6f)));
            }

            var chance = DrawHuntChance(pen, fonts.Stat, width - side, y, line, watch.Read, HuntAlign.Right);
            var address = HousingInfo.ShortAddress(watch.Plot.District, watch.Plot.Ward, watch.Plot.Plot);
            var after = pen.Write(fonts.Strong, side, y, line, Theme.Text, address) + 11;
            AddressTip(pen.At(side, y), pen.At(after, y + line), watch.Plot.District, watch.Plot.Ward, watch.Plot.Plot);
            var words = width >= 700 ? watch.Size + watch.Note : watch.Note;
            pen.Write(fonts.Note, after, y + 0.5f, line, Theme.Muted, pen.Fit(fonts.Note, words, chance - 12 - after));
            OpenWatched(watch, hovered);
            y += line;
        }
    }

    // Up to three plots on one line, for a wide window with little room under the goals.
    private void DrawWatchingLine(Lettering pen, float width, float side, float tall)
    {
        const float gap = 18;
        var fonts = plugin.Fonts;
        var middle = tall / 2;
        var end = DrawStripName(pen, width, side, middle, "Watching", AllPlotsWords, "all-plots", () => OpenAllPlots()) - gap;
        var from = side + pen.Width(fonts.Stat, "Watching") + gap;
        if (huntWatching.Count == 0)
        {
            pen.Write(fonts.Body, from, middle - 10.5f, 21, Theme.Muted, "Star a plot in Plots to follow it here.");
            return;
        }

        const int most = 3;
        var wide = (end - from - ((most - 1) * gap)) / most;
        var figures = Math.Max(52, huntWatching.Take(most).Max(w => HuntChanceWidth(pen, fonts.Heading, w.Read)));
        var x = from;
        foreach (var watch in huntWatching.Take(most).OrderByDescending(w => w.Read?.Chance ?? -1))
        {
            var (min, max) = (pen.At(x - 4, middle - 25), pen.At(x + wide, middle + 25));
            var hovered = HuntHovered(min, max);
            if (hovered)
            {
                ImGui.GetWindowDrawList().AddRectFilled(min, max, ImGui.GetColorU32(Theme.WithAlpha(Theme.Surface2, 0.6f)), 10 * ImGuiHelpers.GlobalScale);
            }

            DrawHuntChance(pen, fonts.Heading, x + figures, middle - 20, 40, watch.Read, HuntAlign.Right);
            var words = x + figures + 12;
            var room = wide - figures - 12;
            var after = pen.Write(fonts.Strong, words, middle - 20.5f, 21, Theme.Text, pen.FitAddress(fonts.Strong, watch.Plot.District, watch.Plot.Ward, watch.Plot.Plot, room, shortForm: true));
            AddressTip(pen.At(words, middle - 20.5f), pen.At(after, middle + 0.5f), watch.Plot.District, watch.Plot.Ward, watch.Plot.Plot);
            var note = pen.Width(fonts.Note, watch.Size + watch.Note) <= room ? watch.Size + watch.Note : watch.Note;
            pen.Write(fonts.Note, words, middle + 1.5f, 18.9f, Theme.Muted, pen.Fit(fonts.Note, note, room));
            OpenWatched(watch, hovered);
            x += wide + gap;
        }
    }

    private void OpenWatched(HuntWatch watch, bool hovered)
    {
        if (hovered && !ImGui.IsAnyItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (RowClick())
            {
                Navigate(NavTarget.Plot(watch.Plot.World, watch.Plot.District, watch.Plot.Ward, watch.Plot.Plot));
            }
        }
    }

    /// <summary>What the next lottery brings, while results are out.</summary>
    /// <param name="pen">What to write with.</param>
    /// <param name="width">The window's width.</param>
    /// <param name="side">The margin.</param>
    /// <param name="tall">The strip's height when it's all on one line in the middle, or 0.</param>
    /// <param name="state">The lottery now.</param>
    private void DrawNextSunrise(Lettering pen, float width, float side, float tall, LotteryState state)
    {
        const string Name = "Next sunrise";
        var fonts = plugin.Fonts;
        var opens = TimeZoneInfo.ConvertTime(state.PhaseEndsAt, TimeZoneInfo.Local).ToString("ddd d MMM 'at' h:mm tt", CultureInfo.InvariantCulture);
        var expected = nextPlots.Plots == 0 ? string.Empty
            : nextPlots.Watched == 0 ? $" {Figure(nextPlots.Plots)} plot{(nextPlots.Plots == 1 ? string.Empty : "s")} expected."
            : $" {Figure(nextPlots.Plots)} plot{(nextPlots.Plots == 1 ? string.Empty : "s")} expected, {Figure(nextPlots.Watched)} of them on your watchlist.";
        var words = $"Entries open again {opens}.{PlannedNext(state)}{expected}";
        var middle = tall > 0 ? tall / 2 : 19.5f;
        var end = DrawStripName(pen, width, side, middle, Name, "See them", "next-plots", () => OpenAllPlots(next: true));
        if (tall > 0)
        {
            var from = side + pen.Width(fonts.Stat, Name) + 26;
            pen.Write(fonts.Body, from, middle - 10.5f, 21, Theme.Text, pen.Fit(fonts.Body, words, end - 26 - from));
            return;
        }

        var y = 36f;
        foreach (var line in pen.Wrap(fonts.Note, words, width - (2 * side)).Take(2))
        {
            pen.Write(fonts.Note, side, y, 18.9f, Theme.Muted, line);
            y += 18.9f;
        }
    }

    // Where the player's characters go when entries open again, as set in Plan or on a plot.
    private string PlannedNext(LotteryState state)
    {
        List<(TrackedCharacter Who, PlotChoice Plot)> planned =
        [
            .. from choice in plugin.Store.Choices.In(PlotChoices.PeriodFor(state))
               let who = plugin.Store.Characters.Find(choice.CharacterId)
               where who is not null
               select (who, choice),
        ];
        return planned switch
        {
            [] => string.Empty,
            [var (who, plot)] => $" {who.Name.Split(' ')[0]}'s plot is {HousingInfo.ShortAddress(plot.District, plot.Ward, plot.Plot)}.",
            _ => $" {planned.Count} characters have a plot planned.",
        };
    }

    /// <summary>The line at the page's foot: past lotteries, all dates, and a way to record an entry by hand.</summary>
    /// <param name="pen">What to write with.</param>
    /// <param name="width">The window's width.</param>
    /// <param name="side">The margin.</param>
    /// <param name="state">The lottery now.</param>
    /// <param name="more">Whether the page goes on under it.</param>
    private void DrawHuntFoot(Lettering pen, float width, float side, LotteryState state, bool more)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pen.At(0, 0), pen.At(width, HuntFootTall), ImGui.GetColorU32(Theme.Surface), 12 * scale, ImDrawFlags.RoundCornersBottom);
        if (more)
        {
            Widgets.Rule(pen.At(0, 0), width * scale);
        }

        var x = side;
        if (plugin.Store.Entries.All.Count > 0)
        {
            x = Link("past", "Past lotteries", x, "Your earlier entries, how they went, and your record.", () => OpenPage(MainTab.Lottery)) + 20;
        }

        Link("dates", "All dates", x, "When entries open and close, for the next lotteries.", () => OpenPage(MainTab.Schedule));
        if (draft is null)
        {
            const string Record = "Record an entry";
            Link("record", Record, width - side - pen.Width(plugin.Fonts.NoteMedium, Record), "EstateKeeper records your entry when you enter at the placard. If it missed one, add it here.", () =>
            {
                draft = EntryDraft.For(plugin, LoggedInCharacter);
                entryError = null;
            });
        }

        float Link(string id, string words, float left, string tip, Action open)
        {
            var font = plugin.Fonts.NoteMedium;
            var wide = pen.Width(font, words);
            ImGui.SetCursorScreenPos(pen.At(left - 4, 1));
            var clicked = ImGui.InvisibleButton($"##hunt-{id}", new Vector2(wide + 8, HuntFootTall - 4) * scale);
#if TEST_COMMANDS
            Qa.TestHook.Press($"hunt.{id}", ref clicked);
#endif
            if (clicked)
            {
                open();
            }

            var hovered = ImGui.IsItemHovered();
            Widgets.Outline(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), 4 * scale);
            pen.Link(font, left, 2, HuntFootTall - 7, words, hovered);
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.Tooltip(tip);
            }

            return left + wide;
        }
    }

    // Whether the pointer is on a part of the page that has no button of its own, and no menu is open.
    private static bool HuntHovered(Vector2 min, Vector2 max) =>
        OnRow(min, max) && !popupAtFrameStart && !ImGui.IsPopupOpen(string.Empty, ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel);

    private enum HuntAlign
    {
        Left,
        Right,
    }

    /// <summary>
    /// Writes a chance, with a wave before it when it's only a rough one, and says more about it when it's pointed at.
    /// Returns its other end.
    /// </summary>
    /// <param name="pen">What to write with.</param>
    /// <param name="font">The numbers' typeface.</param>
    /// <param name="x">Where it starts, or ends.</param>
    /// <param name="top">The line's top.</param>
    /// <param name="line">The line's height.</param>
    /// <param name="read">What is known about the plot's lottery.</param>
    /// <param name="align">Which end <paramref name="x"/> is.</param>
    private static float DrawHuntChance(Lettering pen, IFontHandle font, float x, float top, float line, HuntRead? read, HuntAlign align)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var known = read?.Chance is not null;
        var wide = HuntChanceWidth(pen, font, read);
        var from = align == HuntAlign.Left ? x : x - wide;
        if (known && read!.Rough)
        {
            using var pushed = font.Push();
            Widgets.DrawTilde(pen.At(from, top + (line / 2)) - new Vector2(0, ImGui.GetTextLineHeight() / 2), Theme.Muted);
        }

        var text = HuntChanceText(read);
        pen.Write(font, from + wide - pen.Width(font, text), top, line, known ? Theme.Text : Theme.Muted, text);
        if (read?.About is { } about && OnRow(pen.At(from, top), pen.At(from + wide, top + line)))
        {
            Widgets.Tooltip(about);
        }

        return align == HuntAlign.Left ? from + wide : from;
    }

    private static string HuntChanceText(HuntRead? read) => read?.Chance is { } chance ? OddsFormat.Percent(chance) : "–";

    private static float HuntChanceWidth(Lettering pen, IFontHandle font, HuntRead? read)
    {
        var width = pen.Width(font, HuntChanceText(read));
        if (read is not { Rough: true, Chance: not null })
        {
            return width;
        }

        using var pushed = font.Push();
        return width + (Widgets.TildeWidth() / ImGuiHelpers.GlobalScale);
    }
}
