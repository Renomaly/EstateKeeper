using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>One tag per plot, picked in priority order.</summary>
public partial class OutlookTests
{
    [Fact]
    public void TagsFollowThePriorityOrder()
    {
        var plain = Opportunities.Describe(Open(1), Synth(20), null, 0, Profile());
        Assert.Null(PlotTags.Pick(plain, favourite: false));

        var stale = Opportunities.Describe(Open(2), Synth(20, fresh: CountFreshness.Stale), null, 0, Profile());
        Assert.Equal(PlotTagKind.OutdatedReport, PlotTags.Pick(stale, false)!.Kind);

        var busy = stale with { Indicators = OpportunityIndicators.UnusuallyHigh };
        Assert.Equal(PlotTagKind.HighDemand, PlotTags.Pick(busy, false)!.Kind);

        var quiet = busy with { Relative = 0.5, ComparedWith = 5 };
        Assert.Equal(PlotTagKind.LowCompetition, PlotTags.Pick(quiet, false)!.Kind);

        var goal = quiet with { Goals = ["Medium house"] };
        Assert.Equal(PlotTagKind.MatchesGoal, PlotTags.Pick(goal, false)!.Kind);
        Assert.Equal(PlotTagKind.DreamPlot, PlotTags.Pick(goal, true)!.Kind);

        var entered = goal with { Outlook = goal.Outlook! with { Yours = new YourEntries(1, 0, 0) } };
        Assert.Equal(PlotTagKind.EntrySubmitted, PlotTags.Pick(entered, true)!.Kind);

        // Planned entries aren't submitted ones.
        var planned = goal with { Outlook = goal.Outlook! with { Yours = new YourEntries(0, 2, 0) } };
        Assert.Equal(PlotTagKind.MatchesGoal, PlotTags.Pick(planned, false)!.Kind);
    }
}
