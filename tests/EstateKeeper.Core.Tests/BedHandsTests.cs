using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Core.Tests;

/// <summary>Automatic gardening at beds that answer the way the game's do.</summary>
public sealed class BedHandsTests
{
    private const int Mimett = 46, Kukuru = 36;
    private const uint Soil = 7764;

    private readonly Game game = new();
    private readonly Planter patch;
    private readonly BedHands hands;

    public BedHandsTests()
    {
        patch = new Garden().Planter(PlanterKind.Round, 1);
        hands = new(game, () => game.Now);
        foreach (var bed in patch.Beds)
        {
            game.Really[bed] = (BedLook.Empty, 0);
        }
    }

    private static Crop Crop(int id) => Crops.Find(id)!;

    private Bed Grows(int bed, int crop, BedLook look = BedLook.Well)
    {
        var at = patch.Beds[bed - 1];
        game.Really[at] = (look, crop);
        at.See(look, Crop(crop), game.Now.AddHours(-5));
        return at;
    }

    // Works at the pace of the game's frames.
    private TendReply Work(TendJob job, int bed, int crop = 0, double seconds = 15)
    {
        hands.Begin(new(patch, patch.Beds[bed - 1], job, crop == 0 ? null : Crop(crop), Soil));
        var reply = TendReply.Busy;
        for (var until = game.Now.AddSeconds(seconds); reply == TendReply.Busy && game.Now < until && hands.Hindered == TendEnd.None;)
        {
            game.Frame();
            reply = hands.Work();
        }

        if (reply != TendReply.Busy)
        {
            hands.LetGo();
        }

        return reply;
    }

    [Fact]
    public void A_bed_is_clicked_read_and_only_then_watered()
    {
        var bed = Grows(3, Mimett, BedLook.Wilting);
        game.Away = 12;

        Assert.Equal(TendReply.Done, Work(TendJob.Water, 3, Mimett));
        Assert.Equal("click 3, hear, Tend", game.Did());
        Assert.Equal((BedLook.Well, true), (bed.Look, game.Now - bed.WateredAt < TimeSpan.FromSeconds(1)));
        Assert.True(game.Away <= 3);
    }

    [Fact]
    public void A_ripe_crop_is_harvested_and_its_bed_planted()
    {
        var bed = Grows(1, Mimett, BedLook.Ready);
        Assert.Equal(TendReply.Done, Work(TendJob.Harvest, 1, Mimett));
        Assert.Equal(TendReply.Done, Work(TendJob.Plant, 1, Kukuru));
        Assert.Equal("click 1, hear, Harvest, click 1, hear, Plant, give 36 in 7764", game.Did());
        Assert.Equal((Kukuru, Soil), (bed.Crop, bed.Soil));

        Assert.Equal(TendReply.Done, Work(TendJob.Fertilize, 1, Kukuru));
        Assert.Equal(1, bed.Fertilized);
    }

    [Theory]
    [InlineData(TendJob.Harvest, BedLook.Well, Mimett)]
    [InlineData(TendJob.Harvest, BedLook.Ready, Kukuru)]
    [InlineData(TendJob.Water, BedLook.Ready, Mimett)]
    [InlineData(TendJob.Water, BedLook.Dead, Mimett)]
    [InlineData(TendJob.Plant, BedLook.Well, Kukuru)]
    [InlineData(TendJob.Remove, BedLook.Well, Kukuru)]
    [InlineData(TendJob.Remove, BedLook.Ready, Mimett)]
    [InlineData(TendJob.Clear, BedLook.Dead, Mimett)]
    [InlineData(TendJob.Fertilize, BedLook.Empty, Mimett)]
    public void A_bed_that_isnt_as_expected_is_left_alone(TendJob job, BedLook really, int expected)
    {
        Grows(2, Mimett);
        game.Really[patch.Beds[1]] = (really, really == BedLook.Empty ? 0 : Mimett);

        Assert.Equal(TendReply.NotAsExpected, Work(job, 2, expected));
        Assert.Equal("click 2, hear, Quit", game.Did());

        // What was seen there is known game.Now.
        Assert.Equal(really, patch.Beds[1].Look);
    }

    [Fact]
    public void Looking_only_looks()
    {
        Grows(2, Mimett);
        Assert.Equal(TendReply.Done, Work(TendJob.Look, 2));
        Assert.Equal("click 2, hear, Quit", game.Did());
    }

    [Fact]
    public void Nothing_is_done_to_a_bed_whose_words_arent_understood()
    {
        Grows(2, Mimett);
        game.Mute = true;
        Assert.Equal(TendReply.NotAsExpected, Work(TendJob.Water, 2, Mimett));
        Assert.Equal("click 2, hear, Quit", game.Did());
    }

