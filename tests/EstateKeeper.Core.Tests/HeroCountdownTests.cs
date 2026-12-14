using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Lottery;
using Xunit;

namespace EstateKeeper.Core.Tests;

public sealed class HeroCountdownTests
{
    [Fact]
    public void FollowsThePlayersSituation()
    {
        Assert.Equal((HeroCountdownKind.EntriesClose, false), HeroCountdown.Choose(LotteryPhase.Entry, [], hunting: true));
        Assert.Equal((HeroCountdownKind.EntriesClose, false), HeroCountdown.Choose(LotteryPhase.Entry, [EntryOutcome.Entered], hunting: false));
        Assert.Equal((HeroCountdownKind.Hidden, false), HeroCountdown.Choose(LotteryPhase.Entry, [], hunting: false));

        Assert.Equal((HeroCountdownKind.ResultsClose, false), HeroCountdown.Choose(LotteryPhase.Results, [EntryOutcome.Lost], hunting: false));
        Assert.Equal((HeroCountdownKind.ResultsClose, false), HeroCountdown.Choose(LotteryPhase.Results, [EntryOutcome.Refunded, EntryOutcome.Won], hunting: true));
        Assert.Equal((HeroCountdownKind.NextEntryOpens, true), HeroCountdown.Choose(LotteryPhase.Results, [EntryOutcome.Refunded], hunting: true));
        Assert.Equal((HeroCountdownKind.NextEntryOpens, false), HeroCountdown.Choose(LotteryPhase.Results, [], hunting: true));
        Assert.Equal((HeroCountdownKind.Hidden, true), HeroCountdown.Choose(LotteryPhase.Results, [EntryOutcome.Refunded], hunting: false));
        Assert.Equal((HeroCountdownKind.Hidden, false), HeroCountdown.Choose(LotteryPhase.Results, [EntryOutcome.Claimed], hunting: false));
    }
}
