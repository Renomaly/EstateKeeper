using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Look;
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
        Assert.Equal([Tone.Plain, Tone.Estimate, Tone.Plain], card.Right.Lines.Select(l => l.Tone));

        // Quieter is good news, busier is only good to know, and without enough history it says so.
        PlotCardLine Compared(double typical) => CardOf(o with { Outlook = o.Outlook with { OthersAtClose = Synth(20, typical: typical).OthersAtClose } }, status).Right.Lines[^1];
        Assert.Equal(("Quieter than usual (40)", Tone.Good), (Compared(40).Ways[0], Compared(40).Tone));
        Assert.Equal(("Busier than usual (10)", Tone.Plain), (Compared(10).Ways[0], Compared(10).Tone));
        Assert.Equal(PlotCard.LimitedHistory, CardOf(o with { Outlook = Synth(20) }, status).Right.Lines[^1].Ways[0]);
    }

    [Theory]
    [InlineData(1, 0, "Based on your entry")]
    [InlineData(2, 0, "Based on your 2 entries")]
    [InlineData(1, 2, "Based on 1 entered, 2 planned")]
    [InlineData(0, 1, "Based on 1 planned entry")]
    [InlineData(0, 3, "Based on 3 planned entries")]
    public void TheCardSaysWhoseChanceItIs(int submitted, int planned, string words)
    {
        var status = Status(PlotAvailabilityStatus.TakingEntries, AvailabilityReason.SeenTakingEntries);
        var o = Opportunities.Describe(Open(1), Synth(20) with { Yours = new YourEntries(submitted, planned, 0) }, null, 0, Profile(), status);
        var line = Assert.Single(CardOf(o, status).Left.Lines);
        // Whose chance it is says nothing about how good it is.
        Assert.Equal((words, Tone.Plain), (line.Ways[0], line.Tone));
    }

    // Renomaly, 2026-12-24: "Reserve orange for information that genuinely warrants attention."
    [Theory]
    [InlineData(20, 60, 0, null)]
    [InlineData(30, 60, 0, Tone.Plain)]
    [InlineData(30, 60, 1, Tone.Plain)]
    [InlineData(9, 20, 0, Tone.Plain)]
    [InlineData(9, 20, 1, Tone.Attention)]
    public void AnOldCountOnlyAsksForALookWhereItMatters(double age, double left, int planned, Tone? doubt)
    {
        var status = Status(PlotAvailabilityStatus.TakingEntries, AvailabilityReason.SeenTakingEntries, age);
        var outlook = Synth(20, fresh: CountFreshness.Stale, typical: 20) with { CountAge = TimeSpan.FromHours(age), ClosesIn = TimeSpan.FromHours(left), Yours = new YourEntries(0, planned, 0) };
        var lines = CardOf(Opportunities.Describe(Open(1), outlook, null, 0, Profile(), status), status).Right.Lines;

        // How long ago that was is a fact without a colour. The doubt comes last and never takes the place of what is known.
        Assert.Equal(Tone.Plain, lines[0].Tone);
        Assert.StartsWith("observed", lines[0].Ways[0], StringComparison.Ordinal);
        Assert.Contains(lines, l => l.Ways[0].StartsWith("About usual", StringComparison.Ordinal));
        Assert.Equal(doubt, lines.Where(l => l.Ways[0] == "Entry count may be outdated").Select(l => (Tone?)l.Tone).SingleOrDefault());
        Assert.True(doubt is null || lines[^1].Tone == doubt);
    }

    [Fact]
    public void WhatWasSeenAfterEntriesClosedIsFinalHoweverLongAgo()
    {
        var closed = Synth(20, open: false) with { CountAge = TimeSpan.FromDays(2) };
        var status = Status(PlotAvailabilityStatus.InDraw, AvailabilityReason.SeenInDraw, 48);
        var (before, after) = (Open(1), Open(2));
        after.Phase = LottoPhase.Results;
        PlotCardPart Competition(LivePlot plot) => CardOf(Opportunities.Describe(plot, closed, null, 0, Profile(), status), status).Right;
        Assert.Equal(["observed 2 days ago", "Final count"], Words(Competition(after)));
        Assert.Equal(["observed 2 days ago", "Entry count may be outdated"], Words(Competition(before)));

        // Nobody can enter any more, so neither asks for anything.
        Assert.All(Competition(after).Lines.Concat(Competition(before).Lines), l => Assert.Equal(Tone.Plain, l.Tone));
    }

    // Renomaly, 2026-12-24: "A plot can be available, have outdated competition data and match the player's goal
    // simultaneously. One status should not override another."
    [Fact]
    public void WhatHappensHowSureItIsAndWhatToDoAreThreeAnswers()
    {
        var plot = Open(1);
        foreach (var kind in Enum.GetValues<PlotAvailabilityStatus>())
        {
            foreach (var reason in Enum.GetValues<AvailabilityReason>())
            {
                var status = Status(kind, reason);
                var fresh = PlotReading.Of(plot, status, Synth(20) with { CountAge = TimeSpan.FromMinutes(5) });
                var old = PlotReading.Of(plot, status, Synth(20, fresh: CountFreshness.Stale) with { CountAge = TimeSpan.FromDays(3), ClosesIn = TimeSpan.FromHours(3), Yours = new YourEntries(0, 1, 0) });
                Assert.Equal(status.Text, fresh.Status);
                Assert.Equal((fresh.Status, fresh.Action), (old.Status, old.Action));
                Assert.Equal(status.Confirmed ? PlotAction.Travel : PlotAction.CheckPlacard, fresh.Action);
            }
        }

        // All at once: open for entries, an outdated count, right for a goal, a favourite, and closed to every character.
        var open = Status(PlotAvailabilityStatus.TakingEntries, AvailabilityReason.SeenTakingEntries, 30);
        var stale = Synth(20, fresh: CountFreshness.Stale) with { CountAge = TimeSpan.FromHours(30) };
        var all = Opportunities.Describe(plot, stale, null, 0, Profile(), open) with { Goals = ["A larger plot"], Eligibility = new PlotEligibility(EligibilityStatus.Ineligible, "Only a Free Company can buy it") };
        var card = CardOf(all, open);
        Assert.Equal(("Taking entries", Tone.Good), card.Reading.Status.Say());
        Assert.Equal("Entry count may be outdated", card.Reading.Doubt?.Words);
        Assert.Equal(PlotAction.Travel, card.Reading.Action);
        Assert.Equal(("Goal match", Tone.Plain), all.GoalMatch?.Say());
        Assert.Contains(PlotTags.Of(all), t => t.Kind == PlotTagKind.CantEnter);
    }

    // They stand on many plots, so they aren't gold (Renomaly, 2026-12-24).
    [Fact]
    public void GoalMatchesAndFavouritesAreCalm()
    {
        var o = Opportunities.Describe(Open(1), null, null, 0, Profile());
        Assert.Null(o.GoalMatch);
        Assert.Equal("Fits your goal: A larger plot", (o with { Goals = ["A larger plot"] }).GoalMatch?.About);
        Assert.Equal("Fits 2 goals: A larger plot, Kai's house", (o with { Goals = ["A larger plot", "Kai's house"] }).GoalMatch?.About);
        static StatusText? Rated(Watchlist.PlotWant want) => Watchlist.WatchedPlot.RatingOf(want);
        Assert.Null(Rated(Watchlist.PlotWant.Normal));
        Assert.Equal((("Favourite", Tone.Plain), ("Backup", Tone.Plain)), (Rated(Watchlist.PlotWant.Favourite)!.Value.Say(), Rated(Watchlist.PlotWant.Backup)!.Value.Say()));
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
    [InlineData(AvailabilityReason.DrawUnscanned, null, "This lottery", "Not checked", "May have been claimed", "Placard not checked in this lottery · May have been claimed")]
    [InlineData(AvailabilityReason.NoRecentScan, null, "Last lottery", "Not checked", "May have been claimed", "Placard not checked since the last lottery · May have been claimed")]
    public void APlotNobodyHasSeenSaysWhatIsKnown(AvailabilityReason reason, int? last, string label, string figure, string line, string brief)
    {
        var expected = reason is AvailabilityReason.NoEntriesLastDraw or AvailabilityReason.StillForSale or AvailabilityReason.UnavailableEnded;
        var status = Status(expected ? PlotAvailabilityStatus.ExpectedRelist : PlotAvailabilityStatus.AwaitingConfirmation, reason, 97, last);
        var card = CardOf(status);
        Assert.Equal((label, figure), (card.Left.Label, card.Left.Figure));
        Assert.Equal([line], Words(card.Left));
        Assert.Equal(("Competition", "Unknown"), (card.Right.Label, card.Right.Figure));
        Assert.Equal([expected ? "observed 4 days ago" : "last observed 4 days ago", "Check placard to confirm"], Words(card.Right));
        Assert.All(card.Right.Lines, l => Assert.Equal(Tone.Plain, l.Tone));
        Assert.Equal(expected ? Tone.Estimate : Tone.Attention, status.Tone);
        Assert.Equal(brief, status.Brief);
        Assert.False(status.Confirmed);
    }

    [Fact]
    public void APlotWithoutALotteryPromisesNothing()
    {
        var status = Status(PlotAvailabilityStatus.ForSale, AvailabilityReason.FirstCome);
        var card = CardOf(status);
        // How it's sold is only a fact about it. The status says whether it can be bought (Renomaly, 2026-12-24).
        Assert.Equal("For sale", status.Label);
        Assert.Equal(("How it's sold", "Without a lottery"), (card.Left.Label, card.Left.Figure));
        Assert.Equal("Check placard to confirm", Words(card.Right).Last());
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
        Assert.Equal([("Won", Tone.Good), ("Not won", Tone.Plain), ("Result not checked", Tone.Attention)], new[] { DrawResult.Won, DrawResult.NotWon, DrawResult.Waiting }.Select(r => HuntWords.Past(r).Say()));
        var deposits = Enum.GetValues<DepositState>().ToDictionary(s => s, HuntWords.Past);
        Assert.Equal(("Refund to collect", Tone.Attention), deposits[DepositState.RefundDue].Say());
        Assert.Equal(("Refund collected", Tone.Good, "Collected"), (deposits[DepositState.Refunded].Words, deposits[DepositState.Refunded].Tone, deposits[DepositState.Refunded].Brief));
        Assert.All(deposits.Values, d => Assert.False(string.IsNullOrWhiteSpace(d.Words)));

        // "Collected" alone doesn't say what was, so it only stands where the refund is named already.
        Assert.All(deposits.Values.Where(d => d.Words.Contains("ollect", StringComparison.Ordinal)), d => Assert.Contains("efund", d.Words, StringComparison.Ordinal));
    }
}
