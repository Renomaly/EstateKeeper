using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>The screen that celebrates a win: its words, its fireworks, and that it comes up once.</summary>
public class WinTests
{
    private const ulong Kai = 2;
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);

    private static HuntRow Win(int? number = 3, long deposit = 16_000_000, BuyerType buyer = BuyerType.FreeCompany, bool elsewhere = false, PlotSize size = PlotSize.Medium) => new()
    {
        CharacterId = Kai,
        Name = "Kai Vento",
        Step = HuntStep.Won,
        Elsewhere = elsewhere,
        DueAt = Now.AddHours(54),
        Entry = new LotteryEntry { CharacterId = Kai, World = "Gilgamesh", Deposit = deposit, Buyer = buyer, LotteryNumber = number, Outcome = EntryOutcome.Won, Size = size },
        Plot = new HuntPlot("Gilgamesh", ResidentialDistrict.Goblet, 9, 12, size, deposit, null),
    };

    [Theory]
    [InlineData(3, 9, "number 3 of 9 entries")]
    [InlineData(3, 2, "with number 3")] // The count is from before the last entries.
    [InlineData(3, null, "with number 3")]
    [InlineData(null, 9, "out of 9 entries")]
    [InlineData(1, 1, "the only entry")]
    [InlineData(null, 1, "the only entry")]
    [InlineData(null, null, "")]
    [InlineData(null, 0, "")]
    public void SaysWhichEntryWon(int? number, int? entries, string which) =>
        Assert.Equal(("Kai Vento won it", which), WinWords.Winner(Win(number), entries));

    [Fact]
    public void NamesTheWorldWhenItIsAnotherOne() =>
        Assert.Equal("Kai Vento won it on Gilgamesh", WinWords.Winner(Win(elsewhere: true), null).Who);

    [Fact]
    public void ClaimSaysByWhenAndWhatMissingItCosts()
    {
        Assert.Equal(new WinStep("Claim it by Sat 26 Dec", "2d 6h left. Miss it and you lose the plot and 8M¤."), WinWords.Claim(Win(), Now, TimeZoneInfo.Utc, brief: false));
        Assert.Equal(new WinStep("2d 6h left to claim it", "by Sat 26 Dec at 3:00 PM, or you lose the plot and 8M¤"), WinWords.Claim(Win(), Now, TimeZoneInfo.Utc, brief: true));
    }

    [Fact]
    public void AFirstHouseNeedsAPermit() =>
        Assert.Equal(new WinStep("Build a house on it", "The permit for a small house costs 450,000¤."), WinWords.House(Win(size: PlotSize.Small, buyer: BuyerType.Personal), null, [], [], []));

    [Fact]
    public void TheHouseTheGoalReplacesMovesOver()
    {
        var old = new Estate { Kind = EstateKind.FreeCompanyHouse, Nickname = "Amberdome" };
        var goal = new Budget { Size = PlotSize.Medium, Buyer = BuyerType.FreeCompany, ReplacesEstateId = old.Id };
        Assert.Equal(
            new WinStep("Move the house over", "No new permit, and about 495,000¤ back for Amberdome."),
            WinWords.House(Win(), goal, [goal], [old], [new RelocationPlan { EstateId = old.Id, FromPrice = 3_300_000 }]));

        // Without a price there's still some gil back.
        Assert.Equal("No new permit, and some gil back for Amberdome.", WinWords.House(Win(), goal, [goal], [old], []).Note);
    }

    [Fact]
    public void TheHouseTheyAlreadyHaveMovesAlsoWithoutAGoal()
    {
        var company = new Estate { Kind = EstateKind.FreeCompanyHouse, Members = [Kai] };
        var own = new Estate { Kind = EstateKind.PersonalHouse, OwnerCharacterId = Kai };
        Assert.Equal("Move the house over", WinWords.House(Win(), null, [], [company], []).Title);
        Assert.Equal("Move the house over", WinWords.House(Win(buyer: BuyerType.Personal), null, [], [own], []).Title);

        // The other kind of house stays where it is, and so does one that's gone or someone else's.
        Assert.Equal("Build a house on it", WinWords.House(Win(), null, [], [own], []).Title);
        Assert.Equal("Build a house on it", WinWords.House(Win(buyer: BuyerType.Personal), null, [], [company], []).Title);
        own.NotListedSince = Now;
        Assert.Equal("Build a house on it", WinWords.House(Win(buyer: BuyerType.Personal), null, [], [own], []).Title);
        company.Members = [7];
        Assert.Equal("Build a house on it", WinWords.House(Win(), null, [], [company], []).Title);
    }

    [Fact]
    public void AnEarlierGoalSaysWhatTheOldPlotCost()
    {
        var before = new Budget { Size = PlotSize.Small, Buyer = BuyerType.Personal, GoalGil = 3_000_000 };
        var goal = new Budget { Size = PlotSize.Medium, Buyer = BuyerType.Personal };
        before.NextGoalId = goal.Id;
        var own = new Estate { Kind = EstateKind.PersonalHouse, OwnerCharacterId = Kai };
        Assert.Equal("No new permit, and about 450,000¤ back for the old plot.", WinWords.House(Win(buyer: BuyerType.Personal), goal, [before, goal], [own], []).Note);
    }

    [Fact]
    public void SuggestsTheProjectThatIsWaiting()
    {
        var goal = new Budget { Name = "A larger plot for the Free Company" };
        var meant = new DecorProject { Name = "Thornwick M", GoalId = goal.Id };
        var free = new DecorProject { Name = "Tea house" };
        Assert.Equal(new WinStep("Bring a project", "Thornwick M is planned for this house."), WinWords.Project(goal, [free, meant]));
        Assert.Equal("Thornwick M and 1 more are planned for this house.", WinWords.Project(goal, [meant, new DecorProject { GoalId = goal.Id }]).Note);
        Assert.Equal("Tea house has no home yet.", WinWords.Project(null, [free, meant]).Note);
        Assert.Equal("2 of your projects have no home yet.", WinWords.Project(null, [free, new DecorProject()]).Note);
        Assert.Equal("Start a project", WinWords.Project(goal, [new DecorProject { EstateId = Guid.NewGuid() }]).Title);
    }

    [Fact]
    public void AWinIsCelebratedOnceAndAgainWhenItWasPutRight()
    {
        var clock = new LotteryClock(LotteryClock.DefaultAnchor);
        var results = clock.CycleAt(Now).ResultsStartAt.AddHours(3);
        var entry = new LotteryEntry { CharacterId = Kai, World = "Gilgamesh", Deposit = 16_000_000, CycleStart = clock.CycleAt(results).EntryStartsAt };
        var ledger = new EntryLedger([entry], clock);
        HuntBoard Board() => HuntBoard.Build(new HuntSources { Now = clock.StateAt(results), Goals = [], Characters = [], Entries = ledger, Choices = new PlotChoices([]) });
        Assert.Null(Board().NewWin);

        ledger.SetOutcome(entry.Id, EntryOutcome.Won);
        Assert.Equal(entry, Board().NewWin?.Entry);
        entry.WinSeenAt = results;
        Assert.Null(Board().NewWin);

        ledger.Correct(entry.Id, EntryOutcome.Lost);
        ledger.Correct(entry.Id, EntryOutcome.Won);
        Assert.Equal(entry, Board().NewWin?.Entry);
    }

    [Theory]
    [InlineData(1200)]
    [InlineData(560)]
    public void ThereIsNearlyAlwaysAFireworkToSee(int width)
    {
        var spots = WinPicture.Spots(width, 800, 216);
        Assert.All(spots, s => Assert.True(s.Start <= s.Turn + 0.001f, "The first one is over before the next goes up."));
        Assert.All(spots, s => Assert.True(FireworkMoment.Lasting + 0.5 <= s.Every, "One is over before the next goes up."));
        for (var t = 0.1; t < 300; t += 0.05)
        {
            Assert.Contains(spots, s => !FireworkMoment.At(s, t).Dark);
        }

        // Of the moments, this many have at least one open in full light.
        var bright = Enumerable.Range(0, 6_000).Count(i => spots.Any(s => FireworkMoment.At(s, 2 + (i * 0.05)).Light > 0.6f));
        Assert.True(bright > 5_600, $"{bright} of 6,000");
    }

    [Fact]
    public void AFireworkClimbsOpensHangsAndGoesOut()
    {
        var spot = WinPicture.Spots(1200, 800, 216)[0];
        Assert.True(FireworkMoment.At(spot, 0).Dark);
        var climbing = FireworkMoment.At(spot, 0.45);
        Assert.Equal((0.5f, 0f, 0f), (climbing.Climb, climbing.Open, climbing.Light));
        var open = FireworkMoment.At(spot, 1.9);
        Assert.Equal((1f, 1f, 1f, 0f), (open.Climb, open.Open, MathF.Round(open.Hang, 3), open.Fade));
        Assert.InRange(FireworkMoment.At(spot, 3.6).Fade, 0.4f, 0.6f);
        Assert.InRange(FireworkMoment.At(spot, 3.6).Hang, 1.5f, 2);
        Assert.Equal((false, 1f, 1f, 1f), (FireworkMoment.Still.Dark, FireworkMoment.Still.Open, FireworkMoment.Still.Hang, FireworkMoment.Still.Light));

        // The next one has a shape of its own.
        var next = FireworkMoment.At(spot, FireworkMoment.Lasting + 2.5);
        Assert.Equal(1, next.Round);
        Assert.NotEqual(FireworkTrail.Of(spot, 0, 5), FireworkTrail.Of(spot, 1, 5));
        Assert.Equal(FireworkTrail.Of(spot, 1, 5), FireworkTrail.Of(spot, 1, 5));
    }

    [Fact]
    public void TheTrailsAreThoseOfTheApprovedPicture()
    {
        // The first and last trail of the yellow firework, as its mock-up drew them around (156, 200).
        var spot = WinPicture.Spots(1200, 800, 216)[0];
        Assert.Equal(110, spot.Trails);
        foreach (var (index, x, y, width) in new[] { (0, 256.9, 216.0, 1.21), (109, 251.6, 208.4, 1.00) })
        {
            var trail = FireworkTrail.Of(spot, 0, index);
            var tip = trail.At(1, FireworkMoment.Still);
            Assert.Equal(x, 156 + tip.X, 0.06);
            Assert.Equal(y, 200 + tip.Y, 0.06);
            Assert.Equal(width, trail.Width, 0.006);
            Assert.InRange(trail.At(0, FireworkMoment.Still).Length(), 0, spot.Radius * 0.13f);
        }
    }

    [Theory]
    [InlineData(460, 480, 187)]
    [InlineData(560, 680, 166)]
    [InlineData(1200, 480, 152)]
    [InlineData(860, 720, 216)]
    public void TheFireworksStayOutOfTheWords(int width, int height, float words)
    {
        foreach (var spot in WinPicture.Spots(width, height, words))
        {
            // The title is about 230 px wide in a small window, and 340 in a larger one.
            var beside = Math.Abs((spot.X * width) - (width / 2f)) - (spot.Radius * 1.06f) >= (width < 700 ? 100 : 170);
            Assert.True(beside || (spot.Y * height) - spot.Radius >= words, $"The one at {spot.X} runs into the words.");
        }
    }

    [Theory]
    [InlineData(1200, 800, 216, 695, 1.72f, 524)] // As approved.
    [InlineData(560, 680, 166, 554, 1.167f, 408)]
    [InlineData(860, 720, 216, 615, 1.344f, 472)]
    public void TheIslandStandsAsInThePicture(int width, int height, float words, float foot, float size, float sea)
    {
        var fit = WinPicture.Fit(width, height, words, foot, 106);
        Assert.Equal(size, fit.Size, 0.01);
        Assert.Equal(sea, fit.Sea, 1.0);
    }

    [Theory]
    [InlineData(460, 480, 187, 355)]
    [InlineData(700, 480, 152, 375)]
    [InlineData(1200, 480, 152, 375)]
    [InlineData(2560, 1400, 216, 1316)]
    [InlineData(700, 1400, 216, 1295)]
    public void TheIslandStaysBetweenTheWordsAndTheButtons(int width, int height, float words, float foot)
    {
        foreach (var above in new[] { 100f, 107, 163 })
        {
            var (sea, size) = WinPicture.Fit(width, height, words, foot, above);
            Assert.InRange(size, 0.5f, 1.72f);
            Assert.True(sea - ((196 - above) * size) >= words + 7, "It stays clear of the words.");
            Assert.True(sea + (84 * size) <= foot + 1, "It stays clear of the buttons.");
            Assert.InRange(sea, height * 0.4f, height * 0.7f);
        }
    }
}
