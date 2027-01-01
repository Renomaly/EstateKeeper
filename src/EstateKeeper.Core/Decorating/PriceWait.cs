namespace EstateKeeper.Core.Decorating;

/// <summary>Whether what Caretaker was asked about prices can be answered yet.</summary>
public enum PriceWait
{
    /// <summary>More prices are on their way.</summary>
    Wait,

    /// <summary>All of them are in, also those of the materials.</summary>
    Answer,

    /// <summary>The prices of the things themselves are in, but some of their materials' never came. What it costs to craft them isn't known then.</summary>
    AnswerWithoutCrafting,
}

/// <summary>
/// Decides when prices that are looked up are ready to be spoken of. The materials are asked for after the things that are
/// made of them. Until they're in, one that a merchant sells counts for the merchant's price even when the market board is
/// cheaper, so a cost to craft given then is too high (DalamudQA, 2026-12-31: 223 gil at first and 153 a little later).
/// </summary>
public static class PriceWaits
{
    /// <summary>Decides it.</summary>
    /// <param name="items">The things that the answer is about.</param>
    /// <param name="known">Whether an item's price was looked up, or it's never on the market board.</param>
    /// <param name="crafts">Whether that goes for everything an item is made of.</param>
    /// <param name="givesUp">Whether nothing more is likely to come, or it took too long.</param>
    public static PriceWait For(IReadOnlyCollection<uint> items, Func<uint, bool> known, Func<uint, bool> crafts, bool givesUp)
    {
        ArgumentNullException.ThrowIfNull(items);
        return !items.All(known) ? PriceWait.Wait
            : items.All(crafts) ? PriceWait.Answer
            : givesUp ? PriceWait.AnswerWithoutCrafting
            : PriceWait.Wait;
    }
}
