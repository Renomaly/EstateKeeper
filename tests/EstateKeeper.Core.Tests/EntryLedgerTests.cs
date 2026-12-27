using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Tests;

public class EntryLedgerTests
{
    // Cycle: entry 7 Dec 14:59 UTC, results 12 Dec 14:59, ends 16 Dec 14:59.
    private static readonly DateTimeOffset InEntry = new(2026, 12, 9, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset InResults = new(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset CycleEnd = new(2026, 12, 16, 14, 59, 0, TimeSpan.Zero);

    private static EntryLedger NewLedger(out List<LotteryEntry> store)
    {
        store = [];
        return new EntryLedger(store, new LotteryClock());
    }

    private static LotteryEntry Entry(ulong character = 1, long deposit = 3_000_000) => new()
    {
        CharacterId = character,
        World = "Adamantoise",
        District = ResidentialDistrict.Mist,
        Ward = 12,
        Plot = 19,
        Size = PlotSize.Small,
        Buyer = BuyerType.FreeCompany,
        Deposit = deposit,
    };

    [Fact]
    public void Add_stamps_cycle_and_outcome()
    {
        var ledger = NewLedger(out var store);

        var entry = ledger.Add(Entry(), InEntry);

        Assert.Same(entry, Assert.Single(store));
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 14, 59, 0, TimeSpan.Zero), entry.CycleStart);
        Assert.Equal(EntryOutcome.Entered, entry.Outcome);
        Assert.Equal("Mist, Ward 12, Plot 19", entry.PlotLabel);
        Assert.Single(ledger.InCycle(InEntry));
    }

    [Fact]
    public void One_entry_per_character_per_cycle()
    {
        var ledger = NewLedger(out _);
        ledger.Add(Entry(character: 1), InEntry);

        Assert.Throws<InvalidOperationException>(() => ledger.Add(Entry(character: 1), InEntry));
        ledger.Add(Entry(character: 2), InEntry);
        Assert.Equal(2, ledger.ActiveCount);
    }

    [Theory]
    [InlineData(0, 19, 3_000_000)]
    [InlineData(31, 19, 3_000_000)]
    [InlineData(12, 0, 3_000_000)]
    [InlineData(12, 61, 3_000_000)]
    [InlineData(12, 19, 0)]
    public void Invalid_entries_are_rejected(int ward, int plot, long deposit)
    {
        var ledger = NewLedger(out _);
        var entry = Entry(deposit: deposit);
        entry.Ward = ward;
        entry.Plot = plot;

        Assert.Throws<InvalidOperationException>(() => ledger.Add(entry, InEntry));
    }

    [Fact]
    public void Entries_cannot_be_added_during_results()
    {
        var ledger = NewLedger(out _);

        Assert.Throws<InvalidOperationException>(() => ledger.Add(Entry(), InResults));
    }

    [Fact]
    public void AMissedEntryCanStillBeRecordedOnceResultsAreOut()
    {
        var ledger = NewLedger(out _);
        var entry = ledger.AddMissed(Entry(character: 1), InResults);
        Assert.Equal(EntryOutcome.Entered, entry.Outcome);
        Assert.Equal([entry], ledger.InCycle(InEntry));

        // By the rules of one that was seen: one for each character, on a plot that exists.
        Assert.Throws<InvalidOperationException>(() => ledger.AddMissed(Entry(character: 1), InResults));
        var nowhere = Entry(character: 2);
        nowhere.Plot = 61;
        Assert.Throws<InvalidOperationException>(() => ledger.AddMissed(nowhere, InResults));
        ledger.SetOutcome(entry.Id, EntryOutcome.Lost);
        Assert.Equal(EntryOutcome.Lost, ledger.InCycle(InResults).Single().Outcome);
    }

