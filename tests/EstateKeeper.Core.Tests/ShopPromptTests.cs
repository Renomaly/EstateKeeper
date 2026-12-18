using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Core.Tests;

public sealed class ShopPromptTests
{
    [Theory]
    [InlineData("You cannot currently equip this item. Proceed with the transaction?", true)]
    [InlineData("You cannot currently equip this item.\nProceed with the transaction?", true)]
    [InlineData("Exchange 280 Allagan Tomestones of Poetics for this item?", false)]
    [InlineData("You cannot currently equip this item.", false)]
    [InlineData(null, false)]
    public void Only_the_equip_warning_is_recognised(string? text, bool expected)
    {
        Assert.Equal(expected, ShopPrompts.IsCannotEquip(text));
    }
}
