using EstateKeeper.Core.Instances;

namespace EstateKeeper.Core.Tests;

public class WindowIdentityTests
{
    [Theory]
    [InlineData("       EstateKeeper###EstateKeeperMain", "[QA MODE]        EstateKeeper###EstateKeeperMain-qa")]
    [InlineData("Plot details###ek-plot-details", "[QA MODE] Plot details###ek-plot-details-qa")]
    [InlineData("No explicit id", "[QA MODE] No explicit id###No explicit id-qa")]
    public void Marks_title_and_id(string name, string expected) =>
        Assert.Equal(expected, WindowIdentity.Mark(name, "[QA MODE] ", "-qa"));

    [Fact]
    public void Marking_twice_changes_nothing()
    {
        var once = WindowIdentity.Mark("EstateKeeper###EstateKeeperMain", "[DEV] ", "-dev");
        Assert.Equal(once, WindowIdentity.Mark(once, "[DEV] ", "-dev"));
    }

    [Fact]
    public void A_title_the_window_resets_each_frame_keeps_the_same_id()
    {
        // ShoppingWindow and PlotDetailsWindow set WindowName again while drawing; the ID must not drift.
        var first = WindowIdentity.Mark("Shopping run · A###estatekeeper-shopping", "[QA MODE] ", "-qa");
        var second = WindowIdentity.Mark("Shopping run · B###estatekeeper-shopping", "[QA MODE] ", "-qa");
        Assert.EndsWith("###estatekeeper-shopping-qa", first, StringComparison.Ordinal);
        Assert.EndsWith("###estatekeeper-shopping-qa", second, StringComparison.Ordinal);
    }

    [Fact]
    public void Qa_and_dev_ids_differ_from_the_published_id_and_each_other()
    {
        const string name = "EstateKeeper###EstateKeeperMain";
        var qa = WindowIdentity.Mark(name, "[QA MODE] ", "-qa").Split("###")[1];
        var dev = WindowIdentity.Mark(name, "[DEV] ", "-dev").Split("###")[1];
        Assert.Equal(3, new[] { "EstateKeeperMain", qa, dev }.Distinct(StringComparer.Ordinal).Count());
    }
}
