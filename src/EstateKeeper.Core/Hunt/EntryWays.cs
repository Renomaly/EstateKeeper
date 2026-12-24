using EstateKeeper.Core.Planning;

namespace EstateKeeper.Core.Hunt;

/// <summary>A way to use a lottery's entries.</summary>
public enum EntryWayKind
{
    /// <summary>Everyone enters for a plot of their own.</summary>
    OneEach,

    /// <summary>Everyone enters for the same plot, or for one on each world when they live on several.</summary>
    Together,

    /// <summary>Anything between those two: the player's own numbers, or the best there is.</summary>
    Mix,
}

/// <summary>One of the ways to use a lottery's entries, side by side with the others on House hunt's Plan.</summary>
/// <param name="Kind">Which way it is.</param>
/// <param name="Plan">Who enters where, and the chances that gives; null for a mix that the player hasn't started.</param>
public sealed record EntryWay(EntryWayKind Kind, StrategyOutcome? Plan)
{
    /// <summary>Gets a value indicating whether the characters are down for just this.</summary>
    public bool Yours { get; init; }

    /// <summary>Gets a value indicating whether it's a mix with the player's own numbers.</summary>
    public bool Own { get; init; }

    /// <summary>Gets a value indicating whether the player's own numbers come to the same as one of the other ways, which is what the characters are down for.</summary>
    public bool SameAsYours { get; init; }

    /// <summary>Gets who has entered in a way that rules this one out. Its plan then says what it would have been.</summary>
    public IReadOnlyList<StrategyEntrant> TooLate { get; init; } = [];

    /// <summary>Gets a plan of the same kind on other plots, once those have become clearly better than the ones the player chose.</summary>
    public StrategyOutcome? Better { get; init; }
}

/// <summary>
/// Works out the ways to use a lottery's entries for one goal: a plot each, all on one plot, or a mix (Renomaly approved the
/// Daylight mock-ups, 2026-12-23). Who has entered stays where they are, and a plot that a character has chosen stays theirs
/// wherever it fits.
/// </summary>
public static class EntryWays
{
    /// <summary>A plan is clearly better from one percentage point on. Less than that changes with every new entry.</summary>
    public const double Clearly = 0.01;

