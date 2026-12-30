using System.Text.Json;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Storage;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>A round that breaks off: what's kept, what's looked at again, and that nothing is planted twice.</summary>
public class RoundTests
{
    private const int KrakkaRoot = 49, Almond = 30;

    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(11), "test", "test");
    private static readonly DateTimeOffset Start = new(2027, 1, 1, 19, 20, 0, TimeSpan.FromHours(11));
    private static readonly TendChoices All = new(Water: true, Harvest: true, Plant: true, Fertilize: false);

    private readonly Garden garden = new() { FreeBedsGet = KrakkaRoot };
    private readonly Dictionary<uint, int> bags = new() { [8182] = 5, [Soils.Potting] = 5 };
    private readonly Round round = new() { StartedAt = Start };
    private readonly Game game;
    private DateTimeOffset now = Start;
    private bool goesOn;

    /// <summary>Initializes a new instance of the <see cref="RoundTests"/> class: five ripe Krakka Roots in a deluxe patch.</summary>
    public RoundTests()
    {
        game = new(this);
        var beds = Patch.Beds;
        foreach (var bed in beds)
        {
            var ripe = bed.Number is 1 or 2 or 5 or 6 or 7;
            bed.Plant(Crops.Find(ripe ? KrakkaRoot : Almond)!, Soils.Potting, Start.AddHours(ripe ? -80 : -20));
            bed.Water(Start.AddHours(ripe ? -20 : -2));
        }
    }

    private Planter Patch => garden.Planter(PlanterKind.Deluxe, 1);

    private RoundCheck Check => new(round, garden, Held, goesOn);

    private int Held(uint item) => bags.GetValueOrDefault(item);

    private IReadOnlyList<TendStep> ToDo()
    {
        var check = Check;
        return [.. goesOn ? [] : check.Looks(indoors: false), .. TendPlan.For(garden, indoors: false, All, 0, now, Planting.Of(garden, Held), holds: check.Holds)];
    }

    private RoundFate Fate(int bed) => Check.Beds.Single(b => b.Bed.Number == bed).Fate;

    // Works until everything is done, or until the connection is lost while a bed is being planted.
    private TendRun Work(int? losesAt = null, bool planted = false)
    {
        goesOn = false;
        var steps = ToDo();
        var looks = steps.Any(s => s.Job == TendJob.Look);
        var run = new TendRun(game, steps, () => [.. ToDo().Where(s => looks || s.Job == TendJob.Plant)]);
        round.GoOn();
        goesOn = true;
        for (var i = 0; i < 200 && run.End == TendEnd.None; i++)
        {
            now += TimeSpan.FromSeconds(2);
            if (run.Current is { Stand: TendStand.Now, Step: { Job: TendJob.Plant } step } && step.Bed.Number == losesAt)
            {
                // The game may have done it before the connection was gone. EstateKeeper wasn't told.
                if (planted)
                {
                    bags[step.Crop!.Seed]--;
                    bags[step.Soil]--;
                }

                game.Hindered = TendEnd.Left;
            }

            run.Tick(now);
            if (round.Follow(run, Held, now))
            {
                Round.Settle(Check);
            }
        }

        goesOn = run.End == TendEnd.Done;
        game.Hindered = TendEnd.None;
        now += TimeSpan.FromMinutes(15);
        return run;
    }

    private static string Order(IEnumerable<TendStep> steps) => string.Join(" ", steps.Select(s => $"{s.Job.ToString()[0]}{s.Bed.Number}"));

    [Fact]
    public void EachStepIsWrittenDownBeforeTheGameIsToldToDoIt()
    {
        var run = new TendRun(game, ToDo());
        run.Tick(now);
        Assert.True(round.Follow(run, Held, now));
        Assert.Equal(RoundMark.Begun, round.Steps[0].Mark);
        Assert.Empty(game.Did);
        Assert.False(round.Follow(run, Held, now));

        run.Tick(now);
        Assert.True(round.Follow(run, Held, now));
        Assert.Equal(RoundMark.Done, round.Steps[0].Mark);

        // It's all there again after a restart.
        var read = JsonSerializer.Deserialize<EstateData>(JsonSerializer.Serialize(new EstateData { Rounds = [round] }))!.Rounds![0];
        Assert.Equal(round.Steps.Select(s => (s.Kind, s.Patch, s.Bed, s.Job, s.Crop, s.Soil, s.Mark, s.At)), read.Steps.Select(s => (s.Kind, s.Patch, s.Bed, s.Job, s.Crop, s.Soil, s.Mark, s.At)));
        Assert.Null(new EstateData().Rounds);
    }

    [Fact]
    public void SomeoneElsePlantsTheRestWhileThePlayerIsGone()
    {
        // Five are harvested and three planted. The connection is lost at the fourth.
        var run = Work(losesAt: 6);
        Assert.Equal(TendEnd.Left, run.End);
        Assert.True(round.Close(run.End, Check));
        Assert.False(round.Ended);
        Assert.Equal((2, 2), (Held(8182), Held(Soils.Potting)));
        Assert.Equal(
            ["Beds 1, 2 and 5 to 7 were harvested", "Beds 1, 2 and 5 were planted", "Bed 6 isn't certain", "Bed 7 wasn't started"],
            Page().Before(round).Select(l => l.Title));

        // Nothing is planted in any of them before it has been looked at.
        Assert.All(Check.Beds, b => Assert.Equal(RoundFate.Unseen, b.Fate));
        Assert.Equal("L1 L2 L5 L6 L7", Order(ToDo()));

        (game.Really[6], game.Really[7]) = (Almond, Almond);
        game.Did.Clear();
        var again = Work();
        Assert.Equal(TendEnd.Done, again.End);

        // Both beds were empty when the player left, so what's in them was planted since and needs no water yet.
        Assert.Equal("L1 L2 L5 L6 L7", string.Join(" ", game.Did));
        Assert.Equal((2, 2), (Held(8182), Held(Soils.Potting)));
        Assert.Equal(
            [("Beds 6 and 7 were planted since", "Almonds, not by this round. They stay."), ("Beds 1, 2 and 5 are as you left them", "Krakka Root")],
            Page().Found.Select(l => (l.Title, l.About)));
        Assert.True(Check.Looked);
        Assert.False(round.Close(again.End, Check));
    }

    [Fact]
    public void AnEmptyBedIsPlantedWhenNoSeedIsGone()
    {
        Work(losesAt: 6);
        game.Did.Clear();
        Assert.Equal(TendEnd.Done, Work().End);
        Assert.Equal("L1 L2 L5 L6 L7 P6 P7", string.Join(" ", game.Did));
        Assert.Equal((0, 0), (Held(8182), Held(Soils.Potting)));
        Assert.False(round.Close(TendEnd.Done, Check));
    }

    [Fact]
    public void WhatWasPlantedAfterAllIsntPlantedAgain()
    {
        // The game planted it, and the player's bags show that too.
        Work(losesAt: 6, planted: true);
        game.Really[6] = KrakkaRoot;
        game.Did.Clear();
        Work();

        // Nobody saw it watered, so it gets water.
        Assert.Equal("L1 L2 L5 L6 L7 W6 P7", string.Join(" ", game.Did));
        Assert.Equal(0, Held(8182));
        Assert.Equal(RoundFate.DoneAfterAll, Fate(6));
        Assert.Contains(Page().Found, l => l.Title == "Bed 6 was done after all");

        // It grows since the round came to it, and in that soil.
        Assert.Equal((round.Steps.Single(s => s.Bed == 6 && s.Job == TendJob.Plant).At, Soils.Potting), (Patch.Beds[5].PlantedAt, Patch.Beds[5].Soil));
    }

    [Fact]
    public void TheSameCropFromSomeoneElseIsNoSeedOfThePlayers()
    {
        Work(losesAt: 6);
        Patch.Beds[5].Plant(Crops.Find(KrakkaRoot)!, 0, now);
        Assert.Equal(RoundFate.Changed, Fate(6));
        Assert.Equal("Bed 6 was planted since", Page().Found[0].Title);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void AnEmptyBedAndAMissingSeedNeedThePlayer(bool again, bool plants)
    {
        Work(losesAt: 6, planted: true);
        game.Did.Clear();
        var run = Work();
        Assert.Equal("L1 L2 L5 L6 L7 P7", string.Join(" ", game.Did));
        var ask = Assert.Single(Check.Asks);
        Assert.Equal((6, 1, 1), (ask.Bed.Number, ask.Seeds, ask.Soils));
        Assert.Equal(("Bed 6 needs your choice", "Empty, but a seed and a soil is gone"), Page().Found.Select(l => (l.Title, l.About)).First());

        // It stays that way however often the garden is tended, with new seeds too.
        Assert.True(round.Close(run.End, Check));
        goesOn = false;
        (bags[8182], bags[Soils.Potting]) = (1, 1);
        Assert.Empty(ToDo());

        round.Decide(ask, again);
        Assert.Empty(Check.Asks);
        Assert.Equal(plants ? "P6" : string.Empty, Order(ToDo()));
        game.Did.Clear();
        if (plants)
        {
            Work();
        }

        Assert.Equal(plants ? "P6" : string.Empty, string.Join(" ", game.Did));
        Assert.Equal(plants ? 0 : 1, Held(8182));
        Assert.False(round.GiveUp(Check));
    }

    [Fact]
    public void WhatsLeftIsPlannedAfreshFromTheBags()
    {
        // The player used the other seeds up elsewhere, and bed 5 was cleared.
        Work(losesAt: 7);
        bags[8182] = 1;
        Patch.Beds[4].Clear(now);
        game.Did.Clear();
        Work();
        Assert.Equal("L1 L2 L6 L7 P5", string.Join(" ", game.Did));
        Assert.Contains(Page().Found, l => l is { Title: "Bed 7 is still to do", About: "Nothing was used there yet" });
    }

    [Fact]
    public void ACropThatWasBeingWateredOrHarvestedIsSimplyLookedAt()
    {
        round.Steps.AddRange([Step(1, TendJob.Harvest, KrakkaRoot), Step(3, TendJob.Water, Almond)]);
        now = Start.AddHours(1);
        Assert.Equal([RoundFate.Unseen, RoundFate.Unseen], Check.Beds.Select(b => b.Fate));
        Patch.Beds[0].See(BedLook.Ready, Crops.Find(KrakkaRoot), now);
        Patch.Beds[2].See(BedLook.Wilting, Crops.Find(Almond), now);

        // Water costs nothing, and a ripe crop is still there.
        Assert.Equal([RoundFate.Open, RoundFate.Open], Check.Beds.Select(b => b.Fate));
        Patch.Beds[0].Clear(now);
        Patch.Beds[2].See(BedLook.Dead, Crops.Find(Almond), now);
        Assert.Equal([RoundFate.DoneAfterAll, RoundFate.Changed], Check.Beds.Select(b => b.Fate));
        Assert.Contains(Page().Found, l => l.Title == "Bed 3 has died");
    }

    [Fact]
    public void ARoundThePlayerEndsIsOnlyKeptForASeedThatMayBeGone()
    {
        round.Steps.Add(Step(1, TendJob.Harvest, KrakkaRoot));
        Assert.True(round.Close(TendEnd.NoAnswer, Check));
        Assert.False(round.Ended);
        Assert.False(round.Close(TendEnd.Moved, Check));

        round.Steps.AddRange([Step(1, TendJob.Harvest, KrakkaRoot), Step(2, TendJob.Plant, KrakkaRoot)]);
        Assert.True(round.Close(TendEnd.Stopped, Check));
        Assert.True(round.Ended);
        Assert.Equal(2, Assert.Single(round.Steps).Bed);
        Assert.False(round.GiveUp(null));
    }

    private static RoundStep Step(int bed, TendJob job, int crop) => new() { Kind = PlanterKind.Deluxe, Bed = bed, Job = job, Crop = crop, Mark = RoundMark.Begun, At = Start.AddMinutes(2) };

    private RoundPage Page() => new(Check, new(garden, now, Zone, c => c.Id == KrakkaRoot ? "Krakka Root" : "Almonds"));

    // The game: it does what it's told at the second look, and EstateKeeper's garden follows from what it says.
    private sealed class Game(RoundTests at) : IGardenHands
    {
        private TendStep? step;

        /// <summary>Gets what really grows in a bed when EstateKeeper doesn't know it.</summary>
        public Dictionary<int, int> Really { get; } = [];

        public List<string> Did { get; } = [];

        public TendEnd Hindered { get; set; }

        public void Begin(TendStep next) => step = next;

        public TendReply Work()
        {
            var (planter, bed) = (step!.Planter, step.Bed);
            Did.Add($"{step.Job.ToString()[0]}{bed.Number}");
            switch (step.Job)
            {
                case TendJob.Look when Really.TryGetValue(bed.Number, out var crop):
                    bed.See(BedLook.Well, Crops.Find(crop), at.now);
                    break;
                case TendJob.Look:
                    bed.LookedAt = bed.SeenAt = at.now;
                    break;
                case TendJob.Harvest:
                    bed.Clear(at.now);
                    break;
                case TendJob.Water:
                    bed.Water(at.now);
                    break;
                default:
                    Assert.Equal(BedLook.Empty, bed.Look);
                    Assert.True(at.bags[step.Crop!.Seed]-- > 0 && at.bags[step.Soil]-- > 0);
                    planter.Plant(bed.Number, step.Crop, step.Soil, at.now);
                    break;
            }

            return TendReply.Done;
        }

        public void LetGo() => step = null;
    }
}
