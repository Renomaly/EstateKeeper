using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Money;

/// <summary>What a goal's Next step card asks the player to do now.</summary>
public enum NextStepKind
{
    /// <summary>Nothing to do: the goal is paused, completed or archived.</summary>
    None,

    /// <summary>An earlier step on the goal's path comes first.</summary>
    FinishEarlierStep,

    /// <summary>The gil is there and entries are open: pick plots and enter.</summary>
    EnterNow,

    /// <summary>The gil is there, but entries are closed: get ready for the next entry period.</summary>
    WaitForEntries,

    /// <summary>The gil is there once lottery deposits come back: collect the refunds.</summary>
    CollectRefunds,

    /// <summary>An apartment goal with the gil there: buy it at the apartment building.</summary>
    BuyApartment,

    /// <summary>More gil is needed.</summary>
    SaveGil,
}

/// <summary>The Next step card's advice (mock-up C, Renomaly's refinement plan, 2026-12-20).</summary>
/// <param name="Kind">What to do.</param>
/// <param name="EarlierStep">The earlier path step to finish first, for <see cref="NextStepKind.FinishEarlierStep"/>.</param>
/// <param name="Shortfall">The gil still to save, for <see cref="NextStepKind.SaveGil"/>.</param>
public sealed record GoalNextStep(NextStepKind Kind, Budget? EarlierStep = null, long Shortfall = 0)
{
    /// <summary>Works out the next step for a goal measured on its path.</summary>
    /// <param name="goal">The goal.</param>
    /// <param name="status">The goal's status on its path (see <see cref="GoalPathMath.StatusOnPath"/>).</param>
    /// <param name="path">The goal's path plan.</param>
    /// <param name="phase">The lottery period now.</param>
    public static GoalNextStep For(Budget goal, BudgetStatus status, GoalPathPlan path, LotteryPhase phase)
    {
        ArgumentNullException.ThrowIfNull(goal);
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(path);
        if (!goal.IsActive)
        {
            return new(NextStepKind.None);
        }

        // The first unfinished step before this one: its plot has to be bought before this step can happen.
        var earlier = path.Steps.TakeWhile(s => s.Goal.Id != goal.Id).FirstOrDefault(s => !s.Done);
        if (earlier is not null)
        {
            return new(NextStepKind.FinishEarlierStep, earlier.Goal);
        }

        return status.Funding switch
        {
            Funding.Insufficient => new(NextStepKind.SaveGil, Shortfall: status.Shortfall),
            Funding.FundedIfRefunded => new(NextStepKind.CollectRefunds, Shortfall: status.Shortfall),
            _ when !goal.IsHouse => new(NextStepKind.BuyApartment),
            _ => new(phase == LotteryPhase.Entry ? NextStepKind.EnterNow : NextStepKind.WaitForEntries),
        };
    }
}

/// <summary>How far one pool of gil goes across goals that count the same characters.</summary>
public enum SharedGilVerdict
{
    /// <summary>The gil pays for every goal together.</summary>
    CoversAll,

    /// <summary>The gil pays for each goal alone, but not all of them.</summary>
    OneAtATime,

    /// <summary>The gil doesn't pay for every goal even on its own.</summary>
    NotEnough,
}

/// <summary>Judges goals that draw on the same gil (mock-up C2).</summary>
public static class SharedGil
{
    /// <summary>Judges <paramref name="needs"/> against <paramref name="available"/> spendable gil.</summary>
    public static SharedGilVerdict Judge(long available, IReadOnlyCollection<long> needs)
    {
        ArgumentNullException.ThrowIfNull(needs);
        if (needs.Sum() <= available)
        {
            return SharedGilVerdict.CoversAll;
        }

        return needs.Count > 0 && needs.Max() <= available ? SharedGilVerdict.OneAtATime : SharedGilVerdict.NotEnough;
    }
}
