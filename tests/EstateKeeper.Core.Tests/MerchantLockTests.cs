using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Core.Tests;

public sealed class MerchantLockTests
{
    [Fact]
    public void Nothing_needed_or_everything_done_is_open()
    {
        Assert.Null(MerchantLock.Of(null, null, null));
        Assert.Null(MerchantLock.Of(null, "Tank You, Paladin I", true));
    }

    [Fact]
    public void An_achievement_the_character_lacks_locks_the_item()
    {
        var found = MerchantLock.Of(null, "Tank You, Paladin I", false);

        Assert.Equal(new MerchantLock("Tank You, Paladin I", Achievement: true), found);
        Assert.Equal("Achievement: Tank You, Paladin I", found!.Short);
        Assert.Equal("with the achievement \"Tank You, Paladin I\"", found.When);
    }

    [Fact]
    public void Until_the_game_says_which_achievements_there_are_the_item_is_left_out() =>
        Assert.True(MerchantLock.Of(null, "Tank You, Paladin I", null) is { Unknown: true });

    [Fact]
    public void A_quest_is_named_before_an_achievement()
    {
        var found = MerchantLock.Of("Brotherhood of Ash", "Tank You, Paladin I", null);

        Assert.Equal(new MerchantLock("Brotherhood of Ash"), found);
        Assert.Equal("after the quest \"Brotherhood of Ash\"", found!.When);
        Assert.Equal("the quest \"Brotherhood of Ash\"", found.Needs);
    }
}
