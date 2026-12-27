#if QA_BUILD
using System.Reflection;
using Dalamud.Plugin.Services;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;
using EstateKeeper.Core.Storage;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// Shopping trips for growing plans: a stage, a limit that's reached, a price that rises, a trip that breaks off, and two
/// plans that need the same soil (specification approved by Renomaly, 2026-12-26). <see cref="GardenSuppliesTests"/> plays
/// whole plans with them.
/// </summary>
public sealed class PlanRunTests
{
    private const uint Seeds = 8183, Topsoil = 7766, PottingSoil = 16026, OtherSeeds = 7756;

    static PlanRunTests() => typeof(Plugin).GetProperty("Log", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, DispatchProxy.Create<IPluginLog, ShoppingRunTests.SilentLog>());

    [Fact]
    public void A_stage_is_bought_as_its_list_says()
    {
        var trial = new Trial("plan-stage");
        trial.Shop();

        Assert.All(trial.Run.Report!, line => Assert.Null(line.Problem));
        Assert.Equal((3, 4, 5), (trial.Sim.Held(PottingSoil), trial.Sim.Held(Seeds), trial.Sim.Held(Topsoil)));

        // The merchant takes no tax, the market board does.
        Assert.Equal(120 + Taxed(250) + Taxed(750) + Taxed(3_000) + Taxed(4_500), trial.Spent);
        Assert.Equal(trial.Spent, trial.PaidBy(0));
    }

    [Fact]
    public void Nothing_is_bought_beyond_a_plans_limit()
    {
        var trial = new Trial("plan-limit-reached");
        trial.Shop();

        Assert.Equal(3, trial.Sim.Held(Topsoil));
        Assert.Equal("1,050 gil is more than the 50 left for Ten Thavnairian Onions", trial.Run.Report!.Single(l => l.Name == $"Item {Topsoil}").Problem);

        // What still fits is bought.
        Assert.Equal(2, trial.Sim.Held(Seeds));
        Assert.InRange(trial.Spent, 3_150, 3_200);
        Assert.Equal(trial.Spent, trial.PaidBy(0));
    }

