using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>What a plot's card says in each status, and the words and colours every page has for the same things.</summary>
public partial class OutlookTests
{
    private static PlotStatus Status(PlotAvailabilityStatus status, AvailabilityReason reason, double hoursAgo = 1, int? lastEntries = null, DateTimeOffset? opens = null) =>
        new(status, reason, Moment.AddHours(-hoursAgo), opens, status == PlotAvailabilityStatus.TakingEntries, EntryPeriod: true, lastEntries);

    private static PlotCard CardOf(Opportunity o, PlotStatus status, PlotSort sort = PlotSort.BestOdds, TimeZoneInfo? zone = null) =>
        PlotCard.Of(o, status, sort, Moment, zone ?? TimeZoneInfo.Utc);

    private static PlotCard CardOf(PlotStatus status) => CardOf(Opportunities.Describe(Open(1), null, null, 0, Profile(), status), status);

    private static IEnumerable<string> Words(PlotCardPart part) => part.Lines.Select(l => l.Ways[0]);

    [Fact]
    public void APlotTakingEntriesShowsItsChanceAndItsCompetition()
    {
        var status = Status(PlotAvailabilityStatus.TakingEntries, AvailabilityReason.SeenTakingEntries, 0.7);
        var o = Opportunities.Describe(Open(1), Synth(20, typical: 20) with { CountAge = TimeSpan.FromMinutes(42) }, null, 0, Profile(), status);
        var card = CardOf(o, status);
        Assert.True(card.HasRange);
        Assert.Equal(("Estimated chance", OddsFormat.Percent(o.Outlook!.ProjectedChance!.Value), true), (card.Left.Label, card.Left.Figure, card.Left.Large));
        Assert.Equal(["Based on 1 entry"], Words(card.Left));
        Assert.Equal(("Competition", "5 entries"), (card.Right.Label, card.Right.Figure));
        Assert.Equal(["observed 42m ago", "16 to 25 at close", "About usual (20)"], Words(card.Right));
        Assert.Equal([HuntTone.Plain, HuntTone.Guess, HuntTone.Plain], card.Right.Lines.Select(l => l.Tone));

        // Quieter is good news, busier is something to look at, and without enough history it says so.
        PlotCardLine Compared(double typical) => CardOf(o with { Outlook = o.Outlook with { OthersAtClose = Synth(20, typical: typical).OthersAtClose } }, status).Right.Lines[^1];
        Assert.Equal(("Quieter than usual (40)", HuntTone.Done), (Compared(40).Ways[0], Compared(40).Tone));
        Assert.Equal(("Busier than usual (10)", HuntTone.Ask), (Compared(10).Ways[0], Compared(10).Tone));
        Assert.Equal(PlotCard.LimitedHistory, CardOf(o with { Outlook = Synth(20) }, status).Right.Lines[^1].Ways[0]);
    }

    [Theory]
    [InlineData(1, 0, "Based on your entry", HuntTone.Done)]
    [InlineData(2, 0, "Based on your 2 entries", HuntTone.Done)]
    [InlineData(1, 2, "Based on 1 entered, 2 planned", HuntTone.Done)]
    [InlineData(0, 1, "Based on 1 planned entry", HuntTone.Next)]
    [InlineData(0, 3, "Based on 3 planned entries", HuntTone.Next)]
    public void TheCardSaysWhoseChanceItIs(int submitted, int planned, string words, HuntTone tone)
    {
        var status = Status(PlotAvailabilityStatus.TakingEntries, AvailabilityReason.SeenTakingEntries);
        var o = Opportunities.Describe(Open(1), Synth(20) with { Yours = new YourEntries(submitted, planned, 0) }, null, 0, Profile(), status);
        var line = Assert.Single(CardOf(o, status).Left.Lines);
        Assert.Equal((words, tone), (line.Ways[0], line.Tone));
    }

    [Fact]
    public void AnOldCountIsOrangeAndSaysThatItMayBeOutdated()
    {
        var status = Status(PlotAvailabilityStatus.TakingEntries, AvailabilityReason.SeenTakingEntries, 50);
        var o = Opportunities.Describe(Open(1), Synth(20, fresh: CountFreshness.Stale, typical: 20) with { CountAge = TimeSpan.FromHours(50) }, null, 0, Profile(), status);
        var lines = CardOf(o, status).Right.Lines;
        Assert.Equal(("observed 2 days ago", HuntTone.Ask), (lines[0].Ways[0], lines[0].Tone));
        Assert.Equal(("Entry count may be outdated", HuntTone.Ask), (lines[^1].Ways[0], lines[^1].Tone));
    }

