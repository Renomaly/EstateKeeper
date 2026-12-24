using EstateKeeper.Core.Performance;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class FramePartsTests
{
    private readonly Clock clock = new();
    private readonly List<string> done = [];
    private readonly List<string> failed = [];
    private readonly List<string> slow = [];

    [Fact]
    public void QuickPartsAllRunInEveryFrameInOrder()
    {
        var parts = Of(new("shopping", 0, Work("shopping", 1)), new("prices", 0, Work("prices", 7.9)), new("saving", 0, Work("saving", 0)));
        parts.Run(0, default);
        parts.Run(1, default);
        Assert.Equal(["shopping", "prices", "saving", "shopping", "prices", "saving"], done);
        Assert.Empty(slow);
    }

    [Fact]
    public void ALongPartHasTheFrameToItselfAndTheNextGoesOnAfterIt()
    {
        var parts = Of(new("shopping", 0, Work("shopping", 0)), new("price drops", 0, Work("price drops", 33, 0)), new("live plots", 0, Work("live plots", 42, 0)), new("saving", 0, Work("saving", 0)));
        parts.Run(0, default);
        Assert.Equal(["shopping", "price drops"], done);

        // The next frame starts with what had to wait, so nothing waits twice for the same part.
        done.Clear();
        parts.Run(1, default);
        Assert.Equal(["live plots"], done);
        done.Clear();
        parts.Run(2, default);
        Assert.Equal(["saving", "shopping", "price drops", "live plots"], done);
        done.Clear();
        parts.Run(3, default);
        Assert.Equal(["shopping", "price drops", "live plots", "saving"], done);
        Assert.Equal(["price drops 33", "live plots 42"], slow);
    }

    [Fact]
    public void EvenWhenEveryPartIsSlowNoneIsLeftOut()
    {
        var parts = Of(new("a", 0, Work("a", 20)), new("b", 0, Work("b", 20)), new("c", 0, Work("c", 20)));
        for (var frame = 0; frame < 6; frame++)
        {
            parts.Run(frame, default);
        }

        Assert.Equal(["a", "b", "c", "a", "b", "c"], done);
    }

    [Fact]
    public void ServicesStartInTheirOwnFrame()
    {
        var parts = Of(new("shopping", 2, Work("shopping", 0)), new("prices", 0, Work("prices", 0)), new("live plots", 1, Work("live plots", 0)));
        parts.Run(0, default);
        Assert.Equal(["prices"], done);
        done.Clear();
        parts.Run(1, default);
        Assert.Equal(["prices", "live plots"], done);
        done.Clear();
        parts.Run(2, default);
        Assert.Equal(["shopping", "prices", "live plots"], done);
    }

    [Fact]
    public void OneThatFailsDoesntStopTheOthers()
    {
        var at = new DateTimeOffset(2026, 12, 24, 7, 0, 0, TimeSpan.Zero);
        DateTimeOffset told = default;
        var parts = Of(new("estates", 0, _ => throw new InvalidOperationException()), new("saving", 0, now => told = now));
        parts.Run(0, at);
        parts.Run(1, at);
        Assert.Equal(["estates InvalidOperationException", "estates InvalidOperationException"], failed);
        Assert.Equal(at, told);
    }

    private FrameParts Of(params FramePart[] parts) =>
        new(parts, (part, ex) => failed.Add($"{part} {ex.GetType().Name}"), (part, took) => slow.Add($"{part} {took.TotalMilliseconds}"), clock);

    // Takes as many milliseconds as said, the last number from then on.
    private Action<DateTimeOffset> Work(string name, params double[] takes)
    {
        var times = 0;
        return _ =>
        {
            done.Add(name);
            clock.Pass(takes[Math.Min(times++, takes.Length - 1)]);
        };
    }

    private sealed class Clock : TimeProvider
    {
        private long ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => ticks;

        public void Pass(double milliseconds) => ticks += (long)(milliseconds * TimeSpan.TicksPerMillisecond);
    }
}
