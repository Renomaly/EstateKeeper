using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class DemolitionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 6, 0, 0, TimeSpan.Zero);
    private static readonly HouseAddress Fc = new(73, ResidentialDistrict.Goblet, 1, 1, 0, false, false);
    private static readonly HouseAddress Home = new(73, ResidentialDistrict.Mist, 12, 19, 0, false, false);

    private static OwnedListing Listed(EstateKind kind, HouseAddress address) => new(kind, "Adamantoise", address);

    [Fact]
    public void A_visit_to_another_world_says_nothing_about_homes_the_game_leaves_out()
    {
        var book = new EstateBook([]);
        var house = Assert.Single(book.Reconcile(1, [Listed(EstateKind.FreeCompanyHouse, Fc)], Now));
        var mine = Assert.Single(book.Reconcile(1, [Listed(EstateKind.PersonalHouse, Home)], Now));
        OwnedListing[] nothing = [None(EstateKind.FreeCompanyHouse), None(EstateKind.PersonalHouse)];

        // Two scans before leaving don't count towards those after coming back.
        book.Reconcile(1, nothing, Now.AddMinutes(2));
        book.Reconcile(1, nothing, Now.AddMinutes(4));
        for (var i = 3; i < 300; i++)
        {
            book.Reconcile(1, nothing, Now.AddMinutes(2 * i), atHome: false);
        }

        book.Reconcile(1, nothing, Now.AddMinutes(600));
        book.Reconcile(1, nothing, Now.AddMinutes(602));
        Assert.Equal([1UL], house.Members);
        Assert.Null(mine.NotListedSince);
        Assert.NotEqual(DemolitionState.NoMembers, book.Status(house, Now.AddMinutes(602)).State);
        Assert.Contains(book.DueWarnings(Now.AddDays(29), Now.AddDays(31)), w => w.Estate == house);
        Assert.Contains(book.DueWarnings(Now.AddDays(29), Now.AddDays(31)), w => w.Estate == mine);

        // At home, a third one in a row does.
        book.Reconcile(1, nothing, Now.AddMinutes(604));
        Assert.Empty(house.Members);
        Assert.NotNull(mine.NotListedSince);
    }

    [Fact]
    public void A_character_dropped_on_another_world_is_a_member_again_at_home_and_no_visit_is_lost()
    {
        // What builds before this one may have saved.
        var book = new EstateBook([]);
        var house = Assert.Single(book.Reconcile(1, [Listed(EstateKind.FreeCompanyHouse, Fc)], Now));
        house.LastVisitAt = Now.AddDays(1);
        house.LastVisitSource = VisitSource.Seen;
        house.Members.Clear();

        book.Reconcile(1, [Listed(EstateKind.FreeCompanyHouse, Fc)], Now.AddDays(3));
        Assert.Equal([1UL], house.Members);
        Assert.Equal((Now.AddDays(1), VisitSource.Seen), (house.LastVisitAt, house.LastVisitSource));
    }

    private static OwnedListing None(EstateKind kind) => new(kind, null, null);

    private static HouseVisit VisitTo(ulong character, HouseAddress a) => new(character, "Adamantoise", a.District, a.Ward, a.Plot);

    [Fact]
    public void AFoundHouseIsUnconfirmedUntilAVisitIsSeen()
    {
        var book = new EstateBook([]);
        var found = Assert.Single(book.Reconcile(1, [Listed(EstateKind.PersonalHouse, Home)], Now));

        var status = book.Status(found, Now.AddDays(1));
        Assert.Equal(DemolitionState.Unconfirmed, status.State);
        Assert.False(status.Confirmed);
        Assert.True(status.NeedsAttention);

        book.RecordVisit(VisitTo(1, Home), Now.AddDays(2));
        status = book.Status(found, Now.AddDays(3));
        Assert.Equal(DemolitionState.Counting, status.State);
        Assert.True(status.Confirmed);
        Assert.False(status.NeedsAttention);
        Assert.Equal(Now.AddDays(47), status.EarliestAt);
    }

    [Fact]
    public void AVisitSeenAtTheMomentOfDiscoveryConfirmsTheTimer()
    {
        var book = new EstateBook([]);
        var found = Assert.Single(book.Reconcile(1, [Listed(EstateKind.PersonalHouse, Home)], Now));
        Assert.Same(found, book.RecordVisit(VisitTo(1, Home), Now));
        Assert.Equal(VisitSource.Seen, found.LastVisitSource);
    }

    [Fact]
    public void OnlyCharactersListedInTheCompanyCount()
    {
        var book = new EstateBook([]);
        var house = Assert.Single(book.Reconcile(1, [Listed(EstateKind.FreeCompanyHouse, Fc)], Now));

        // Character 2 is the player's alt in a different company: visiting as a guest doesn't count.
        book.Reconcile(2, [None(EstateKind.FreeCompanyHouse)], Now);
        Assert.Null(book.RecordVisit(VisitTo(2, Fc), Now.AddDays(1)));

        // Character 3 joins the company: the game lists the house for them too.
        book.Reconcile(3, [Listed(EstateKind.FreeCompanyHouse, Fc)], Now.AddDays(2));
        Assert.Equal(new ulong[] { 1, 3 }, house.Members);
        Assert.Same(house, book.RecordVisit(VisitTo(3, Fc), Now.AddDays(2)));
    }

    [Fact]
    public void LeavingTheCompanyStopsCountingOnlyAfterRepeatedScans()
    {
        var book = new EstateBook([]);
        var house = Assert.Single(book.Reconcile(1, [Listed(EstateKind.FreeCompanyHouse, Fc)], Now));

        for (var i = 1; i < EstateBook.MissesBeforeGone; i++)
        {
            book.Reconcile(1, [None(EstateKind.FreeCompanyHouse)], Now.AddMinutes(2 * i));
            Assert.Contains(1UL, house.Members);
        }

        book.Reconcile(1, [None(EstateKind.FreeCompanyHouse)], Now.AddMinutes(10));
        Assert.Empty(house.Members);
        Assert.Null(book.RecordVisit(VisitTo(1, Fc), Now.AddMinutes(11)));
        Assert.Equal(DemolitionState.NoMembers, book.Status(house, Now.AddMinutes(11)).State);
    }

    // What is saved is read again at the next start, and the finder came back as a member then (DalamudQA on PR 128).
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACompanyHouseEverybodyLeftStaysWithoutMembersAfterAStart(bool listedBefore)
    {
        var house = new Estate { Kind = EstateKind.FreeCompanyHouse, OwnerCharacterId = 1, World = "Adamantoise", District = Fc.District, Ward = Fc.Ward, Plot = Fc.Plot, AddedAt = Now, LastVisitAt = Now };
        List<Estate> saved = [house];
        var book = new EstateBook(saved);
        Assert.Equal([1UL], house.Members);
        if (listedBefore)
        {
            book.Reconcile(1, [Listed(EstateKind.FreeCompanyHouse, Fc)], Now);
        }

        for (var i = 1; i <= EstateBook.MissesBeforeGone; i++)
        {
            book.Reconcile(1, [None(EstateKind.FreeCompanyHouse)], Now.AddMinutes(2 * i));
        }

        Assert.Empty(house.Members);
        var next = new EstateBook(saved);
        Assert.Empty(house.Members);
        Assert.Equal(DemolitionState.NoMembers, next.Status(house, Now.AddDays(1)).State);

        // Back in the company, the game lists it again.
        next.Reconcile(1, [Listed(EstateKind.FreeCompanyHouse, Fc)], Now.AddDays(1));
        Assert.Equal([1UL], house.Members);
    }

    [Fact]
    public void JoiningAnotherCompanyWithAHouseEndsMembershipAtOnce()
    {
        var book = new EstateBook([]);
        var first = Assert.Single(book.Reconcile(1, [Listed(EstateKind.FreeCompanyHouse, Fc)], Now));
        var other = Fc with { Ward = 5 };

        book.Reconcile(1, [Listed(EstateKind.FreeCompanyHouse, other)], Now.AddDays(1));
        Assert.Empty(first.Members);
        Assert.Equal(2, book.All.Count);
    }

    [Fact]
    public void AHouseTheGameStopsListingIsFlaggedNotReassured()
    {
        var book = new EstateBook([]);
        var house = Assert.Single(book.Reconcile(1, [Listed(EstateKind.PersonalHouse, Home)], Now));
        book.RecordVisit(VisitTo(1, Home), Now);

        for (var i = 1; i <= EstateBook.MissesBeforeGone; i++)
        {
            book.Reconcile(1, [None(EstateKind.PersonalHouse)], Now.AddDays(10).AddMinutes(2 * i));
        }

        var status = book.Status(house, Now.AddDays(11));
        Assert.Equal(DemolitionState.NotListed, status.State);
        Assert.True(status.NeedsAttention);
        Assert.True(status.IsUrgent);
        Assert.Empty(book.DueWarnings(Now, Now.AddDays(44)));

        // Listed again (data was just slow): back to normal.
        book.Reconcile(1, [Listed(EstateKind.PersonalHouse, Home)], Now.AddDays(12));
        Assert.Null(house.NotListedSince);
        Assert.Equal(DemolitionState.Counting, book.Status(house, Now.AddDays(12)).State);
    }

    [Fact]
    public void AnOpenSuspensionHoldsTheTimerAndAClosedOneCarriesOn()
    {
        var house = new Estate { Kind = EstateKind.PersonalHouse, OwnerCharacterId = 1, World = "Adamantoise", DataCentre = "Aether", LastVisitAt = Now, LastVisitSource = VisitSource.Seen, AddedAt = Now };
        var pause = new DemolitionPause { DataCentre = "Aether", From = Now.AddDays(10) };
        var book = new EstateBook([house], [pause]);

        var held = book.Status(house, Now.AddDays(100));
        Assert.Equal(DemolitionState.Suspended, held.State);
        Assert.Null(held.EarliestAt);
        Assert.Equal(TimeSpan.FromDays(10), held.Counted);
        Assert.Equal(TimeSpan.FromDays(35), held.Remaining);

        pause.Until = Now.AddDays(100);
        var resumed = book.Status(house, Now.AddDays(101));
        Assert.Equal(TimeSpan.FromDays(11), resumed.Counted);
        Assert.Equal(Now.AddDays(135), resumed.EarliestAt);

        // The 30-day warning fires 30 counted days in, after the suspension.
        var warning = Assert.Single(book.DueWarnings(Now.AddDays(110), Now.AddDays(125)));
        Assert.Equal(30, warning.Days);
        Assert.Equal(Now.AddDays(120), warning.FireAt);
    }

    [Fact]
    public void ASuspensionOnAnotherDataCentreChangesNothing()
    {
        var house = new Estate { Kind = EstateKind.PersonalHouse, OwnerCharacterId = 1, DataCentre = "Aether", LastVisitAt = Now, LastVisitSource = VisitSource.Seen, AddedAt = Now };
        var book = new EstateBook([house], [new DemolitionPause { DataCentre = "Chaos", From = Now }]);
        Assert.Equal(Now.AddDays(45), book.Status(house, Now.AddDays(1)).EarliestAt);
        Assert.Equal(DemolitionState.PastDeadline, book.Status(house, Now.AddDays(46)).State);
    }

    [Fact]
    public void OverlappingSuspensionsAreNotCountedTwice()
    {
        var pauses = new[]
        {
            new DemolitionPause { From = Now.AddDays(1), Until = Now.AddDays(5) },
            new DemolitionPause { From = Now.AddDays(3), Until = Now.AddDays(8) },
        };
        Assert.Equal(TimeSpan.FromDays(3), DemolitionClock.Counted(Now, pauses, Now.AddDays(10)));
        Assert.Equal(Now.AddDays(52), DemolitionClock.WhenCounted(Now, pauses, TimeSpan.FromDays(45)));
    }

    [Fact]
    public void OldSavesKeepTheirSeenVisitsAndCompanyFinder()
    {
        var visited = new Estate { Kind = EstateKind.FreeCompanyHouse, OwnerCharacterId = 4, AddedAt = Now, LastVisitAt = Now.AddDays(3) };
        var never = new Estate { Kind = EstateKind.PersonalHouse, OwnerCharacterId = 5, AddedAt = Now, LastVisitAt = Now };
        _ = new EstateBook([visited, never]);

        Assert.Equal(VisitSource.Seen, visited.LastVisitSource);
        Assert.Equal(new ulong[] { 4 }, visited.Members);
        Assert.Equal(VisitSource.Assumed, never.LastVisitSource);
    }

    [Fact]
    public void WordingNeverCallsAHouseSafe()
    {
        var zone = TimeZoneInfo.Utc;
        var house = new Estate { Kind = EstateKind.FreeCompanyHouse, OwnerCharacterId = 1, Members = [1], AddedAt = Now, LastVisitAt = Now, Ward = 1, Plot = 1 };
        var book = new EstateBook([house]);

        foreach (var days in new[] { 1, 20, 31, 41, 46 })
        {
            foreach (var source in new[] { VisitSource.Assumed, VisitSource.Seen })
            {
                house.LastVisitSource = source;
                var status = book.Status(house, Now.AddDays(days));
                var text = DemolitionText.Summary(status, Now.AddDays(days), zone, "Mira") + " " + DemolitionText.Caveat(status, zone, "Mira");
                Assert.DoesNotContain("safe", text, StringComparison.OrdinalIgnoreCase);
                if (source == VisitSource.Assumed)
                {
                    Assert.Contains("may be earlier", text, StringComparison.Ordinal);
                }
                else
                {
                    Assert.Contains("can't see", text, StringComparison.Ordinal);
                }
            }
        }

        house.LastVisitSource = VisitSource.Assumed;
        var warning = new DemolitionWarning(house, 30, Now.AddDays(30));
        var (title, body) = DemolitionText.Warning(warning, book.Status(house, Now.AddDays(30)), null);
        Assert.Contains("not confirmed", title, StringComparison.Ordinal);
        Assert.Contains("in as little as 15d 0h unless", body, StringComparison.Ordinal);

        // A home with a name is called by it.
        house.Nickname = "Violet Rest";
        Assert.StartsWith("Violet Rest could be demolished", DemolitionText.Warning(warning, book.Status(house, Now.AddDays(30)), null).Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(21, "44d 3h", "earliest demolition in 44d 3h")]
    [InlineData(1064, "16h 0m", "earliest demolition in 16h 0m")]
    [InlineData(1090, "any time now", "could be demolished any time now")]
    public void TheLoginSummarySaysTheSameTimeAsTheHomesPage(int hours, string left, string chat)
    {
        var house = new Estate { Kind = EstateKind.PersonalHouse, AddedAt = Now, LastVisitAt = Now, LastVisitSource = VisitSource.Assumed, Ward = 1, Plot = 1 };
        var later = Now.AddHours(hours);
        var status = new EstateBook([house]).Status(house, later);
        var row = Assert.Single(LoginSummaries.Homes([status], [], _ => null, later));
        Assert.Equal((left, chat), (row.Value, row.ChatValue));
        if (hours < 1080)
        {
            Assert.Contains($"demolished in {left}", DemolitionText.Summary(status, later, TimeZoneInfo.Utc), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AClosedHouseCountsNoDays()
    {
        // While the game's own suspension has no end, no date is known.
        var house = new Estate { Kind = EstateKind.PersonalHouse, AddedAt = Now, LastVisitAt = Now, LastVisitSource = VisitSource.Seen, Ward = 1, Plot = 1 };
        var status = DemolitionClock.StatusOf(house, [new DemolitionPause { From = Now.AddDays(35) }], Now.AddDays(36));
        Assert.Null(DemolitionText.Left(status, Now.AddDays(36)));
        Assert.Null(Assert.Single(LoginSummaries.Homes([status], [], _ => null, Now.AddDays(36))).ChatValue);
    }
}

public class GameNoticeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 6, 0, 0, TimeSpan.Zero);

    private static (EstateBook Book, Estate House) FcHouse(DateTimeOffset lastVisit, VisitSource source)
    {
        var house = new Estate { Kind = EstateKind.FreeCompanyHouse, OwnerCharacterId = 1, Members = [1], AddedAt = Now.AddDays(-60), LastVisitAt = lastVisit, LastVisitSource = source, Ward = 1, Plot = 1 };
        return (new EstateBook([house]), house);
    }

    [Fact]
    public void DecodesTheFreeCompanyAndPersonalSlots()
    {
        var deadline = (ulong)Now.AddDays(10).ToUnixTimeSeconds();
        var notices = GameNoticeDecoder.Decode([4, 0, 1, 0, 0], [deadline, 0, 0, 0, 0], windowOpen: false);

        var fc = notices.Single(n => n.Kind == EstateKind.FreeCompanyHouse);
        Assert.Equal(GameNoticeState.Scheduled, fc.State);
        Assert.Equal(Now.AddDays(10), fc.Deadline);
        Assert.Equal(GameNoticeState.NotScheduled, notices.Single(n => n.Kind == EstateKind.PersonalHouse).State);

        Assert.All(GameNoticeDecoder.Decode([4, 0, 99, 0, 0], [0, 0, 0, 0, 0], false), n => Assert.Equal(GameNoticeState.Unknown, n.State));
        Assert.Empty(GameNoticeDecoder.Decode([0, 0], [0, 0], false));
    }

    [Fact]
    public void TheGamesDateWinsEvenWhenAnotherMemberVisited()
    {
        // EstateKeeper last saw a visit 40 days ago, but another member went in since: the game says 12 days left.
        var (book, house) = FcHouse(Now.AddDays(-40), VisitSource.Seen);
        Assert.Same(house, book.ApplyGameNotice(1, new GameNotice(EstateKind.FreeCompanyHouse, GameNoticeState.Scheduled, Now.AddDays(12), false), Now));

        var status = book.Status(house, Now);
        Assert.True(status.Official);
        Assert.True(status.Confirmed);
        Assert.False(status.OthersMayReset);
        Assert.Equal(Now.AddDays(12), status.EarliestAt);
        Assert.Equal(DemolitionState.Warning, status.State);
        Assert.Equal(Now.AddDays(-33), house.LastVisitAt);
        Assert.Contains("Timers window", DemolitionText.Summary(status, Now, TimeZoneInfo.Utc), StringComparison.Ordinal);
    }

    [Fact]
    public void AGameDateCloserThanTheCountIsAlsoBelieved()
    {
        var (book, house) = FcHouse(Now.AddDays(-5), VisitSource.Assumed);
        book.ApplyGameNotice(1, new GameNotice(EstateKind.FreeCompanyHouse, GameNoticeState.Scheduled, Now.AddDays(3), false), Now);
        var status = book.Status(house, Now);
        Assert.Equal(Now.AddDays(3), status.EarliestAt);
        Assert.Equal(DemolitionState.Urgent, status.State);
    }

    [Fact]
    public void ANonMemberCantApplyTheCompanysNotice()
    {
        var (book, house) = FcHouse(Now.AddDays(-5), VisitSource.Seen);
        Assert.Null(book.ApplyGameNotice(2, new GameNotice(EstateKind.FreeCompanyHouse, GameNoticeState.Scheduled, Now.AddDays(3), false), Now));
        Assert.Null(house.GameDeadline);
    }

    [Fact]
    public void UnbelievableDatesAreIgnored()
    {
        var (book, house) = FcHouse(Now.AddDays(-5), VisitSource.Seen);
        book.ApplyGameNotice(1, new GameNotice(EstateKind.FreeCompanyHouse, GameNoticeState.Scheduled, Now.AddDays(400), false), Now);
        book.ApplyGameNotice(1, new GameNotice(EstateKind.FreeCompanyHouse, GameNoticeState.Scheduled, Now.AddDays(-30), false), Now);
        Assert.Null(house.GameDeadline);
    }

    [Fact]
    public void ACancelledNoticeOnlyCountsWithTheTimersWindowOpenAndFromWhenItWasLastSeen()
    {
        var (book, house) = FcHouse(Now.AddDays(-40), VisitSource.Seen);
        book.ApplyGameNotice(1, new GameNotice(EstateKind.FreeCompanyHouse, GameNoticeState.Scheduled, Now.AddDays(5), false), Now);

        // Window closed: the data may be stale, so the notice stands.
        book.ApplyGameNotice(1, new GameNotice(EstateKind.FreeCompanyHouse, GameNoticeState.NotScheduled, null, false), Now.AddDays(2));
        Assert.Equal(Now.AddDays(5), house.GameDeadline);

        // Window open: someone went in after the notice was last seen (Now), so count from Now.
        book.ApplyGameNotice(1, new GameNotice(EstateKind.FreeCompanyHouse, GameNoticeState.NotScheduled, null, true), Now.AddDays(2));
        Assert.Null(house.GameDeadline);
        Assert.Equal(Now, house.LastVisitAt);
        Assert.Equal(VisitSource.Game, house.LastVisitSource);
        Assert.Equal(Now.AddDays(45), book.Status(house, Now.AddDays(2)).EarliestAt);
    }

    [Fact]
    public void GoingInsideClearsTheNotice()
    {
        var (book, house) = FcHouse(Now.AddDays(-40), VisitSource.Seen);
        book.ApplyGameNotice(1, new GameNotice(EstateKind.FreeCompanyHouse, GameNoticeState.Scheduled, Now.AddDays(5), false), Now);
        book.RecordVisit(new HouseVisit(1, string.Empty, house.District, 1, 1), Now.AddHours(1));
        Assert.Null(house.GameDeadline);
        Assert.False(book.Status(house, Now.AddHours(2)).Official);
    }
}
