#if DEV_BUILD || QA_BUILD
using System.Reflection;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>Gardening as DalamudQA records it in the Dev build, and as it has the QA build work through a recording.</summary>
public sealed class GardenRecordTests
{
#if DEV_BUILD
    // Without the plugin around it, of which a tap uses nothing.
    private static GardenTender Gardener(IGardenHands? hands = null)
    {
        var gardener = (GardenTender)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(GardenTender));
        gardener.Hands = hands;
        return gardener;
    }

    /// <summary>Plants one bed and fertilizes it, with and without someone listening.</summary>
    [Fact]
    public void Listening_changes_nothing_and_hears_everything_in_order()
    {
        var alone = new Garden();
        alone.Plants(GardenReplay.Hands(alone, alone, () => alone.Ticks, () => alone.Now));
        Assert.Equal(["Click", "Choose 0", "HandOver", "Agree", "Click", "Choose 0", "Open 7767", "Line 1"], alone.Did);

        var garden = new Garden();
        var gardener = Gardener(GardenReplay.Hands(garden, garden, () => garden.Ticks, () => garden.Now));
        var own = gardener.Hands;
        var tap = new Dev.GardenTap(gardener, () => garden, () => garden, () => garden.Now, () => garden.Ticks);
        List<string> heard = [];
        Assert.Null(tap.Tap((type, real) => Ear.On(type, real, heard)));
        Assert.NotSame(own, gardener.Hands);
        garden.Plants(gardener.Hands!);
        Assert.Equal(alone.Did, garden.Did);
        Assert.Equal(
            ["IGardenHands.Begin", "IBedGame.Click", "IBedNotes.Seen 1", "IBedGame.Choose", "IPlantingGame.HandOver", "IPlantingGame.Answer", "IBedNotes.Seen 2", "IBedNotes.Planted 1", "IBedNotes.Watered 1", "IGardenHands.LetGo",
             "IGardenHands.Begin", "IBedGame.Click", "IBedNotes.Seen 3", "IBedGame.Choose", "IPlantingGame.OpenItemMenu", "IPlantingGame.ChooseLine", "IBedNotes.Fertilized 1", "IGardenHands.LetGo"],
            heard.Where(h => !h.EndsWith(" 0", StringComparison.Ordinal)));

        // Afterwards it's as it was before.
        Assert.Null(tap.Tap(null));
        Assert.Same(own, gardener.Hands);
    }

    [Fact]
    public void It_does_not_start_in_the_middle_of_a_round()
    {
        var garden = new Garden();
        var gardener = Gardener();
        Assert.NotNull(new Dev.GardenTap(gardener, () => garden, () => garden, () => garden.Now).Tap((_, real) => real));
        gardener.Hands = GardenReplay.Hands(garden, garden, () => garden.Ticks, () => garden.Now);
        typeof(GardenTender).GetProperty(nameof(GardenTender.Last))!.SetValue(gardener, (Guid.Empty, new TendRun(gardener.Hands, [new(new Planter(), new Bed(), TendJob.Look, null)], null)));
        var own = gardener.Hands;
        Assert.NotNull(new Dev.GardenTap(gardener, () => garden, () => garden, () => garden.Now).Tap((_, real) => real));
        Assert.Same(own, gardener.Hands);
    }
#endif
#if QA_BUILD
    /// <summary>The bed of a replay knows what the recorded one knew, no sooner: otherwise the real hands would do something else.</summary>
    [Fact]
    public void A_replay_tells_the_bed_what_was_known_of_it()
    {
        var garden = new Garden { Offers = [BedLine.Fertilize, BedLine.Tend, BedLine.Quit] };
        var notes = new Told();
        var tell = GardenReplay.Play(GardenReplay.List, type =>
            type == typeof(Func<long>) ? () => garden.Ticks : type == typeof(Func<DateTimeOffset>) ? () => garden.Now : type == typeof(IBedNotes) ? notes : garden)!;
        string Work()
        {
            garden.Pass();
            return tell("Work", [])!;
        }

        // An earlier bed was seen, which says nothing about this one.
        notes.Seen = 4;
        tell("Begin", ["Water", "21", "0"]);
        Assert.Equal("None", tell("Hindered", []));
        while (garden.Menu is null)
        {
            Assert.Equal("Busy", Work());
        }

        (notes.Seen, notes.Look, notes.Crop) = (5, BedLook.Well, 21);
        while (garden.Did[^1] != "Choose 1")
        {
            Assert.Equal("Busy", Work());
        }

        notes.Watered++;
        Assert.Equal("Done", Work());
        tell("LetGo", []);

        // The same bed that wasn't seen anew is left alone.
        tell("Begin", ["Water", "21", "0"]);
        var said = "Busy";
        while (said == "Busy")
        {
            said = Work();
        }

        Assert.Equal("NotAsExpected", said);
        Assert.Null(GardenReplay.Play("something-else", _ => garden));
    }

    private sealed class Told : IBedNotes
    {
        public BedLook Look { get; set; }

        public int Crop { get; set; }

        public int Seen { get; set; }

        public int Planted { get; set; }

        public int Watered { get; set; }

        public int Fertilized { get; set; }
    }