    [Fact]
    public void WhatWasSeenAfterEntriesClosedIsFinalHoweverLongAgo()
    {
        var closed = Synth(20, open: false) with { CountAge = TimeSpan.FromDays(2) };
        var before = Open(1);
        Assert.True(PlotCard.IsOld(before, closed));
        Assert.False(PlotCard.IsOld(before, closed with { CountAge = TimeSpan.FromHours(20) }));

        var after = Open(2);
        after.Phase = LottoPhase.Results;
        Assert.False(PlotCard.IsOld(after, closed));

        var status = Status(PlotAvailabilityStatus.InDraw, AvailabilityReason.SeenInDraw, 48);
        PlotCardPart Competition(LivePlot plot) => CardOf(Opportunities.Describe(plot, closed, null, 0, Profile(), status), status).Right;
        Assert.Equal(["observed 2 days ago", "Final count"], Words(Competition(after)));
        Assert.Equal(["observed 2 days ago", "Entry count may be outdated"], Words(Competition(before)));
        Assert.Equal([HuntTone.Plain, HuntTone.Plain], Competition(after).Lines.Select(l => l.Tone));
        Assert.Equal([HuntTone.Ask, HuntTone.Ask], Competition(before).Lines.Select(l => l.Tone));
    }

    [Fact]
    public void TheDrawSaysWhetherThePlayerIsInIt()
    {
        var status = Status(PlotAvailabilityStatus.InDraw, AvailabilityReason.SeenInDraw);
        var closed = Synth(20, open: false);
        var without = CardOf(Opportunities.Describe(Open(1), closed, null, 0, Profile(), status), status);
        Assert.Equal(("Your entry", "None"), (without.Left.Label, without.Left.Figure));
        Assert.Equal(["You didn't enter this lottery"], Words(without.Left));

        var with = CardOf(Opportunities.Describe(Open(1), closed with { Yours = new YourEntries(1, 0, 1), CurrentChance = 0.125 }, null, 0, Profile(), status), status);
        Assert.Equal(("Your chance", OddsFormat.Percent(0.125)), (with.Left.Label, with.Left.Figure));
        Assert.False(with.HasRange);
    }

    [Fact]
    public void APlotThatOpensLaterSaysWhen()
    {
        var east = TimeZoneInfo.CreateCustomTimeZone("eleven ahead", TimeSpan.FromHours(11), "eleven ahead", "eleven ahead");
        var status = Status(PlotAvailabilityStatus.Upcoming, AvailabilityReason.SeenUnavailable, 2, opens: Moment.AddDays(6).AddHours(4));
        var card = CardOf(Opportunities.Describe(Open(1), null, null, 0, Profile(), status), status, zone: east);
        Assert.Equal(("Entries open", "in 6d 4h", true), (card.Left.Label, card.Left.Figure, card.Left.Large));
        Assert.Equal([TimeZoneInfo.ConvertTime(status.OpensAt!.Value, east).ToString("ddd d MMM, h:mm tt", System.Globalization.CultureInfo.InvariantCulture)], Words(card.Left));
        Assert.Equal(("Competition", "None yet"), (card.Right.Label, card.Right.Figure));
        Assert.Equal("observed 2h ago, Entry count available, when lottery opens", string.Join(", ", Words(card.Right)));
    }

    // Renomaly's own words (2026-12-24): what the last lottery says, and that only its placard can confirm it.
    [Theory]
    [InlineData(AvailabilityReason.NoEntriesLastDraw, null, "Last lottery", "0 entries", "Likely taking entries again", "No previous entries · Likely taking entries again")]
    [InlineData(AvailabilityReason.StillForSale, null, "Last lottery", "Not claimed", "Likely taking entries again", "Not claimed after the last lottery · Likely taking entries again")]
    [InlineData(AvailabilityReason.UnavailableEnded, null, "Last lottery", "Unavailable", "Likely taking entries now", "Unavailable in the last lottery · Likely taking entries now")]
    [InlineData(AvailabilityReason.ProbablyWon, 61, "Previous entries", "61", "May have been claimed", "61 previous entries · May have been claimed")]
    [InlineData(AvailabilityReason.ProbablyWon, 1, "Previous entries", "1", "May have been claimed", "1 previous entry · May have been claimed")]
    [InlineData(AvailabilityReason.DrawUnscanned, null, "This lottery", "Not seen", "May have been claimed", "Not seen in this lottery · May have been claimed")]
    [InlineData(AvailabilityReason.NoRecentScan, null, "Last lottery", "Not seen", "May have been claimed", "Not seen since the last lottery · May have been claimed")]
    public void APlotNobodyHasSeenSaysWhatIsKnown(AvailabilityReason reason, int? last, string label, string figure, string line, string brief)
    {
        var expected = reason is AvailabilityReason.NoEntriesLastDraw or AvailabilityReason.StillForSale or AvailabilityReason.UnavailableEnded;
        var status = Status(expected ? PlotAvailabilityStatus.ExpectedRelist : PlotAvailabilityStatus.AwaitingConfirmation, reason, 97, last);
        var card = CardOf(status);
        Assert.Equal((label, figure), (card.Left.Label, card.Left.Figure));
        Assert.Equal([line], Words(card.Left));
        Assert.Equal(("Competition", "Unknown"), (card.Right.Label, card.Right.Figure));
        Assert.Equal([expected ? "observed 4 days ago" : "last observed 4 days ago", "Check placard to confirm"], Words(card.Right));
        Assert.Equal(HuntTone.Ask, card.Right.Lines[0].Tone);
        Assert.Equal(brief, status.Brief);
        Assert.False(status.Confirmed);
    }