    [Fact]
    public void What_wasnt_used_is_taken_back()
    {
        var bed = Grows(1, Mimett, BedLook.Empty);
        game.InBags = false;
        Assert.Equal(TendReply.NotAsExpected, Work(TendJob.Plant, 1, Kukuru));
        Assert.Equal("click 1, hear, Plant, take back", game.Did());

        // The player moves while the game asks whether to plant it.
        game.InBags = true;
        var run = new TendRun(hands, [new(patch, bed, TendJob.Plant, Crops.Find(Kukuru), Soil)]);
        for (var i = 0; i < 400 && run.End == TendEnd.None; i++)
        {
            game.Frame();
            game.Hindered = game.Told("give") ? TendEnd.Moved : TendEnd.None;
            run.Tick(game.Now);
        }

        Assert.Equal(TendEnd.Moved, run.End);
        Assert.Equal("click 1, hear, Plant, give 36 in 7764, take back", game.Did());
        Assert.Equal(BedLook.Empty, bed.Look);
    }

    [Theory]
    [InlineData("asks", "yes")]
    [InlineData("sure", "Yes")]
    public void Only_the_temporary_seed_is_removed_once_the_game_asks(string window, string answer)
    {
        Grows(4, Mimett);
        game.Removing = window;
        Assert.Equal(TendReply.Done, Work(TendJob.Remove, 4, Mimett));
        Assert.Equal($"click 4, hear, Remove, {answer}", game.Did());
        Assert.Equal(BedLook.Empty, patch.Beds[3].Look);
    }

    [Fact]
    public void Another_question_is_never_answered_with_yes()
    {
        Grows(4, Mimett);
        game.Window = "asks";
        Assert.Equal(TendReply.Done, Work(TendJob.Water, 4, Mimett));
        Assert.Equal("no, click 4, hear, Tend", game.Did());
    }

    [Fact]
    public void What_the_game_refuses_is_left_alone()
    {
        Grows(1, Mimett);
        game.Refuses = true;
        Assert.Equal(TendReply.NotAsExpected, Work(TendJob.Fertilize, 1, Mimett));

        // Enough for today ends the round.
        Grows(2, Mimett, BedLook.Ready);
        game.ForToday = true;
        Assert.Equal(TendReply.Busy, Work(TendJob.Harvest, 2, Mimett));
        Assert.Equal(TendEnd.EnoughToday, hands.Hindered);
        Assert.Equal(BedLook.Ready, patch.Beds[1].Look);

        // The next one starts afresh.
        game.Refuses = false;
        Assert.Equal(TendReply.Done, Work(TendJob.Harvest, 2, Mimett));
    }

    [Fact]
    public void Full_bags_are_noticed_before_the_harvest()
    {
        Grows(1, Mimett, BedLook.Ready);
        game.HasRoom = false;
        Assert.Equal(TendReply.BagsFull, Work(TendJob.Harvest, 1, Mimett));
        Assert.Equal("click 1, hear, Quit", game.Did());
    }

    [Theory]
    [InlineData(TendEnd.TooFar)]
    [InlineData(TendEnd.CantWalk)]
    public void A_bed_that_cant_be_reached_ends_the_round_and_one_that_is_gone_is_left_alone(TendEnd why)
    {
        Grows(1, Mimett);
        (game.Away, game.Way) = (12, why);
        Assert.Equal(TendReply.Busy, Work(TendJob.Water, 1, Mimett));
        Assert.Equal(why, hands.Hindered);
        hands.LetGo();

        game.Stands = false;
        Assert.Equal(TendReply.NotAsExpected, Work(TendJob.Water, 1, Mimett));
        Assert.Empty(game.Did());
    }

    [Fact]
    public void A_click_that_opens_nothing_is_tried_again()
    {
        Grows(1, Mimett);
        game.Silent = true;
        Assert.Equal(TendReply.Busy, Work(TendJob.Water, 1, Mimett, seconds: 8));
        Assert.Equal("click 1, click 1, click 1", game.Did());
    }

    [Fact]
    public void The_player_may_walk_about_between_two_rounds()
    {
        game.Hindered = TendEnd.Moved;
        Assert.Equal(TendEnd.None, hands.Hindered);
        hands.Begin(new(patch, patch.Beds[0], TendJob.Look, null));
        Assert.Equal(TendEnd.Moved, hands.Hindered);
        hands.LetGo();
        Assert.Equal(TendEnd.None, hands.Hindered);
    }

    [Fact]
    public void A_whole_round_goes_from_bed_to_bed()
    {
        Grows(1, Mimett, BedLook.Ready);
        Grows(2, Mimett, BedLook.Wilting);
        Grows(3, Kukuru, BedLook.Wilting);
        game.Really[patch.Beds[2]] = (BedLook.Dead, Kukuru);
        TendStep[] steps = [new(patch, patch.Beds[1], TendJob.Water, Crop(Mimett)), new(patch, patch.Beds[2], TendJob.Water, Crop(Kukuru)), new(patch, patch.Beds[0], TendJob.Harvest, Crop(Mimett))];
        var run = new TendRun(hands, steps);
        for (var i = 0; i < 2000 && run.End == TendEnd.None; i++)
        {
            game.Frame();
            run.Tick(game.Now);
        }

        Assert.Equal(TendEnd.Done, run.End);
        Assert.Equal([TendStand.Done, TendStand.LeftAlone, TendStand.Done], run.Items.Select(i => i.Stand));
        Assert.Equal("click 2, hear, Tend, click 3, hear, Quit, click 1, hear, Harvest", game.Did());
        Assert.True(game.Free);
    }

