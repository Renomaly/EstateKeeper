using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Core.Money;

/// <summary>How a step on a goal path gets its house.</summary>
public enum PathStepKind
{
    /// <summary>A purchase that stands on its own: the first house, an apartment, or a different kind of owner.</summary>
    NewPurchase,

    /// <summary>
    /// Moving a house the player owns (or will own after an earlier step) to a new plot: about 15% of the old plot's
    /// price comes off the new one, and the house moves with its owner, so no new construction permit is bought.
    /// </summary>
    Relocation,
}

/// <summary>One step of a goal path, costed in order.</summary>
/// <param name="Goal">The goal.</param>
/// <param name="Kind">New purchase or relocation.</param>
/// <param name="Done">Whether the step is completed or archived: its gil is already spent, so it costs nothing now.</param>
/// <param name="Cost">What the step still costs: its plan minus the relocation credit and any permit it doesn't need.</param>
/// <param name="Credit">The relocation credit taken off the plot price, or 0.</param>
/// <param name="PermitSkipped">Construction permit lines left out because the house moves, or 0.</param>
/// <param name="Before">Spendable gil left for this step once earlier unfinished steps are paid for.</param>
/// <param name="InLottery">The step's lottery deposits, which only come back if the entries don't win.</param>
public sealed record PathStep(Budget Goal, PathStepKind Kind, bool Done, long Cost, long Credit, long PermitSkipped, long Before, long InLottery)
{
    /// <summary>Gets what is still missing for this step, or 0.</summary>
    public long Shortfall => Done ? 0 : Math.Max(0, Cost - Before);

    /// <summary>Gets the gil left after this step is bought, or 0 when it isn't covered.</summary>
    public long After => Math.Max(0, Before - Cost);

    /// <summary>Gets progress toward this step, 0 to 1.</summary>
    public float Progress => Done || Cost <= 0 ? 1f : (float)Math.Clamp((double)Before / Cost, 0, 1);

    /// <summary>Gets whether the step is covered now, only once lottery deposits come back, or not at all.</summary>
    public Funding Funding => Shortfall == 0 ? Funding.FullyFunded
        : InLottery > 0 && Before + InLottery >= Cost ? Funding.FundedIfRefunded
        : Funding.Insufficient;
}

/// <summary>A goal path costed step by step.</summary>
/// <param name="Steps">Every step, first to last.</param>
public sealed record GoalPathPlan(IReadOnlyList<PathStep> Steps)
{
    /// <summary>Gets whether the path has more than one step.</summary>
    public bool IsSequential => Steps.Count > 1;

    /// <summary>Gets what the unfinished steps still cost together.</summary>
    public long Total => Steps.Where(s => !s.Done).Sum(s => s.Cost);

    /// <summary>Gets the spendable gil the first unfinished step starts with.</summary>
    public long Have => Steps.FirstOrDefault(s => !s.Done)?.Before ?? 0;

    /// <summary>Gets what the whole path is still missing, or 0.</summary>
    public long Shortfall => Math.Max(0, Total - Have);

    /// <summary>Gets progress toward the whole path, 0 to 1.</summary>
    public float Progress => Total <= 0 ? 1f : (float)Math.Clamp((double)Have / Total, 0, 1);

    /// <summary>Gets the step for <paramref name="goal"/>, or null when it isn't on this path.</summary>
    public PathStep? StepOf(Budget goal) => Steps.FirstOrDefault(s => s.Goal.Id == goal.Id);

    /// <summary>Gets the 1-based position of <paramref name="goal"/> on the path, or 0.</summary>
    public int NumberOf(Budget goal)
    {
        for (var i = 0; i < Steps.Count; i++)
        {
            if (Steps[i].Goal.Id == goal.Id)
            {
                return i + 1;
            }
        }

        return 0;
    }
}

