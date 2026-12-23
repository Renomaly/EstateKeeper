namespace EstateKeeper.Core.Shopping;

/// <summary>
/// Some merchants only sell once a quest is done (DalamudQA on PR 100: an Amalj'aa vendor who needs "Brotherhood of
/// Ash" was planned for any character). A quest can lock the whole shop or one of its items.
/// </summary>
public static class MerchantQuests
{
    /// <summary>Gets the first quest still to do before a shop sells an item, or null when it sells it now.</summary>
    /// <param name="shopQuest">The quest the shop needs, or 0.</param>
    /// <param name="itemQuests">The quests the item needs in that shop; 0 is none.</param>
    /// <param name="completed">Whether the character has done a quest.</param>
    /// <returns>The quest's row, or null.</returns>
    public static uint? Missing(uint shopQuest, IEnumerable<uint> itemQuests, Func<uint, bool> completed)
    {
        foreach (var quest in itemQuests.Prepend(shopQuest))
        {
            if (quest != 0 && !completed(quest))
            {
                return quest;
            }
        }

        return null;
    }
}
