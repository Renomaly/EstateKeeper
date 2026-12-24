using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Core.Money;

/// <summary>What a goal still costs, part by part.</summary>
/// <param name="Plot">The plot or the apartment; 0 once a win has paid for it.</param>
/// <param name="Back">What comes off the plot for the old one, when the house moves.</param>
/// <param name="Permit">The construction permit; 0 when the house moves, because it brings its own.</param>
/// <param name="Furnishing">What its projects still need.</param>
/// <param name="Other">The costs the player added.</param>
public sealed record GoalCost(long Plot, long Back, long Permit, long Furnishing, long Other)
{
    /// <summary>Gets all of it together.</summary>
    public long Total => Plot - Back + Permit + Furnishing + Other;
}

/// <summary>Where a goal stands.</summary>
public enum GoalState
{
    /// <summary>The gil for it is there.</summary>
    Ready,

    /// <summary>More gil is needed.</summary>
    ToGo,

    /// <summary>The gil for it is there, and some of it is a deposit in the lottery.</summary>
    InDraw,

    /// <summary>The gil for it is there once a deposit is collected at the placard.</summary>
    ToCollect,

    /// <summary>Its plot is won, and the gil for the rest is there.</summary>
    Won,

    /// <summary>Set aside for now.</summary>
    Paused,

    /// <summary>The player has the house.</summary>
    Done,

    /// <summary>No longer wanted.</summary>
    Archived,
}

/// <summary>A goal, with what it costs and the gil there is for it.</summary>
/// <param name="Goal">The goal.</param>
/// <param name="Cost">What it still costs.</param>
/// <param name="Moves">Whether the player's house moves to the new plot, or a new one is built.</param>
public sealed record GoalStand(Budget Goal, GoalCost Cost, bool Moves)
{
    /// <summary>Gets the gil set aside for it, never more than it costs.</summary>
    public long Have { get; init; }

    /// <summary>Gets how much of what's missing is in deposits that only need collecting.</summary>
    public long ToCollect { get; init; }

    /// <summary>Gets how much of what's missing is in deposits that wait for the draw.</summary>
    public long InDraw { get; init; }

    /// <summary>Gets how many goals take their gil before this one, out of the same purses.</summary>
    public int Above { get; init; }

    /// <summary>Gets a value indicating whether those are all of the goals above it.</summary>
    public bool AfterAllAbove { get; init; }

    /// <summary>Gets the win that has paid for its plot, if there is one.</summary>
    public LotteryEntry? Win { get; init; }

    /// <summary>Gets the character who won it, if that's one of the player's.</summary>
    public TrackedCharacter? Winner { get; init; }

    /// <summary>Gets a step on its path that comes first, if one isn't done yet.</summary>
    public Budget? Earlier { get; init; }

    /// <summary>Gets the character whose gil pays for it, when it's one alone.</summary>
    public TrackedCharacter? Payer { get; init; }

    /// <summary>Gets the characters whose gil counts for it and hasn't been read yet.</summary>
    public IReadOnlyList<TrackedCharacter> Unread { get; init; } = [];

    /// <summary>Gets a value indicating whether the gil of nobody who pays for it has been read yet.</summary>
    public bool NothingRead { get; init; }

    /// <summary>Gets what's still missing, with every deposit back.</summary>
    public long ToGo => Goal.IsActive ? Math.Max(0, Cost.Total - Have - ToCollect - InDraw) : 0;

    /// <summary>Gets how much of it is there to spend, 0 to 1.</summary>
    public float Progress => Share(Have);

    /// <summary>Gets how much of it is there with every deposit back, 0 to 1.</summary>
    public float ProgressWithDeposits => Share(Have + ToCollect + InDraw);

    /// <summary>Gets where it stands.</summary>
    public GoalState State => Goal.Status switch
    {
        GoalStatus.Paused => GoalState.Paused,
        GoalStatus.Completed => GoalState.Done,
        GoalStatus.Archived => GoalState.Archived,
        _ when ToGo > 0 => GoalState.ToGo,
        _ when InDraw > 0 => GoalState.InDraw,
        _ when ToCollect > 0 => GoalState.ToCollect,
        _ => Win is null ? GoalState.Ready : GoalState.Won,
    };

    private float Share(long gil) => Cost.Total <= 0 ? 1f : (float)Math.Clamp((double)gil / Cost.Total, 0, 1);
}

/// <summary>The gil of one character.</summary>
/// <param name="Character">The character.</param>
/// <param name="Seen">What was last seen of it, or null when it was never read.</param>
public sealed record Purse(TrackedCharacter Character, GilSnapshot? Seen)
{
    /// <summary>Gets the gil the character carries.</summary>
    public long Carried => Seen?.Gil ?? 0;

    /// <summary>Gets the gil on the character's retainers.</summary>
    public long OnRetainers => Seen?.RetainerGil ?? 0;
}

/// <summary>What the plan is made from.</summary>
public sealed record SavingSources
{
    /// <summary>Gets the time.</summary>
    public required DateTimeOffset Now { get; init; }