    /// <summary>Gets the ways that differ from one another, a plot each first.</summary>
    /// <param name="entrants">Everyone who enters, the player's characters first.</param>
    /// <param name="plots">The plots that fit the goal.</param>
    /// <param name="freeCompany">Whether they enter for a Free Company.</param>
    /// <param name="own">The player's own numbers: how many enter on each plot, if they have started a mix.</param>
    /// <param name="limit">The most gil to have in deposits, if the player has set that.</param>
    public static IReadOnlyList<EntryWay> Compare(
        IReadOnlyList<StrategyEntrant> entrants,
        IReadOnlyList<StrategyPlot> plots,
        bool freeCompany,
        IReadOnlyDictionary<StrategyPlot, int>? own = null,
        long? limit = null)
    {
        ArgumentNullException.ThrowIfNull(entrants);
        ArgumentNullException.ThrowIfNull(plots);
        StrategyOutcome Judge(IReadOnlyList<StrategyAssignment> placed) => LotteryStrategy.Evaluate(placed, freeCompany);
        plots = Worthwhile(entrants, plots, own);

        var down = entrants.All(e => e.At is not null) ? entrants.Select(e => new StrategyAssignment(e, e.At!)).ToList() : null;
        var entered = entrants.Where(e => e.Entered is not null).ToList();

        // One each. Two who have entered for the same plot rule it out, unless there's no other plot.
        var sharing = entered.GroupBy(e => e.Entered).Where(g => g.Count() > 1).SelectMany(g => g).ToList();
        var apart = Judge(Fill(sharing.Count > 0 ? Undecided(entrants) : entrants, plots, limit, spread: true, keepChosen: true));

        // Together. Two who have entered for different plots of one world rule it out.
        var parted = ByWorld(entered).Where(w => w.Select(e => e.Entered).Distinct().Count() > 1).SelectMany(w => w).ToList();
        var joined = Judge(Join(parted.Count > 0 ? Undecided(entrants) : entrants, plots, limit));

        var yours = down is null ? null : Judge(down);
        var shape = yours is null ? (EntryWayKind?)null : SamePlaces(yours, joined) || OnOnePlot(yours) ? EntryWayKind.Together : SamePlaces(yours, apart) || OneOnEach(yours) ? EntryWayKind.OneEach : EntryWayKind.Mix;
        var ways = new List<EntryWay>();
        var differ = !SamePlaces(apart, joined);
        if (apart.Assignments.Count > 0 && (differ || !joined.Assignments.GroupBy(a => a.Plot).Any(g => g.Count() > 1)))
        {
            ways.Add(shape == EntryWayKind.OneEach || (shape is not null && !differ)
                ? new EntryWay(EntryWayKind.OneEach, yours) { Yours = true, Better = Beats(yours!, Judge(Settle(Fill(entrants, plots, limit, spread: true, keepChosen: false)))) }
                : new EntryWay(EntryWayKind.OneEach, apart) { TooLate = sharing });
        }

        if (joined.Assignments.Count > 0 && (ways.Count == 0 || differ))
        {
            ways.Add(shape == EntryWayKind.Together
                ? new EntryWay(EntryWayKind.Together, yours) { Yours = true, Better = Beats(yours!, Judge(Join([.. entrants.Select(e => e with { Chosen = null })], plots, limit))) }
                : new EntryWay(EntryWayKind.Together, joined) { TooLate = parted });
        }

        if (ways.Count == 0)
        {
            return [];
        }

        var best = Judge(Settle(Fill(entrants, plots, limit, spread: false, keepChosen: false)));
        if (own is { Count: > 0 })
        {
            var mine = Judge(ByNumbers(entrants, plots, own));
            var same = yours is not null && SamePlaces(mine, yours);
            ways.Add(new EntryWay(EntryWayKind.Mix, mine) { Own = true, Yours = same && shape == EntryWayKind.Mix, SameAsYours = same && shape != EntryWayKind.Mix, Better = Beats(mine, best) });
        }
        else if (shape == EntryWayKind.Mix)
        {
            ways.Add(new EntryWay(EntryWayKind.Mix, yours) { Own = true, Yours = true, Better = Beats(yours!, best) });
        }
        else
        {
            var ahead = ways.Where(w => w.TooLate.Count == 0).Select(w => w.Plan!.Win).DefaultIfEmpty(0).Max() + (Clearly / 2);
            ways.Add(best.Win >= ahead && !OnOnePlot(best) && !OneOnEach(best)
                ? new EntryWay(EntryWayKind.Mix, best)
                : new EntryWay(EntryWayKind.Mix, null) { TooLate = entered.Count == entrants.Count ? entered : [] });
        }

        return ways;
    }

    /// <summary>Gets the plots for someone who enters alone, the one they're down for first and then the best ones.</summary>
    /// <param name="entrant">Who enters.</param>
    /// <param name="plots">The plots that fit the goal.</param>
    public static IReadOnlyList<StrategyPlot> For(StrategyEntrant entrant, IReadOnlyList<StrategyPlot> plots)
    {
        ArgumentNullException.ThrowIfNull(entrant);
        ArgumentNullException.ThrowIfNull(plots);
        var fit = plots.Where(p => p != entrant.At && OnWorld(p, entrant.World))
            .OrderBy(p => entrant.ShortFor(p) > 0)
            .ThenByDescending(p => LotteryStrategy.Gain(p.Others, 0, 1, p.Weight))
            .ThenBy(p => p.Plot.Price);
        return entrant.At is { } at ? [at, .. fit] : [.. fit];
    }

    /// <summary>Gets how many more entries a plot could take: those of its world who aren't placed yet.</summary>
    /// <param name="entrants">Everyone who enters.</param>
    /// <param name="placed">Who is placed where.</param>
    /// <param name="plot">The plot.</param>
    public static int Room(IReadOnlyList<StrategyEntrant> entrants, StrategyOutcome placed, StrategyPlot plot)
    {
        ArgumentNullException.ThrowIfNull(placed);
        ArgumentNullException.ThrowIfNull(plot);
        return entrants.Count(e => OnWorld(plot, e.World)) - placed.Assignments.Count(a => OnWorld(plot, a.Entrant.World));
    }

