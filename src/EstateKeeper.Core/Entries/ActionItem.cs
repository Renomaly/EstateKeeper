namespace EstateKeeper.Core.Entries;

/// <summary>What a player needs to do about an entry.</summary>
public enum ActionKind
{
    /// <summary>The results period is open; check the placard to see if the entry won.</summary>
    CheckResult,

    /// <summary>The entry won; claim the plot before results close.</summary>
    ClaimPlot,

    /// <summary>The entry lost; collect the deposit refund at the placard.</summary>
    CollectRefund,

    /// <summary>The cycle ended without a recorded result.</summary>
    RecordResult,
}

/// <summary>Something that needs the player's attention.</summary>
/// <param name="Kind">What to do.</param>
/// <param name="Entry">The entry it concerns.</param>
/// <param name="DueAt">The deadline, if there is one.</param>
public sealed record ActionItem(ActionKind Kind, LotteryEntry Entry, DateTimeOffset? DueAt)
{
    /// <summary>Gets a short title.</summary>
    public string Title => Kind switch
    {
        ActionKind.CheckResult => "Check your result",
        ActionKind.ClaimPlot => "Claim your plot",
        ActionKind.CollectRefund => "Collect your refund",
        ActionKind.RecordResult => "Record the result",
        _ => "Action needed",
    };

    /// <summary>Gets a value indicating whether missing the deadline costs gil.</summary>
    public bool IsUrgent => Kind == ActionKind.ClaimPlot;
}
