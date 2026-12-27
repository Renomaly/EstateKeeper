using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Core.Hunt;

/// <summary>Who enters for a goal and the plots there are for them: what the ways to use the entries are worked out from.</summary>
/// <param name="Entrants">The player's characters who enter, then the other members of the Free Company.</param>
/// <param name="Plots">The plots that fit the goal, and those somebody is down for.</param>
public sealed record EntryTable(IReadOnlyList<StrategyEntrant> Entrants, IReadOnlyList<StrategyPlot> Plots)
{
    /// <summary>An empty table.</summary>
    public static readonly EntryTable Empty = new([], []);

    // Others to count on for a plot nothing is known about. Its chance is then next to nothing, rather than a guess.
    private const double Unknown = 1_000_000;

    /// <summary>
    /// Gets the one character who could enter, when nobody is down for the goal yet. They are among the entrants, so that there
    /// are plots to choose from, but they only enter for it once the player saves a plan.
    /// </summary>
    public TrackedCharacter? Suggested { get; init; }

    /// <summary>Gets a value indicating whether several enter, so that there's more than one way to do it.</summary>
    public bool Several => Entrants.Count > 1;

    /// <summary>Gets whether anything is known about how many others enter for a plot.</summary>
    public static bool Knows(StrategyPlot plot) => plot is { Others: < Unknown };

    /// <summary>Works out the table for a goal.</summary>
    /// <param name="from">What the board was made from.</param>
    /// <param name="board">The board.</param>
    /// <param name="goal">The goal.</param>
    /// <param name="plots">The plots that fit the goal, without those the player has ruled out.</param>
    /// <param name="others">Gets how many other players to count on for a plot, or null when there's no telling.</param>
    /// <param name="members">Gets how many other members of the Free Company have entered for a plot, and how many more are going to.</param>
    public static EntryTable Of(
        HuntSources from,
        HuntBoard board,
        Budget goal,
        IEnumerable<LivePlot> plots,
        Func<LivePlot, double?> others,
        Func<LivePlot, (int Entered, int Planned)> members)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(goal);
        ArgumentNullException.ThrowIfNull(plots);
        ArgumentNullException.ThrowIfNull(others);
        ArgumentNullException.ThrowIfNull(members);
        Dictionary<string, StrategyPlot> known = [];
        foreach (var plot in plots)
        {
            if (others(plot) is { } count)
            {
                known.TryAdd(HuntPlot.Of(plot).Key, new StrategyPlot(plot, count, from.Weight(plot)));
            }
        }

        List<StrategyEntrant> entrants = [];
        var group = board.Groups.FirstOrDefault(g => g.Goal?.Id == goal.Id);
        foreach (var row in group?.Rows ?? [])
        {
            var character = from.Characters.FirstOrDefault(c => c.ContentId == row.CharacterId)
                ?? new TrackedCharacter { ContentId = row.CharacterId, Name = row.Name, HomeWorldName = row.Plot?.World ?? string.Empty };
            entrants.Add(new StrategyEntrant(character.Name, character.HomeWorldName, character)
            {
                Gil = GilOf(row.CharacterId),
                Entered = row.Entry is null || row.Plot is null ? null : At(row.Plot),
                Chosen = row is { Step: HuntStep.ToEnter, Plot: { } chosen } ? At(chosen) : null,
            });
        }

        // With a single character there's nobody to choose between, unless the player took them off the goal.
        var suggested = group is { Rows.Count: 0, Others: [var only] } && HuntBoard.Said(goal, only.ContentId) is null ? only : null;
        if (suggested is not null)
        {
            entrants.Add(new StrategyEntrant(suggested.Name, suggested.HomeWorldName, suggested) { Gil = GilOf(suggested.ContentId) });
        }

        if (goal.Buyer == Housing.BuyerType.FreeCompany && WorldOf(from, goal, entrants) is { Length: > 0 } world)
        {
            // A company is on one world, and its other members enter there.
            List<StrategyEntrant> company = [];
            foreach (var plot in known.Values.Where(p => string.Equals(p.Plot.World, world, StringComparison.OrdinalIgnoreCase)))
            {
                var (entered, planned) = members(plot.Plot);
                company.AddRange(Enumerable.Range(0, Math.Max(0, entered)).Select(_ => new StrategyEntrant(Member, world) { Entered = plot }));
                company.AddRange(Enumerable.Range(0, Math.Max(0, planned)).Select(_ => new StrategyEntrant(Member, world) { Chosen = plot }));
            }

            entrants.AddRange(company.OrderByDescending(m => m.Entered is not null));
            entrants.AddRange(Enumerable.Range(0, Math.Max(0, goal.OtherMembers - company.Count)).Select(_ => new StrategyEntrant(Member, world)));
        }

        return new EntryTable(entrants, [.. known.Values]) { Suggested = suggested };

        long? GilOf(ulong character) =>
            from.Gil.FirstOrDefault(g => g.CharacterId == character) is { } seen ? seen.Total + from.WaitingFor(character) : null;

        StrategyPlot At(HuntPlot plot)
        {
            if (known.TryGetValue(plot.Key, out var found))
            {
                return found;
            }

            // Down for a plot that PaissaDB no longer has, or that doesn't fit the goal.
            var live = plot.Live ?? new LivePlot
            {
                World = plot.World,
                District = plot.District,
                Ward = plot.Ward,
                Plot = plot.Number,
                Size = plot.Size ?? goal.Size ?? Housing.PlotSize.Small,
                Price = plot.Price,
                IsLottery = true,
            };
            return known[plot.Key] = new StrategyPlot(live, others(live) ?? Unknown, from.Weight(live));
        }
    }

    /// <summary>
    /// Gets how many other players enter for a plot, so that the plan's chances are the same as everywhere else. The chance on
    /// record is for all of the player's entries there together.
    /// </summary>
    /// <param name="outlook">What is known about the plot's lottery.</param>
    /// <param name="atClose">Whether to go by what is expected at the close, rather than by the entries so far.</param>
    public static double? OthersIn(PlotOutlook? outlook, bool atClose)
    {
        var chance = atClose ? outlook?.ProjectedChance ?? outlook?.CurrentChance : outlook?.CurrentChance;
        return chance is > 0 and var p ? outlook!.OddsEntries * (1 - p) / p : null;
    }

    /// <summary>Gets how many other members a plan sends to each plot, without those who have entered.</summary>
    /// <param name="plan">The plan.</param>
    public static IReadOnlyDictionary<StrategyPlot, int> MembersIn(StrategyOutcome plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan.Assignments.Where(a => a.Entrant is { IsMember: true, Entered: null }).CountBy(a => a.Plot).ToDictionary();
    }

    /// <summary>Gets how many members enter in all.</summary>
    public int Members => Entrants.Count(e => e.IsMember);

    // What to call a member EstateKeeper can't see.
    private const string Member = "A member";

    private static string WorldOf(HuntSources from, Budget goal, List<StrategyEntrant> entrants) =>
        goal.World.Length > 0 ? goal.World
            : entrants.FirstOrDefault()?.World
            ?? BudgetMath.CharactersIn(goal, from.Characters).FirstOrDefault()?.HomeWorldName
            ?? string.Empty;
}
