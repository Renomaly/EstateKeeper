namespace EstateKeeper.Core.Decorating;

/// <summary>Something the shopping run does in the game for the player, rather than only showing it.</summary>
public enum AutomatedAction
{
    /// <summary>Starting a run from the review.</summary>
    StartRun,

    /// <summary>Carrying on with a paused run.</summary>
    ResumeRun,

    /// <summary>"Continue run" on an interrupted run's report.</summary>
    ContinueRun,

    /// <summary>"Retry remaining" on a run's report.</summary>
    RetryRun,

    /// <summary>"Collect now": a trip to the retainers with nothing to buy.</summary>
    CollectNow,

    /// <summary>One step of a run that is under way.</summary>
    RunStep,

    /// <summary>Buying from a merchant or the market board.</summary>
    Purchase,

    /// <summary>Teleporting, changing world or data centre, or using an aethernet shard for a run.</summary>
    Travel,

    /// <summary>Walking to a merchant, market board or summoning bell.</summary>
    Walk,

    /// <summary>Talking to an NPC or answering one of its menus.</summary>
    Interact,

    /// <summary>Taking items from, or handing them to, retainers.</summary>
    Retainers,
}

/// <summary>
/// Keeps automatic shopping (purchasing, shopping travel and retainer handling) in testing builds until it has been
/// checked in game (Renomaly, 2026-12-16). Stable builds keep the planning side: decoration projects, Re:MakePlace
/// import, furnishing inventory, acquisition recommendations, the Shopping Planner, strategies and manual help (map
/// flags, Export list). Every place that would act in the game asks <see cref="Refuse"/> first, so a command, a retry
/// or a continuation can't get round a hidden button.
/// </summary>
/// <param name="enabled">Whether this build may shop automatically (testing builds only).</param>
public sealed class ShoppingAutomation(bool enabled)
{
    /// <summary>What a stable build tells the player when something asks it to shop automatically.</summary>
    public const string TestingOnly = "Automatic shopping is only in EstateKeeper testing builds until it has been checked in game. The Shopping Planner, map flags and Export list still work.";

    /// <summary>Gets a value indicating whether this build may shop automatically.</summary>
    public bool Enabled { get; } = enabled;

    /// <summary>Gets why an action must not run in this build, or null when it may.</summary>
    /// <param name="action">What would happen in the game.</param>
    /// <returns>The reason to show the player, or null.</returns>
    public string? Refuse(AutomatedAction action) => Enabled ? null : TestingOnly;

    /// <summary>Gets whether a run that is under way may carry on; a build without automation ends it at once.</summary>
    /// <param name="running">Whether a run is under way.</param>
    /// <returns>True when the run must be stopped now.</returns>
    public bool MustStop(bool running) => running && !Enabled;
}
