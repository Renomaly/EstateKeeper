using System.Globalization;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>The Plots page: who enters for a plot, what it means for the player, and its entry graph.</summary>
public partial class OutlookTests
{
    private static IReadOnlyList<(string Text, HuntTone Tone)> TagsOn(HuntSources from, LivePlot plot) =>
        PlotEntrants.ByPlot(from, HuntBoard.Build(from)).TryGetValue(HuntPlot.Of(plot).Key, out var on) ? HuntWords.Tags(on) : [];

    [Fact]
    public void ARowInTheListSaysWhoItsFor()
    {
        var fc = ForFc();
        var small = ForOne(Ari);
        var (kais, rhos, aris) = (FcPlot(12), FcPlot(13), Open(30, PlotSize.Small, 3_200_000));
        var choices = new PlotChoices([]);
        choices.Choose(Kai, kais, fc.Id, Current.EntryStartsAt, Moment);
        var from = Sources([fc, small], [Entered(Rho, rhos)], [(kais, 8), (rhos, 20), (aris, 5), (FcPlot(14), 40)], choices);

        Assert.Equal([("Kai's choice", HuntTone.Next)], TagsOn(from, kais));
        Assert.Equal([("Rho entered", HuntTone.Done)], TagsOn(from, rhos));
        Assert.Equal([("Best for Ari", HuntTone.Ask)], TagsOn(from, aris));
        Assert.Empty(TagsOn(from, FcPlot(14)));
    }

    [Fact]
    public void SeveralOnOnePlotAreNamedTogether()
    {
        static PlotEntrant Who(string name, PlotTie tie) => new(1, name + " Vento", tie);
        var both = new[] { Who("Rho", PlotTie.Entered), Who("Kai", PlotTie.Chosen) };
        Assert.Equal([("Rho entered", HuntTone.Done), ("Kai's choice", HuntTone.Next)], HuntWords.Tags(both));
        Assert.Equal(("Rho entered, Kai enters too", HuntTone.Next), HuntWords.Enters(both));

        var three = new[] { Who("Rho", PlotTie.Chosen), Who("Kai", PlotTie.Chosen), Who("Ari", PlotTie.Chosen) };
        Assert.Equal([("3 enter here", HuntTone.Next)], HuntWords.Tags(three));
        Assert.Equal(("3 enter here", HuntTone.Next), HuntWords.Enters(three));
        Assert.Equal([("Rho and Kai's choice", HuntTone.Next)], HuntWords.Tags(three[..2]));
        Assert.Equal(("Rho and Kai enter here", HuntTone.Next), HuntWords.Enters(three[..2]));
        Assert.Equal(("Kai enters here", HuntTone.Next), HuntWords.Enters(three[1..2]));

        Assert.Equal(("Kai won", HuntTone.Next), HuntWords.Enters([Who("Kai", PlotTie.Won), Who("Rho", PlotTie.Entered)]));
        Assert.Equal(("Rho and Kai entered", HuntTone.Done), HuntWords.Enters([Who("Rho", PlotTie.Entered), Who("Kai", PlotTie.Entered)]));

        // An idea isn't an entry, so the plot's page still asks who enters.
        Assert.Null(HuntWords.Enters([Who("Ari", PlotTie.Suggested)]));
        Assert.Equal([("Best for 3 of you", HuntTone.Ask)], HuntWords.Tags([Who("Rho", PlotTie.Suggested), Who("Kai", PlotTie.Suggested), Who("Ari", PlotTie.Suggested)]));
    }

    [Fact]
    public void APlotPickedForTheNextLotteryIsTaggedToo()
    {
        var goal = ForFc();
        var next = FcPlot(15);
        var choices = new PlotChoices([]);
        choices.Choose(Rho, next, goal.Id, Current.EndsAt, Moment);
        foreach (var now in new[] { Moment, Night })
        {
            var from = Sources([goal], [Entered(Kai, FcPlot(12))], [(FcPlot(12), 8)], choices, now: now);
            Assert.Equal([("Rho's choice", HuntTone.Next)], TagsOn(from, next));
            Assert.Equal([("Kai entered", HuntTone.Done)], TagsOn(from, FcPlot(12)));
        }
    }