/// <summary>
/// Costs goal paths in order instead of measuring every step against all the gil. A path such as "small FC house now,
/// a large FC house later" spends the first step's gil before the second, and the second is a relocation: a Free
/// Company can only own one house, so it moves, and about 15% of the first plot's price comes off the second
/// (<see cref="RelocationMath"/>). Relocation doesn't build a new house, so no second construction permit is counted.
/// </summary>
public static class GoalPathMath
{
    /// <summary>Gets whether a budget line is a construction permit.</summary>
    public static bool IsPermit(BudgetLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Title.EndsWith("construction permit", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Gets how <paramref name="goal"/> gets its house. A goal that replaces an owned house is a relocation. So is a
    /// house goal that follows a house goal for the same kind of owner and the same characters: a Free Company owns one
    /// house, and a personal upgrade moves the house the earlier step bought.
    /// </summary>
    public static PathStepKind KindOf(Budget goal, Budget? previous)
    {
        ArgumentNullException.ThrowIfNull(goal);
        if (!goal.IsHouse)
        {
            return PathStepKind.NewPurchase;
        }

        if (goal.ReplacesEstateId is not null)
        {
            return PathStepKind.Relocation;
        }

        return previous is { IsHouse: true } && previous.Buyer == goal.Buyer && SameCharacters(previous, goal) ? PathStepKind.Relocation : PathStepKind.NewPurchase;
    }

    /// <summary>
    /// Gets whether two goals count the same characters' gil, so they're for the same owner: two personal goals for
    /// different characters are two houses, not a move.
    /// </summary>
    public static bool SameCharacters(Budget a, Budget b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return a.Scope == b.Scope && a.Scope switch
        {
            BudgetScope.Character => a.CharacterId == b.CharacterId,
            BudgetScope.Account => string.Equals(a.AccountTag, b.AccountTag, StringComparison.OrdinalIgnoreCase),
            _ => true,
        };
    }

    /// <summary>
    /// Costs a path, first step to last. Completed and archived steps cost nothing (that gil is already spent) but still
    /// give the next step its relocation credit. Each unfinished step starts with its own spendable gil minus what the
    /// unfinished steps before it cost.
    /// </summary>
    /// <param name="path">The path, as <see cref="HousingGoals.Path"/> gives it.</param>
    /// <param name="statusOf">Each goal's own status (<see cref="BudgetMath.Status"/>).</param>
    /// <param name="relocations">Relocation plans, for goals that replace a house the player owns.</param>
    public static GoalPathPlan Plan(IReadOnlyList<Budget> path, Func<Budget, BudgetStatus> statusOf, IEnumerable<RelocationPlan>? relocations = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(statusOf);
        var plans = relocations?.ToList() ?? [];
        var steps = new List<PathStep>(path.Count);
        long spentBefore = 0;
        for (var i = 0; i < path.Count; i++)
        {
            var goal = path[i];
            var previous = i > 0 ? path[i - 1] : null;
            var status = statusOf(goal);
            var kind = KindOf(goal, previous);
            var done = goal.Status is GoalStatus.Completed or GoalStatus.Archived;

            long credit = 0, permit = 0;
            if (kind == PathStepKind.Relocation)
            {
                var fromPrice = goal.ReplacesEstateId is { } estate && plans.FirstOrDefault(p => p.EstateId == estate) is { } move
                    ? move.FromPrice
                    : previous?.GoalGil ?? 0;
                credit = Math.Min(status.Goal, RelocationCredit(fromPrice));
                permit = goal.Lines.Where(IsPermit).Sum(l => Math.Max(0, l.Amount));
            }

            var cost = Math.Max(0, status.Needed - credit - permit);
            var before = Math.Max(0, status.Available - spentBefore);
            steps.Add(new PathStep(goal, kind, done, done ? 0 : cost, credit, permit, done ? 0 : before, status.InLottery));
            if (!done)
            {
                spentBefore += cost;
            }
        }

        return new GoalPathPlan(steps);
    }

    /// <summary>
    /// Gets the status a goal should show on its own: for a later path step, the gil left after the earlier steps and
    /// the cost after its relocation credit; for a goal on its own, its plain status.
    /// </summary>
    public static BudgetStatus StatusOnPath(BudgetStatus own, PathStep? step)
    {
        ArgumentNullException.ThrowIfNull(own);
        if (step is null || step.Done)
        {
            return own;
        }

        // Goal and Planned are reduced separately so callers that show the plot price and other costs still add up.
        var goal = Math.Max(0, own.Goal - step.Credit);
        var planned = Math.Max(0, own.Planned - step.PermitSkipped);
        return own with { OnHand = step.Before, Goal = goal, Planned = planned };
    }

    /// <summary>Gets the relocation credit for moving from a plot bought at <paramref name="fromPrice"/>.</summary>
    public static long RelocationCredit(long fromPrice) => (long)Math.Round(Math.Max(0, fromPrice) * RelocationMath.RefundShare);
}
