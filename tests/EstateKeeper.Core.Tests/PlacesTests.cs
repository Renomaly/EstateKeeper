using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class PlacesTests
{
    private const ulong Kai = 1;
    private const ulong Rho = 2;

    // Entries open 1 Dec 14:59 UTC and close 6 Dec 14:59; results close 10 Dec 14:59.
    private static readonly DateTimeOffset Opens = new(2026, 12, 1, 14, 59, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Closes = Opens.AddDays(5);
    private static readonly DateTimeOffset Ends = Opens.AddDays(9);

    [Fact]
    public void AllPlacesShowInOrder()
    {
        Assert.Equal([MainPlace.HouseHunt, MainPlace.Homes, MainPlace.Gardening, MainPlace.Shopping], Places.All);
        Assert.Equal(["House Hunt", "Homes", "Gardening", "Shopping"], Places.All.Select(Places.Name));
        Assert.Equal(["Hunt", "Homes", "Garden", "Shop"], Places.All.Select(Places.ShortName));

        // Which places the mini window shows folded is saved as these numbers.
        Assert.Equal((0, 1, 2, 3), ((int)MainPlace.HouseHunt, (int)MainPlace.Homes, (int)MainPlace.Shopping, (int)MainPlace.Gardening));
    }

    [Fact]
    public void ABuildWithoutGardeningOpensNoneOfItsPages()
    {
        // Saved by a testing build, which opened on a garden, and by one that knows a page nobody knows here.
        List<string> recent = ["Garden", "GrowNew", "Research", "AddressBook", "SomethingNew", "Gardens", "Estates", "Plots"];
        var there = Places.Without(MainPlace.Gardening, recent);
        Assert.Equal(["AddressBook", "SomethingNew", "Estates", "Plots"], there);
        Assert.Equal(8, recent.Count);
        Assert.Equal(MainTab.AddressBook, Places.OpensOn(OpensAt.WhereILeftOff, there));
        Assert.Equal(MainTab.Estates, Places.Before(MainTab.AddressBook, there));
    }

    [Fact]
    public void EveryPageBelongsToOnePlace()
    {
        foreach (var place in Places.All)
        {
            Assert.All(Places.Pages(place), page => Assert.Equal(place, Places.Of(page)));
        }

        // Every page is in a place's row except those that open from another page and go back to it, and a home's garden.
        var shown = Places.All.SelectMany(Places.Pages).ToList();
        Assert.Equal(shown.Count, shown.Distinct().Count());
        Assert.Equal([MainTab.Lottery, MainTab.Schedule, MainTab.GrowNew, MainTab.Garden], Enum.GetValues<MainTab>().Except(shown));
        Assert.Equal(["Past lotteries", "All dates", "Create growing plan"], new[] { MainTab.Lottery, MainTab.Schedule, MainTab.GrowNew }.Select(Places.Name));
        Assert.Equal((MainTab.Overview, MainTab.Overview, MainTab.GardenPlans, null), (Places.Behind(MainTab.Lottery), Places.Behind(MainTab.Schedule), Places.Behind(MainTab.GrowNew), Places.Behind(MainTab.Garden)));
        Assert.All(shown, page => Assert.Null(Places.Behind(page)));
        Assert.Equal([MainPlace.HouseHunt, MainPlace.HouseHunt, MainPlace.Gardening, MainPlace.Gardening], new[] { MainTab.Lottery, MainTab.Schedule, MainTab.GrowNew, MainTab.Garden }.Select(Places.Of));

        Assert.Equal(["This cycle", "Plots", "Plan"], Places.Pages(MainPlace.HouseHunt).Select(Places.Name));
        Assert.Equal(["Your homes", "Decorate", "Browse furnishings", "Everything you own", "Address Book"], Places.Pages(MainPlace.Homes).Select(Places.Name));
        Assert.Equal(["Today", "Plans", "Research", "Guide"], Places.Pages(MainPlace.Gardening).Select(Places.Name));
        Assert.Equal(["Shopping"], Places.Pages(MainPlace.Shopping).Select(Places.Name));
    }

    [Fact]
    public void APlaceReopensOnItsLastPage()
    {
        var recent = new List<string>();
        Assert.Equal(MainTab.Overview, Places.LastOpenIn(MainPlace.HouseHunt, recent));
        Assert.Equal(MainTab.Estates, Places.LastOpenIn(MainPlace.Homes, recent));

        Assert.True(Places.Remember(recent, MainTab.Decorate));
        Assert.True(Places.Remember(recent, MainTab.Plots));
        Assert.False(Places.Remember(recent, MainTab.Plots));
        Assert.True(Places.Remember(recent, MainTab.Schedule));
        Assert.Equal(["Schedule", "Plots", "Decorate"], recent);

        // All dates has no place in the row, so House Hunt goes back to the page under it.
        Assert.Equal(MainTab.Plots, Places.LastOpenIn(MainPlace.HouseHunt, recent));
        Assert.Equal(MainTab.Decorate, Places.LastOpenIn(MainPlace.Homes, recent));
        Assert.Equal(MainTab.Shopping, Places.LastOpenIn(MainPlace.Shopping, recent));

        Assert.True(Places.Remember(recent, MainTab.Decorate));
        Assert.Equal(["Decorate", "Schedule", "Plots"], recent);
    }

    [Fact]
    public void FromOneOfItsPagesHomesLeadsBackToAllTheHomes()
    {
        List<string> recent = ["Decorate", "Plots", "Estates"];

        // From another place it opens where the player left off there.
        Assert.Equal(MainTab.Decorate, Places.OpensFrom(MainPlace.Homes, MainTab.Plots, recent));
        Assert.Equal(MainTab.Decorate, Places.OpensFrom(MainPlace.Homes, MainTab.Shopping, recent));

        foreach (var page in Places.Pages(MainPlace.Homes))
        {
            Assert.Equal(MainTab.Estates, Places.OpensFrom(MainPlace.Homes, page, recent));
        }

        // House Hunt shows its pages, so its name leaves the open one open.
        Assert.Equal(MainTab.Plots, Places.OpensFrom(MainPlace.HouseHunt, MainTab.Plots, ["Plots", "Overview"]));
        Assert.Equal(MainTab.Shopping, Places.OpensFrom(MainPlace.Shopping, MainTab.Shopping, ["Shopping"]));
    }

    [Fact]
    public void TheWindowOpensWhereThePlayerChose()
    {
        List<string> recent = ["Decorate", "Lottery"];
        Assert.Equal(MainTab.Decorate, Places.OpensOn(OpensAt.WhereILeftOff, recent));
        Assert.Equal(MainTab.Overview, Places.OpensOn(OpensAt.HouseHunt, recent));
        Assert.Equal(MainTab.Estates, Places.OpensOn(OpensAt.Homes, recent));
        Assert.Equal(MainTab.Shopping, Places.OpensOn(OpensAt.Shopping, recent));
        Assert.Equal(MainTab.Gardens, Places.OpensOn(OpensAt.Gardening, recent));
        Assert.Equal([OpensAt.HouseHunt, OpensAt.Homes, OpensAt.Gardening, OpensAt.Shopping], Places.All.Select(Places.Opening));

        // What the player was choosing in Create growing plan is gone with the window, so it opens on the plans.
        Assert.Equal(MainTab.GardenPlans, Places.OpensOn(OpensAt.WhereILeftOff, ["GrowNew", "Plots"]));

        // Nothing remembered yet, or only pages this version doesn't have.
        Assert.Equal(MainTab.Overview, Places.OpensOn(OpensAt.WhereILeftOff, []));
        Assert.Equal(MainTab.Plots, Places.OpensOn(OpensAt.WhereILeftOff, ["ThisCycle", "3", "plots", "Plots"]));

        // Past lotteries and all dates are a click away from This cycle, which is where the window opens again.
        Assert.Equal(MainTab.Overview, Places.OpensOn(OpensAt.WhereILeftOff, ["Lottery", "Plots"]));
        Assert.Equal(MainTab.Overview, Places.OpensOn(OpensAt.WhereILeftOff, ["Schedule", "Plots"]));

        // Resuming is the default, and the saved numbers stay what they are.
        Assert.Equal(OpensAt.WhereILeftOff, default);
        Assert.Equal((0, 1, 2, 3, 4), ((int)OpensAt.WhereILeftOff, (int)OpensAt.HouseHunt, (int)OpensAt.Homes, (int)OpensAt.Shopping, (int)OpensAt.Gardening));
    }

    [Theory]
    [InlineData(100, "4d 4h", NoteTone.Plain)]
    [InlineData(72.5, "3d 0h", NoteTone.Plain)]
    [InlineData(72, "3d 0h", NoteTone.Soon)]
    [InlineData(52, "2d 4h", NoteTone.Soon)]
    [InlineData(24.5, "1d 0h", NoteTone.Soon)]
    [InlineData(24, "1d 0h", NoteTone.LastDay)]
    [InlineData(5.9, "5h", NoteTone.LastDay)]
    [InlineData(0.4, "24m", NoteTone.LastDay)]
    [InlineData(300, "12d", NoteTone.Plain)]
    public void ADeadlineGetsLouder(double hours, string text, NoteTone tone)
    {
        var left = TimeSpan.FromHours(hours);
        Assert.Equal(text, PlaceNotes.Left(left));
        Assert.Equal(tone, PlaceNotes.ToneOf(left));
    }

    [Fact]
    public void SomethingLeftToEnterCountsDownToTheDraw()
    {
        var goal = House("Medium FC house", BuyerType.FreeCompany);
        var note = Hunt(Closes.AddHours(-52), [], goals: [(goal, NextStepKind.EnterNow)]);
        Assert.Equal(("2d 4h to enter", "2d 4h", NoteTone.Soon), (note.Text, note.Short, note.Tone));
        Assert.Equal("Entries close Sun 6 Dec, 2:59 PM. Nothing is entered for Medium FC house yet.", note.Tip);

        Assert.Equal(("5h to enter", NoteTone.LastDay), Brief(Hunt(Closes.AddHours(-5), [], goals: [(goal, NextStepKind.EnterNow)])));
        Assert.Equal(("4d 4h to enter", NoteTone.Plain), Brief(Hunt(Closes.AddHours(-100), [], goals: [(goal, NextStepKind.EnterNow)])));
    }

    [Fact]
    public void WithNothingToEnterTheDrawIsOnlyInformation()
    {
        // The gil isn't there, the goal is paused, or it's an apartment: the date shows, but it isn't theirs to meet.
        var goal = House("Small house", BuyerType.Personal);
        Assert.Equal(("5h to enter", NoteTone.Plain), Brief(Hunt(Closes.AddHours(-5), [], goals: [(goal, NextStepKind.SaveGil)])));
        Assert.Equal(("5h to enter", NoteTone.Plain), Brief(Hunt(Closes.AddHours(-5), [])));

        var paused = House("Later", BuyerType.Personal);
        paused.Status = GoalStatus.Paused;
        Assert.Equal(("5h to enter", NoteTone.Plain), Brief(Hunt(Closes.AddHours(-5), [], goals: [(paused, NextStepKind.None)])));

        // Out of the entry period there's nothing to enter, whatever the gil.
        var results = Hunt(Closes.AddHours(2), [], goals: [(goal, NextStepKind.WaitForEntries)]);
        Assert.Equal(("Entries open in 3d 22h", NoteTone.Plain), Brief(results));
        Assert.Equal("The results period ends Thu 10 Dec, 2:59 PM, and entries open again.", results.Tip);
    }

    [Fact]
    public void WatchedPlotsCountWithoutAGoal()
    {
        var note = Hunt(Closes.AddHours(-30), [], watched: 3);
        Assert.Equal(("1d 6h to enter", NoteTone.Soon), Brief(note));
        Assert.Equal("Entries close Sun 6 Dec, 2:59 PM. You watch 3 plots and haven't entered yet.", note.Tip);

        // With a goal, its gil decides; once something is entered, watching is only watching.
        Assert.Equal(NoteTone.Plain, Hunt(Closes.AddHours(-30), [], goals: [(House("Small house", BuyerType.Personal), NextStepKind.SaveGil)], watched: 3).Tone);
        Assert.Equal(("Results in 1d 6h", NoteTone.Plain), Brief(Hunt(Closes.AddHours(-30), [Entry(Kai)], watched: 3)));
    }

    [Fact]
    public void AChosenPlotIsLeftToEnterUntilItsCharacterHas()
    {
        var at = Closes.AddHours(-30);
        var characters = new[] { Known(Kai, "Kai Vento"), Known(Rho, "Rho Tane") };
        (TrackedCharacter, PlotChoice)[] choices = [.. characters.Select((c, i) => (c, new PlotChoice { CharacterId = c.ContentId, World = "Gilgamesh", District = ResidentialDistrict.Goblet, Ward = 9, Plot = 12 + i }))];

        var both = Hunt(at, [], choices: choices);
        Assert.Equal(("1d 6h to enter", NoteTone.Soon), Brief(both));
        Assert.EndsWith("2 of your characters haven't entered yet.", both.Tip, StringComparison.Ordinal);

        // Kai's entry counts wherever it is, and Rho's plot is still to enter for.
        var one = Hunt(at, [Entry(Kai)], choices: choices);
        Assert.Equal(("1d 6h to enter", NoteTone.Soon), Brief(one));
        Assert.EndsWith("Rho hasn't entered for Goblet, Ward 9, Plot 13 yet.", one.Tip, StringComparison.Ordinal);
        Assert.Equal(("Results in 1d 6h", NoteTone.Plain), Brief(Hunt(at, [Entry(Kai), Entry(Rho, plot: 20)], choices: choices)));

        // A choice says more than the plots being watched.
        Assert.DoesNotContain("You watch", Hunt(at, [], watched: 3, choices: choices).Tip, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEntryCoversTheGoalItWasFor()
    {
        var at = Closes.AddHours(-30);
        var company = House("FC house", BuyerType.FreeCompany);
        var forRho = House("A house for Rho", BuyerType.Personal);
        forRho.Scope = BudgetScope.Character;
        forRho.CharacterId = Rho;
        (Budget, NextStepKind)[] goals = [(company, NextStepKind.EnterNow), (forRho, NextStepKind.EnterNow)];

        Assert.Contains("Nothing is entered for 2 of your goals yet.", Hunt(at, [], goals: goals).Tip, StringComparison.Ordinal);

        // Anyone's entry counts for the company, but the personal house needs Rho's own.
        var companyEntry = Entry(Kai, buyer: BuyerType.FreeCompany);
        Assert.Contains("Nothing is entered for A house for Rho yet.", Hunt(at, [companyEntry], goals: goals).Tip, StringComparison.Ordinal);
        Assert.Contains("Nothing is entered for A house for Rho yet.", Hunt(at, [companyEntry, Entry(Kai)], goals: goals).Tip, StringComparison.Ordinal);

        var done = Hunt(at, [companyEntry, Entry(Rho)], goals: goals);
        Assert.Equal(("Results in 1d 6h", NoteTone.Plain), Brief(done));
        Assert.Equal("2 entries waiting for the draw. Results come out Sun 6 Dec, 2:59 PM.", done.Tip);
    }

    [Fact]
    public void AWinComesBeforeAResultToCheck()
    {
        var at = Ends.AddHours(-54);
        var note = Hunt(at, [Entry(Kai, EntryOutcome.Entered), Entry(Rho, EntryOutcome.Won, plot: 7)]);
        Assert.Equal(("2d 6h to claim", NoteTone.Soon), Brief(note));
        Assert.Equal(
            "Claim Mist, Ward 12, Plot 7 by Thu 10 Dec, 2:59 PM, or half the deposit is lost.\n"
            + "Check your result for Mist, Ward 12, Plot 19 by Thu 10 Dec, 2:59 PM.\n"
            + "The results period ends Thu 10 Dec, 2:59 PM, and entries open again.",
            note.Tip);

        Assert.Equal(("2d 6h to check", NoteTone.Soon), Brief(Hunt(at, [Entry(Kai), Entry(Rho)])));
        Assert.StartsWith("2 results to check by Thu 10 Dec, 2:59 PM.", Hunt(at, [Entry(Kai), Entry(Rho)]).Tip, StringComparison.Ordinal);
    }

    [Fact]
    public void ARefundWaitsQuietlyUntilItsLastWeek()
    {
        var lost = Entry(Kai, EntryOutcome.Lost);
        var expires = Ends + EntryLedger.RefundWindow;
        var fresh = Hunt(Ends.AddHours(-20), [lost]);
        Assert.Equal(("1 refund to collect", "1 refund", NoteTone.Plain), (fresh.Text, fresh.Short, fresh.Tone));

        Assert.Equal(("6d 23h for a refund", NoteTone.Plain), Brief(Hunt(expires.AddHours(-167), [lost])));
        Assert.Equal(("3h for a refund", NoteTone.LastDay), Brief(Hunt(expires.AddHours(-3), [lost])));

        // Something nearer goes first.
        var goal = House("Small house", BuyerType.Personal);
        var next = Hunt(Ends.AddHours(80), [lost], goals: [(goal, NextStepKind.EnterNow)]);
        Assert.Equal(("1d 16h to enter", NoteTone.Soon), Brief(next));
        Assert.Contains("Collect your refund for Mist, Ward 12, Plot 19 by Wed 10 Mar, 2:59 PM.", next.Tip, StringComparison.Ordinal);
    }

    [Fact]
    public void ResultsNeverRecordedAreStillToDo()
    {
        var at = Ends.AddHours(10);
        Assert.Equal(("1 result to record", "1 result"), Texts(Hunt(at, [Entry(Kai)])));
        Assert.Equal(("2 results to record", "2 results"), Texts(Hunt(at, [Entry(Kai), Entry(Rho)])));
        Assert.Equal(("2 to do", "2 to do"), Texts(Hunt(at, [Entry(Kai), Entry(Rho, EntryOutcome.Lost)])));

        // Settled entries leave nothing behind.
        Assert.Equal(("4d 14h to enter", "4d 14h"), Texts(Hunt(at, [Entry(Kai, EntryOutcome.Refunded), Entry(Rho, EntryOutcome.Claimed)])));
    }

    [Fact]
    public void HomesCountDownToTheNearestVisit()
    {
        var now = Opens;
        var fine = Home(9, now.AddDays(-3));
        Assert.Null(Note([fine], now));

        var soon = Note([fine, Home(34, now.AddDays(-32)), Home(12, now.AddDays(-35.5))], now)!;
        Assert.Equal(("9d to visit", "9d", NoteTone.Plain), (soon.Text, soon.Short, soon.Tone));
        var lines = soon.Tip.Split('\n');
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("Mist, Ward 3, Plot 12: Last visit seen", lines[0], StringComparison.Ordinal);
        Assert.StartsWith("Mist, Ward 3, Plot 34: Last visit seen", lines[1], StringComparison.Ordinal);

        Assert.Equal(("2d to visit", NoteTone.Soon), Brief(Note([Home(12, now.AddDays(-42.5))], now)!));
        Assert.Equal(("12h to visit", NoteTone.LastDay), Brief(Note([Home(12, now.AddDays(-44.5))], now)!));
        Assert.Equal(("Visit now", NoteTone.LastDay), Brief(Note([Home(12, now.AddDays(-46))], now)!));
    }

    [Fact]
    public void TheHeaderShowsTheNearestDeadlineOfTheLastWeek()
    {
        var now = Closes.AddHours(-52);
        var goal = (House("Small house", BuyerType.Personal), NextStepKind.EnterNow);
        var enter = Hunt(now, [], goals: [goal]);
        var visit = Home(12, now.AddDays(-41.5));
        var soon = Note([visit], now)!;
        var shop = PlaceNotes.Shopping(12, 1);
        Assert.Equal((MainPlace.HouseHunt, enter), PlaceNotes.Nearest([enter, soon, shop]));

        // House Hunt's own pages say theirs already, and so does the page of the home.
        Assert.Equal((MainPlace.Homes, soon), PlaceNotes.Nearest([enter, soon, shop], hunt: false));
        Assert.Null(PlaceNotes.Nearest([enter, soon, shop], hunt: false, visit.Id));
        Assert.Equal((MainPlace.HouseHunt, enter), PlaceNotes.Nearest([enter, soon, shop], hunt: true, visit.Id));

        // Nothing shows for a lottery the player isn't in, a home with more than a week, or things without a day.
        Assert.Null(PlaceNotes.Nearest([Hunt(now, []), Note([Home(12, now.AddDays(-35.5))], now), shop]));
        Assert.Null(PlaceNotes.Nearest([null, Note([], now, chores: 1), null]));

        // Past its last day it stays.
        Assert.Equal("Visit now", PlaceNotes.Nearest([enter, Note([Home(12, now.AddDays(-46))], now), null])!.Value.Note.Text);
    }

    [Fact]
    public void HomesWithoutADayToVisitAreCounted()
    {
        var now = Opens;
        var unseen = Home(34, now.AddDays(-2), VisitSource.Assumed);
        var note = Note([unseen], now, chores: 2)!;
        Assert.Equal(("3", "3", NoteTone.Count), (note.Text, note.Short, note.Tone));
        Assert.StartsWith("Mist, Ward 3, Plot 34: Timer not confirmed", note.Tip, StringComparison.Ordinal);
        Assert.EndsWith("\n2 chores are due.", note.Tip, StringComparison.Ordinal);
        Assert.Equal("1 chore is due.", Note([], now, chores: 1)!.Tip);

        // A chore never hides a day to visit by.
        Assert.Equal("9d to visit", Note([Home(12, now.AddDays(-35.5))], now, chores: 5)!.Text);

        // While Square Enix holds the timers, no day is counting down.
        var pause = new DemolitionPause { From = now.AddDays(-1) };
        Assert.Null(PlaceNotes.Homes([DemolitionClock.StatusOf(Home(12, now.AddDays(-40)), [pause], now)], 0, default, now, TimeZoneInfo.Utc, _ => null));
    }

    [Fact]
    public void PiecesToReviewShowBesideHomesWhenNothingElseIsDue()
    {
        var now = Opens;
        var fine = Home(9, now.AddDays(-3));
        var note = Note([fine], now, review: (26, 2))!;
        Assert.Equal(("26", "26", NoteTone.Count), (note.Text, note.Short, note.Tone));
        Assert.Equal("26 pieces need review, in 2 projects.", note.Tip);
        Assert.Equal("1 piece needs review, in 1 project.", Note([], now, review: (1, 1))!.Tip);
        Assert.Equal("1,184", Note([], now, review: (1_184, 3))!.Text);

        // A visit and a chore come first, and the tip names them all. A home with a name is called by it.
        var chore = Note([fine], now, chores: 1, review: (26, 2))!;
        Assert.Equal(("1", "1 chore is due.\n26 pieces need review, in 2 projects."), (chore.Text, chore.Tip));
        var named = Home(12, now.AddDays(-35.5));
        named.Nickname = "Violet Rest";
        var visit = Note([named], now, review: (26, 2))!;
        Assert.Equal("9d to visit", visit.Text);
        Assert.StartsWith("Violet Rest: Last visit seen", visit.Tip, StringComparison.Ordinal);
        Assert.EndsWith("\n26 pieces need review, in 2 projects.", visit.Tip, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(4, 4, false)]
    [InlineData(5, 5, false)]
    [InlineData(6, 4, true)]
    public void ALongListOfHomesIsCutShort(int homes, int listed, bool cut)
    {
        var now = Opens;
        var note = Note([.. Enumerable.Range(1, homes).Select(i => Home(i, now.AddDays(-35)))], now)!;
        var lines = note.Tip.Split('\n');
        Assert.Equal(listed, lines.Count(l => l.StartsWith("Mist, Ward 3, Plot ", StringComparison.Ordinal)));
        Assert.Equal(cut, lines[^1] == "2 more homes want a look.");
    }

    [Fact]
    public void ShoppingSaysWhatIsLeft()
    {
        Assert.Null(PlaceNotes.Shopping(0, 3));
        var note = PlaceNotes.Shopping(1184, 3)!;
        Assert.Equal(("1,184", "1,184", NoteTone.Count), (note.Text, note.Short, note.Tone));
        Assert.Equal("1,184 pieces still to buy, for 3 projects and lists.", note.Tip);
        Assert.Equal("1 piece still to buy, for 1 project or list.", PlaceNotes.Shopping(1, 1)!.Tip);
    }

    private static PlaceNote Hunt(DateTimeOffset now, List<LotteryEntry> entries, (Budget Goal, NextStepKind Next)[]? goals = null, int watched = 0, (TrackedCharacter Character, PlotChoice Plot)[]? choices = null)
    {
        var clock = new LotteryClock(Opens);
        var ledger = new EntryLedger(entries, clock);
        return PlaceNotes.HouseHunt(clock.StateAt(now), ledger.ActionItems(now), LeftToEnter.For(goals ?? [], watched, ledger.InCycle(now), choices), TimeZoneInfo.Utc);
    }

    private static TrackedCharacter Known(ulong id, string name) => new() { ContentId = id, Name = name, HomeWorldName = "Gilgamesh" };

    private static LotteryEntry Entry(ulong character, EntryOutcome outcome = EntryOutcome.Entered, int plot = 19, BuyerType buyer = BuyerType.Personal) => new()
    {
        CharacterId = character,
        World = "Gilgamesh",
        District = ResidentialDistrict.Mist,
        Ward = 12,
        Plot = plot,
        Buyer = buyer,
        Deposit = 3_000_000,
        CycleStart = Opens,
        Outcome = outcome,
    };

    // Renomaly, 2026-12-25: "Address book needs a back button".
    [Theory]
    [InlineData(MainTab.AddressBook, "AddressBook,Shopping,Estates", MainTab.Shopping)]
    [InlineData(MainTab.AddressBook, "Plots,AddressBook", MainTab.Plots)]
    [InlineData(MainTab.AddressBook, "AddressBook,Owned,Browse,Decorate", MainTab.Decorate)]
    [InlineData(MainTab.Owned, "Owned,AddressBook", MainTab.Estates)]
    [InlineData(MainTab.Garden, "Garden,Decorate,Estates", MainTab.Decorate)]
    [InlineData(MainTab.Garden, "Garden,AddressBook,Garden,Gardens", MainTab.Gardens)]
    [InlineData(MainTab.Garden, "Garden", MainTab.Gardens)]
    [InlineData(MainTab.AddressBook, "", MainTab.Estates)]
    public void ThePagesOpenedFromAnywhereGoBackToTheOneBefore(MainTab page, string recent, MainTab before) =>
        Assert.Equal(before, Places.Before(page, recent.Split(',')));

    private static Budget House(string name, BuyerType buyer) => new() { Name = name, Size = PlotSize.Small, Buyer = buyer };

    private static Estate Home(int plot, DateTimeOffset lastVisit, VisitSource source = VisitSource.Seen) => new()
    {
        Kind = EstateKind.PersonalHouse,
        World = "Gilgamesh",
        District = ResidentialDistrict.Mist,
        Ward = 3,
        Plot = plot,
        AddedAt = lastVisit,
        LastVisitAt = lastVisit,
        LastVisitSource = source,
    };

    private static PlaceNote? Note(IReadOnlyList<Estate> homes, DateTimeOffset now, int chores = 0, (int Pieces, int Projects) review = default) =>
        PlaceNotes.Homes([.. homes.Select(h => DemolitionClock.StatusOf(h, [], now))], chores, review, now, TimeZoneInfo.Utc, _ => "Kai Vento");

    private static (string Text, NoteTone Tone) Brief(PlaceNote note) => (note.Text, note.Tone);

    private static (string Text, string Short) Texts(PlaceNote note) => (note.Text, note.Short);
}
