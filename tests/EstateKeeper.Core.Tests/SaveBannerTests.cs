using EstateKeeper.Core.Storage;

namespace EstateKeeper.Core.Tests;

public class SaveBannerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void It_comes_and_goes_at_once_when_the_page_is_not_in_use()
    {
        var banner = new SaveBanner();
        Assert.False(banner.Update(false, false, Now));
        Assert.True(banner.Update(true, false, Now));
        Assert.False(banner.Update(false, false, Now));
    }

    [Fact]
    public void It_waits_for_the_mouse_to_rest_both_ways()
    {
        var banner = new SaveBanner();
        Assert.False(banner.Update(true, true, Now));
        Assert.False(banner.Update(true, true, Now.AddSeconds(3)));
        Assert.False(banner.Update(true, false, Now.AddSeconds(4)));
        Assert.True(banner.Update(true, false, Now.AddSeconds(4.5)));

        Assert.True(banner.Update(false, true, Now.AddSeconds(10)));
        Assert.False(banner.Update(false, false, Now.AddSeconds(11.5)));
    }

    [Fact]
    public void Try_again_closes_it_at_once()
    {
        var banner = new SaveBanner();
        banner.Update(true, false, Now);
        banner.Close();
        Assert.False(banner.Update(false, true, Now.AddMilliseconds(16)));
    }
}
