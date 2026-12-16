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
/// Automatic shopping (purchasing, shopping travel and retainer handling) is an opt-in beta in every build (Renomaly,
/// 2026-12-16): off until the player turns it on in Settings › Decorate and accepts a one-time warning. The planning side
/// (decoration projects, Re:MakePlace import, furnishing inventory, acquisition recommendations, the Shopping Planner,
/// strategies and manual help) is always there. Every place that would act in the game asks <see cref="Refuse"/> first,
/// so a command, a retry or a continuation can't get round a hidden button, and a run under way stops at its next step
/// once the beta is turned off (<see cref="MustStop"/>).
/// </summary>
/// <param name="enabled">Reads whether the player has the beta switched on and has accepted the warning.</param>
public sealed class ShoppingAutomation(Func<bool> enabled)
{
    /// <summary>What the player is told when something asks for automatic shopping while the beta is off.</summary>
    public const string Off = "Automatic shopping (beta) is off. Turn it on in Settings > Decorate, or buy these yourself with the map flags and Export list.";

    /// <summary>Why a run under way stopped when the beta was turned off.</summary>
    public const string TurnedOff = "automatic shopping was turned off in Settings. Everything bought so far is in the report.";

    /// <summary>Initializes a new instance of the <see cref="ShoppingAutomation"/> class with a fixed answer.</summary>
    /// <param name="enabled">Whether automatic shopping may run.</param>
    public ShoppingAutomation(bool enabled)
        : this(() => enabled)
    {
    }

    /// <summary>Gets a value indicating whether automatic shopping may run now.</summary>
    public bool Enabled => enabled();

    /// <summary>Gets whether the beta counts as on: switched on, and the warning accepted.</summary>
    /// <param name="switchedOn">The Settings switch.</param>
    /// <param name="acknowledgedAt">When the player accepted the one-time warning, or null.</param>
    /// <returns>True when automatic shopping may run.</returns>
    public static bool IsOn(bool switchedOn, DateTimeOffset? acknowledgedAt) => switchedOn && acknowledgedAt is not null;

    /// <summary>Gets why an action must not run now, or null when it may.</summary>
    /// <param name="action">What would happen in the game.</param>
    /// <returns>The reason to show the player, or null.</returns>
    public string? Refuse(AutomatedAction action) => Enabled ? null : Off;

    /// <summary>Gets whether a run under way must stop now because the beta is off.</summary>
    /// <param name="running">Whether a run is under way.</param>
    /// <returns>True when the run must be stopped now.</returns>
    public bool MustStop(bool running) => running && !Enabled;
}
