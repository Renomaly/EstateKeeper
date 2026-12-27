#if QA_BUILD
using EstateKeeper.Core.Gardening;
using EstateKeeper.QA;
using EstateKeeper.Qa;
using Xunit.Abstractions;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// Crosses the player chooses for beds outside the plans, beside crops that grow there already (Renomaly, 2026-12-26: "Old World
/// Figs already planted in cross plant positions. Other spots empty."). They go on for weeks, with rounds and by hand, and every
/// seed is planted beside a partner that's there.
/// </summary>
public sealed class GardenOwnCrossTests(ITestOutputHelper output)
{
    private const uint Topsoil = 7766;

    private static readonly Crop Fig = Crops.Find(65)!, Lemon = Crops.Find(14)!, Bean = Crops.Find(36)!;

    // Figs stand in every other bed when EstateKeeper first sees the garden.
    private static WorldTrial Figs(WorldPatchKind kind, bool automatic)
    {
        var trial = new WorldTrial([[kind]], before: world =>
        {
            foreach (var bed in world.Homes[0].Patches[0].Beds.Where(b => b.Number % 2 == 1))
            {
                world.Plant(QaWorldPlayer.Who, bed, Fig.Seed, Topsoil, fromBags: false);
            }
        });
        trial.Settings.AutomaticGardening = automatic;
        foreach (var item in new[] { Fig.Seed, Lemon.Seed, Topsoil })
        {
            trial.World.Give(item, 200);
        }

        trial.Player.Look();
        return trial;
    }

    private static QaWorldCrosses Crosses(WorldTrial trial) => new(trial.Work, trial.Gardens);

    private static List<WorldLine> Plantings(WorldTrial trial, int from) => [.. trial.World.Books.Lines.Skip(from).Where(l => l.Deed == WorldDeed.Planted)];

    // They come by twice a day for some days.
    private static void Pass(WorldTrial trial, int days, bool automatic)
    {
        for (var n = 0; n < days * 2; n++)
        {
            if (automatic)
            {
                trial.Visit();
            }
            else
            {
                trial.VisitByHand();
            }

            trial.Tick(12 * 3_600);
        }
    }

