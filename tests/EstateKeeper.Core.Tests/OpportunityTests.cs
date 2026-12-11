using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;
using EstateKeeper.Core.Watchlist;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Phase 7: housing opportunities, eligibility, budgets, relocation, sorting, explanations and watchlist alerts.</summary>
public partial class OutlookTests
{
    private static DateTimeOffset Moment => Left(30);

    private static LivePlot Open(int plot, PlotSize size = PlotSize.Medium, long price = 16_000_000, bool personal = true, bool fc = false, ResidentialDistrict district = ResidentialDistrict.Mist, string world = "Alpha", int ward = 1) => new()
    {
        World = world,
        District = district,
        Ward = ward,
        Plot = plot,
        Size = size,
        Price = price,
        IsLottery = true,
        AllowsPersonal = personal,
        AllowsFreeCompany = fc,
        Entries = 5,
        Phase = LottoPhase.Entry,
        FirstSeen = Moment.AddDays(-plot),
        LastUpdated = Moment,
    };

    // A hand-made outlook, so each test controls exactly what the prediction says.
    private static PlotOutlook Synth(
        int likely,
        int? reported = 5,
        ConfidenceLevel level = ConfidenceLevel.Moderate,
        CountFreshness fresh = CountFreshness.Recent,
        BiddingTrend trend = BiddingTrend.Steady,
        Popularity popularity = Popularity.Average,
        double? typical = null,
        bool projected = true,
        bool open = true)
    {
        var chance = 1.0 / (likely + 1);
        return new PlotOutlook
        {
            Count = new CountReport(reported, reported is null ? null : Moment, open),
            Freshness = reported is null ? CountFreshness.Unavailable : fresh,
            Yours = YourEntries.None,
            OthersNow = reported,
            OthersAtClose = projected
                ? new ProjectedEntries((int)(likely * 0.8), likely, (int)Math.Ceiling(likely * 1.25), true)
                {
                    History = typical is { } t ? new DemandEstimate(t, t * 0.7, t * 1.3, 0.8, [], "history", null) : null,
                }
                : null,
            CurrentChance = reported is { } r ? 1.0 / (r + 1) : null,
            ProjectedChance = projected ? chance : null,
            ProjectedChanceLow = projected ? 1.0 / (Math.Ceiling(likely * 1.25) + 1) : null,
            ProjectedChanceHigh = projected ? 1.0 / ((int)(likely * 0.8) + 1) : null,
            Confidence = new PredictionConfidence(projected ? level : ConfidenceLevel.InsufficientData, []),
            Trend = trend,
            Popularity = popularity,
            Basis = "test",
        };
    }

    private static TrackedCharacter Character(ulong id, string world = "Alpha", string? account = null) =>
        new() { ContentId = id, Name = $"Char {id}", HomeWorldName = world, AccountTag = account };

    private static HousingProfile Profile(
        IEnumerable<TrackedCharacter>? characters = null,
        IEnumerable<Estate>? estates = null,
        IEnumerable<Budget>? goals = null,
        IEnumerable<GilSnapshot>? gil = null,
        IEnumerable<RelocationPlan>? relocations = null) =>
        HousingProfile.Build(characters ?? [Character(1, account: "A")], estates ?? [], goals ?? [], relocations ?? [], gil ?? [], [], []);

    private static Budget Goal(string name, PlotSize size = PlotSize.Medium, BuyerType buyer = BuyerType.Personal, long gil = 20_000_000, string world = "", params ResidentialDistrict[] districts) => new()
    {
        Name = name,
        Size = size,
        Buyer = buyer,
        GoalGil = gil,
        World = world,
        Districts = [.. districts],
        IncludeWishlist = false,
    };

    // ---- Eligibility, budgets and preferences ----

