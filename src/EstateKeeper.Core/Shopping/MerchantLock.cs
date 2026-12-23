namespace EstateKeeper.Core.Shopping;

/// <summary>
/// Why no merchant sells an item to this character yet: a quest still to do, or an achievement (DalamudQA on PR 109:
/// "Purchase Achievement Rewards I" was empty for a character without any of its achievements).
/// </summary>
/// <param name="Name">The quest's or the achievement's name.</param>
/// <param name="Achievement">Whether it's an achievement rather than a quest.</param>
/// <param name="Unknown">
/// Whether the game hasn't said yet which achievements the character has: it only does once the player opens the
/// Achievements window. The item is left out until then, as the merchant may refuse.
/// </param>
/// <param name="Reward">
/// Whether the character has the achievement and the item is its own reward. The merchant's shop stays empty while the
/// reward is unclaimed (DalamudQA on PR 112), and the game data has no way to see that, so the item is left out.
/// </param>
public sealed record MerchantLock(string Name, bool Achievement = false, bool Unknown = false, bool Reward = false)
{
    /// <summary>What to do when the character's achievements aren't known.</summary>
    public const string UnknownHint = "Open the game's Achievements window once so EstateKeeper can check if you have it.";

    /// <summary>What to know about an achievement's own reward.</summary>
    public const string RewardHint = "An unclaimed reward is free. EstateKeeper can't see if you've claimed it. If you have, buy more from the merchant yourself.";

    /// <summary>Gets what else the player should know, once for all items it applies to, or null.</summary>
    public string? Hint => Unknown ? UnknownHint : Reward ? RewardHint : null;

    /// <summary>Gets a few words for a narrow column, the name first.</summary>
    public string Short => $"{(Reward ? "Claim reward" : Achievement ? "Achievement" : "Quest")}: {Name}";

    /// <summary>Gets when the merchant sells it, to follow "only" or "sells it".</summary>
    public string When => Reward ? $"once the reward for \"{Name}\" is claimed" : Achievement ? $"with the achievement \"{Name}\"" : $"after the quest \"{Name}\"";

    /// <summary>Gets what the merchant needs, to follow "needs".</summary>
    public string Needs => Reward ? $"the reward for \"{Name}\" claimed first" : $"the {(Achievement ? "achievement" : "quest")} \"{Name}\"";

    /// <summary>Finds what stops a shop from selling an item to a character, or null when it sells it now.</summary>
    /// <param name="missingQuest">The name of a quest still to do, or null.</param>
    /// <param name="achievement">The name of the achievement the item needs, or null for none.</param>
    /// <param name="earned">Whether the character has it; null while the game hasn't said.</param>
    /// <param name="isReward">Whether the item is the achievement's own reward.</param>
    /// <returns>The lock, or null.</returns>
    public static MerchantLock? Of(string? missingQuest, string? achievement, bool? earned, bool isReward = false) =>
        missingQuest is not null ? new MerchantLock(missingQuest)
        : achievement is not null && earned != true ? new MerchantLock(achievement, Achievement: true, Unknown: earned is null)
        : achievement is not null && isReward ? new MerchantLock(achievement, Achievement: true, Reward: true)
        : null;
}