#endif

    /// <summary>A little garden with one bed. Its menus open and close at once.</summary>
    private sealed class Garden : IBedGame, IPlantingGame
    {
        private readonly Bed bed = new() { Look = BedLook.Empty };
        private bool open, bags, asks, menu;

        public List<string> Did { get; } = [];

        public long Ticks { get; private set; } = 50_000;

        public DateTimeOffset Now => new DateTimeOffset(2027, 1, 2, 3, 0, 0, TimeSpan.Zero).AddMilliseconds(Ticks);

        public IReadOnlyList<BedLine?> Offers { get; set; } = [BedLine.Plant, BedLine.Quit];

        public TendEnd Hindered => TendEnd.None;

        public bool Free => true;

        public (DateTimeOffset At, bool ForToday)? Refusal => null;

        public bool HasRoom => true;

        public bool Talks => false;

        bool IBedGame.Asks => false;

        public IReadOnlyList<BedLine?>? Menu { get; private set; }

        public uint? ChoosesFor { get; private set; }

        public bool WindowOpen => open;

        public bool BagsOpen => bags;

        bool IPlantingGame.Asks => asks;

        public bool ItemMenuOpen => menu;

        public int? FertilizeLine => menu ? 1 : null;

        public void Pass() => Ticks += 16;

        public void Plants(IGardenHands hands)
        {
            foreach (var job in new[] { TendJob.Plant, TendJob.Fertilize })
            {
                hands.Begin(new TendStep(new Planter { Beds = [bed] }, bed, job, Crops.Find(21), Soils.Potting));
                for (var frames = 0; hands.Work() != TendReply.Done; frames++)
                {
                    Assert.True(frames < 1_000, string.Join(", ", Did));
                    Pass();
                }

                hands.LetGo();
            }
        }

        public bool? Reaches(TendStep step) => true;

        public TendEnd Approach(TendStep step) => TendEnd.None;

        public void Stay()
        {
        }

        public void Click(TendStep step)
        {
            Did.Add("Click");
            bed.SeenAt = Now;
            Menu = Offers;
        }

        public void HearOn() => Did.Add("HearOn");

        public void Choose(int line)
        {
            Did.Add($"Choose {line}");
            (open, bags, ChoosesFor) = Menu![line] switch { BedLine.Plant => (true, false, PlantingHands.PlantsBed), BedLine.Fertilize => (false, true, PlantingHands.Fertilizes), _ => (false, false, 0u) };
            Menu = null;
        }

        void IBedGame.Answer(bool yes) => Did.Add("Answer");

        public bool Give(TendStep step) => throw new InvalidOperationException("the planting window has its own hands");

        public void TakeBack() => throw new InvalidOperationException("the planting window has its own hands");

        public bool HandOver(uint soil, uint seed)
        {
            Did.Add("HandOver");
            return asks = true;
        }

        public bool Holds(uint soil, uint seed) => true;

        void IPlantingGame.Answer(bool yes)
        {
            Did.Add(yes ? "Agree" : "Refuse");
            (open, asks) = (false, false);
            bed.Plant(Crops.Find(21)!, Soils.Potting, Now);
            bed.SeenAt = Now;
            Offers = [BedLine.Fertilize, BedLine.Tend, BedLine.Remove, BedLine.Quit];
        }

        public bool OpenItemMenu(uint item)
        {
            Did.Add($"Open {item}");
            return menu = true;
        }

        public void ChooseLine(int line)
        {
            Did.Add($"Line {line}");
            (menu, bags) = (false, false);
            bed.Fertilized++;
        }

        public void CloseItemMenu() => Did.Add("CloseItemMenu");

        public void CloseWindow() => Did.Add("CloseWindow");

        public void CloseBags() => Did.Add("CloseBags");
    }

#if DEV_BUILD
    /// <summary>What DalamudQA does, without its list: notes what's done, and each count that changes.</summary>
    public class Ear : DispatchProxy
    {
        private readonly Dictionary<string, string> known = [];
        private object real = null!;
        private string name = string.Empty;
        private List<string> heard = null!;

        public static object On(Type type, object real, List<string> heard)
        {
            var ear = (Ear)Create(type, typeof(Ear));
            (ear.real, ear.name, ear.heard) = (real, type.Name, heard);
            return ear;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? with)
        {
            var member = $"{name}.{method!.Name.Replace("get_", string.Empty, StringComparison.Ordinal)}";
            if (method.ReturnType == typeof(void) ? member != "IBedGame.Stay" : member is "IPlantingGame.HandOver" or "IPlantingGame.OpenItemMenu")
            {
                heard.Add(member);
            }

            var gave = method.Invoke(real, with);
            if (gave is int count && name == nameof(IBedNotes) && !member.EndsWith("Crop", StringComparison.Ordinal) && known.GetValueOrDefault(member) != $"{count}")
            {
                heard.Add($"{member} {known[member] = $"{count}"}");
            }

            return gave;
        }
    }
#endif
}
#endif