    [Fact]
    public void Outcomes_follow_the_game_flow()
    {
        var ledger = NewLedger(out _);
        var entry = ledger.Add(Entry(), InEntry);

        Assert.Throws<InvalidOperationException>(() => ledger.SetOutcome(entry.Id, EntryOutcome.Claimed));
        ledger.SetOutcome(entry.Id, EntryOutcome.Won);
        Assert.Throws<InvalidOperationException>(() => ledger.SetOutcome(entry.Id, EntryOutcome.Refunded));
        ledger.SetOutcome(entry.Id, EntryOutcome.Claimed);
        Assert.Empty(EntryLedger.NextOutcomes(EntryOutcome.Claimed));
    }

    [Fact]
    public void Gil_held_counts_pending_deposits_only()
    {
        var ledger = NewLedger(out _);
        var a = ledger.Add(Entry(character: 1, deposit: 3_000_000), InEntry);
        var b = ledger.Add(Entry(character: 2, deposit: 16_000_000), InEntry);
        var c = ledger.Add(Entry(character: 3, deposit: 40_000_000), InEntry);

        Assert.Equal(59_000_000, ledger.GilHeldAt(InEntry));

        ledger.SetOutcome(a.Id, EntryOutcome.Lost);
        ledger.SetOutcome(a.Id, EntryOutcome.Refunded);
        ledger.SetOutcome(b.Id, EntryOutcome.Won);
        ledger.SetOutcome(b.Id, EntryOutcome.Claimed);
        ledger.SetOutcome(c.Id, EntryOutcome.Lost);

        Assert.Equal(40_000_000, ledger.GilHeldAt(InResults));
        Assert.Equal(0, ledger.ActiveCount);
    }

    [Fact]
    public void An_expired_refund_is_no_longer_held()
    {
        var ledger = NewLedger(out _);
        var lost = ledger.Add(Entry(character: 1, deposit: 3_750_000), InEntry);
        ledger.SetOutcome(lost.Id, EntryOutcome.Lost);

        Assert.Equal(3_750_000, ledger.GilHeldAt(CycleEnd + EntryLedger.RefundWindow - TimeSpan.FromMinutes(1)));
        Assert.Equal(0, ledger.GilHeldAt(CycleEnd + EntryLedger.RefundWindow));
        Assert.Empty(ledger.Holding(CycleEnd + EntryLedger.RefundWindow));
    }

    [Fact]
    public void Nothing_needs_attention_during_entry_period()
    {
        var ledger = NewLedger(out _);
        ledger.Add(Entry(), InEntry);

        Assert.Empty(ledger.ActionItems(InEntry));
    }

    [Fact]
    public void Results_period_asks_to_check_then_claim_or_refund()
    {
        var ledger = NewLedger(out _);
        var won = ledger.Add(Entry(character: 1), InEntry);
        var lost = ledger.Add(Entry(character: 2), InEntry);

        var check = ledger.ActionItems(InResults);
        Assert.Equal(2, check.Count);
        Assert.All(check, i => Assert.Equal(ActionKind.CheckResult, i.Kind));
        Assert.All(check, i => Assert.Equal(CycleEnd, i.DueAt));

        ledger.SetOutcome(won.Id, EntryOutcome.Won);
        ledger.SetOutcome(lost.Id, EntryOutcome.Lost);
        var items = ledger.ActionItems(InResults);

        Assert.Equal(ActionKind.ClaimPlot, items[0].Kind);
        Assert.True(items[0].IsUrgent);
        Assert.Equal(CycleEnd, items[0].DueAt);
        Assert.Equal(ActionKind.CollectRefund, items[1].Kind);
        Assert.Equal(CycleEnd.AddDays(90), items[1].DueAt);
    }

    [Fact]
    public void After_the_cycle_unrecorded_results_and_missed_claims_are_handled()
    {
        var ledger = NewLedger(out _);
        var unknown = ledger.Add(Entry(character: 1), InEntry);
        var won = ledger.Add(Entry(character: 2), InEntry);
        ledger.SetOutcome(won.Id, EntryOutcome.Won);

        var items = ledger.ActionItems(CycleEnd.AddDays(1));

        var item = Assert.Single(items);
        Assert.Equal(ActionKind.RecordResult, item.Kind);
        Assert.Equal(unknown.Id, item.Entry.Id);
    }