    [Fact]
    public void BudgetLimitsUseTheGoalsAvailableGil()
    {
        var goal = Goal("Medium house");
        var profile = Profile(goals: [goal], gil: [new GilSnapshot { CharacterId = 1, Gil = 10_000_000 }]);
        var cheap = Opportunities.Describe(Open(1, price: 8_000_000), Synth(20), null, 0, profile);
        var dear = Opportunities.Describe(Open(2, price: 16_000_000), Synth(5), null, 0, profile);

        Assert.True(cheap.Budget.Fits);
        Assert.False(dear.Budget.Fits);
        Assert.Equal(10_000_000, dear.Budget.Available);
        Assert.Contains(dear.Explanations, e => e.Contains("costs more than", StringComparison.Ordinal));
        Assert.Contains("fits your budget and housing preferences", string.Join(" ", cheap.Explanations), StringComparison.Ordinal);

        // Within budget: the affordable plot leads even though the other one has better odds.
        var ordered = Opportunities.Order([dear, cheap], PlotSort.BestOddsInBudget);
        Assert.Same(cheap, ordered[0]);
        Assert.Same(dear, Opportunities.Order([dear, cheap], PlotSort.BestOdds)[0]);
    }

    [Fact]
    public void UnknownGilLeavesTheBudgetUnknown()
    {
        var o = Opportunities.Describe(Open(1), Synth(10), null, 0, Profile(goals: [Goal("Medium house")]));
        Assert.Null(o.Budget.Fits);
        Assert.DoesNotContain(o.Explanations, e => e.Contains("fits your budget", StringComparison.Ordinal));
    }

    [Fact]
    public void GoalsRespectWorldDistrictSizeAndBuyers()
    {
        var profile = Profile(goals:
        [
            Goal("Mist medium", districts: ResidentialDistrict.Mist),
            Goal("Beta large", size: PlotSize.Large, world: "Beta"),
            Goal("FC medium", buyer: BuyerType.FreeCompany),
        ]);

        Assert.Equal(["Mist medium"], profile.GoalsFor(Open(1)).Select(g => g.Name));
        Assert.Empty(profile.GoalsFor(Open(2, district: ResidentialDistrict.Goblet)));
        Assert.Empty(profile.GoalsFor(Open(3, size: PlotSize.Large)));
        Assert.Single(profile.GoalsFor(Open(4, size: PlotSize.Large, world: "Beta")));
        Assert.Equal(["FC medium"], profile.GoalsFor(Open(5, personal: false, fc: true, district: ResidentialDistrict.Goblet)).Select(g => g.Name));
    }

    [Fact]
    public void OwningAPrivateHouseMakesAWinARelocation()
    {
        // Since patch 6.3 owners can still enter: a win moves their house (one private plot per account per world).
        var owner = Character(1, account: "A");
        var house = new Estate { Kind = EstateKind.PersonalHouse, OwnerCharacterId = 1, World = "Alpha", District = ResidentialDistrict.Goblet, Ward = 3, Plot = 9 };

        var sameAccount = Profile(characters: [owner, Character(2, account: "A")], estates: [house]);
        var personalOnly = sameAccount.Eligibility(Open(1));
        Assert.Equal(EligibilityStatus.Eligible, personalOnly.Status);
        Assert.Contains("move your house in Goblet", personalOnly.Reason, StringComparison.Ordinal);
        var move = sameAccount.Relocation(Open(1));
        Assert.NotNull(move);
        Assert.True(move!.Automatic);
        Assert.Equal("Winning would relocate your house in Goblet here", move.Describe(PlotSize.Medium));
        var o = Opportunities.Describe(Open(1), Synth(20), null, 0, sameAccount);
        Assert.Contains("Winning would relocate your house in Goblet here.", o.Explanations);

        // A character on another account would get a new house, so it's not a relocation.
        var otherAccount = Profile(characters: [owner, Character(2, account: "B")], estates: [house]);
        Assert.Equal(PlotEligibility.Yes, otherAccount.Eligibility(Open(1)));
        Assert.Null(otherAccount.Relocation(Open(1)));

        // Without account labels it can't be told which.
        var unlabelled = Profile(characters: [Character(1), Character(2)], estates: [house]).Eligibility(Open(1));
        Assert.Equal(EligibilityStatus.Unknown, unlabelled.Status);
        Assert.Contains("account labels", unlabelled.Reason, StringComparison.Ordinal);

        // A house on another world doesn't matter.
        Assert.Null(sameAccount.Relocation(Open(1, world: "Beta")));
    }

