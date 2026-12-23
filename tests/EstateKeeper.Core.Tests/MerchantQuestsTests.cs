using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Core.Tests;

public sealed class MerchantQuestsTests
{
    private const uint BrotherhoodOfAsh = 66754;

    [Fact]
    public void A_shop_without_a_quest_sells_to_everyone() =>
        Assert.Null(MerchantQuests.Missing(0, [0, 0], _ => false));

    [Fact]
    public void A_shop_that_needs_a_quest_sells_only_once_it_is_done()
    {
        Assert.Equal(BrotherhoodOfAsh, MerchantQuests.Missing(BrotherhoodOfAsh, [], _ => false));
        Assert.Null(MerchantQuests.Missing(BrotherhoodOfAsh, [], q => q == BrotherhoodOfAsh));
    }

    [Fact]
    public void An_item_can_need_quests_of_its_own()
    {
        Assert.Equal(2u, MerchantQuests.Missing(1, [0, 2], q => q == 1));
        Assert.Null(MerchantQuests.Missing(1, [2, 3], _ => true));
    }
}
