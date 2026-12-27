using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Core.Tests;

/// <summary>
/// "A plan suggests it in two cases: you pause for longer than the crops can go without water, or a second patch can take the
/// first one's place between two stages" (specification approved by Renomaly, 2026-12-26).
/// </summary>
public sealed class StoreNoteTests
{
    private const int Mimett = 46, Kukuru = 36, Onion = 50;

    private static readonly DateTimeOffset Now = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero);

    private readonly Estate home = new() { Id = Guid.NewGuid(), Nickname = "Amberdome", Kind = EstateKind.PersonalHouse, Garden = new() };

    private readonly CrossUse use = new() { Target = Onion, Wanted = 10, Crops = true, StartedAt = Now.AddDays(-9), Early = Now.AddDays(30), Late = Now.AddDays(40) };

    private static Crop Crop(int id) => Crops.Find(id)!;

    // Mimett in every other bed for the next step, planted some days ago, and the plan plants beside it later.
    private Planter Patch(int number, double planted, double next)
    {
        var patch = home.Garden!.Planter(PlanterKind.Deluxe, number);
        patch.Beds.ForEach(b => b.See(BedLook.Empty, null, Now.AddDays(-20)));
        foreach (var bed in new[] { 1, 3, 5, 7 })
        {
            patch.Plant(bed, Crop(Mimett), Soils.Best.Item, Now.AddDays(planted));
            patch.Beds[bed - 1].Water(Now.AddHours(-2));
        }

        use.Plantings.Add(new() { Step = 1, Home = home.Id, Patch = number, Crop = Mimett, Beside = Kukuru, Gives = Onion, Beds = [1, 3, 5, 7], Stays = true, From = Now.AddDays(planted), To = Now.AddDays(next + 5), PlantedAt = Now.AddDays(planted) });
        use.Plantings.Add(new() { Step = 2, Home = home.Id, Patch = number, Crop = Kukuru, Beside = Mimett, Gives = Onion, Beds = [2, 4, 6, 8], From = Now.AddDays(next), To = Now.AddDays(next + 5) });
        return patch;
    }

    private IReadOnlyList<StoreNote> Notes(double days = 0, bool another = true) =>
        StoreNote.For(use, new(use, [home], Now.AddDays(days)), new(Now.AddDays(days), TimeZoneInfo.Utc), another);

    [Fact]
    public void APauseLongerThanTheCropsCanGoWithoutWater()
    {
        var patch = Patch(1, -1, 3);
        Assert.Empty(Notes());
        use.Paused = true;
        var note = Assert.Single(Notes());
        var dry = BedReading.Of(patch.Beds[0], Now).WaterBy!.Value;
        Assert.Equal(("Pausing for longer?", $"Its crops need water by {new GardenClock(Now, TimeZoneInfo.Utc).Date(dry)}. In the outdoor storeroom they need none, and they don't grow."), (note.Title, note.Text));
        Assert.Same(patch, note.Planter);

        // Once it's there, nothing dries any more.
        Storeroom.Put(home, patch, Now);
        Assert.Equal(("The patch is in the storeroom", "The plan's dates move along until it's back at Amberdome."), Said(Assert.Single(Notes())));
    }

    [Fact]
    public void TheOneThatDriesFirstSaysHowLong()
    {
        Patch(1, -1, 3);
        var second = Patch(2, -1, 3);
        second.Beds[2].Water(Now.AddDays(-0.5));
        use.Paused = true;
        Assert.Same(second, Assert.Single(Notes()).Planter);
    }

    [Theory]
    [InlineData(-9, 15, true, true)]
    [InlineData(-9, 15, false, false)]
    [InlineData(-9, 2, true, false)]
    [InlineData(-1, 15, true, false)]
    public void AnotherPatchCanTakeItsPlaceBetweenTwoStages(double planted, double next, bool another, bool says)
    {
        var patch = Patch(1, planted, next);
        var notes = Notes(another: another);
        if (!says)
        {
            Assert.Empty(notes);
            return;
        }

        Assert.Equal(("Nothing grows in the patch until Sun 10 Jan", "You have another garden patch. Store this one with its crops, and grow something else in the other one until then."), Said(Assert.Single(notes)));
        Assert.Same(patch, notes[0].Planter);
    }

    [Fact]
    public void AnEmptyPatchCanBeUsedAsItIs()
    {
        var patch = Patch(1, -9, 15);
        patch.Beds.ForEach(b => b.Clear(Now));
        use.Plantings.RemoveAt(0);
        Assert.Empty(Notes());
    }

    // Ripe crops lose no time in the storeroom, so nothing is late until the plan needs them again.
    [Fact]
    public void OneWhereNothingGrowsMovesNoDateUntilItIsNeeded()
    {
        var patch = Patch(1, -9, 15);
        PatchBook book = new([use], null, null);
        Storeroom.Put(home, patch, Now);
        Storeroom.Keep([home], book, Now.AddDays(6));
        Storeroom.Keep([home], book, Now.AddDays(14));
        Assert.Equal((Now.AddDays(40), Now.AddDays(15)), (use.Late, use.Plantings[1].From));
        Assert.Equal(("The patch is in the storeroom", "The plan needs it at Amberdome again on Sun 10 Jan."), Said(Assert.Single(Notes(14))));

        Storeroom.Keep([home], book, Now.AddDays(18));
        Assert.Equal((Now.AddDays(43), Now.AddDays(18)), (use.Late, use.Plantings[1].From));
        Assert.Equal("The plan goes on there once it's back at Amberdome.", Assert.Single(Notes(18)).Text);

        Storeroom.Back(home, patch, 1, book, Now.AddDays(18));
        Assert.All(patch.Beds.Where(b => b.Growing is not null), b => Assert.Equal(BedState.Ready, BedReading.Of(b, Now.AddDays(18)).State));
        Assert.Empty(Notes(18));
    }

    [Fact]
    public void SeveralAreSaidAtOnce()
    {
        var patches = new[] { Patch(1, -1, 3), Patch(2, -9, 15), Patch(3, -1, 3) };
        foreach (var patch in patches)
        {
            Storeroom.Put(home, patch, Now);
        }

        Assert.Equal(("Patches 1, 2 and 3 are in the storeroom", "The plan's dates move along until they're back at Amberdome."), Said(Assert.Single(Notes())));
        Assert.Equal(("Patches 1, 2 and 3 are in the storeroom", "3 patches stored"), (StoreNote.Line(home), StoreNote.Brief(home)));
        Assert.Equal(("Patch 2 is in the storeroom", "Since Sat 26 Dec, with 4 crops. They don't grow there and need no water."), StoreNote.Of(home, patches[1], new(Now, TimeZoneInfo.Utc)));

        // The garden still has its place on the pages, with nothing to do in it.
        GardenPage page = new(home.Garden!, Now, TimeZoneInfo.Utc, c => c.Id.ToString());
        Assert.Equal(("In the storeroom", "In the storeroom", "Three deluxe patches", "24 beds", false), (page.Line.Text.Words, page.Updated.Words, page.Holds, page.HoldsBriefly, page.Learning));
        use.DoneAt = Now;
        Assert.Empty(Notes());
    }

    private static (string Title, string Text) Said(StoreNote note) => (note.Title, note.Text);
}