    [Fact]
    public void AWinIsTaggedAsOne()
    {
        var from = Sources([ForFc()], [Entered(Kai, FcPlot(12), outcome: EntryOutcome.Won), Entered(Rho, FcPlot(13), outcome: EntryOutcome.Lost)], now: Night);
        Assert.Equal([("Kai won", HuntTone.Next)], TagsOn(from, FcPlot(12)));
        Assert.Equal([("Rho entered", HuntTone.Done)], TagsOn(from, FcPlot(13)));
    }

    [Fact]
    public void ThePlotsPageListsEveryoneWhoCouldEnter()
    {
        var goal = ForFc();
        var (here, there) = (FcPlot(12), FcPlot(13));
        var choices = new PlotChoices([]);
        choices.Choose(Ari, there, goal.Id, Current.EntryStartsAt, Moment);
        List<Characters.TrackedCharacter> characters = [.. Three(), new() { ContentId = 9, Name = "Una Far", HomeWorldName = "Beta" }];
        var from = Sources([goal], [Entered(Rho, here, number: 4)], [(here, 8), (there, 9)], choices,
            gil: [new() { CharacterId = Kai, Gil = 14_000_000 }, new() { CharacterId = Ari, Gil = 20_000_000 }], characters: characters);

        var who = PlotEntrants.For(from, here, Current.EntryStartsAt);
        Assert.Equal([Kai, Rho, Ari], who.Select(w => w.CharacterId));
        Assert.Equal([EntrantStand.Free, EntrantStand.Entered, EntrantStand.ChosenElsewhere], who.Select(w => w.Stand));
        Assert.Equal([("needs 2M¤ more", HuntTone.Ask), ("entered, number 4", HuntTone.Done), ("enters at Mist, W1 P13", HuntTone.Plain)], who.Select(HuntWords.Stand));
        Assert.All(who, w => Assert.Equal(goal.Id, w.Goal!.Id));
        Assert.Equal([false, true, false], who.Select(w => w.Settled));

        // Seen from the other plot, Rho's entry can't be moved any more.
        var other = PlotEntrants.For(from, there, Current.EntryStartsAt).Single(w => w.CharacterId == Rho);
        Assert.True(other.Settled);
        Assert.Equal(("entered at Mist, W1 P12", HuntTone.Plain), HuntWords.Stand(other));

        // The next lottery is a new one for everybody.
        Assert.All(PlotEntrants.For(from, here, Current.EndsAt), w => Assert.Equal(EntrantStand.Free, w.Stand));
    }

    [Fact]
    public void AHouseOfTheirOwnWouldMove()
    {
        var home = new Estate { World = "Alpha", District = ResidentialDistrict.Goblet, Ward = 3, Plot = 4, OwnerCharacterId = Kai, Kind = EstateKind.PersonalHouse };
        var small = Open(30, PlotSize.Small, 3_200_000, personal: true, fc: true);
        Estate? MovesFor(Budget goal, LivePlot plot) => PlotEntrants.For(Sources([goal], plots: [(plot, 5)], homes: [home]), plot, Current.EntryStartsAt)[0].Moves;

        Assert.Same(home, MovesFor(ForOne(Kai), small));
        Assert.Null(MovesFor(ForFc(PlotSize.Small), small));
        Assert.Null(MovesFor(ForFc(), FcPlot(12)));
    }

    [Theory]
    [InlineData(PlotAvailabilityStatus.TakingEntries, true, 0)]
    [InlineData(PlotAvailabilityStatus.ExpectedRelist, true, 0)]
    [InlineData(PlotAvailabilityStatus.AwaitingConfirmation, true, 0)]
    [InlineData(PlotAvailabilityStatus.Upcoming, true, 1)]
    [InlineData(PlotAvailabilityStatus.ForSale, true, null)]
    [InlineData(PlotAvailabilityStatus.Unavailable, true, null)]
    [InlineData(PlotAvailabilityStatus.InDraw, false, null)]
    [InlineData(PlotAvailabilityStatus.ExpectedRelist, false, 1)]
    [InlineData(PlotAvailabilityStatus.Upcoming, false, 1)]
    public void APlotIsEnteredInTheLotteryItsIn(PlotAvailabilityStatus status, bool entries, int? lottery)
    {
        var state = Clock.StateAt(entries ? Moment : Night);
        var period = PlotEntrants.PeriodOf(new PlotStatus(status, default, null, null, false, entries), state);
        Assert.Equal(lottery switch { 0 => Current.EntryStartsAt, 1 => Current.EndsAt, _ => null }, period);
    }