    [Fact]
    public void EligibilityIsUnknownWhenItCantBeChecked()
    {
        Assert.Equal(EligibilityStatus.Unknown, HousingProfile.Empty.Eligibility(Open(1)).Status);
        Assert.Contains("live on Alpha", Profile(characters: [Character(1, world: "Beta")]).Eligibility(Open(1)).Reason, StringComparison.Ordinal);
        var fcOnly = Profile().Eligibility(Open(1, personal: false, fc: true));
        Assert.Equal(EligibilityStatus.Unknown, fcOnly.Status);
        Assert.Contains("Free Company", fcOnly.Reason, StringComparison.Ordinal);
        Assert.Equal(EligibilityStatus.Eligible, Profile(goals: [Goal("FC", buyer: BuyerType.FreeCompany)]).Eligibility(Open(1, personal: false, fc: true)).Status);
    }

    [Fact]
    public void PlotsThePlayerCantBuyAreNeverRecommended()
    {
        var blocked = Opportunities.Describe(Open(1), Synth(2, typical: 10), null, 0, Profile());
        blocked = blocked with { Eligibility = new PlotEligibility(EligibilityStatus.Ineligible, "Not for you") };
        var ok = Opportunities.Describe(Open(2), Synth(30), null, 0, Profile());

        Assert.Equal(("Can't buy", OpportunityTone.Caution), blocked.Badge);
        foreach (var sort in Enum.GetValues<PlotSort>())
        {
            Assert.Same(ok, Opportunities.Order([blocked, ok], sort)[0]);
        }

        // Describe turns an ineligible plot's reason line into the restriction.
        var house = new Estate { Kind = EstateKind.FreeCompanyHouse, OwnerCharacterId = 1, World = "Alpha", District = ResidentialDistrict.Goblet };
        Assert.Equal(EligibilityStatus.Unknown, Profile(estates: [house]).Eligibility(Open(3, personal: false, fc: true)).Status);
    }

    [Fact]
    public void MissingPreferencesStillRankPlots()
    {
        var plots = new[] { (Open(1), (PlotOutlook?)Synth(30)), (Open(2), Synth(5)), (Open(3), Synth(12)) };
        var list = Opportunities.Order(Opportunities.Build(plots, HousingProfile.Empty), PlotSort.BestOdds);
        Assert.Equal([2, 3, 1], list.Select(o => o.Plot.Plot));
        Assert.All(list, o =>
        {
            Assert.Null(o.Budget.Fits);
            Assert.Empty(o.Goals);
            Assert.Null(o.Relocation);
            Assert.Equal(EligibilityStatus.Unknown, o.Eligibility.Status);
        });
    }

    // ---- Relocation ----

    [Fact]
    public void RelocationGoalsFindUpgradesAndCountTheRefund()
    {
        var owner = Character(1, account: "A");
        var house = new Estate { Kind = EstateKind.PersonalHouse, OwnerCharacterId = 1, World = "Alpha", District = ResidentialDistrict.Mist, Ward = 4, Plot = 2 };
        var goal = Goal("Bigger house", size: PlotSize.Medium);
        goal.ReplacesEstateId = house.Id;
        var plan = new RelocationPlan { EstateId = house.Id, FromSize = PlotSize.Small, FromPrice = 4_000_000 };
        var profile = Profile(characters: [owner], estates: [house], goals: [goal], relocations: [plan], gil: [new GilSnapshot { CharacterId = 1, Gil = 15_500_000 }]);

        var target = Opportunities.Describe(Open(1, price: 16_000_000), Synth(20), null, 0, profile);
        Assert.NotNull(target.Relocation);
        Assert.Equal("Upgrade from your Small house in Mist", target.Relocation!.Describe(PlotSize.Medium));
        Assert.Equal(EligibilityStatus.Eligible, target.Eligibility.Status);

        // 16M less a 15% refund on 4M = 15.4M, which 15.5M covers.
        Assert.Equal(15_400_000, target.Budget.Cost);
        Assert.True(target.Budget.Fits);
        Assert.Contains(target.Explanations, e => e.StartsWith("Upgrade from your Small house in Mist", StringComparison.Ordinal));

        Assert.False(target.Relocation.Automatic);

        // A plot the goal doesn't want could still be won, but only as an automatic relocation of the same house.
        var other = Opportunities.Describe(Open(2, size: PlotSize.Small, price: 3_000_000), Synth(2), null, 0, profile);
        Assert.True(other.Relocation!.Automatic);
        Assert.Equal(EligibilityStatus.Eligible, other.Eligibility.Status);

        var sorted = Opportunities.Order([other, Opportunities.Describe(Open(3), Synth(60), null, 0, Profile()), target], PlotSort.Relocation);
        Assert.Same(target, sorted[0]);
    }