    // The plots that can end up in a plan: as many of each price as there are entries, the best first, and those that somebody
    // is down for. A world can have hundreds that fit a goal.
    private static List<StrategyPlot> Worthwhile(IReadOnlyList<StrategyEntrant> entrants, IReadOnlyList<StrategyPlot> plots, IReadOnlyDictionary<StrategyPlot, int>? own) =>
        [.. plots.GroupBy(p => (World: p.Plot.World.ToUpperInvariant(), p.Plot.Price))
            .SelectMany(g => g.OrderByDescending(p => LotteryStrategy.Gain(p.Others, 0, 1, p.Weight)).Take(entrants.Count))
            .Concat(entrants.Select(e => e.At).OfType<StrategyPlot>())
            .Concat(own?.Where(o => o.Value > 0).Select(o => o.Key) ?? [])
            .Distinct()];

    // Places everyone who isn't, one at a time, each where it does most against winning nothing. Because every further entry
    // on a plot helps less than the one before, that gives the best mix there is; with "spread", nobody goes to a plot that
    // has one of ours while there is one without. A plot someone can pay for comes before one they can't, and between two who
    // could go to the same plot it's the one with less gil, so the other can take a dearer one.
    private static List<StrategyAssignment> Fill(IReadOnlyList<StrategyEntrant> entrants, IReadOnlyList<StrategyPlot> plots, long? limit, bool spread, bool keepChosen)
    {
        var at = new Dictionary<StrategyEntrant, StrategyPlot>(ReferenceEqualityComparer.Instance);
        var mine = new Dictionary<StrategyPlot, int>();
        var spent = 0L;
        void Put(StrategyEntrant who, StrategyPlot plot)
        {
            at[who] = plot;
            mine[plot] = mine.GetValueOrDefault(plot) + 1;
            spent += plot.Plot.Price;
        }

        foreach (var who in entrants.Where(e => e.Entered is not null))
        {
            Put(who, who.Entered!);
        }

        foreach (var who in keepChosen ? entrants : [])
        {
            // Only the first of those who chose the same plot.
            if (who.Entered is null && who.Chosen is { } chosen && !mine.ContainsKey(chosen))
            {
                Put(who, chosen);
            }
        }

        while (true)
        {
            // Members are all alike, so one of them stands for the others.
            var next = (from who in entrants.Where(e => !at.ContainsKey(e)).DistinctBy(e => e.IsMember ? e.World : e.Name + e.World)
                        from plot in plots
                        where OnWorld(plot, who.World) && !(limit is { } most && spent + plot.Plot.Price > most)
                        let already = mine.GetValueOrDefault(plot)
                        orderby spread ? already : 0,
                            who.ShortFor(plot) > 0,
                            LotteryStrategy.Gain(plot.Others, already, 1, plot.Weight) descending,
                            plot.Plot.Price,
                            who.Gil ?? long.MaxValue
                        select (Who: who, Plot: plot)).FirstOrDefault();
            if (next.Who is null)
            {
                return [.. entrants.Where(at.ContainsKey).Select(e => new StrategyAssignment(e, at[e]))];
            }

            Put(next.Who, next.Plot);
        }
    }

    // Everyone of a world on one plot: where somebody has entered, or else the one they have all chosen, or else the best.
    private static List<StrategyAssignment> Join(IReadOnlyList<StrategyEntrant> entrants, IReadOnlyList<StrategyPlot> plots, long? limit)
    {
        var placed = new List<StrategyAssignment>();
        var spent = 0L;
        foreach (var world in ByWorld(entrants))
        {
            var count = world.Count;
            var settled = world.Select(e => e.Entered).OfType<StrategyPlot>().FirstOrDefault()
                ?? (world.Select(e => e.Chosen).OfType<StrategyPlot>().Distinct().ToList() is [var agreed] ? agreed : null);
            var plot = settled ?? plots.Where(p => OnWorld(p, world[0].World))
                .OrderBy(p => world.Count(e => e.ShortFor(p) > 0))
                .ThenByDescending(p => LotteryStrategy.Gain(p.Others, 0, count, p.Weight))
                .ThenBy(p => p.Plot.Price)
                .FirstOrDefault();
            foreach (var who in plot is null ? [] : world.OrderByDescending(e => e.Entered is not null).ToList())
            {
                if (who.Entered is null && limit is { } most && spent + plot!.Plot.Price > most)
                {
                    continue;
                }

                placed.Add(new StrategyAssignment(who, plot!));
                spent += plot!.Plot.Price;
            }
        }

        return [.. entrants.SelectMany(e => placed.Where(a => ReferenceEquals(a.Entrant, e)))];
    }

