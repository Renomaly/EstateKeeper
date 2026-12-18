using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Core.Tests;

public sealed class MerchantMenuTests
{
    [Fact]
    public void An_exact_line_wins_over_one_that_only_holds_the_name()
    {
        Assert.Equal(1, MerchantMenu.Pick(["Purchase Items (Lv. 1-50)", "Purchase Items", "Cancel"], ["Purchase Items"]));
    }

    [Fact]
    public void A_line_holding_the_name_is_picked_when_none_matches_exactly()
    {
        Assert.Equal(0, MerchantMenu.Pick(["Purchase Tools (Lv. 1-50)", "Cancel"], ["Purchase Tools"]));
    }

    [Fact]
    public void Case_and_spaces_are_ignored()
    {
        Assert.Equal(0, MerchantMenu.Pick(["  purchase materials "], ["Purchase Materials"]));
    }

    [Fact]
    public void Closing_lines_and_unknown_menus_are_never_picked()
    {
        Assert.Equal(-1, MerchantMenu.Pick(["Browse Wares", "Cancel"], ["Purchase Items"]));
        Assert.Equal(-1, MerchantMenu.Pick(["Cancel"], ["Cancel purchase"]));
        Assert.Equal(-1, MerchantMenu.Pick(["Purchase Items"], []));
    }
}