    [Theory]
    [InlineData(WorldPatchKind.Round, true)]
    [InlineData(WorldPatchKind.Oblong, true)]
    [InlineData(WorldPatchKind.Deluxe, true)]
    [InlineData(WorldPatchKind.Round, false)]
    [InlineData(WorldPatchKind.Oblong, false)]
    [InlineData(WorldPatchKind.Deluxe, false)]
    public void A_cross_for_the_empty_beds_goes_on_and_every_seed_has_its_partner(WorldPatchKind kind, bool automatic)
    {
        var trial = Figs(kind, automatic);
        var from = trial.World.Books.Lines.Count;
        var patch = trial.Homes[0].Garden!.Planters[0];

        // Nothing is planted by itself.
        Pass(trial, 1, automatic);
        Assert.Empty(Plantings(trial, from));

        // It names what can come out. The game's own rules agree that these two give it.
        var ideas = Crosses(trial).Ideas(trial.Homes[0], patch);
        Assert.Contains(ideas, r => r.Gives == Bean && r.Seeds.Any(s => s.Crop == Lemon));
        Assert.Equal(19, ideas.Count);
        Assert.Null(Crosses(trial).Cross("1.1", [$"{Lemon.Seed}", $"{Bean.Seed}", $"{Topsoil}"]));
        Pass(trial, 28, automatic);

        var plantings = Plantings(trial, from);
        output.WriteLine(string.Join("\n", plantings));
        Assert.All(plantings, l => Assert.True(l.Note.Contains(" beside Old World Fig", StringComparison.Ordinal) || l.Note.Contains(" beside Sun Lemon", StringComparison.Ordinal), $"without a partner: {l}"));

        // Both take five days: that's at least four times for each bed.
        Assert.True(plantings.Count >= patch.Beds.Count * 4, $"{plantings.Count} plantings");
        Assert.True(trial.World.Held(Bean.Seed) > 0);
        Assert.Empty(trial.World.Books.Judge(trial.World, automatic ? QaWorldHands.Who : QaWorldPlayer.Who, null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Once_means_once(bool automatic)
    {
        var trial = Figs(WorldPatchKind.Deluxe, automatic);
        var from = trial.World.Books.Lines.Count;
        Assert.Null(Crosses(trial).Cross("1.1", [$"{Lemon.Seed}", $"{Bean.Seed}", $"{Topsoil}", "once"]));
        Pass(trial, 16, automatic);
        var plantings = Plantings(trial, from);
        Assert.Equal(["2", "4", "6", "8"], plantings.Select(l => l.Where[^1..]).Order());
        Assert.All(trial.Homes[0].Garden!.Planters[0].Beds, b => Assert.Equal(BedLook.Empty, b.Look));
    }

    [Theory]
    [InlineData("replant", true)]
    [InlineData("keep", true)]
    [InlineData("harvest", true)]
    [InlineData("replant", false)]
    [InlineData("keep", false)]
    [InlineData("harvest", false)]
    public void A_crop_that_is_ready_first_loses_no_cross(string way, bool automatic)
    {
        // The figs have a day's start.
        var trial = Figs(WorldPatchKind.Deluxe, automatic);
        Pass(trial, 1, automatic);
        Assert.Null(Crosses(trial).Cross("1.1", [$"{Lemon.Seed}", $"{Bean.Seed}", $"{Topsoil}", "once"]));
        trial.World.Luck = GardenLuck.Average();
        var crossed = 0;
        while (Crosses(trial).Early("1.1", way) is not null)
        {
            Assert.True(trial.Days < 9, "the figs were never ready first");

            // Until then they only water and plant.
            foreach (var step in trial.Work.Gardener.All(trial.Homes[0], null, trial.Time.Now).Where(s => s.Job is TendJob.Water or TendJob.Plant && !s.Awaits).ToList())
            {
                trial.Player.Do(step.Job, step.Planter, step.Bed.Number, step.Crop, step.Soil);
                crossed += step.Job == TendJob.Plant ? 1 : 0;
            }

            trial.Tick(6 * 3_600);
            trial.Player.Look();
        }

        Assert.Equal(4, crossed);
        var from = trial.World.Books.Lines.Count;
        var seeds = trial.World.Held(Bean.Seed);
        Pass(trial, 2, automatic);
        var done = trial.World.Books.Lines.Skip(from).ToList();
        output.WriteLine(string.Join("\n", done));
        var figs = done.Count(l => l.Deed == WorldDeed.Harvested && l.Where[^1..] is "1" or "3" or "5" or "7");
        Assert.Equal(way == "keep" ? 0 : 4, figs);

        // The lemons' crosses were decided when they were planted, whatever happened to the figs since.
        Pass(trial, 5, automatic);
        Assert.True(trial.World.Held(Bean.Seed) - seeds >= 3, $"{trial.World.Held(Bean.Seed) - seeds} seeds");
        Assert.All(Plantings(trial, from), l => Assert.Contains(" beside ", l.Note, StringComparison.Ordinal));
        Assert.Equal(way switch { "replant" => 4, "keep" => 4, _ => 0 }, Plantings(trial, from).Count switch { >= 4 => 4, var few => few });
    }

    [Fact]
    public void A_plans_beds_are_not_offered()
    {
        var trial = new WorldTrial([[WorldPatchKind.Oblong]]);
        trial.Start(WorldTrial.Onion, 4);
        Assert.Empty(Crosses(trial).Ideas(trial.Homes[0], trial.Homes[0].Garden!.Planters[0]));
        Assert.NotNull(Crosses(trial).Cross("1.1", [$"{Lemon.Seed}", $"{Bean.Seed}", $"{Topsoil}"]));
    }
}
#endif
