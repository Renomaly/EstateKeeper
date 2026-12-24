using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Money;

/// <summary>What there is to do for a goal now.</summary>
public enum NextStepKind
{
    /// <summary>Nothing: the goal is paused, done or archived.</summary>
    None,

    /// <summary>An earlier step on its path comes first.</summary>
    FinishEarlierStep,

    /// <summary>The gil is there and entries are open: pick plots and enter.</summary>
    EnterNow,

    /// <summary>The gil is there, and the next entries still have to open.</summary>
    WaitForEntries,

    /// <summary>The gil is there, part of it as a deposit that waits for the draw.</summary>
    WaitForDraw,

    /// <summary>The gil is there once deposits are collected.</summary>
    CollectRefunds,

    /// <summary>The gil for an apartment is there: buy it at the apartment building.</summary>
    BuyApartment,

    /// <summary>More gil is needed.</summary>
    SaveGil,

    /// <summary>Its plot is won: say when it's done.</summary>
    FinishGoal,
}

/// <summary>Works out what there is to do for a goal.</summary>
public static class GoalNextStep
{
    /// <summary>Gets the next thing to do for a goal.</summary>
    /// <param name="stand">Where the goal stands.</param>
    /// <param name="phase">The lottery period.</param>
    public static NextStepKind For(GoalStand stand, LotteryPhase phase)
    {
        ArgumentNullException.ThrowIfNull(stand);
        return stand switch
        {
            { Goal.IsActive: false } => NextStepKind.None,
            { Earlier: not null } => NextStepKind.FinishEarlierStep,
            { State: GoalState.ToGo } => NextStepKind.SaveGil,
            { State: GoalState.InDraw } => NextStepKind.WaitForDraw,
            { State: GoalState.ToCollect } => NextStepKind.CollectRefunds,
            { State: GoalState.Won } => NextStepKind.FinishGoal,
            { Goal.IsHouse: false } => NextStepKind.BuyApartment,
            _ => phase == LotteryPhase.Entry ? NextStepKind.EnterNow : NextStepKind.WaitForEntries,
        };
    }
}