    /// <summary>Gets every goal.</summary>
    public required IReadOnlyList<Budget> Goals { get; init; }

    /// <summary>Gets the player's characters.</summary>
    public required IReadOnlyList<TrackedCharacter> Characters { get; init; }

    /// <summary>Gets the entries.</summary>
    public required EntryLedger Entries { get; init; }

    /// <summary>Gets the gil last seen on each character.</summary>
    public IReadOnlyList<GilSnapshot> Gil { get; init; } = [];

    /// <summary>Gets what the player said about the houses that move.</summary>
    public IReadOnlyList<RelocationPlan> Moves { get; init; } = [];

    /// <summary>Gets the gil the player never wants to go below.</summary>
    public long Keep { get; init; }

    /// <summary>Gets what a goal's projects still need.</summary>
    public Func<Budget, long> Furnishing { get; init; } = _ => 0;

    /// <summary>Gets who enters for which goal, so that a deposit counts for the goal it was paid for.</summary>
    public HuntBoard Board { get; init; } = HuntBoard.Empty;
}

/// <summary>
/// What the player is saving for, on one page: the gil goes to the goals in their order, so a goal is measured on what the
/// ones above it leave (Renomaly approved the Daylight mock-ups, 2026-12-23). A character's gil only counts for the goals it's
/// meant for, and none of it counts twice.
/// </summary>
/// <param name="Goals">The goals in the order they get their gil, then the paused ones, then those that are over.</param>
/// <param name="Purses">The gil of each character.</param>
/// <param name="InDraw">The entries whose deposits wait for the draw.</param>
/// <param name="ToCollect">The entries whose deposits wait at the placard.</param>
/// <param name="Keep">The gil that's kept back.</param>
public sealed record SavingPlan(
    IReadOnlyList<GoalStand> Goals,
    IReadOnlyList<Purse> Purses,
    IReadOnlyList<LotteryEntry> InDraw,
    IReadOnlyList<LotteryEntry> ToCollect,
    long Keep)
{
    /// <summary>A plan without goals or gil.</summary>
    public static readonly SavingPlan Empty = new([], [], [], [], 0);

    /// <summary>Gets the gil the characters carry.</summary>
    public long Carried => Purses.Sum(p => p.Carried);

    /// <summary>Gets the gil on the retainers.</summary>
    public long OnRetainers => Purses.Sum(p => p.OnRetainers);

    /// <summary>Gets the gil the player can spend: all of it, less what is kept back.</summary>
    public long ToSpend => Math.Max(0, Carried + OnRetainers - Keep);

    /// <summary>Gets where a goal stands, or null when it isn't in the plan.</summary>
    public GoalStand? Of(Budget goal) => Goals.FirstOrDefault(g => g.Goal.Id == goal?.Id);

    /// <summary>Works out the plan.</summary>
    public static SavingPlan Build(SavingSources from)
    {
        ArgumentNullException.ThrowIfNull(from);
        return new Builder(from).Build();
    }

    // Gil in one place, with the goals that count on it, by their place in the order.
    private sealed class Pool(long gil, IEnumerable<int> goals)
    {
        private readonly HashSet<int> goals = [.. goals];
        private long left = gil;

        public HashSet<int> TakenFor { get; } = [];

        public bool CountsFor(int goal) => goals.Contains(goal);

        // How much the goals from this place on need it. Each counts half as much as the one before it, so the nearest goal
        // decides before all the others together.
        public double NeededFrom(int place) => goals.Where(g => g >= place).Sum(g => Math.Pow(2, -g));

        public long Take(long most, int? goal)
        {
            var part = Math.Clamp(most, 0, left);
            left -= part;
            if (part > 0 && goal is { } taker)
            {
                TakenFor.Add(taker);
            }

            return part;
        }
    }

    private sealed class Builder
    {
        private readonly SavingSources from;
        private readonly IReadOnlyList<Budget> goals;
        private readonly IReadOnlyDictionary<Guid, LotteryEntry> wins;
        private readonly List<Purse> purses;
        private readonly List<HashSet<ulong>> payers;
        private readonly List<Pool> pools;

        public Builder(SavingSources from)
        {
            this.from = from;
            goals = HousingGoals.Active(from.Goals);
            wins = GoalWins.Of(goals, from.Entries, from.Characters, from.Now);
            purses = [.. from.Characters.Select(c => new Purse(c, from.Gil.FirstOrDefault(g => g.CharacterId == c.ContentId)))];
            payers = [.. goals.Select(g => BudgetMath.CharactersIn(g, from.Characters).Select(c => c.ContentId).ToHashSet())];
            var places = Enumerable.Range(0, goals.Count).ToList();
            pools = [.. purses.SelectMany(p => new[]
            {
                new Pool(p.Carried, places.Where(i => payers[i].Contains(p.Character.ContentId))),
                new Pool(p.OnRetainers, places.Where(i => payers[i].Contains(p.Character.ContentId) && goals[i].IncludeRetainers)),
            })];
        }

        public SavingPlan Build()
        {
            // The deposit of a win has paid for its plot, and one from a lottery that's over with no result on record may have
            // been collected long ago. Neither counts.
            var holding = from.Entries.Holding(from.Now);
            var inDraw = holding.Where(e => e.Outcome == EntryOutcome.Entered && from.Now < from.Entries.CycleOf(e).EndsAt).ToList();
            var toCollect = holding.Where(e => e.Outcome == EntryOutcome.Lost).ToList();
            var left = holding.ToDictionary(e => e.Id, e => e.Deposit);
            var paidFor = from.Board.Groups
                .SelectMany(g => g.Rows.Where(r => r.Entry is not null).Select(r => (Entry: r.Entry!.Id, Goal: g.Goal?.Id)))
                .ToDictionary(p => p.Entry, p => p.Goal);

            // What is kept back comes first, out of the gil that the goals need least.
            var keep = Math.Max(0, from.Keep);
            Take(keep, pools, 0, null);
            var stands = new List<GoalStand>();
            for (var i = 0; i < goals.Count; i++)
            {
                var goal = goals[i];
                var paying = payers[i];
                var place = i;
                var mine = pools.Where(p => p.CountsFor(place)).ToList();
                var above = mine.SelectMany(p => p.TakenFor).Distinct().Count();
                var stand = Bare(goal);
                var have = Take(stand.Cost.Total, mine, i + 1, i);
                var collect = TakeDeposits(stand.Cost.Total - have, toCollect.Where(e => paying.Contains(e.CharacterId)), left);

                // A deposit in the draw is for the goal its character enters for.
                var draw = TakeDeposits(
                    stand.Cost.Total - have - collect,
                    inDraw.Where(e => paidFor.GetValueOrDefault(e.Id) is { } whose ? whose == goal.Id : paying.Contains(e.CharacterId)),
                    left);
                var unread = purses.Where(p => p.Seen is null && paying.Contains(p.Character.ContentId)).Select(p => p.Character).ToList();
                stands.Add(stand with
                {
                    Have = have,
                    ToCollect = collect,
                    InDraw = draw,
                    Above = above,
                    AfterAllAbove = above == i,
                    Payer = goal.Scope == BudgetScope.Character ? from.Characters.FirstOrDefault(c => c.ContentId == goal.CharacterId) : null,
                    Unread = unread,
                    NothingRead = unread.Count == paying.Count,
                });
            }

            stands.AddRange(from.Goals.Where(g => !g.IsActive).OrderBy(g => g.Status).ThenByDescending(g => g.StatusChangedAt).Select(Bare));
            return new SavingPlan(stands, purses, inDraw, toCollect, keep);
        }

        // Takes gil first from the pools that the goals from a place on need least, and says how much there was.
        private static long Take(long amount, IEnumerable<Pool> pools, int below, int? goal)
        {
            var taken = 0L;
            foreach (var pool in pools.OrderBy(p => p.NeededFrom(below)))
            {
                taken += pool.Take(amount - taken, goal);
            }

            return taken;
        }

        private static long TakeDeposits(long amount, IEnumerable<LotteryEntry> entries, Dictionary<Guid, long> left)
        {
            var taken = 0L;
            foreach (var entry in entries)
            {
                var part = Math.Clamp(amount - taken, 0, Math.Max(0, left[entry.Id]));
                left[entry.Id] -= part;
                taken += part;
            }

            return taken;
        }

        // A goal with what it costs, before any gil goes to it.
        private GoalStand Bare(Budget goal)
        {
            var before = HousingGoals.LeadingTo(from.Goals, goal);
            var moves = GoalPathMath.Moves(goal, before);
            var win = wins.GetValueOrDefault(goal.Id);
            var plot = win is null ? Math.Max(0, goal.GoalGil) : 0;
            var paid = goal.ReplacesEstateId is { } house && from.Moves.FirstOrDefault(m => m.EstateId == house) is { } move ? move.FromPrice : before?.GoalGil ?? 0;
            var cost = new GoalCost(
                plot,
                moves ? Math.Min(plot, GoalPathMath.RelocationCredit(paid)) : 0,
                moves ? 0 : goal.Lines.Where(GoalPathMath.IsPermit).Sum(l => Math.Max(0, l.Amount)),
                goal.IncludeWishlist ? Math.Max(0, from.Furnishing(goal)) : 0,
                goal.Lines.Where(l => !GoalPathMath.IsPermit(l)).Sum(l => Math.Max(0, l.Amount)));
            return new GoalStand(goal, cost, moves)
            {
                Win = win,
                Winner = win is null ? null : from.Characters.FirstOrDefault(c => c.ContentId == win.CharacterId),
                Earlier = HousingGoals.Path(from.Goals, goal)
                    .TakeWhile(g => g.Id != goal.Id)
                    .FirstOrDefault(g => g.Status is GoalStatus.Active or GoalStatus.Paused && !wins.ContainsKey(g.Id)),
            };
        }
    }
}
