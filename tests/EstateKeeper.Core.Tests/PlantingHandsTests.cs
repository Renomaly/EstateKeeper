using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Core.Tests;

/// <summary>What's clicked after "Plant Seeds" and "Fertilize Crop", with what the game showed at each moment in real gardens.</summary>
public class PlantingHandsTests
{
    private const int Garlic = 21;

    private readonly Garden garden = new();
    private readonly Game game = new();
    private readonly PlantingHands hands;

    public PlantingHandsTests() => hands = new(game, () => game.Now);

    private Crop Crop => Crops.Find(Garlic)!;

    private TendStep Step(TendJob job) => new(garden.Planter(PlanterKind.Deluxe, 1), garden.Planter(PlanterKind.Deluxe, 1).Beds[0], job, Crop, Soils.Potting);

    // The planting window never says it's open while a fertilizer is chosen, in a bed as in a flowerpot (DalamudQA, 2027-01-02).
    [Fact]
    public void Fertilizer_is_chosen_from_the_bags_though_no_window_is_open()
    {
        // The last thing planted is still what the game chose for, until the bags are open.
        game.ChoosesFor = PlantingHands.PlantsBed;
        game.At(300, () => (game.ChoosesFor, game.BagsOpen) = (PlantingHands.Fertilizes, true));
        Assert.True(Give(TendJob.Fertilize, 2_000));
        Assert.False(game.WindowOpen);
        Assert.Equal("menu of 7767, line 0", game.Did());

        // The next bed can't be clicked before the bags are closed.
        hands.TakeBack();
        Assert.Equal("close bags", game.Did());
    }

    [Fact]
    public void Fertilize_is_chosen_by_its_words_and_nothing_else_ever_is()
    {
        (game.ChoosesFor, game.BagsOpen, game.Line) = (PlantingHands.Fertilizes, true, null);
        Assert.False(Give(TendJob.Fertilize, 6_000));
        Assert.DoesNotContain("line", game.Did(), StringComparison.Ordinal);

        // It can be at any place in the menu. One that was open already is closed first: it may be another item's.
        hands.TakeBack();
        game.Did();
        (game.BagsOpen, game.ItemMenuOpen, game.Line) = (true, true, 3);
        Assert.True(Give(TendJob.Fertilize, 2_000));
        Assert.Equal("close menu, menu of 7767, line 3", game.Did());
    }

    [Fact]
    public void Without_an_answer_it_ends_by_itself_and_closes_what_it_opened()
    {
        Assert.True(Give(TendJob.Fertilize, 3_900));
        Assert.False(Give(TendJob.Fertilize, 200));
        hands.TakeBack();
        Assert.Empty(game.Did());

        (game.ChoosesFor, game.BagsOpen, game.Has) = (PlantingHands.Fertilizes, true, false);
        Assert.False(Give(TendJob.Fertilize, 400));
        hands.TakeBack();
        Assert.Equal("menu of 7767, close bags", game.Did());
    }

    [Fact]
    public void The_players_own_bags_stay_open_after_planting()
    {
        (game.ChoosesFor, game.BagsOpen) = (PlantingHands.PlantsBed, true);
        game.At(300, () => game.WindowOpen = true);
        Assert.True(Give(TendJob.Plant, 2_000));
        Assert.Equal($"hand over {Soils.Potting} and {Crop.Seed}, yes", game.Did());
        hands.TakeBack();
        Assert.Empty(game.Did());
    }

    [Fact]
    public void Nothing_is_planted_when_something_else_is_in_the_window()
    {
        (game.ChoosesFor, game.WindowOpen, game.Same) = (PlantingHands.PlantsPot, true, false);
        Assert.False(Give(TendJob.Plant, 2_000));
        hands.TakeBack();
        Assert.Equal($"hand over {Soils.Potting} and {Crop.Seed}, no, close window", game.Did());

        (game.ChoosesFor, game.WindowOpen) = (99, true);
        Assert.False(Give(TendJob.Plant, 400));
        Assert.Empty(game.Did());
    }

    // Frame by frame, until it says that it doesn't work.
    private bool Give(TendJob job, long ms)
    {
        for (var end = game.Now + ms; game.Now < end; game.Frame())
        {
            if (!hands.Give(Step(job)))
            {
                return false;
            }
        }

        return true;
    }

    private sealed class Game : IPlantingGame
    {
        private readonly List<string> did = [];
        private readonly List<(long At, Action What)> comes = [];

        public long Now { get; private set; } = 1_000_000;

        public uint? ChoosesFor { get; set; } = 0;

        public bool WindowOpen { get; set; }

        public bool BagsOpen { get; set; }

        public bool Asks { get; set; }

        public bool ItemMenuOpen { get; set; }

        public int? Line { get; set; } = 0;

        public bool Has { get; set; } = true;

        public bool Same { get; set; } = true;

        public int? FertilizeLine => ItemMenuOpen ? Line : null;

        public bool HandOver(uint soil, uint seed)
        {
            did.Add($"hand over {soil} and {seed}");
            At(200, () => Asks = true);
            return Has;
        }

        public bool Holds(uint soil, uint seed) => Same;

        public void Answer(bool yes)
        {
            did.Add(yes ? "yes" : "no");
            Asks = false;
            WindowOpen &= !yes;
        }

        public bool OpenItemMenu(uint item)
        {
            did.Add($"menu of {item}");
            if (Has)
            {
                At(100, () => ItemMenuOpen = true);
            }

            return Has;
        }

        public void ChooseLine(int line)
        {
            did.Add($"line {line}");
            ItemMenuOpen = false;
        }

        public void CloseItemMenu()
        {
            did.Add("close menu");
            ItemMenuOpen = false;
        }

        public void CloseWindow()
        {
            did.Add("close window");
            WindowOpen = false;
        }

        public void CloseBags()
        {
            did.Add("close bags");
            BagsOpen = false;
        }

        public void At(long ms, Action what) => comes.Add((Now + ms, what));

        public void Frame()
        {
            Now += 16;
            foreach (var due in comes.Where(c => c.At <= Now).ToList())
            {
                comes.Remove(due);
                due.What();
            }
        }

        public string Did()
        {
            var all = string.Join(", ", did);
            did.Clear();
            return all;
        }
    }
}
