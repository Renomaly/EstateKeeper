using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>What sets a plot apart: every tag that holds, in a fixed order.</summary>
public partial class OutlookTests
{
    [Fact]
    public void EveryTagOfAPlotIsSaidTheFirmestFirst()
    {
        IEnumerable<PlotTagKind> Kinds(Opportunity o, string? missing = null) => PlotTags.Of(o, missing).Select(t => t.Kind);

        var plain = Opportunities.Describe(Open(1), Synth(20), null, 0, Profile());
        Assert.Empty(PlotTags.Of(plain));

        // How old a count is belongs to the count, not to the plot.
        var stale = Opportunities.Describe(Open(2), Synth(20, fresh: CountFreshness.Stale), null, 0, Profile());
        Assert.Empty(PlotTags.Of(stale));

        var busy = stale with { Indicators = OpportunityIndicators.UnusuallyHigh };
        Assert.Equal([PlotTagKind.HighDemand], Kinds(busy));

        var quiet = plain with { Relative = 0.5, ComparedWith = 5 };
        Assert.Equal([PlotTagKind.LowCompetition], Kinds(quiet));
        Assert.Equal([PlotTagKind.MissingMustHave, PlotTagKind.LowCompetition], Kinds(quiet, "Near the entrance"));
        Assert.Equal("You checked this plot and it doesn't have: Near the entrance.", PlotTags.Of(quiet, "Near the entrance").First().Text.About);

        // None takes another's place: a plot can be quiet, entered for and closed to the others at once.
        var entered = quiet with { Outlook = quiet.Outlook! with { Yours = new YourEntries(1, 0, 0) } };
        Assert.Equal([PlotTagKind.Entered, PlotTagKind.MissingMustHave, PlotTagKind.LowCompetition], Kinds(entered, "Near the entrance"));
        Assert.Equal(Tone.Pending, PlotTags.Of(entered).First().Text.Tone);

        // Planned entries aren't submitted ones.
        Assert.Equal([PlotTagKind.LowCompetition], Kinds(quiet with { Outlook = quiet.Outlook! with { Yours = new YourEntries(0, 2, 0) } }));

        var blocked = entered with { Eligibility = new PlotEligibility(EligibilityStatus.Ineligible, "Only a Free Company can buy it") };
        Assert.Equal([PlotTagKind.CantEnter, PlotTagKind.Entered, PlotTagKind.LowCompetition], Kinds(blocked));
        Assert.Equal(("Can't enter", Tone.Lost, "Only a Free Company can buy it."), (PlotTags.Of(blocked).First().Text.Words, PlotTags.Of(blocked).First().Text.Tone, PlotTags.Of(blocked).First().Text.About));
    }
}
