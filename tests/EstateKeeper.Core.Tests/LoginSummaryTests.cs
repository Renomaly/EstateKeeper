using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Watchlist;
using Xunit;

namespace EstateKeeper.Core.Tests;

public sealed class LoginSummaryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private static LotteryEntry Entry(ResidentialDistrict district, int ward, int plot, long deposit = 3_500_000) =>
        new() { CharacterId = 7, World = "Adamantoise", District = district, Ward = ward, Plot = plot, Deposit = deposit };

    [Fact]
    public void LotteryRowsNameTheCharacterAndDeadline()
    {
        var claim = new ActionItem(ActionKind.ClaimPlot, Entry(ResidentialDistrict.Shirogane, 21, 20), Now.AddHours(23));
        var refund = new ActionItem(ActionKind.CollectRefund, Entry(ResidentialDistrict.Mist, 4, 12), Now.AddDays(6));
        var rows = LoginSummaries.Lottery([refund, claim], _ => "Aria", showNames: true, Now).ToList();

        var claimRow = rows.Single(r => r.Kind == SummaryRowKind.Claim);
        Assert.Equal(DigestTone.Urgent, claimRow.Tone);
        Assert.Equal("23h 0m left", claimRow.Value);
        Assert.Equal("Shirogane, W21 P20, Aria", claimRow.CardDetail);
        Assert.Equal("• Claim your winning plot: Shirogane, Ward 21, Plot 20 (Aria), 23h 0m left.", claimRow.ChatLine);

        var refundRow = rows.Single(r => r.Kind == SummaryRowKind.Refund);
        Assert.Equal("Mist, W4 P12, 3.5M, Aria", refundRow.CardDetail);
        Assert.Equal(refundRow.CardDetail, refundRow.BriefDetail);
        var longer = refundRow with { Place = new SummaryPlace(ResidentialDistrict.LavenderBeds, 14, 33) };
        Assert.Equal(("Lavender Beds, W14 P33, 3.5M, Aria", "Lavender, W14 P33, 3.5M, Aria"), (longer.CardDetail, longer.BriefDetail));
        Assert.Equal("Collect it", (longer with { Place = null, Detail = "Collect it" }).BriefDetail);
        Assert.Equal("• Collect refund: Mist, Ward 4, Plot 12 (Aria), 3.5M to collect, 6d 0h left.", refundRow.ChatLine);

        Assert.Equal(SummaryRowKind.Claim, LoginSummaries.Order(rows)[0].Kind);
        Assert.DoesNotContain("Aria", LoginSummaries.Lottery([claim], _ => "Aria", showNames: false, Now).Single().CardDetail);
    }

    [Fact]
    public void WatchlistOnlyReportsRealChangesWithFreshData()
    {
        var opened = new WatchedPlot { World = "Adamantoise", District = ResidentialDistrict.LavenderBeds, Ward = 11, Plot = 32 };
        var busier = new WatchedPlot { World = "Adamantoise", District = ResidentialDistrict.Goblet, Ward = 5, Plot = 12 };
        var sold = new WatchedPlot { World = "Adamantoise", District = ResidentialDistrict.Mist, Ward = 2, Plot = 3 };
        var quiet = new WatchedPlot { World = "Adamantoise", District = ResidentialDistrict.Mist, Ward = 2, Plot = 4 };
        var stale = new WatchedPlot { World = "Gilgamesh", District = ResidentialDistrict.Mist, Ward = 1, Plot = 1 };
        var unseen = new WatchedPlot { World = "Adamantoise", District = ResidentialDistrict.Mist, Ward = 9, Plot = 9 };
        var before = new List<WatchSnapshot>
        {
            new() { WatchId = opened.Id, Listed = true, Taking = false },
            new() { WatchId = busier.Id, Listed = true, Taking = true, Entries = 4 },
            new() { WatchId = sold.Id, Listed = true, Taking = false },
            new() { WatchId = quiet.Id, Listed = true, Taking = true, Entries = 10 },
            new() { WatchId = stale.Id, Listed = true, Taking = true, Entries = 1 },
        };

        LivePlot Live(WatchedPlot w, int entries) => new() { World = w.World, District = w.District, Ward = w.Ward, Plot = w.Plot, IsLottery = true, Phase = LottoPhase.Entry, Entries = entries };
        (bool, LivePlot?) Current(WatchedPlot w) =>
            w == opened ? (true, Live(w, 0))
            : w == busier ? (true, Live(w, 11))
            : w == sold ? (true, null)
            : w == quiet ? (true, Live(w, 13))
            : w == unseen ? (true, Live(w, 2))
            : (false, null);

        var watched = new[] { opened, busier, sold, quiet, stale, unseen };
        var rows = LoginSummaries.Watchlist(watched, before, Current).ToList();
        Assert.Equal([SummaryRowKind.WatchOpened, SummaryRowKind.WatchBusier, SummaryRowKind.WatchSold], rows.Select(r => r.Kind));
        Assert.Equal("11 entries", rows[1].Value);
        Assert.Equal("• Watched plot busier: Goblet, Ward 5, Plot 12, 11 entries (was 4).", rows[1].ChatLine);

        var next = LoginSummaries.Snapshot(watched, before, Current);
        Assert.Equal(6, next.Count);
        Assert.Equal(1, next.Single(s => s.WatchId == stale.Id).Entries);
        Assert.Equal(11, next.Single(s => s.WatchId == busier.Id).Entries);
        Assert.False(next.Single(s => s.WatchId == sold.Id).Listed);
    }

    [Fact]
    public void ShoppingRowOnlyForAnUnfinishedInterruptedRun()
    {
        var record = new ShoppingRunRecord { CutOff = true, Ended = Now.AddHours(-3), Lines = [new RunRecordLine { Wanted = 14, Bought = 6 }] };
        var row = LoginSummaries.Shopping(false, record, Now);
        Assert.NotNull(row);
        Assert.Equal("6 of 14 bought", row!.Detail);

        record.ContinuedAt = Now;
        Assert.Null(LoginSummaries.Shopping(false, record, Now));
        Assert.Null(LoginSummaries.Shopping(false, new ShoppingRunRecord { CutOff = false, Lines = [new RunRecordLine { Wanted = 2 }] }, Now));
        Assert.Equal(SummaryRowKind.ShoppingDoubt, LoginSummaries.Shopping(true, null, Now)!.Kind);
    }

    [Fact]
    public void NoShoppingRowForARunWhoseListWasDeleted()
    {
        var kept = Guid.NewGuid();
        var gone = Guid.NewGuid();
        bool Exists(Guid? id) => id is null || id == kept;
        ShoppingRunRecord Interrupted(Guid? list) => new() { ProjectId = list, CutOff = true, Ended = Now.AddHours(-1), Lines = [new RunRecordLine { Wanted = 75 }] };

        Assert.Null(LoginSummaries.Shopping(false, Interrupted(gone), Now, Exists));
        Assert.NotNull(LoginSummaries.Shopping(false, Interrupted(kept), Now, Exists));
        Assert.NotNull(LoginSummaries.Shopping(false, Interrupted(null), Now, Exists));

        // A purchase in doubt is always asked about: the ledger needs the answer whatever happened to the list.
        Assert.Equal(SummaryRowKind.ShoppingDoubt, LoginSummaries.Shopping(true, Interrupted(gone), Now, Exists)!.Kind);
    }

    [Fact]
    public void TitleMoreLineAndChat()
    {
        var phase = new SummaryPhase(LotteryPhase.Entry, TimeSpan.FromHours(52), 2, 3);
        Assert.Equal("Entries close in 2d 4h", phase.Countdown);
        Assert.Equal("2 of 3 characters entered", phase.Progress);
        Assert.Equal("Login summary: entries open, close in 2d 4h. 2 of 3 characters entered.", phase.ChatLine);

        var rows = Enumerable.Range(1, 7).Select(i => new SummaryRow(SummaryRowKind.Chore, DigestTone.Chore, $"Chore {i}", "Mist, Ward 1, Plot 1", null, Now)).ToList();
        var summary = new LoginSummary(phase, rows, []);
        Assert.Equal("7 things need you", summary.Title);
        Assert.Equal(5, summary.Shown.Count);
        Assert.Equal("+2 more in EstateKeeper: Chore 6", summary.MoreLine);
        Assert.Equal(7, summary.ChatLines().Count);
        Assert.Equal("Since you last played, 2d ago.", summary.Subtitle(TimeSpan.FromDays(2)));

        var away = new LoginSummary(new SummaryPhase(LotteryPhase.Results, TimeSpan.FromDays(3), 0, 0), [], ["Entry period has begun"]);
        Assert.True(away.HasNews);
        Assert.Equal("While you were away", away.Title);
        Assert.Equal("Entry period has begun.", away.Subtitle(null));

        var calm = new LoginSummary(new SummaryPhase(LotteryPhase.Results, TimeSpan.FromDays(3), 0, 0), [], []);
        Assert.False(calm.HasNews);
        Assert.Equal("You're all caught up", calm.Title);
    }
}