    [Fact]
    public void RelocationPlansWorkWithoutAGoal()
    {
        var house = new Estate { Kind = EstateKind.PersonalHouse, OwnerCharacterId = 1, World = "Alpha", District = ResidentialDistrict.Goblet };
        var plan = new RelocationPlan { EstateId = house.Id, FromSize = PlotSize.Small, TargetSize = PlotSize.Medium, FromPrice = 3_000_000 };
        var profile = Profile(estates: [house], relocations: [plan]);
        Assert.NotNull(profile.Relocation(Open(1)));
        // Smaller than planned: not the planned move, though a win would still relocate the house automatically.
        Assert.True(profile.Relocation(Open(2, size: PlotSize.Small))!.Automatic);
        Assert.False(profile.Relocation(Open(1))!.Automatic);
        Assert.Null(profile.Relocation(Open(3, world: "Beta")));
    }

    // ---- Reliability ----

    [Fact]
    public void LowConfidenceOpportunitiesAreMarkedAndRankedCautiously()
    {
        var sure = Opportunities.Describe(Open(1), Synth(9, typical: 12), null, 0, Profile());
        var unsure = Opportunities.Describe(Open(2), Synth(8, level: ConfidenceLevel.Low, typical: 12), null, 0, Profile());

        Assert.Equal(Evidence.Reliable, sure.Evidence);
        Assert.True(sure.StrongOpportunity);
        Assert.Equal(("Favourable opportunity", OpportunityTone.Good), sure.Badge);

        Assert.Equal(Evidence.Limited, unsure.Evidence);
        Assert.True(unsure.Indicators.HasFlag(OpportunityIndicators.Uncertain));
        Assert.True(unsure.Indicators.HasFlag(OpportunityIndicators.Favourable));
        Assert.False(unsure.StrongOpportunity);
        Assert.Equal(("Possible opportunity", OpportunityTone.Neutral), unsure.Badge);
        Assert.Contains("Limited recent observations make this recommendation uncertain.", unsure.Explanations);

        // Its projected chance is higher, but ranking uses its cautious end, so the reliable plot leads.
        Assert.True(unsure.Outlook!.ProjectedChance > sure.Outlook!.ProjectedChance);
        Assert.Equal(unsure.Outlook.ProjectedChanceLow, unsure.RankingChance);
        Assert.Same(sure, Opportunities.Order([unsure, sure], PlotSort.BestOdds)[0]);
        Assert.Same(sure, Opportunities.Order([unsure, sure], PlotSort.HighestConfidence)[0]);
    }

    [Fact]
    public void StaleCountsAreFlaggedNotTrusted()
    {
        var o = Opportunities.Describe(Open(1), Synth(3, fresh: CountFreshness.Stale, typical: 10), null, 0, Profile());
        Assert.Equal("Entry count may be out of date", o.Reason);
        Assert.Equal(OpportunityTone.Caution, o.Tone);
        Assert.Equal(Evidence.Limited, o.Evidence);
        Assert.False(o.StrongOpportunity);
        Assert.Contains("The last entry count is out of date, so this recommendation is uncertain.", o.Explanations);

        // Lowest current competition puts stale counts after fresh ones, even when lower.
        var fresh = Opportunities.Describe(Open(2), Synth(10, reported: 8), null, 0, Profile());
        Assert.Same(fresh, Opportunities.Order([o, fresh], PlotSort.LowestCurrent)[0]);
    }

    [Fact]
    public void ALowLastCountAloneIsNotARecommendation()
    {
        // One entry reported, but no projection behind it: no favourable badge, and ranked after projected plots.
        var lowCount = Opportunities.Describe(Open(1), Synth(1, reported: 1, projected: false), null, 0, Profile());
        var projected = Opportunities.Describe(Open(2), Synth(25, reported: 12, typical: 25), null, 0, Profile());
        Assert.Equal(OpportunityIndicators.None, lowCount.Indicators & OpportunityIndicators.Favourable);
        Assert.Null(lowCount.Badge);
        Assert.Equal("Not enough data to project yet", lowCount.Reason);
        Assert.Equal("Chance if entries closed now", lowCount.OddsLabel);
        Assert.Same(projected, Opportunities.Order([lowCount, projected], PlotSort.BestOdds)[0]);

        // A projection with no history and only low confidence isn't favourable either.
        var thin = Opportunities.Describe(Open(3), Synth(2, level: ConfidenceLevel.Low), null, 0, Profile());
        Assert.False(thin.Indicators.HasFlag(OpportunityIndicators.Favourable));
    }