    [Fact]
    public void Refund_reminder_expires_after_90_days()
    {
        var ledger = NewLedger(out _);
        var lost = ledger.Add(Entry(), InEntry);
        ledger.SetOutcome(lost.Id, EntryOutcome.Lost);

        Assert.Single(ledger.ActionItems(CycleEnd.AddDays(89)));
        Assert.Empty(ledger.ActionItems(CycleEnd.AddDays(91)));
    }

    [Fact]
    public void Remove_deletes_an_entry()
    {
        var ledger = NewLedger(out _);
        var entry = ledger.Add(Entry(), InEntry);

        Assert.True(ledger.Remove(entry.Id));
        Assert.Empty(ledger.All);
    }

    [Theory]
    [InlineData(950, "950")]
    [InlineData(450_000, "450,000")]
    [InlineData(3_000_000, "3M")]
    [InlineData(16_500_000, "16.5M")]
    [InlineData(999_999, "999,999")]
    [InlineData(3_187_500, "3.2M")]
    [InlineData(3_149_999, "3.1M")]
    [InlineData(3_750_000, "3.8M")]
    [InlineData(-3_187_500, "-3.2M")]
    [InlineData(999_949_999, "999.9M")]
    [InlineData(999_950_000, "1B")]
    [InlineData(1_200_000_000, "1.2B")]
    public void Gil_short_format(long gil, string expected)
    {
        Assert.Equal(expected, Gil.Short(gil));
    }

    [Fact]
    public void Gil_full_format()
    {
        Assert.Equal("3,000,000 gil", Gil.Full(3_000_000));
    }

    [Fact]
    public void AwaitingResult_finds_the_entry_for_that_plot()
    {
        var ledger = NewLedger(out _);
        var entry = ledger.Add(Entry(), InEntry);

        Assert.Same(entry, ledger.AwaitingResult(1, ResidentialDistrict.Mist, 12, 19, InResults));
        Assert.Null(ledger.AwaitingResult(1, ResidentialDistrict.Mist, 12, 20, InResults));
        Assert.Null(ledger.AwaitingResult(2, ResidentialDistrict.Mist, 12, 19, InResults));
    }

    [Fact]
    public void AwaitingResult_skips_entries_that_already_have_a_result()
    {
        var ledger = NewLedger(out _);
        var entry = ledger.Add(Entry(), InEntry);
        ledger.SetOutcome(entry.Id, EntryOutcome.Won);

        Assert.Null(ledger.AwaitingResult(1, ResidentialDistrict.Mist, 12, 19, InResults));
    }

    [Fact]
    public void AwaitingResult_ignores_entries_from_long_ago()
    {
        var ledger = NewLedger(out _);
        ledger.Add(Entry(), InEntry);

        Assert.Null(ledger.AwaitingResult(1, ResidentialDistrict.Mist, 12, 19, InEntry.AddDays(30)));
    }

