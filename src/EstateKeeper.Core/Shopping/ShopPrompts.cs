namespace EstateKeeper.Core.Shopping;

/// <summary>Prompts the game shows during a purchase that the shopping run knows how to answer.</summary>
public static class ShopPrompts
{
    /// <summary>
    /// Gets whether the prompt is the game's warning about gear the current job can't wear: "You cannot currently
    /// equip this item. Proceed with the transaction?" (DalamudQA live check of PR 25, 2026-12-18). It has a Proceed
    /// box to tick before Yes.
    /// </summary>
    /// <param name="text">The prompt's text.</param>
    /// <returns>True for the equip warning.</returns>
    public static bool IsCannotEquip(string? text)
    {
        var said = text ?? string.Empty;
        return said.Contains("cannot currently equip", StringComparison.OrdinalIgnoreCase)
            && said.Contains("proceed", StringComparison.OrdinalIgnoreCase);
    }
}