    [Fact]
    public void MultipleEntriesFlowIntoOpportunityOdds()
    {
        var plot = Plot();
        var model = new Builder().Neighbourhood().Periods(plot, 40, Normal).Now(plot, (30, 9), (10, 10)).Model(10);
        var one = Outlook(model, plot, 10, 10);
        var three = Outlook(model, plot, 10, 10, yours: new YourEntries(1, 2, 1));
        var live = Open(plot.Plot);
        var a = Opportunities.Describe(live, one, null, 0, Profile());
        var b = Opportunities.Describe(live, three, null, 0, Profile());
        Assert.Equal(three.ProjectedOddsText, b.Odds);
        Assert.Equal("Estimated winning chance", b.OddsLabel);
        Assert.True(b.Outlook!.ProjectedChance > a.Outlook!.ProjectedChance * 2.5);
    }

    // ---- Comparisons, indicators and explanations ----

    [Fact]
    public void CompetitionIsComparedWithOpenPlotsOfTheSameKind()
    {
        var plots = new List<(LivePlot, PlotOutlook?)>
        {
            (Open(1), Synth(8)), (Open(2), Synth(30)), (Open(3), Synth(32)), (Open(4), Synth(28)), (Open(5), Synth(60)),
            (Open(6, size: PlotSize.Large), Synth(2)), // a different kind isn't part of the comparison
        };
        var list = Opportunities.Build(plots, Profile());
        var quiet = list.Single(o => o.Plot.Plot == 1);
        Assert.Equal(4, quiet.ComparedWith);
        Assert.True(quiet.Relative <= Opportunities.ClearlyLower);
        Assert.Equal(("Lower competition than comparable plots", OpportunityTone.Good), (quiet.Reason, quiet.Tone));
        Assert.Contains("Projected competition is lower than other available medium personal plots.", quiet.Explanations);

        var busy = list.Single(o => o.Plot.Plot == 5);
        Assert.Equal("Higher competition than comparable plots", busy.Reason);

        var large = list.Single(o => o.Plot.Plot == 6);
        Assert.Null(large.Relative);

        var byRelative = Opportunities.Order(list, PlotSort.RelativeCompetition);
        Assert.Equal(1, byRelative[0].Plot.Plot);
        Assert.Equal(6, byRelative[^1].Plot.Plot);
    }

    [Fact]
    public void IndicatorsAndReasonsFollowTheSpec()
    {
        Opportunity Of(PlotOutlook o) => Opportunities.Describe(Open(1), o, null, 0, Profile());

        var surge = Of(Synth(20, trend: BiddingTrend.Accelerating, typical: 20));
        Assert.True(surge.Indicators.HasFlag(OpportunityIndicators.UnusuallyHigh));
        Assert.Equal(("Accelerating bidding activity", OpportunityTone.Caution), (surge.Reason, surge.Tone));
        Assert.False(surge.Indicators.HasFlag(OpportunityIndicators.Favourable));

        var slow = Of(Synth(20, trend: BiddingTrend.SlowerThanExpected, typical: 20));
        Assert.True(slow.Indicators.HasFlag(OpportunityIndicators.LowerThanUsual));
        Assert.Contains("Current competition is unusually low for this location.", slow.Explanations);

        var lowerThanUsual = Of(Synth(10, typical: 30));
        Assert.True(lowerThanUsual.Indicators.HasFlag(OpportunityIndicators.LowerThanUsual));

        var sought = Of(Synth(40, popularity: Popularity.HighlySought, typical: 40));
        Assert.True(sought.Indicators.HasFlag(OpportunityIndicators.SoughtAfter));
        Assert.Equal("Historically sought-after location", sought.Reason);
        Assert.Contains("This plot has historically attracted more entries than comparable properties.", sought.Explanations);

        var quiet = Of(Synth(30, popularity: Popularity.Quiet, typical: 30));
        Assert.Equal(("Below-average historical demand", OpportunityTone.Good), (quiet.Reason, quiet.Tone));
        Assert.Contains("This plot historically attracts fewer entries than comparable properties.", quiet.Explanations);

        var scarce = Of(Synth(30, typical: 30) with { Supply = new SupplyPicture(true, 10, 0, 1, 3, 12, 4, 5, Moment) });
        Assert.True(scarce.Indicators.HasFlag(OpportunityIndicators.LimitedAvailability));
        Assert.Equal("Few comparable plots open this lottery", scarce.Reason);

        var plenty = Of(Synth(30, typical: 30) with { Supply = new SupplyPicture(true, 30, 7, 6, 3, 12, 3, 5, Moment) });
        Assert.Contains("Several comparable properties are available during this lottery.", plenty.Explanations);

        // At most one badge, and never more than five explanation lines.
        Assert.All(new[] { surge, slow, lowerThanUsual, sought, quiet, scarce, plenty }, o => Assert.InRange(o.Explanations.Count, 0, 5));
    }