    // The game's beds: a click opens them after a moment, they say what's in them, and then their menu opens.
    private sealed class Game : IBedGame
    {
        private readonly List<string> did = [];
        private Bed? open;
        private (DateTimeOffset At, Action What)? comes;
        private bool held;

        public DateTimeOffset Now { get; private set; } = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);

        /// <summary>Gets what's really in the beds.</summary>
        public Dictionary<Bed, (BedLook Look, int Crop)> Really { get; } = [];

        public double Away { get; set; } = 2;

        public TendEnd Hindered { get; set; }

        public string Window { get; set; } = string.Empty;

        public bool Free => Window.Length == 0 && comes is null;

        public (DateTimeOffset At, bool ForToday)? Refusal { get; private set; }

        public bool HasRoom { get; set; } = true;

        public bool InBags { get; set; } = true;

        public bool Talks => Window == "talk";

        public bool Asks => Window == "asks";

        public IReadOnlyList<BedLine?>? Menu => Window switch
        {
            "menu" => Really[open!].Look switch
            {
                BedLook.Empty => [BedLine.Plant, BedLine.Quit],
                BedLook.Ready => [BedLine.Harvest, BedLine.Quit],
                BedLook.Dead => [BedLine.Remove, BedLine.Quit],
                _ => [BedLine.Fertilize, BedLine.Tend, BedLine.Remove, BedLine.Quit],
            },
            "sure" => [BedLine.Yes, BedLine.No],
            _ => null,
        };

        public bool Stands { get; set; } = true;

        public TendEnd Way { get; set; }

        public bool Silent { get; set; }

        public bool Refuses { get; set; }

        public bool ForToday { get; set; }

        public bool Mute { get; set; }

        public string Removing { get; set; } = "asks";

        public bool? Reaches(TendStep step) => Stands ? Away <= 3 : null;

        public TendEnd Approach(TendStep step)
        {
            Away -= Way == TendEnd.None ? 1.5 : 0;
            return Way;
        }

        public void Stay()
        {
        }

        public void Click(TendStep step)
        {
            did.Add($"click {step.Bed.Number}");
            if (!Silent)
            {
                open = step.Bed;
                comes = (Now.AddSeconds(0.5), () =>
                {
                    Window = "talk";
                    if (!Mute)
                    {
                        step.Bed.See(Really[step.Bed].Look, Crops.Find(Really[step.Bed].Crop), Now);
                    }
                });
            }
        }

        public void HearOn()
        {
            did.Add("hear");
            Window = "menu";
        }

        public void Choose(int line)
        {
            var choice = Menu![line];
            did.Add($"{choice}");
            Window = string.Empty;
            if (choice == BedLine.Remove)
            {
                Window = Removing;
            }
            else if (choice is not (BedLine.Quit or BedLine.No))
            {
                Happens(choice!.Value);
            }
        }

        public void Answer(bool yes)
        {
            did.Add(yes ? "yes" : "no");
            Window = string.Empty;
            if (yes)
            {
                Happens(BedLine.Yes);
            }
        }

        public bool Give(TendStep step)
        {
            if (!InBags)
            {
                held = true;
                return false;
            }

            if (Window.Length == 0 && comes is null)
            {
                held = true;
                did.Add($"give {step.Crop?.Id} in {step.Soil}");
                comes = (Now.AddSeconds(1), () => Answers(() =>
                {
                    held = false;
                    Really[step.Bed] = (BedLook.Well, step.Crop!.Id);
                    step.Planter.Plant(step.Bed.Number, step.Crop, step.Soil, Now);
                }));
            }

            return true;
        }

        public void TakeBack()
        {
            if (held)
            {
                (held, comes) = (false, null);
                did.Add("take back");
            }
        }

        private void Happens(BedLine choice)
        {
            var bed = open!;
            if (choice is BedLine.Plant)
            {
                return;
            }

            comes = (Now.AddSeconds(1), () => Answers(() =>
            {
                switch (choice)
                {
                    case BedLine.Tend:
                        Really[bed] = Really[bed] with { Look = BedLook.Well };
                        bed.Water(Now);
                        break;
                    case BedLine.Harvest or BedLine.Yes:
                        Really[bed] = (BedLook.Empty, 0);
                        bed.Clear(Now);
                        break;
                    case BedLine.Fertilize:
                        bed.Fertilize(Now);
                        break;
                }
            }));
        }

        private void Answers(Action does)
        {
            if (Refuses)
            {
                Refusal = (Now, ForToday);
            }
            else
            {
                does();
            }
        }

        /// <summary>One frame of the game.</summary>
        public void Frame()
        {
            Now = Now.AddSeconds(0.05);
            if (comes is { } next && Now >= next.At)
            {
                comes = null;
                next.What();
            }
        }

        /// <summary>Gets whether something was done since the last time.</summary>
        public bool Told(string what) => did.Any(d => d.StartsWith(what, StringComparison.Ordinal));

        /// <summary>Gets what was clicked since the last time.</summary>
        public string Did()
        {
            var all = string.Join(", ", did);
            did.Clear();
            return all;
        }
    }
}
