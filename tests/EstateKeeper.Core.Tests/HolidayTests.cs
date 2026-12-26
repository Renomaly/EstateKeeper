using System.Text.Json;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Storage;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Holiday mode: what becomes of the gardens while the player is away, and what's planted before they leave.</summary>
public class HolidayTests
{
    private const int Cabbage = 9, Apple = 17, Kukuru = 36, Glazenut = 42, Curiel = 44, Mimett = 46, Krakka = 49, Onion = 50, Fig = 65, Tulip = 86;

    // It's Wednesday morning. The player leaves on Saturday, 2 January, and is back on the 15th.
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 9, 0, 0, TimeSpan.FromHours(11));
    private static readonly DateTimeOffset Leaves = Now.AddDays(3), Back = Now.AddDays(16);
    private static readonly TendChoices All = new(Water: true, Harvest: true, Plant: true, Fertilize: false);
    private static readonly CrossTable Table = new([(Mimett, Krakka, Cabbage), (Kukuru, Apple, Fig), (Onion, Mimett, Kukuru)]);

    private readonly Estate home = new() { Nickname = "Amberdome", Garden = new() };
    private readonly Holiday holiday = new() { LeavesAt = Leaves, BackAt = Back };

    private List<Bed> Beds => home.Garden!.Planter(PlanterKind.Deluxe, 1).Beds;

    private static void Grow(Bed bed, int crop, double readyIn, double watered = 1)
    {
        var grows = Crops.Find(crop)!;
        bed.Plant(grows, 0, Now.AddDays(readyIn) - grows.Grows);
        bed.Water(Now.AddHours(-watered));
    }

    private HolidayPlan Plan(DateTimeOffset? now = null) => HolidayPlan.For([home], holiday, now ?? Now);

    private string Fates(DateTimeOffset? now = null) => string.Join(" ", Plan(now).Beds.Select(b => $"{b.Bed.Number}:{b.Fate}{(b.LastWater ? "+" : string.Empty)}"));

    [Fact]
    public void SaysWhatBecomesOfEveryCrop()
    {
        // Watered on Saturday, an onion wilts after a day and dies after another: on Monday, five days after this morning.
        Grow(Beds[0], Onion, 1.5);
        Grow(Beds[1], Onion, 4.5);
        Grow(Beds[2], Onion, 9);
        Beds[3].Clear(Now);
        Beds[4].See(BedLook.Dead, null, Now);
        Beds[5].See(BedLook.Ready, Crops.Find(Krakka), Now);
        home.Garden!.Planter(PlanterKind.Flowerpot, 1).Beds[0].Plant(Crops.Find(Tulip)!, 0, Now);
        home.Garden.Planters[1].Beds[0].ReadyAt = Now.AddDays(5);
        Assert.Equal("1:Harvest 2:Keeps+ 3:Dies 6:Harvest 1:Keeps", Fates());

        var lost = Assert.Single(Plan().Of(HolidayFate.Dies));
        Assert.Equal(Leaves + Crops.Find(Onion)!.Wilts + TimeSpan.FromDays(1), lost.DiesAt);
        Assert.Equal([6, 1], Plan().Of(HolidayFate.Harvest).OrderBy(b => b.ReadyAt).Select(b => b.Bed.Number));

        // Somebody waters it, so nothing dies and no last round is needed.
        holiday.Watered.Add(home.Id);
        Assert.Equal("1:Harvest 2:Keeps 3:Keeps 6:Harvest 1:Keeps", Fates());
    }

    [Fact]
    public void ACropThatIsRipeJustBeforeItDiesIsNotCalledSafe()
    {
        var dies = Leaves + Crops.Find(Onion)!.Wilts!.Value + BedReading.DiesAfter;
        Grow(Beds[0], Onion, (dies - Now - GardenBreak.Spare).TotalDays);
        Grow(Beds[1], Onion, (dies - Now - GardenBreak.Spare).TotalDays + 0.01);
        Assert.Equal("1:Keeps+ 2:Dies", Fates());
    }

    [Fact]
    public void AShortTripHarmsNothing()
    {
        Grow(Beds[0], Glazenut, 6.9);
        holiday.BackAt = Leaves.AddHours(40);
        Assert.Equal("1:Keeps+", Fates());
        holiday.BackAt = Leaves.AddDays(2);
        Assert.Equal("1:Dies", Fates());
    }

    [Fact]
    public void OnceThePlayerIsAwayTheLastWateringCounts()
    {
        Grow(Beds[0], Onion, 9);
        Grow(Beds[1], Onion, 4.5);
        Grow(Beds[2], Krakka, 1);

        // Nobody watered them again: the first two were last watered this morning.
        Assert.Equal("1:Dies 2:Dies 3:Keeps", Fates(Leaves.AddHours(1)));
        Beds[1].Water(Leaves);
        Assert.Equal("1:Dies 2:Keeps 3:Keeps", Fates(Leaves.AddHours(1)));
        Assert.Empty(Plan(Back).Beds);
        Assert.Equal((false, true, true, false), (holiday.Away(Now), holiday.Away(Leaves), holiday.Away(Back.AddHours(-1)), holiday.Away(Back)));
    }

    [Fact]
    public void NamesABetterDayToLeave()
    {
        Grow(Beds[0], Onion, 6.25);
        Grow(Beds[1], Onion, 5.4);
        Grow(Beds[2], Glazenut, 9);
        Assert.Equal("1:Dies 2:Dies 3:Dies", Fates());

        // A day later saves one, two days later both, and three days later no more than that.
        Assert.Equal(new HolidayLater(Leaves.AddDays(2), 1), Plan().Better);
        Beds[0].Clear(Now);
        Beds[1].Clear(Now);
        Assert.Null(Plan().Better);

        // On a short trip a day is enough, because they're back before anything dies.
        holiday.BackAt = Leaves.AddDays(2);
        Assert.Equal(new HolidayLater(Leaves.AddDays(1), 0), Plan().Better);
    }

    [Fact]
    public void OnlyPlantsWhatCanBeLeftAlone()
    {
        Beds.ForEach(b => b.Clear(Now));
        var away = holiday.At(home, Now)!;
        Assert.True(away.Keeps(Crops.Find(Krakka)!, Now));
        Assert.False(away.Keeps(Crops.Find(Onion)!, Now));
        Assert.Equal((8, 0), (Planted(Krakka, away), Planted(Onion, away)));
        Assert.Equal(8, Planted(Onion, away with { Watered = true }));
        Assert.Equal(8, Planted(Onion, null));

        // Long before they leave there's time for an onion.
        Assert.True(new GardenBreak(Now.AddDays(9), Now.AddDays(30), false).Keeps(Crops.Find(Onion)!, Now));
        Assert.Null(holiday.At(home, Back));

        int Planted(int crop, GardenBreak? at) => TendPlan.For(home.Garden!, false, All, 0, Now, new(Crops.Find(crop)!, Soils.Potting, 9, 9), away: at).Count;
    }

    [Fact]
    public void TheLastRoundWatersWhatOnlyThatSaves()
    {
        // A cabbage has more than a day left, and is ripe a day after it would die.
        Grow(Beds[0], Cabbage, 4.5, watered: 6);
        var away = holiday.At(home, Now)!;
        Assert.Empty(Steps(Now, away));
        var last = Leaves.AddHours(-20);
        Beds[0].Water(last.AddHours(-20));
        Beds[0].ReadyAt = last.AddHours(60);
        Assert.Empty(Steps(last, null));
        Assert.Equal(TendJob.Water, Assert.Single(Steps(last, away)).Job);
        Assert.True(TendPlan.Due(Steps(last, away), last, away));
        Assert.False(TendPlan.Due(Steps(last, away), last));

        // Once it's watered there's nothing left to do, and nothing when somebody else waters it.
        Assert.Empty(Steps(last, away with { Watered = true }));
        Beds[0].Water(last);
        Assert.Empty(Steps(last, away));

        IReadOnlyList<TendStep> Steps(DateTimeOffset at, GardenBreak? by) => TendPlan.For(home.Garden!, false, All, 0, at, away: by);
    }

    [Fact]
    public void ACrossbreedingPlanWaitsForThePlayer()
    {
        Beds.ForEach(b => b.Clear(Now));
        var use = Use(Mimett, Krakka, Cabbage);
        Assert.Equal(8, Steps(Now));

        // Both of its crops are ripe before they die. The onions' parents aren't.
        Assert.Equal(8, Steps(Now, holiday.At(home, Now)));
        use = Use(Onion, Mimett, Kukuru);
        Assert.Equal((8, 0), (Steps(Now), Steps(Now, holiday.At(home, Now))));
        Assert.Equal((8, 8), (Steps(Now, holiday.At(home, Now)! with { Watered = true }), Steps(Back, holiday.At(home, Back))));

        // A paused one keeps its patch and plants nothing.
        use.Paused = true;
        Assert.Equal(0, Steps(Now));
        Assert.Equal([1], new CrossProgress(use, [home], Now).In(home, true, _ => 99).Patches);

        CrossUse Use(int gives, int one, int other) => new() { Target = gives, Wanted = 5, StartedAt = Now, Plantings = [new() { Step = 1, Home = home.Id, Patch = 1, One = one, Other = other, Gives = gives }] };

        int Steps(DateTimeOffset at, GardenBreak? away = null) => new CrossProgress(use, [home], at).In(home, true, _ => 99, away).Steps.Count;
    }

    [Fact]
    public void ThePlansDatesMoveWithTheHoliday()
    {
        var patch = new CrossPatch(home, PlanterKind.Deluxe);
        var route = new Dictionary<int, CrossPair> { [Mimett] = Table.For(Mimett)[0], [Kukuru] = Table.For(Kukuru)[0], [Onion] = Table.For(Onion)[0] };
        CrossOutlook outlook = new(new(Onion, 10), route, [patch], CrossOutlook.Even(Soils.Best));
        CrossStand stand = new(Now, _ => 0, []);
        var (usual, moved) = (outlook.Dates(stand)!, outlook.Dates(stand with { Holiday = holiday })!);

        // What's planted now is ripe before it dies and waits for the player. Nothing is planted until they're back.
        Assert.NotEqual(Onion, moved.Growths[0].Gives);
        Assert.Equal((Now, Back, 0), (moved.Growths[0].From, moved.Growths[0].To, moved.Growths[0].Lost));
        Assert.Equal(Back, moved.Growths[1].From);
        Assert.InRange((moved.Middle - usual.Middle).TotalDays, 5, 16);

        // With enough parents the onions would come next, but they'd die.
        CrossStand parents = new(Now, c => c == Onion ? 0 : 9, []);
        Assert.Equal(Onion, Assert.Single(outlook.Next(parents)).Gives);
        Assert.Empty(outlook.Next(parents with { Holiday = holiday }));
        Assert.Equal(Back, outlook.Dates(parents with { Holiday = holiday })!.Growths[0].From);
        Assert.Empty(outlook.Next(parents with { Now = Leaves.AddDays(1), Holiday = holiday }));
        Assert.Single(outlook.Next(parents with { Now = Back, Holiday = holiday }));

        // Somebody waters them, so they're planted now and harvested when the player is back.
        holiday.Watered.Add(home.Id);
        var watered = outlook.Dates(parents with { Holiday = holiday })!;
        Assert.Equal((Now, Back, 0), (watered.Growths[0].From, watered.Growths[0].To, watered.Growths[0].Lost));
    }

    [Fact]
    public void WhatDiesGivesThePlanNothing()
    {
        var patch = new CrossPatch(home, PlanterKind.Deluxe);
        var route = new Dictionary<int, CrossPair> { [Mimett] = Table.For(Mimett)[0], [Kukuru] = Table.For(Kukuru)[0], [Onion] = Table.For(Onion)[0] };
        CrossOutlook outlook = new(new(Onion, 3), route, [patch], CrossOutlook.Even(Soils.Best));

        // The onions' parents were planted this morning, and nobody waters them. Without a holiday they'd give about three.
        CrossGrowth growing = new(patch, route[Onion], Onion, 8, Now, Now + CrossPlanner.Grows(route[Onion]) + CrossOutlook.Waits, 7);
        CrossStand stand = new(Now, _ => 0, [growing]);
        Assert.True(outlook.Dates(stand)!.Growths.Count < outlook.Dates(stand with { Holiday = holiday })!.Growths.Count);
        Assert.Equal(Back, outlook.Dates(stand with { Holiday = holiday })!.Growths[0].From);
    }

    [Fact]
    public void ABedCanBeHarvestedAndNothingElse()
    {
        Garden garden = new() { Rule = TendRule.HarvestOnly };

        // Looking at a bed after a round that broke off changes nothing in it.
        Assert.Equal([TendJob.Harvest, TendJob.Look], Enum.GetValues<TendJob>().Where(j => TendRules.Allow(j, garden, new(), false, All)));
    }

    [Fact]
    public void WarnsOfHousesThatCouldBeDemolished()
    {
        Estate cottage = House("Cottage", 31), lantern = House("Frostlantern", 2), company = House("Amberdome", 0);
        (company.Kind, company.Members) = (EstateKind.FreeCompanyHouse, [1]);
        Estate room = House("Apartment", 90), gone = House("Gone", 90);
        (room.Kind, gone.NotListedSince) = (EstateKind.Apartment, Now);
        Estate[] homes = [company, lantern, cottage, room, gone];

        // Sixteen days from now the cottage has had 47 days without a visit. One on the last day is enough to save it.
        var short1 = Assert.Single(Danger());
        Assert.Equal((cottage, Now.AddDays(14), Now.AddDays(9), true, false), (short1.House, short1.DemolishedAt, short1.BackBy, short1.VisitFirst, short1.OthersCount));

        // On a holiday this long a visit still helps the cottage, but for the others only coming back earlier does.
        holiday.BackAt = Now.AddDays(55);
        Assert.Equal([("Cottage", 14, true, false), ("Frostlantern", 43, false, false), ("Amberdome", 45, false, true)], Danger().Select(h => (h.House.Nickname, (h.DemolishedAt - Now).Days, h.VisitFirst, h.OthersCount)));

        // Back five days before it could happen is early enough, and an hour later isn't.
        homes = [company];
        holiday.BackAt = Now.AddDays(40);
        Assert.Empty(Danger());
        holiday.BackAt = Now.AddDays(40).AddHours(1);
        var late = Assert.Single(Danger());

        // Going there on the last day moves it past the holiday.
        Assert.True(late.VisitFirst);
        Assert.False(Assert.Single(Danger(Leaves)).VisitFirst);
        Assert.Empty(Danger(holiday.BackAt));

        // While the game has stopped demolishing houses, nothing can happen.
        Assert.Empty(Danger(pause: new() { From = Now.AddDays(-1) }));
        Assert.Empty(Danger(pause: new() { From = Now, Until = Now.AddDays(10) }));

        // The game's own date counts more than EstateKeeper's.
        company.GameDeadline = Now.AddDays(6);
        Assert.Equal(Now.AddDays(6), Assert.Single(Danger()).DemolishedAt);

        IReadOnlyList<HolidayHouse> Danger(DateTimeOffset? at = null, DemolitionPause? pause = null) => HolidayHouse.InDanger(homes, pause is null ? [] : [pause], holiday, at ?? Now);

        static Estate House(string name, int days) => new() { Nickname = name, LastVisitAt = Now.AddDays(-days), LastVisitSource = VisitSource.Seen, AddedAt = Now.AddDays(-100) };
    }

    [Fact]
    public void IsSavedWithTheGardens()
    {
        holiday.Watered.Add(home.Id);
        var read = JsonSerializer.Deserialize<EstateData>(JsonSerializer.Serialize(new EstateData { Holiday = holiday }))!.Holiday!;
        Assert.Equal((Leaves, Back), (read.LeavesAt, read.BackAt));
        Assert.Equal([home.Id], read.Watered);
        Assert.Null(JsonSerializer.Deserialize<EstateData>("{}")!.Holiday);
    }
}