    [Fact]
    public void APlotSaysWhatItMeansForThePlayer()
    {
        var fc = ForFc();
        fc.ReplacesEstateId = Guid.NewGuid();
        var home = new Estate { Id = fc.ReplacesEstateId.Value, World = "Alpha", District = ResidentialDistrict.Goblet, Ward = 3, Plot = 4, Kind = EstateKind.FreeCompanyHouse };
        var plan = new RelocationPlan { EstateId = home.Id, FromPrice = 3_300_000 };
        var profile = new HousingProfile(Three(), [home], [fc], [plan], new Dictionary<Guid, long?>(), new Dictionary<string, long>());
        var o = Opportunities.Describe(FcPlot(12), Synth(8), null, 0, profile);

        Assert.Equal(
            [
                new PlotFact(FactKind.Goal, HuntTone.Done, "A larger plot", "fits this goal"),
                new PlotFact(FactKind.Gil, HuntTone.Done, "Kai can spend 17M¤", "the 16M deposit fits"),
                new PlotFact(FactKind.Move, HuntTone.Plain, "Moving from Amberdome", "about 495,000 back"),
            ],
            PlotFacts.Of(o, "Kai", 17_000_000, paid: false, _ => "Amberdome"));

        // The bar for "can spend" is the whole deposit, which the character pays at the placard.
        Assert.Equal(new PlotFact(FactKind.Gil, HuntTone.Ask, "Kai has 14M¤", "2M short of the 16M deposit"), PlotFacts.Of(o, "Kai", 14_000_000, false, _ => "Amberdome")[1]);
        Assert.Equal(new PlotFact(FactKind.Gil, HuntTone.Done, "Rho paid the deposit", "16M¤"), PlotFacts.Of(o, "Rho", 1, paid: true, _ => "Amberdome")[1]);

        // Nothing is said about gil nobody has seen.
        Assert.DoesNotContain(PlotFacts.Of(o, "Kai", null, false, _ => "Amberdome"), f => f.Kind == FactKind.Gil);
        Assert.Equal("some gil back", PlotFacts.Of(o with { Relocation = o.Relocation! with { Refund = null } }, null, null, false, _ => "Amberdome")[^1].Note);
        Assert.Equal(["fits this goal", "and 2 more goals"], PlotFacts.Of(o with { Goals = ["One", "Two", "Three", "Four"], Relocation = null }, null, null, false, _ => string.Empty).Select(f => f.Note));
    }

    [Theory]
    [InlineData(0, "0,2,4")]
    [InlineData(5, "0,2,4")]
    [InlineData(11, "0,5,10")]
    [InlineData(19, "0,5,10,15")]
    [InlineData(20, "0,10,20")]
    [InlineData(47, "0,20,40")]
    [InlineData(140, "0,50,100")]
    [InlineData(199, "0,50,100,150")]
    [InlineData(870, "0,500")]
    public void TheGraphKeepsToAFewRoundNumbers(int highest, string lines)
    {
        var scale = EntryScale.For(highest);
        Assert.Equal(lines, string.Join(",", scale.Lines.Select(l => l.ToString(CultureInfo.InvariantCulture))));
        Assert.True(scale.Top >= highest);
    }

    [Fact]
    public void TheGraphNamesThePlayersOwnDays()
    {
        // Entries open at 1:59 AM in Sydney's summer and at 9:59 AM in New York.
        var start = new DateTimeOffset(2026, 12, 25, 14, 59, 0, TimeSpan.Zero);
        var east = TimeZoneInfo.CreateCustomTimeZone("eleven ahead", TimeSpan.FromHours(11), "eleven ahead", "eleven ahead");
        var days = EntryScale.Days(start, start.AddDays(5), east);
        Assert.Equal(["Sat", "Sun", "Mon", "Tue", "Wed", "Thu"], days.Select(d => d.Name));
        Assert.Equal(0, days[0].From);
        Assert.Equal(1, days[^1].To);
        Assert.True(days[^1].To - days[^1].From < 0.02);
        Assert.All(days.Zip(days.Skip(1)), pair => Assert.Equal(pair.First.To, pair.Second.From));

        var west = TimeZoneInfo.CreateCustomTimeZone("five behind", TimeSpan.FromHours(-5), "five behind", "five behind");
        Assert.Equal(["Fri", "Sat", "Sun", "Mon", "Tue", "Wed"], EntryScale.Days(start, start.AddDays(5), west).Select(d => d.Name));
    }

