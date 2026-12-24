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
        PlotTagKind? Tag(Opportunity o, string? missing = null) => PlotTags.Pick(o, missing)?.Kind;

        var plain = Opportunities.Describe(Open(1), Synth(20), null, 0, Profile());
        Assert.Null(PlotTags.Pick(plain));

        var stale = Opportunities.Describe(Open(2), Synth(20, fresh: CountFreshness.Stale), null, 0, Profile());
        Assert.Equal(PlotTagKind.OutdatedCount, Tag(stale));

        var busy = stale with { Indicators = OpportunityIndicators.UnusuallyHigh };
        Assert.Equal(PlotTagKind.HighDemand, Tag(busy));

        var quiet = busy with { Relative = 0.5, ComparedWith = 5 };
        Assert.Equal(PlotTagKind.LowCompetition, Tag(quiet));

        // That a plot is right for a goal is a badge, so it never takes the tag's place.
        Assert.Equal(PlotTagKind.LowCompetition, Tag(quiet with { Goals = ["Medium house"] }));
        Assert.Equal(PlotTagKind.MissingMustHave, Tag(quiet, "Near the entrance"));
        Assert.Equal("You checked this plot and it doesn't have: Near the entrance.", PlotTags.Pick(quiet, "Near the entrance")!.Description);

        var entered = quiet with { Outlook = quiet.Outlook! with { Yours = new YourEntries(1, 0, 0) } };
        Assert.Equal(PlotTagKind.Entered, Tag(entered, "Near the entrance"));

        // Planned entries aren't submitted ones.
        Assert.Equal(PlotTagKind.LowCompetition, Tag(quiet with { Outlook = quiet.Outlook! with { Yours = new YourEntries(0, 2, 0) } }));

        var blocked = entered with { Eligibility = new PlotEligibility(EligibilityStatus.Ineligible, "Only a Free Company can buy it") };
        Assert.Equal(("Can't enter", "Only a Free Company can buy it."), (PlotTags.Pick(blocked)!.Text, PlotTags.Pick(blocked)!.Description));
    }
}
