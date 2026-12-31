namespace EstateKeeper.Core.Asking;

/// <summary>Which words have to do with what EstateKeeper knows.</summary>
internal static class OurWords
{
    private static readonly string[] Meanings =
    [
        "harvest", "water", "grow", "plant", "cross", "growplan", "seed", "soil", "fertiliser", "patch", "pot", "flower", "garden", "plot", "house", "home", "apartment", "company", "sale", "entry", "lottery",
        "result", "won", "district", "chance", "enter", "price", "sell", "watch", "watchlist", "remind", "list", "buy", "shop", "visit", "setting", "goal", "gil", "refund", "claim", "furnish", "item", "estatekeeper",
    ];
    /// <summary>Whether any word of a question does.</summary>
    public static bool In(AskWords words) => words.Has(Meanings);
}