    [Fact]
    public void AddWon_records_a_won_entry_in_the_cycle_being_drawn()
    {
        var ledger = NewLedger(out var store);

        var entry = ledger.AddWon(Entry(), InResults);

        Assert.Same(entry, Assert.Single(store));
        Assert.Equal(EntryOutcome.Won, entry.Outcome);
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 14, 59, 0, TimeSpan.Zero), entry.CycleStart);
        Assert.Equal(CycleEnd, ledger.CycleOf(entry).EndsAt);
        Assert.Contains(ledger.ActionItems(InResults), i => i.Kind == ActionKind.ClaimPlot && i.Entry == entry && i.DueAt == CycleEnd);
    }

    [Fact]
    public void AddWon_only_during_results() =>
        Assert.Throws<InvalidOperationException>(() => NewLedger(out _).AddWon(Entry(), InEntry));

    [Fact]
    public void AddWon_never_adds_a_second_entry_for_the_cycle()
    {
        var ledger = NewLedger(out var store);
        ledger.Add(Entry(), InEntry);

        Assert.Throws<InvalidOperationException>(() => ledger.AddWon(Entry(), InResults));
        Assert.Single(store);
    }

    [Fact]
    public void AddWon_needs_a_deposit() =>
        Assert.Throws<InvalidOperationException>(() => NewLedger(out _).AddWon(Entry(deposit: 0), InResults));

    [Fact]
    public void MarkClaimed_claims_a_won_entry()
    {
        var ledger = NewLedger(out _);
        var entry = ledger.AddWon(Entry(), InResults);

        Assert.Same(entry, ledger.MarkClaimed(1, ResidentialDistrict.Mist, 12, 19, InResults));
        Assert.Equal(EntryOutcome.Claimed, entry.Outcome);
        Assert.DoesNotContain(ledger.ActionItems(InResults), i => i.Kind == ActionKind.ClaimPlot);
    }

    [Fact]
    public void MarkClaimed_also_claims_an_entry_whose_win_was_missed()
    {
        var ledger = NewLedger(out _);
        var entry = ledger.Add(Entry(), InEntry);

        ledger.MarkClaimed(1, ResidentialDistrict.Mist, 12, 19, InResults);

        Assert.Equal(EntryOutcome.Claimed, entry.Outcome);
    }

    [Fact]
    public void MarkClaimed_leaves_other_plots_and_losses_alone()
    {
        var ledger = NewLedger(out _);
        var entry = ledger.Add(Entry(), InEntry);
        ledger.SetOutcome(entry.Id, EntryOutcome.Lost);

        Assert.Null(ledger.MarkClaimed(1, ResidentialDistrict.Mist, 12, 19, InResults));
        Assert.Null(ledger.MarkClaimed(1, ResidentialDistrict.Mist, 12, 20, InResults));
        Assert.Equal(EntryOutcome.Lost, entry.Outcome);
    }

    private static Estate Home(EstateKind kind = EstateKind.FreeCompanyHouse, int plot = 19, ulong character = 1, DateTimeOffset? listed = null) => new()
    {
        Kind = kind,
        OwnerCharacterId = character,
        Members = kind == EstateKind.FreeCompanyHouse ? [character] : [],
        World = "Adamantoise",
        District = ResidentialDistrict.Mist,
        Ward = 12,
        Plot = plot,
        LastListedAt = listed ?? InResults,
    };

    [Fact]
    public void A_win_is_claimed_once_the_plot_is_one_of_your_homes()
    {
        var ledger = NewLedger(out _);
        var entry = ledger.AddWon(Entry(), InResults);

        Assert.Same(entry, Assert.Single(ledger.ClaimOwned([Home()])));
        Assert.Equal(EntryOutcome.Claimed, entry.Outcome);
        Assert.DoesNotContain(ledger.ActionItems(InResults), i => i.Kind == ActionKind.ClaimPlot);
        Assert.Empty(ledger.ClaimOwned([Home()]));
    }

    [Fact]
    public void A_win_stays_unclaimed_without_proof_that_the_winner_owns_the_plot()
    {
        var ledger = NewLedger(out _);
        var entry = ledger.AddWon(Entry(), InResults);
        var gone = Home();
        gone.NotListedSince = InResults;
        var elsewhere = Home();
        elsewhere.World = "Faerie";

        Assert.Empty(ledger.ClaimOwned([Home(plot: 20), Home(character: 2), Home(listed: InEntry), Home(EstateKind.PrivateChamber), gone, elsewhere]));
        Assert.Equal(EntryOutcome.Won, entry.Outcome);
    }

    [Fact]
    public void A_waiting_entry_is_claimed_by_a_personal_house_but_not_a_company_one()
    {
        var ledger = NewLedger(out _);
        var entry = ledger.Add(Entry(), InEntry);

        // Another member's entry may have won the company's house.
        Assert.Empty(ledger.ClaimOwned([Home()]));
        Assert.Equal(EntryOutcome.Entered, entry.Outcome);

        Assert.Single(ledger.ClaimOwned([Home(EstateKind.PersonalHouse)]));
        Assert.Equal(EntryOutcome.Claimed, entry.Outcome);
        Assert.Equal(BuyerType.Personal, entry.Buyer);
    }

    [Theory]
    [InlineData(EntryOutcome.Lost)]
    [InlineData(EntryOutcome.Refunded)]
    [InlineData(EntryOutcome.Forfeited)]
    public void Owning_the_plot_leaves_settled_entries_alone(EntryOutcome outcome)
    {
        var ledger = NewLedger(out _);
        var entry = ledger.AddWon(Entry(), InResults);
        ledger.Correct(entry.Id, outcome);

        Assert.Empty(ledger.ClaimOwned([Home()]));
        Assert.Equal(outcome, entry.Outcome);
    }

    [Fact]
    public void A_returned_deposit_finds_a_waiting_entry_once_results_are_out()
    {
        var ledger = NewLedger(out _);
        var entry = ledger.Add(Entry(character: 1), InEntry);

        // During entries nothing can be refunded yet.
        Assert.Null(ledger.RefundCandidate(1, At(InEntry), entry.Deposit, InEntry));

        // Results out, result prompt missed: the entry at the placard's plot.
        Assert.Same(entry, ledger.RefundCandidate(1, At(InResults), entry.Deposit, InResults));
        Assert.Null(ledger.RefundCandidate(2, At(InResults), entry.Deposit, InResults));
        Assert.Null(ledger.RefundCandidate(2, At(InResults, character: 2), entry.Deposit, InResults));

        ledger.MarkRefunded(entry.Id);
        Assert.Equal(EntryOutcome.Refunded, entry.Outcome);
        Assert.Null(ledger.RefundCandidate(1, At(InResults), entry.Deposit, InResults));
    }

    [Theory]
    [InlineData(EntryOutcome.Entered)]
    [InlineData(EntryOutcome.Lost)]
    public void Gil_picked_up_elsewhere_is_not_a_deposit(EntryOutcome outcome)
    {
        var ledger = NewLedger(out _);
        var entry = ledger.Add(Entry(character: 1), InEntry);
        ledger.Correct(entry.Id, outcome);
        var deposit = entry.Deposit;

        // The character's only deposit, but no placard was opened, or another plot's, or this one's a while ago.
        Assert.Null(ledger.RefundCandidate(1, null, 312, InResults));
        Assert.Null(ledger.RefundCandidate(1, null, deposit, InResults));
        Assert.Null(ledger.RefundCandidate(1, At(InResults, plot: 20), deposit, InResults));
        Assert.Null(ledger.RefundCandidate(1, At(InResults.AddMinutes(-3)), deposit, InResults));

        // At the placard without collecting: a sale or a quest reward a moment later.
        Assert.Null(ledger.RefundCandidate(1, At(InResults), 312, InResults));
        Assert.Null(ledger.RefundCandidate(1, At(InResults), 3_100_000, InResults));

        // The deposit itself still counts afterwards.
        Assert.Same(entry, ledger.RefundCandidate(1, At(InResults.AddMinutes(-1)), deposit, InResults));
    }

    [Fact]
    public void A_deposit_recorded_with_the_wrong_amount_still_comes_back()
    {
        var ledger = NewLedger(out _);
        var entry = ledger.Add(Entry(character: 1), InEntry);
        entry.Deposit = 40_000_000;

        Assert.Same(entry, ledger.RefundCandidate(1, At(InResults), 47_500_000, InResults));
    }

    [Fact]
    public void A_won_entry_is_never_a_refund_candidate()
    {
        var ledger = NewLedger(out _);
        var entry = ledger.Add(Entry(character: 1), InEntry);
        ledger.SetOutcome(entry.Id, EntryOutcome.Won);
        Assert.Null(ledger.RefundCandidate(1, At(InResults), entry.Deposit, InResults));
        Assert.Throws<InvalidOperationException>(() => ledger.MarkRefunded(entry.Id));
    }

    private static PlacardVisit At(DateTimeOffset when, ulong character = 1, int plot = 19) =>
        new(character, ResidentialDistrict.Mist, 12, plot, when);
}