    [Fact]
    public void FirstComePlotsAndClosedLotteriesReadPlainly()
    {
        var fcfs = Open(1);
        fcfs.IsLottery = false;
        var o = Opportunities.Describe(fcfs, null, null, 0, Profile());
        Assert.Equal("First come, first served", o.Reason);
        Assert.Equal("First come", o.OddsLabel);
        Assert.False(o.Open);
    }

    // ---- Sorting ----

    [Fact]
    public void EverySortIsConsistentAndKeepsEveryPlot()
    {
        var plots = Enumerable.Range(1, 8).Select(i => (Open(i, price: 3_000_000L * i, ward: 9 - i), (PlotOutlook?)Synth(5 * i, reported: 9 - i, typical: 40 - (3 * i), level: i % 3 == 0 ? ConfidenceLevel.Low : ConfidenceLevel.Moderate))).ToList();
        var list = Opportunities.Build(plots, Profile(goals: [Goal("Medium")], gil: [new GilSnapshot { CharacterId = 1, Gil = 12_000_000 }]));
        var names = new HashSet<string>();
        foreach (var sort in Enum.GetValues<PlotSort>())
        {
            var a = Opportunities.Order(list, sort).Select(o => o.Plot.Plot).ToList();
            var b = Opportunities.Order(list.AsEnumerable().Reverse(), sort).Select(o => o.Plot.Plot).ToList();
            Assert.Equal(a, b);
            Assert.Equal(list.Count, a.Distinct().Count());
            Assert.True(names.Add(Opportunities.SortName(sort)), $"duplicate name for {sort}");
            Assert.NotEmpty(Opportunities.SortHelp(sort));
        }

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], Opportunities.Order(list, PlotSort.LowestProjected).Select(o => o.Plot.Plot));
        Assert.Equal([8, 7, 6, 5, 4, 3, 2, 1], Opportunities.Order(list, PlotSort.LowestCurrent).Select(o => o.Plot.Plot));
        Assert.Equal([8, 7, 6, 5, 4, 3, 2, 1], Opportunities.Order(list, PlotSort.LowestHistorical).Select(o => o.Plot.Plot));
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], Opportunities.Order(list, PlotSort.Cheapest).Select(o => o.Plot.Plot));
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], Opportunities.Order(list, PlotSort.Newest).Select(o => o.Plot.Plot));
        Assert.Equal([8, 7, 6, 5, 4, 3, 2, 1], Opportunities.Order(list, PlotSort.Location).Select(o => o.Plot.Plot));
        // Plots 1-4 fit 12M; plot 3's low-confidence cautious end (1 in 20) still beats plot 4's 1 in 21.
        Assert.Equal([1, 2, 3], Opportunities.Order(list, PlotSort.BestOddsInBudget).Take(3).Select(o => o.Plot.Plot));
        Assert.True(Opportunities.Order(list, PlotSort.HighestConfidence).Take(6).All(o => o.Outlook!.Confidence.Level == ConfidenceLevel.Moderate));
    }

    [Fact]
    public void FilterSummaryReadsLikeTheMockUp()
    {
        var filter = new PlotFilter { Buyer = BuyerFilter.FreeCompany, Sizes = [PlotSize.Medium], Sort = PlotSort.BestOdds };
        Assert.Equal("FC · Medium · Best projected odds", Opportunities.FilterSummary(filter));
        Assert.Equal("All plots · Cheapest", Opportunities.FilterSummary(new PlotFilter { Sort = PlotSort.Cheapest }));
    }

    // ---- Watchlist alerts ----

    private static readonly OpportunityAlertChoices AllAlerts = new(true, true, true, true);

    private static WatchedPlot Watch(LivePlot p) => new() { World = p.World, District = p.District, Ward = p.Ward, Plot = p.Plot, Size = p.Size, AllowsPersonal = p.AllowsPersonal };

    [Fact]
    public void AlertsStartQuietAndSayEachThingOnce()
    {
        var live = Open(1);
        var watch = Watch(live);
        var states = new List<OpportunityAlertState>();
        var cycle = Current.EntryStartsAt;
        Opportunity Now(int likely) => Opportunities.Describe(live, Synth(likely, typical: 40), null, 0, Profile());

        // Not open yet, first look: nothing said.
        Assert.Empty(OpportunityAlerts.Check([(watch, null)], [], states, cycle, Moment, AllAlerts));

        // It opens: one alert, once.
        var opened = OpportunityAlerts.Check([(watch, Now(40))], [], states, cycle, Moment.AddMinutes(5), AllAlerts);
        Assert.Equal([OpportunityAlertKind.NowOpen], opened.Select(a => a.Kind));
        Assert.Contains(live.Label, opened[0].Body, StringComparison.Ordinal);
        Assert.Empty(OpportunityAlerts.Check([(watch, Now(40))], [], states, cycle, Moment.AddMinutes(10), AllAlerts));

        // Competition falls materially: one alert after the cooldown, none during it.
        Assert.Empty(OpportunityAlerts.Check([(watch, Now(39))], [], states, cycle, Moment.AddHours(1), AllAlerts));
        var fell = OpportunityAlerts.Check([(watch, Now(24))], [], states, cycle, Moment.AddHours(7), AllAlerts);
        Assert.Equal([OpportunityAlertKind.CompetitionDropped], fell.Select(a => a.Kind));
        Assert.Contains("from about 40 to about 24", fell[0].Body, StringComparison.Ordinal);
        Assert.Empty(OpportunityAlerts.Check([(watch, Now(10))], [], states, cycle, Moment.AddHours(8), AllAlerts));

        // It becomes favourable (good odds on a reliable projection): said once.
        var good = OpportunityAlerts.Check([(watch, Now(10))], [], states, cycle, Moment.AddHours(14), AllAlerts);
        Assert.Equal([OpportunityAlertKind.Favourable], good.Select(a => a.Kind));

        // Then competition rises substantially from the last baseline (24).
        var rose = OpportunityAlerts.Check([(watch, Now(40))], [], states, cycle, Moment.AddHours(21), AllAlerts);
        Assert.Equal([OpportunityAlertKind.CompetitionRose], rose.Select(a => a.Kind));
        Assert.Empty(OpportunityAlerts.Check([(watch, Now(10))], [], states, cycle, Moment.AddHours(28), new(false, false, true, false)));

        // A new lottery period starts fresh.
        var next = Current.EntryStartsAt.AddDays(9);
        Assert.Equal([OpportunityAlertKind.NowOpen], OpportunityAlerts.Check([(watch, Now(40))], [], states, next, Moment.AddDays(9), AllAlerts).Select(a => a.Kind));
    }

    [Fact]
    public void FavourableAlertsWaitForTheLastDayOfEntries()
    {
        var live = Open(1);
        var watch = Watch(live);
        var favourableOnly = new OpportunityAlertChoices(false, false, true, false);
        Opportunity Good() => Opportunities.Describe(live, Synth(10, typical: 40), null, 0, Profile());

        // Two days into the entry period: a favourable plot says nothing yet.
        var early = new List<OpportunityAlertState>();
        var earlyCycle = Moment.AddDays(-2);
        OpportunityAlerts.Check([(watch, Good())], [], early, earlyCycle, Moment, favourableOnly);
        Assert.Empty(OpportunityAlerts.Check([(watch, Good())], [], early, earlyCycle, Moment.AddHours(7), favourableOnly));

        // Within the last day before entries close: it's said.
        var late = new List<OpportunityAlertState>();
        var lateCycle = Moment.AddDays(-4).AddHours(-6);
        OpportunityAlerts.Check([(watch, Good())], [], late, lateCycle, Moment, favourableOnly);
        Assert.Equal([OpportunityAlertKind.Favourable], OpportunityAlerts.Check([(watch, Good())], [], late, lateCycle, Moment.AddHours(7), favourableOnly).Select(a => a.Kind));
    }

    [Fact]
    public void AlertsAreOptionalAndIgnoreUnreliableNumbers()
    {
        var live = Open(1);
        var watch = Watch(live);
        var states = new List<OpportunityAlertState>();
        var cycle = Current.EntryStartsAt;
        var off = new OpportunityAlertChoices(false, false, false, false);
        Assert.False(off.Any);
        OpportunityAlerts.Check([(watch, null)], [], states, cycle, Moment, off);
        Assert.Empty(OpportunityAlerts.Check([(watch, Opportunities.Describe(live, Synth(5, typical: 40), null, 0, Profile()))], [], states, cycle, Moment.AddHours(1), off));

        // A stale count never triggers competition or favourable alerts.
        var stale = new List<OpportunityAlertState>();
        var openOnly = new OpportunityAlertChoices(false, true, true, true);
        OpportunityAlerts.Check([(watch, Opportunities.Describe(live, Synth(40, typical: 40), null, 0, Profile()))], [], stale, cycle, Moment, openOnly);
        Assert.Empty(OpportunityAlerts.Check([(watch, Opportunities.Describe(live, Synth(5, fresh: CountFreshness.Stale, typical: 40), null, 0, Profile()))], [], stale, cycle, Moment.AddHours(7), openOnly));
    }

    [Fact]
    public void AlertsAreCappedPerCheck()
    {
        var plots = Enumerable.Range(1, 6).Select(i => Open(i)).ToList();
        var watches = plots.Select(Watch).ToList();
        var states = new List<OpportunityAlertState>();
        var cycle = Current.EntryStartsAt;
        OpportunityAlerts.Check(watches.Select(w => (w, (Opportunity?)null)), [], states, cycle, Moment, AllAlerts);
        var all = OpportunityAlerts.Check(watches.Zip(plots, (w, p) => (w, (Opportunity?)Opportunities.Describe(p, Synth(40), null, 0, Profile()))), [], states, cycle, Moment.AddMinutes(5), AllAlerts);
        Assert.Equal(OpportunityAlerts.MaxPerCheck, all.Count);
    }

    [Fact]
    public void ABetterMatchIsSuggestedOnce()
    {
        var goal = Goal("Medium house");
        var profile = Profile(goals: [goal]);
        var mine = Open(1);
        var watch = Watch(mine);
        var better = Opportunities.Describe(Open(2), Synth(6, typical: 20), null, 0, profile);
        var wrongKind = Opportunities.Describe(Open(3, size: PlotSize.Large), Synth(1, typical: 20), null, 0, profile);
        var watched = Opportunities.Describe(mine, Synth(30, typical: 30), null, 0, profile);
        var market = new[] { watched, better, wrongKind };

        Assert.Same(better, OpportunityAlerts.BetterThan(watched, market));

        var states = new List<OpportunityAlertState> { new() { WatchId = watch.Id, CycleStart = Current.EntryStartsAt, SeenOpen = true, Baseline = 30 } };
        var alerts = OpportunityAlerts.Check([(watch, watched)], market, states, Current.EntryStartsAt, Moment, AllAlerts);
        Assert.Equal([OpportunityAlertKind.BetterMatch], alerts.Select(a => a.Kind));
        Assert.Contains(better.Plot.Label, alerts[0].Body, StringComparison.Ordinal);
        Assert.Empty(OpportunityAlerts.Check([(watch, watched)], market, states, Current.EntryStartsAt, Moment.AddHours(7), AllAlerts));

        // No better match when the alternative is only a little better.
        var close = Opportunities.Describe(Open(4), Synth(25, typical: 25), null, 0, profile);
        Assert.Null(OpportunityAlerts.BetterThan(watched, [watched, close]));
    }
}
