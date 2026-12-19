#if QA_BUILD
using System.Reflection;
using Dalamud.Plugin.Services;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// Runs that buy one item in both qualities (Decorate and Shopping restructure, phase 3; Renomaly chose "buy each
/// quality separately", 2026-12-19): the NQ and HQ needs stay apart through the run, its fallback worlds, its record
/// and the share each list gets. Simulated results, like <see cref="SimulatedRunTests"/>.
/// </summary>
public sealed class MixedQualityRunTests
{
    private const uint Camise = 2997;
    private const long Start = 10_000_000;
    private static readonly uint CamiseHq = MixedQuality.Of(Camise, true);
    private static readonly Guid NqList = Guid.NewGuid();
    private static readonly Guid HqList = Guid.NewGuid();
    private static readonly Guid AnyList = Guid.NewGuid();

    static MixedQualityRunTests()
    {
        typeof(Plugin).GetProperty("Log", BindingFlags.Static | BindingFlags.NonPublic)!
            .SetValue(null, DispatchProxy.Create<IPluginLog, ShoppingRunTests.SilentLog>());
    }

    [Fact]
    public void Each_quality_is_bought_only_from_its_own_listings_and_shared_to_its_lists()
    {
        var t = Run("mixed-quality", Plan(hqWanted: 2));

        Assert.False(t.Run.Running);
        Assert.Equal(5, t.Sim.Held(Camise));

        // The cheap NQ stack serves the NQ need; the HQ stack only the HQ need. The dearer NQ stack is left alone.
        Assert.Equal(["3x 2997 at 40 on Adamantoise: Taken", "2x 2997 at 150 on Adamantoise: Taken"], t.Buys);
        var report = t.Run.Report!;
        Assert.Equal((3, 3), Line(report, "Hempen Camise (NQ)"));
        Assert.Equal((2, 2), Line(report, "Hempen Camise (HQ)"));

        var record = t.Run.LastRecord!;
        Assert.Empty(record.Unresolved());
        Assert.False(record.Lines.Single(l => l.Name == "Hempen Camise (NQ)").Hq);
        Assert.True(record.Lines.Single(l => l.Name == "Hempen Camise (HQ)").Hq);
        Assert.All(record.Lines, l => Assert.Equal(Camise, l.ItemId));

        // NQ only gets its two, Any its one, HQ only both HQ pieces: nothing is counted for two lists.
        Assert.Equal([(NqList, 2, 2), (HqList, 2, 2), (AnyList, 1, 1)], record.Projects.Select(p => (p.ProjectId!.Value, p.Wanted, p.Bought)));
    }

    [Fact]
    public void A_short_hq_need_does_not_hold_back_the_nq_need_and_stays_to_buy_on_its_own()
    {
        var t = Run("mixed-quality-partial", Plan(hqWanted: 2));

        Assert.False(t.Run.Running);
        Assert.Equal(["3x 2997 at 99 on Adamantoise: Taken", "1x 2997 at 150 on Adamantoise: Taken"], t.Buys);
        Assert.Equal((3, 3), Line(t.Run.Report!, "Hempen Camise (NQ)"));
        Assert.Equal((2, 1), Line(t.Run.Report!, "Hempen Camise (HQ)"));

        // Retry and Continue see one HQ piece still to buy; the NQ need is done.
        var record = t.Run.LastRecord!;
        var left = Assert.Single(record.Unresolved());
        Assert.Equal((Camise, "Hempen Camise (HQ)", 1), left);
        Assert.Equal([(NqList, 2), (HqList, 1), (AnyList, 1)], record.Projects.Select(p => (p.ProjectId!.Value, p.Bought)));
    }

    [Fact]
    public void Only_the_short_quality_falls_back_to_another_world()
    {
        // Midgardsormr has cheaper NQ too, but the NQ need was met: only the HQ need goes there.
        var alternatives = new Dictionary<uint, IReadOnlyList<WorldPrice>>
        {
            [CamiseHq] = [new WorldPrice { World = "Midgardsormr", Price = 160 }],
        };
        var t = Run("mixed-quality-partial", Plan(hqWanted: 2, alternatives));

        Assert.False(t.Run.Running);
        Assert.Equal(["3x 2997 at 99 on Adamantoise: Taken", "1x 2997 at 150 on Adamantoise: Taken", "1x 2997 at 160 on Midgardsormr: Taken"], t.Buys);
        Assert.Equal(5, t.Sim.Held(Camise));
        Assert.Empty(t.Run.LastRecord!.Unresolved());
        Assert.Equal([(NqList, 2), (HqList, 2), (AnyList, 1)], t.Run.LastRecord!.Projects.Select(p => (p.ProjectId!.Value, p.Bought)));
    }

    [Fact]
    public void A_continued_run_keeps_each_qualitys_first_price()
    {
        // The interrupted run first authorised HQ at 100, so a continued run's fallback ceiling for HQ counts from 100
        // (125 with the default 25%), and Midgardsormr's 160 is too dear. Without that carry the same run goes there
        // (Only_the_short_quality_falls_back_to_another_world). The NQ need keeps its own price and is bought.
        var alternatives = new Dictionary<uint, IReadOnlyList<WorldPrice>>
        {
            [CamiseHq] = [new WorldPrice { World = "Midgardsormr", Price = 160 }],
        };
        var carry = new ShoppingPlanner.Carry(100_000, 100_000, 0, false, new Dictionary<uint, long> { [CamiseHq] = 100 }, []);
        var t = Run("mixed-quality-partial", Plan(hqWanted: 2, alternatives), carry);

        Assert.Equal(["3x 2997 at 99 on Adamantoise: Taken", "1x 2997 at 150 on Adamantoise: Taken"], t.Buys);
        Assert.Equal((3, 3), Line(t.Run.Report!, "Hempen Camise (NQ)"));
        Assert.Equal((Camise, "Hempen Camise (HQ)", 1), Assert.Single(t.Run.LastRecord!.Unresolved()));
    }

