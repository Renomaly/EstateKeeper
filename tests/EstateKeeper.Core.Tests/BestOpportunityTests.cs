using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Planning;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>The Overview's single "Best opportunity for you".</summary>
public partial class OutlookTests
{
    [Fact]
    public void BestOpportunityPicksOneOpenPlotWorthALook()
    {
        var profile = Profile();
        var good = Opportunities.Describe(Open(1), Synth(5), null, 0, profile);
        var poor = Opportunities.Describe(Open(2), Synth(80), null, 0, profile);
        var closed = Opportunities.Describe(Open(3), Synth(2, open: false), null, 0, profile);

        Assert.Same(good, BestOpportunity.Pick([poor, closed, good], hasHouseGoal: false));

        // Nothing worth a look: no suggestion rather than a poor one.
        Assert.Null(BestOpportunity.Pick([poor, closed], hasHouseGoal: false));

        // Plots the player's characters can't buy never lead.
        var blocked = good with { Eligibility = new PlotEligibility(EligibilityStatus.Ineligible, "Already owns one here") };
        Assert.Null(BestOpportunity.Pick([blocked], hasHouseGoal: false));
    }

    [Fact]
    public void BestOpportunityFitsTheHousingGoal()
    {
        var profile = Profile(goals: [Goal("Small house", size: PlotSize.Small)]);
        var medium = Opportunities.Describe(Open(1), Synth(3), null, 0, profile);
        var small = Opportunities.Describe(Open(2, size: PlotSize.Small, price: 3_000_000), Synth(9), null, 0, profile);

        Assert.Empty(medium.Goals);
        Assert.NotEmpty(small.Goals);
        Assert.Same(small, BestOpportunity.Pick([medium, small], hasHouseGoal: true));
        Assert.Same(medium, BestOpportunity.Pick([medium, small], hasHouseGoal: false));
    }

    [Fact]
    public void BestPlotsRankAgreesWithBestOpportunity()
    {
        // The Overview's "Best plots" card uses Rank, so its first plot is always Best opportunity (owner, 2026-12-20).
        var profile = Profile();
        var good = Opportunities.Describe(Open(1), Synth(5), null, 0, profile);
        var fair = Opportunities.Describe(Open(2), Synth(14), null, 0, profile);
        var poor = Opportunities.Describe(Open(3), Synth(80), null, 0, profile);

        var ranked = BestOpportunity.Rank([poor, fair, good], hasHouseGoal: false);

        Assert.Same(BestOpportunity.Pick([poor, fair, good], hasHouseGoal: false), ranked[0]);
        Assert.DoesNotContain(poor, ranked);
    }
}