    // The player's own numbers, filled with those who have entered there, then those who chose the plot, then the others.
    private static List<StrategyAssignment> ByNumbers(IReadOnlyList<StrategyEntrant> entrants, IReadOnlyList<StrategyPlot> plots, IReadOnlyDictionary<StrategyPlot, int> own)
    {
        var placed = entrants.Where(e => e.Entered is not null).Select(e => new StrategyAssignment(e, e.Entered!)).ToList();
        var free = entrants.Where(e => e.Entered is null).ToList();
        foreach (var plot in plots)
        {
            for (var n = own.GetValueOrDefault(plot) - placed.Count(a => a.Plot == plot); n > 0; n--)
            {
                var who = free.Where(e => OnWorld(plot, e.World))
                    .OrderByDescending(e => e.Chosen == plot)
                    .ThenBy(e => e.IsMember)
                    .ThenBy(e => e.ShortFor(plot) > 0)
                    .ThenBy(e => e.Chosen is not null && own.GetValueOrDefault(e.Chosen) > 0)
                    .FirstOrDefault();
                if (who is null)
                {
                    break;
                }

                free.Remove(who);
                placed.Add(new StrategyAssignment(who, plot));
            }
        }

        return [.. entrants.SelectMany(e => placed.Where(a => ReferenceEquals(a.Entrant, e)))];
    }

    // Lets those who chose a plot of the plan have it, instead of whoever was sent there.
    private static List<StrategyAssignment> Settle(List<StrategyAssignment> placed)
    {
        for (var i = 0; i < placed.Count; i++)
        {
            var (who, plot) = placed[i];
            if (who.Entered is not null || who.Chosen is not { } wanted || wanted == plot || who.ShortFor(wanted) > 0)
            {
                continue;
            }

            var j = placed.FindIndex(a => a.Plot == wanted && a.Entrant.Entered is null && a.Entrant.Chosen != wanted && OnWorld(plot, a.Entrant.World) && a.Entrant.ShortFor(plot) == 0);
            if (j >= 0)
            {
                (placed[i], placed[j]) = (new StrategyAssignment(who, wanted), new StrategyAssignment(placed[j].Entrant, plot));
            }
        }

        return placed;
    }

    private static StrategyOutcome? Beats(StrategyOutcome yours, StrategyOutcome other) =>
        other.Assignments.Count >= yours.Assignments.Count && other.Win >= yours.Win + Clearly ? other : null;

    private static List<StrategyEntrant> Undecided(IReadOnlyList<StrategyEntrant> entrants) => [.. entrants.Select(e => e with { Entered = null, Chosen = null })];

    private static bool SamePlaces(StrategyOutcome a, StrategyOutcome b) =>
        a.Assignments.Count == b.Assignments.Count && a.Plots.All(p => a.EntriesOn(p) == b.EntriesOn(p));

    // Everyone of a world on one plot, with two or more on one of them.
    private static bool OnOnePlot(StrategyOutcome plan) =>
        plan.Plots.Any(p => plan.EntriesOn(p) > 1) && plan.Assignments.GroupBy(a => a.Entrant.World, StringComparer.OrdinalIgnoreCase).All(w => w.Select(a => a.Plot).Distinct().Count() == 1);

    private static bool OneOnEach(StrategyOutcome plan) => plan.Plots.All(p => plan.EntriesOn(p) == 1);

    private static IEnumerable<List<StrategyEntrant>> ByWorld(IEnumerable<StrategyEntrant> entrants) =>
        entrants.GroupBy(e => e.World, StringComparer.OrdinalIgnoreCase).Select(g => g.ToList());

    private static bool OnWorld(StrategyPlot plot, string world) => string.Equals(plot.Plot.World, world, StringComparison.OrdinalIgnoreCase);
}