    [Fact]
    public void A_run_cut_off_part_way_keeps_its_qualities_apart()
    {
        // As when the game closes mid-run: the record is rebuilt from the ledger alone.
        var book = new RunLedger { Limit = 10_000, Lists = [new RunRecordProject { ProjectId = NqList }, new RunRecordProject { ProjectId = HqList }] };
        book.Shares = [new RunShare(NqList, Camise, 3), new RunShare(HqList, CamiseHq, 2)];
        book.PlannedLines =
        [
            new LedgerPlanLine { ItemId = Camise, Name = "Hempen Camise (NQ)", Quantity = 3, Where = "Adamantoise", Price = 99 },
            new LedgerPlanLine { ItemId = Camise, Hq = true, Name = "Hempen Camise (HQ)", Quantity = 2, Where = "Adamantoise", Price = 150 },
        ];
        var now = DateTimeOffset.UtcNow;
        var entry = book.Plan(Camise, "Hempen Camise (NQ)", "Adamantoise", true, 3, 297, now)!;
        Assert.True(book.Send(entry, 0, 1_000_000, now));
        Assert.Equal(PurchaseState.Confirmed, book.Observe(entry, 3, 1_000_000 - 297, false, now));

        var record = ShoppingHistory.CutOff(book);

        var missing = Assert.Single(record.Unresolved());
        Assert.Equal((Camise, "Hempen Camise (HQ)", 2), missing);
        var line = record.Lines.Single(l => l.Bought == 0);
        Assert.True(line.Hq);
        Assert.Equal(150, line.Planned);
        Assert.Equal([(NqList, 3), (HqList, 0)], record.Projects.Select(p => (p.ProjectId!.Value, p.Bought)));
    }

    private static (int Wanted, int Bought) Line(IReadOnlyList<ShoppingResult> report, string name)
    {
        var lines = report.Where(r => r.Name == name).ToList();
        return (lines.Max(r => r.Wanted), lines.Sum(r => r.Bought));
    }

    // NQ only wants 2, Any 1 (the planner put it on NQ, the cheaper side), HQ only wants hqWanted.
    private static (ShoppingRun.RunPlan Plan, ShoppingRun.RunContext About) Plan(int hqWanted, Dictionary<uint, IReadOnlyList<WorldPrice>>? alternatives = null)
    {
        var plan = new ShoppingRun.RunPlan(
            alternatives ?? [],
            new ShoppingRoute<ShoppingRun.Merchant>([], []),
            [
                new MarketStop("Adamantoise", "Aether",
                [
                    new MarketNeed(Camise, "Hempen Camise (NQ)", 3, 99, "Adamantoise") { Quality = ItemQuality.NqOnly },
                    new MarketNeed(Camise, "Hempen Camise (HQ)", hqWanted, 150, "Adamantoise") { Quality = ItemQuality.HqOnly, Key = CamiseHq },
                ]),
            ],
            [],
            false,
            [],
            [],
            (3 * 99) + (hqWanted * 150));
        var about = new ShoppingRun.RunContext(NqList, "Cheapest", "Aether", null, 0, () => (0, 3 + hqWanted))
        {
            Lists = [new(NqList, "Linen", () => (0, 2)), new(HqList, "Gifts", () => (0, hqWanted)), new(AnyList, "Spare", () => (0, 1))],
            Shares = [new RunShare(NqList, Camise, 2), new RunShare(HqList, CamiseHq, hqWanted), new RunShare(AnyList, Camise, 1)],
        };
        return (plan, about);
    }

    private static Trial Run(string scenario, (ShoppingRun.RunPlan Plan, ShoppingRun.RunContext About) plan, ShoppingPlanner.Carry? carry = null)
    {
        var trial = new Trial();
        trial.Sim.Load(ShoppingScenario.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Scenarios", scenario + ShoppingScenario.FileSuffix))));
        trial.Run = new ShoppingRun(null!, trial.Sim, trial.Host, new ShoppingAutomation(true));
        trial.Run.Start(plan.Plan, cap: 10, goHome: true, projectName: "Three lists", keepAtLeast: 100_000, about: plan.About, carry: carry);
        trial.AdvanceUntil(() => !trial.Run.Running || trial.Run.Paused, 600_000);
        return trial;
    }

    private sealed class Trial
    {
        private long now = Start;

        public Trial()
        {
            Sim = new SimulatedShopping(() => now, (_, _) => { });
        }

        public SimulatedShopping Sim { get; }

        public FakeHost Host { get; } = new();

        public ShoppingRun Run { get; set; } = null!;

        public List<string> Buys => [.. Sim.Actions.Where(a => a.What == "buy").Select(a => a.Detail)];

        public void AdvanceUntil(Func<bool> done, long limitMs)
        {
            for (var end = now + limitMs; now < end && !done();)
            {
                now += 250;
                Run.Tick();
            }
        }
    }
}
#endif
