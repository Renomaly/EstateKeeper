#if QA_BUILD || DEV_BUILD
using System.Reflection;
using Dalamud.Plugin.Services;

namespace EstateKeeper.Run.Tests;

/// <summary>What watches the first seconds after loading has to end, also when nothing else of EstateKeeper runs.</summary>
public sealed class LoadWatchTests
{
    static LoadWatchTests() =>
        typeof(Plugin).GetProperty("Log", BindingFlags.Static | BindingFlags.NonPublic)!
            .SetValue(null, DispatchProxy.Create<IPluginLog, ShoppingRunTests.SilentLog>());

    /// <summary>
    /// DalamudQA, 2026-12-30: a QA build that was refused beside the public EstateKeeper still wrote three lines a second a
    /// quarter of an hour later.
    /// </summary>
    [Fact]
    public void ItEndsWithoutAnyFrames()
    {
        using var watch = new LoadWatch(TimeSpan.FromMilliseconds(50));
        Assert.True(SpinWait.SpinUntil(() => !watch.Listens, TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void ItEndsAtOnceWhenItIsPutAway()
    {
        var watch = new LoadWatch();
        Assert.True(watch.Listens);

        watch.Dispose();
        watch.Dispose();
        Assert.False(watch.Listens);
    }
}
#endif