    [Fact]
    public void ThePlotsPageStartsWithWhoseChanceItIs()
    {
        static PlotEntrant Who(string name, PlotTie tie = PlotTie.Chosen) => new(1, name + " Vento", tie);
        static YourEntries Mine(int planned) => new(0, planned, 0);
        var o = Synth(8) with { Yours = Mine(1), ProjectedChance = 0.11, ProjectedChanceLow = 0.08, ProjectedChanceHigh = 0.14, Count = new CountReport(5, Moment, true), CountAge = TimeSpan.FromMinutes(18) };

        var one = PlotHeadline.Of(o, [Who("Kai")]);
        Assert.Equal(("11%", "Kai's chance", "likely 8 to 14%", "5 entries, read 18 minutes ago", "5 entries, 18m ago", HuntTone.Plain), (one.Figure, one.Whose, one.Likely, one.Count, one.Brief, one.Tone));

        // The chance is for all of them, so nobody is left out.
        Assert.Equal("Kai and Rho together", PlotHeadline.Of(o with { Yours = Mine(2) }, [Who("Kai"), Who("Rho", PlotTie.Entered)]).Whose);
        Assert.Equal("Your 3 entries together", PlotHeadline.Of(o with { Yours = Mine(3) }, [Who("Kai"), Who("Rho")]).Whose);
        Assert.Equal("Your chance", PlotHeadline.Of(o, []).Whose);

        // An idea isn't an entry.
        Assert.Equal("With one entry", PlotHeadline.Of(o with { Yours = YourEntries.None }, [Who("Ari", PlotTie.Suggested)]).Whose);
        
        // A range that is all one number says nothing.
        Assert.Empty(PlotHeadline.Of(o with { ProjectedChanceLow = 0.11, ProjectedChanceHigh = 0.112 }, [Who("Kai")]).Likely);
    }

    [Fact]
    public void AnOldCountStandsOut()
    {
        var o = Synth(8) with { Count = new CountReport(1, Moment, true), CountAge = TimeSpan.FromHours(20), Freshness = CountFreshness.Stale };
        Assert.Equal(("1 entry, read 20 hours ago", HuntTone.Ask), (PlotHeadline.Of(o, []).Count, PlotHeadline.Of(o, []).Tone));
        Assert.Equal(("1 entry, read 3 days ago", HuntTone.Stop), (PlotHeadline.Of(o with { CountAge = TimeSpan.FromDays(3) }, []).Count, PlotHeadline.Of(o with { CountAge = TimeSpan.FromDays(3) }, []).Tone));
        Assert.Equal("No count yet in this lottery", PlotHeadline.Of(o with { Count = new CountReport(null, null, true) }, []).Count);
    }

    [Fact]
    public void TheDrawIsToldByWhatCameOfIt()
    {
        var kai = new PlotEntrant(Kai, "Kai Vento", PlotTie.Entered);
        var o = Synth(8) with { Yours = new YourEntries(1, 0, 1), CurrentChance = 0.125, Count = new CountReport(8, Moment, false) };
        var his = PlotHeadline.Of(o, [kai]);
        Assert.Equal(("12%", "Kai's chance in the draw", string.Empty, "8 entries in the end"), (his.Figure, his.Whose, his.Likely, his.Count));
        Assert.False(his.Rough);

        // Without an entry there's no chance to tell, only how many entered.
        var none = PlotHeadline.Of(o with { Yours = YourEntries.None }, []);
        Assert.Equal(("8", true, "entries in the end", "none of them yours"), (none.Figure, none.Known, none.Whose, none.Count));
        Assert.False(PlotHeadline.Of(o with { Yours = YourEntries.None, Count = new CountReport(null, null, false) }, []).Known);
    }
}
