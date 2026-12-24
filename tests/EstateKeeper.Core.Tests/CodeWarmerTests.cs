using System.Reflection;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Performance;
using EstateKeeper.Core.Planning;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class CodeWarmerTests
{
    [Fact]
    public void PreparesTheOddsAndPlotCodeWithoutThrowing()
    {
        var types = CodeWarmer.TypesIn(typeof(Opportunities).Assembly, "EstateKeeper.Core.Planning", "EstateKeeper.Core.Live").ToList();
        Assert.Contains(typeof(Opportunities), types);
        Assert.Contains(typeof(PlotAvailability), types);
        Assert.DoesNotContain(types, t => t.Namespace == "EstateKeeper.Core.Shopping");
        var warmer = new CodeWarmer();
        warmer.Prepare(types);
        var alone = warmer.Count;
        Assert.True(alone > 100);

        // Nothing is compiled twice, and what they call in other namespaces only when asked.
        warmer.Prepare(types);
        Assert.Equal(alone, warmer.Count);
        var further = new CodeWarmer(["EstateKeeper."]);
        further.Prepare(types);
        Assert.True(further.Count > alone);
    }

    [Fact]
    public void StopsWhenCancelled()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var warmer = new CodeWarmer(token: cancelled.Token);
        warmer.Prepare(CodeWarmer.TypesIn(typeof(Opportunities).Assembly, "EstateKeeper.Core"));
        Assert.Equal(0, warmer.Count);
    }

    [Fact]
    public async Task OtherThreadsHelpWithoutCompilingAnythingTwice()
    {
        var types = CodeWarmer.TypesIn(typeof(Opportunities).Assembly, "EstateKeeper.Core.Planning", "EstateKeeper.Core.Live", "EstateKeeper.Core.Housing").ToList();
        var alone = new CodeWarmer(["EstateKeeper."]);
        alone.Prepare(types);

        // They wait for the work to begin, and end with it.
        var warmer = new CodeWarmer(["EstateKeeper."]);
        var helpers = Enumerable.Range(0, 3).Select(_ => Task.Factory.StartNew(warmer.Help, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        Assert.Equal(0, warmer.Count);
        warmer.Prepare(types);
        await Task.WhenAll(helpers).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(alone.Count, warmer.Count);
    }

    [Fact]
    public async Task HelpersStopWhenCancelledBeforeTheWorkBegins()
    {
        using var cancelled = new CancellationTokenSource();
        var helper = Task.Run(new CodeWarmer(token: cancelled.Token).Help);
        await cancelled.CancelAsync();
        await helper.WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void FindsWhatAMethodCalls()
    {
        var called = CodeWarmer.CalledBy(typeof(Page).GetMethod(nameof(Page.Draw))!);
        Assert.Equal(
            [nameof(Page.Measure), nameof(Enumerable.Range), nameof(Enumerable.Select), nameof(Enumerable.Sum), nameof(Parts<>.Count)],
            called.Select(m => m.Name).Where(n => n[0] is not ('.' or '<')));

        // The code that is shared by lists of anything is named with what this one holds.
        Assert.Equal(typeof(Parts<(int, byte)>), called[^1].DeclaringType);
        Assert.Equal([typeof(int), typeof(int)], ((MethodInfo)called.Single(m => m.Name == "Select")).GetGenericArguments());
        Assert.Empty(CodeWarmer.CalledBy(typeof(IDisposable).GetMethod("Dispose")!));

        // Followed from the page's own method, one of its parts and what that one calls.
        var warmer = new CodeWarmer([typeof(Parts<>).FullName!]);
        warmer.Prepare([typeof(Page)]);
        var own = new CodeWarmer();
        own.Prepare([typeof(Page)]);
        Assert.Equal(own.Count + 2, warmer.Count);
    }

    // A long number, a switch and a fraction: every kind of code that is followed by something other than four bytes.
    private static class Page
    {
        public static double Draw(int part)
        {
            var wide = part switch
            {
                0 => 1L << 40,
                1 => 0x1234_5678_9ABC_DEF0,
                2 => 12,
                3 => 13,
                4 => 77,
                _ => Measure(part),
            };
            return (wide * 0.125) + Enumerable.Range(0, part).Select(i => i * 2).Sum() + Parts<(int, byte)>.Count(part);
        }

        public static long Measure(int part) => part;
    }

    private static class Parts<T>
    {
        public static int Count(int most) => Math.Min(most, Size());

        private static int Size() => typeof(T).GetHashCode() & 7;
    }
}
