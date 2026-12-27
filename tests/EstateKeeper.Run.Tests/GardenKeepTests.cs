#if QA_BUILD
using EstateKeeper.Core.Gardening;
using EstateKeeper.QA;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>Plans that keep growing a crop (mock-ups approved by Renomaly, 2026-12-26), played for months.</summary>
public sealed class GardenKeepTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const WorldPatchKind Oblong = WorldPatchKind.Oblong, Deluxe = WorldPatchKind.Deluxe, Pot = WorldPatchKind.Flowerpot;

    private static readonly Crop Onion = WorldTrial.Onion;

    // A patch of eight and four flowerpots at one home, and a patch of six at another.
    private static WorldTrial Gardens(bool automatic, Buying buys = Buying.WhatsNext)
    {
        WorldTrial trial = new([[Deluxe, Pot, Pot, Pot, Pot], [Oblong]]) { Buys = buys };
        trial.Settings.AutomaticGardening = automatic;
        return trial;
    }

    private static double Play(WorldTrial trial, Func<bool> until, int daysAtMost = 200) =>
        trial.Play(until, daysAtMost, trial.Settings.AutomaticGardening ? null : () => trial.VisitByHand());

    private static List<WorldLine> Harvests(WorldTrial trial) => [.. trial.World.Books.Lines.Where(l => l.Deed == WorldDeed.Harvested && l.Gave.ContainsKey(Onion.Item))];

    // A month is one where the player lives, as it is in the plugin.
    private static List<long> Months(WorldTrial trial) =>
        [.. trial.World.Books.Lines.Where(l => l.Gil > 0).GroupBy(l => (l.At.ToLocalTime().Year, l.At.ToLocalTime().Month)).Select(g => g.Sum(l => l.Gil))];

    private static void Fine(WorldTrial trial) => trial.Fine(null, trial.Settings.AutomaticGardening ? QaWorldHands.Who : QaWorldPlayer.Who);

    private void Say(WorldTrial trial, CrossUse plan) => output.WriteLine($"""
        {trial.Days:0} days, {Harvests(trial).Count} onions, {plan.Grown} counted, {trial.World.Books.Spent} gil: {string.Join(" ", Months(trial))} of {plan.Limits!.Gil} a month, {trial.Trips} trips, asked {trial.Asked.Count} times, stopped {trial.Forked.Count} times, refused {trial.Refused}
        {string.Join("\n", trial.Asked.Concat(trial.Forked))}
        bags {string.Join(", ", trial.World.Bags.Select(b => $"{b.Value} {GardenBooks.Name(b.Key)}"))}
        {trial.Story(40)}
        """);

    [Theory]
    [InlineData(true, Buying.ForThem, 91)]
    [InlineData(false, Buying.WhatsNext, 182)]
    public void Onions_keep_coming(bool automatic, object buys, int days)
    {
        var trial = Gardens(automatic, (Buying)buys);
        var plan = trial.Keep(Onion);
        var (limit, weekly) = (plan.Limits!.Gil, plan.Weekly);
        trial.Always = () =>
        {
            // Never more than a week ahead, and a day.
            Assert.InRange(plan.Until!.Value, trial.Time.Now.AddHours(-1), trial.Time.Now.AddDays(8.1));
            Assert.Null(plan.DoneAt);
        };
        Play(trial, () => trial.Days >= days);
        Say(trial, plan);

        // As many a week as it said, all in the flowerpots and in turns.
        var onions = Harvests(trial);
        Assert.InRange(onions.Count / ((trial.Time.Now - onions[0].At).TotalDays / 7), weekly * 0.75, weekly * 1.35);
        Assert.Equal((onions.Count, onions.Count), (plan.Grown, trial.World.Held(Onion.Item)));
        Assert.True(onions.Select(o => o.Where).Distinct().Count() == 4 && onions.All(o => trial.World.Homes[0].Patches.Any(p => p.Indoors && p.Beds[0].ToString() == o.Where)));

        // Within a month's limit without a question, about once a week in the shops, and with no more than a week's supplies left.
        Assert.All(Months(trial), gil => Assert.True(gil <= limit, $"{gil} of {limit}"));
        Assert.Empty(trial.Asked.Concat(trial.Forked));
        Assert.InRange(trial.Trips, days / 7, (days / 7 * 1.5) + 3);
        var crops = trial.World.Bags.Where(b => GardenRules.Of(b.Key) is null && !GardenRules.Crops.Any(c => c.Fruit == b.Key));
        Assert.All(crops, b => Assert.InRange(b.Value, 0, 16));
        Fine(trial);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void It_pauses_with_enough_and_goes_on_with_fewer(bool automatic)
    {
        var trial = Gardens(automatic);
        var plan = trial.Keep(Onion, enough: 4);
        Play(trial, () => plan.Full);
        Assert.InRange(trial.World.Held(Onion.Item), 4, 5);
        var (planted, spent) = (trial.Planted.Count, trial.World.Books.Spent);
        var day = trial.Days;
        Play(trial, () => trial.Days >= day + 15);
        Say(trial, plan);

        // What grew is harvested, and nothing was planted or bought.
        Assert.Equal((planted, spent), (trial.Planted.Count, trial.World.Books.Spent));
        Assert.All(trial.World.Beds, b => Assert.Equal(0u, b.Seed));
        Assert.Null(plan.DoneAt);

        // The player uses some of them.
        trial.World.Use(QaWorldPlayer.Who, Onion.Item, trial.World.Held(Onion.Item) - 3);
        Play(trial, () => trial.Planted.Count > planted, daysAtMost: 2);
        Assert.False(plan.Full);
        Fine(trial);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Finishing_it_harvests_what_grows_and_plants_nothing(bool automatic)
    {
        var trial = Gardens(automatic, automatic ? Buying.ForThem : Buying.WhatsNext);
        var plan = trial.Keep(Onion);
        Play(trial, () => trial.Days >= 30);
        var (planted, spent) = (trial.Planted.Count, trial.World.Books.Spent);
        plan.Ends = true;
        trial.Work.Plans.Changed(trial.Time.Now);
        Play(trial, () => plan.DoneAt is not null, daysAtMost: 14);
        Say(trial, plan);
        Assert.Equal((planted, spent), (trial.Planted.Count, trial.World.Books.Spent));
        Assert.All(trial.World.Beds, b => Assert.Equal(0u, b.Seed));
        Assert.Equal(Harvests(trial).Count, plan.Grown);
        Fine(trial);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_plan_for_a_set_number_goes_first(bool automatic)
    {
        var trial = Gardens(automatic);
        var keeps = trial.Keep(Onion);
        Play(trial, () => trial.Days >= 12);
        var six = trial.Start(Crops.Find(36)!, 6);
        Assert.Equal([six, keeps], trial.Work.Plans.All);
        Play(trial, () => six.DoneAt is not null, daysAtMost: 60);
        var (done, onions) = (trial.Days, Harvests(trial).Count);
        Say(trial, keeps);
        Assert.Null(keeps.DoneAt);
        Assert.True(trial.World.Held(Crops.Find(36)!.Item) >= 6);

        // The other one has all beds again.
        Play(trial, () => trial.Days >= done + 20);
        Say(trial, keeps);
        Assert.True(Harvests(trial).Count > onions);
        Assert.True(trial.World.Beds.Count(b => b.Seed != 0) >= 14);
        Fine(trial);
    }

    // The player has set a limit that doesn't last for the whole month, and doesn't answer.
    [Fact]
    public void It_waits_at_the_months_limit_and_goes_on_in_the_next_month()
    {
        var trial = Gardens(automatic: true, Buying.ForThem);
        (trial.Limit, trial.Agrees, trial.Raises) = (100_000, false, false);
        var plan = trial.Keep(Onion);
        Play(trial, () => trial.Time.Now.ToLocalTime().Month == 4);
        Say(trial, plan);
        Assert.All(Months(trial), gil => Assert.True(gil <= 100_000, $"{gil}"));
        Assert.True(Months(trial).Count == 3 && Harvests(trial).Count > 0);
        Assert.Equal(100_000, plan.Limits!.Gil);
        Fine(trial);
    }

    [Fact]
    public void It_goes_on_after_a_restart_and_with_fish_meal()
    {
        var trial = Gardens(automatic: true, Buying.ForThem);
        trial.Feeds = CrossFeeding.Daily;
        var plan = trial.Keep(Onion);
        var visits = 0;
        trial.Always = () =>
        {
            if (++visits % 9 == 0)
            {
                trial.Restart();
            }
        };
        Play(trial, () => trial.Days >= 60);
        plan = Assert.Single(trial.Work.Plans.All);
        Say(trial, plan);
        var fed = trial.World.Books.Lines.Count(l => l.Deed == WorldDeed.Fertilized);
        output.WriteLine($"{fed} Fish Meal, {plan.Weekly:0.00} a week");
        Assert.True(fed > 300, $"{fed}");
        Assert.InRange(trial.World.Held(TendPlan.Fertilizer), 0, 150);
        Assert.InRange(plan.Grown, 10, 30);
        Assert.Equal(Harvests(trial).Count, plan.Grown);
        Assert.Empty(trial.Asked.Concat(trial.Forked));
        Fine(trial);
    }
}
#endif