    [Fact]
    public void A_price_that_rises_never_takes_a_plan_over_its_limit()
    {
        var trial = new Trial("plan-price-rises");
        trial.Shop();

        Assert.Equal(3, trial.Sim.Held(Topsoil));
        Assert.Equal(1_050 + (2 * Taxed(1_090)), trial.Spent);
        Assert.Contains("left for Ten Thavnairian Onions", Assert.Single(trial.Run.Report!).Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void After_a_trip_that_broke_off_nothing_is_bought_twice()
    {
        var trial = new Trial("plan-breaks-off");
        trial.Shop(stopWhen: () => trial.Sim.Held(Topsoil) == 2);
        Assert.True(trial.Run.Running);
        Assert.True(CrossTrip.Note(trial.Plans[0], trial.Lists[0], trial.Data.ActiveRun!, DateTimeOffset.UtcNow));

        // The game closed. EstateKeeper has only what it saved, and reads the same trip again.
        trial.Restart();
        Assert.False(CrossTrip.Note(trial.Plans[0], trial.Lists[0], trial.Data.ActiveRun!, DateTimeOffset.UtcNow));
        Assert.Equal(2_100, Assert.Single(trial.Plans[0].Trips).Gil);

        trial.Shop();
        CrossTrip.Note(trial.Plans[0], trial.Lists[0], trial.Data.ActiveRun!, DateTimeOffset.UtcNow);
        Assert.Equal(4, trial.Sim.Held(Topsoil));
        Assert.Equal([2_100L, 2_100L], trial.Plans[0].Trips.Select(t => t.Gil));
        Assert.Equal(trial.Spent, trial.Plans[0].Trips.Sum(t => t.Gil));
        Assert.InRange(trial.Spent, 1, trial.Scenario.Lists[0].Left!.Value);
    }

    [Fact]
    public void Two_plans_that_need_the_same_soil_each_pay_for_their_own()
    {
        var trial = new Trial("plans-share-soil");
        trial.Shop();

        Assert.All(trial.Run.Report!, line => Assert.Null(line.Problem));
        Assert.Equal((6, 1, 2), (trial.Sim.Held(Topsoil), trial.Sim.Held(Seeds), trial.Sim.Held(OtherSeeds)));
        Assert.Equal(3_150 + Taxed(20), trial.PaidBy(0));
        Assert.Equal(3_150 + Taxed(600), trial.PaidBy(1));
        Assert.Equal(trial.Spent, trial.PaidBy(0) + trial.PaidBy(1));
        Assert.All(trial.Scenario.Lists, (list, n) => Assert.InRange(trial.PaidBy(n), 1, list.Left!.Value));
    }

    // What a listing costs with its tax of 5 percent. The simulated board rounds it up.
    private static long Taxed(long gil) => gil + ((gil + 19) / 20);

    private sealed class Trial
    {
        private long now = 1_000_000;
        private readonly uint gil;

        public Trial(string scenario)
        {
            Scenario = ShoppingScenario.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Scenarios", scenario + ShoppingScenario.FileSuffix)));
            Sim = new SimulatedShopping(() => now, (_, _) => { });
            Sim.Load(Scenario);
            gil = Sim.Gil;
            Lists = [.. Scenario.Lists.Select((_, n) => new Guid(n + 1, 0, 0, new byte[8]))];
            Plans = [.. Scenario.Lists.Select(_ => new CrossUse())];
        }

        public ShoppingScenario Scenario { get; }

        public SimulatedShopping Sim { get; }

        public EstateData Data { get; private set; } = new();

        public ShoppingRun Run { get; private set; } = null!;

        public IReadOnlyList<Guid> Lists { get; }

        public IReadOnlyList<CrossUse> Plans { get; }

        public long Spent => gil - Sim.Gil;

        /// <summary>Gets what the trip cost one of the plans.</summary>
        public long PaidBy(int list) => Data.ActiveRun!.Parts().Where(p => p.ProjectId == Lists[list]).Sum(p => p.Gil);

        /// <summary>Everything goes through the file, as when the game closes.</summary>
        public void Restart() => Data = System.Text.Json.JsonSerializer.Deserialize<EstateData>(System.Text.Json.JsonSerializer.Serialize(Data))!;

        /// <summary>A trip for what the lists still lack, as the review has it.</summary>
        public void Shop(Func<bool>? stopWhen = null)
        {
            var host = new FakeHost { Data = Data };
            var held = Sim.HeldItems();
            List<RunShare> shares = [];
            foreach (var (list, n) in Scenario.Lists.Select((l, n) => (l, n)))
            {
                foreach (var item in list.Items)
                {
                    var there = Math.Min(item.Quantity, held.GetValueOrDefault(item.ItemId));
                    held[item.ItemId] = held.GetValueOrDefault(item.ItemId) - there;
                    if (item.Quantity > there)
                    {
                        shares.Add(new(Lists[n], item.ItemId, item.Quantity - there));
                    }
                }
            }

            var prices = Scenario.Lists.SelectMany(l => l.Items).DistinctBy(i => i.ItemId).ToDictionary(i => i.ItemId, i => i.Price);
            var lacks = shares.GroupBy(s => s.ItemId).Select(g => (Item: g.Key, Count: g.Sum(s => s.Quantity))).ToList();
            List<ShoppingStop<ShoppingRun.Merchant>> merchants = [];
            foreach (var merchant in Scenario.Merchants)
            {
                host.Spots[merchant.NpcId] = merchant.AllSpots;
                host.Lines[merchant.ShopId] = [.. merchant.Items.Select(i => (i.ItemId, i.Name ?? $"Item {i.ItemId}"))];
                merchants.Add(new(
                    new(new(merchant.Name, "Limsa Lominsa Lower Decks", Sim.MerchantTerritory, 0, merchant.X, merchant.Z, string.Empty, merchant.NpcId, merchant.Y), merchant.ShopId),
                    [.. lacks.Where(w => merchant.Items.Exists(i => i.ItemId == w.Item)).Select(w => new ShoppingNeed(w.Item, $"Item {w.Item}", w.Count, prices[w.Item]))]));
            }

            List<MarketNeed> board = [.. lacks.Where(w => !Scenario.Merchants.Exists(m => m.Items.Exists(i => i.ItemId == w.Item))).Select(w => new MarketNeed(w.Item, $"Item {w.Item}", w.Count, prices[w.Item], "Adamantoise"))];
            var cost = board.Sum(b => MarketRun.WithTax(b.Price) * b.Quantity);
            List<RunCap> caps = [.. Scenario.Lists.Select((l, n) => (l, n)).Where(l => l.l.Left is not null).Select(l => new RunCap(Lists[l.n], l.l.Name, l.l.Left!.Value - Plans[l.n].Trips.Sum(t => t.Gil)))];
            Run = new ShoppingRun(null!, Sim, host, new ShoppingAutomation(true));
            Run.Start(
                new ShoppingRun.RunPlan(new Dictionary<uint, IReadOnlyList<WorldPrice>>(), new ShoppingRoute<ShoppingRun.Merchant>(merchants, []), [new MarketStop("Adamantoise", "Aether", board)], [], false, [], [], cost),
                cap: 10,
                goHome: false,
                keepAtLeast: 100_000,
                about: new ShoppingRun.RunContext(Lists[0], "Balanced", "Region", null, 0, null!)
                {
                    Lists = Lists.Count == 1 ? [] : [.. Scenario.Lists.Select((l, n) => new ShoppingRun.RunList(Lists[n], l.Name, () => (0, 0)))],
                    Shares = Lists.Count == 1 ? [] : shares,
                    Caps = caps,
                });
            for (var end = now + 600_000; now < end && Run.Running && !Run.Paused && stopWhen?.Invoke() != true;)
            {
                now += 250;
                Run.Tick();
            }
        }
    }
}
#endif