    [Fact]
    public void APlotWithoutALotteryPromisesNothing()
    {
        var status = Status(PlotAvailabilityStatus.ForSale, AvailabilityReason.FirstCome);
        var card = CardOf(status);
        Assert.Equal(("Sale", "No lottery"), (card.Left.Label, card.Left.Figure));
        Assert.Equal(["Check placard to confirm"], Words(card.Left));
        Assert.Equal("No lottery", status.Label);
    }

    [Fact]
    public void EveryCardHasTheSameTwoHalvesAndPlainWords()
    {
        foreach (var kind in Enum.GetValues<PlotAvailabilityStatus>())
        {
            foreach (var reason in Enum.GetValues<AvailabilityReason>())
            {
                var status = Status(kind, reason, opens: kind == PlotAvailabilityStatus.Upcoming ? Moment.AddDays(3) : null);
                var card = CardOf(status);
                Assert.Equal("Competition", card.Right.Label);
                Assert.False(card.HasRange);
                Assert.NotEmpty(card.Left.Lines);
                Assert.NotEmpty(card.Right.Lines);
                string[] said = [card.Left.Label, card.Left.Figure, card.Right.Figure, status.Label, status.ShortLabel, status.Explanation, status.Brief, .. card.Left.Lines.Concat(card.Right.Lines).SelectMany(l => l.Ways)];
                foreach (var words in said)
                {
                    Assert.False(string.IsNullOrWhiteSpace(words));
                    Assert.DoesNotContain("—", words, StringComparison.Ordinal);
                    Assert.DoesNotContain("scan", words, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("first come", words, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain(Gil.Coin.ToString(), words, StringComparison.Ordinal);
                }
            }
        }
    }

    [Fact]
    public void WhenAPlotWasObservedIsSaidInFewerAndFewerWords()
    {
        Assert.Equal(["observed 42m ago", "42m ago"], OddsFormat.Observed(TimeSpan.FromMinutes(42)));
        Assert.Equal(["observed 19h ago", "19h ago"], OddsFormat.Observed(TimeSpan.FromHours(19)));
        Assert.Equal(["observed 2 days ago", "observed 2d ago", "2d ago"], OddsFormat.Observed(TimeSpan.FromHours(50)));
        Assert.Equal(["last observed 2 days ago", "last observed 2d ago", "observed 2d ago", "2d ago"], OddsFormat.Observed(TimeSpan.FromHours(50), last: true));
        Assert.All(new[] { 0.001, 0.5, 5, 47, 49, 500 }, hours =>
        {
            var ways = OddsFormat.Observed(TimeSpan.FromHours(hours), last: true);
            Assert.Equal(ways.OrderByDescending(w => w.Length), ways);
        });
    }

    [Fact]
    public void ThePastSaysHowEachEntryAndItsDepositWent()
    {
        Assert.Equal([("Won", HuntTone.Done), ("Not won", HuntTone.Plain), ("Result not checked", HuntTone.Ask)], new[] { DrawResult.Won, DrawResult.NotWon, DrawResult.Waiting }.Select(HuntWords.Past));
        var deposits = Enum.GetValues<DepositState>().ToDictionary(s => s, HuntWords.Past);
        Assert.Equal(("To collect", HuntTone.Ask), deposits[DepositState.RefundDue]);
        Assert.Equal(("Collected", HuntTone.Done), deposits[DepositState.Refunded]);
        Assert.All(deposits.Values, d => Assert.False(string.IsNullOrWhiteSpace(d.Text)));
        Assert.DoesNotContain(deposits.Values, d => d.Text.Contains("efund", StringComparison.Ordinal));
    }
}
