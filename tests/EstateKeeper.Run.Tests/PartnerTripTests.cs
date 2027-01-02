#if QA_BUILD && PARTNER_TRIPS
using System.Reflection;
using System.Text.Json;
using Dalamud.Plugin.Services;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;
using EstateKeeper.Partners;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// Trips Relicarium starts, with the real run in the QA build's simulated game: only a list checked a moment ago starts,
/// once and unchanged, and it never pays more than the limits that came with it.
/// </summary>
public sealed class PartnerTripTests
{
    private const uint Gil = PartnerTrips.Gil;
    private const uint Poetics = 28;
    private const uint Powder = 23000;
    private const uint Oil = 23001;
    private const uint Thread = 23002;

    static PartnerTripTests()
    {
        typeof(Plugin).GetProperty("Log", BindingFlags.Static | BindingFlags.NonPublic)!
            .SetValue(null, DispatchProxy.Create<IPluginLog, ShoppingRunTests.SilentLog>());
    }

    [Fact]
    public void A_checked_list_is_bought_in_one_trip_and_its_progress_can_be_followed()
    {
        var t = new Trial();
        var check = t.Trips.Check(t.List([(Gil, 1_000), (Poetics, 1_500)], (Powder, 4, Poetics), (Oil, 1, Poetics), (Thread, 3, Gil)));

        Assert.Equal((true, null), (check.CanStart, check.Reason));
        Assert.Equal([1_000L, 500L, 360L], check.Lines.Select(l => l.Total));
        Assert.Equal(["Tomestone Exchange", "Tomestone Exchange", "Material Supplier"], check.Lines.Select(l => l.Seller));
        Assert.Equal([(Gil, 360L, 1_000L), (Poetics, 1_500L, 1_500L)], check.Totals.OrderBy(c => c.Currency).Select(c => (c.Currency, c.Total, c.Most!.Value)));
        Assert.False(t.Run.Running);

        var start = t.Trips.Start(check.CheckId);
        Assert.Equal((true, null), (start.Started, start.Reason));
        Assert.Equal("Relicarium", t.Run.ProjectName);
        Assert.Equal("running", t.Trips.Progress(start.RunId).State);
        t.Finish();

        Assert.Equal((4, 1, 3), (t.Sim.Held(Powder), t.Sim.Held(Oil), t.Sim.Held(Thread)));
        Assert.Equal((500, 1_000_000u - 360), (t.Sim.CurrencyCount(Poetics), t.Sim.Gil));
        var end = t.Trips.Progress(start.RunId);
        Assert.Equal(("finished", null), (end.State, end.Reason));
        Assert.Equal([(Powder, 4, 4), (Oil, 1, 1), (Thread, 3, 3)], end.Lines.OrderBy(l => l.Item).Select(l => (l.Item, l.Wanted, l.Bought)));
        Assert.Equal([("Poetics", 1_500L), ("gil", 360L)], end.Spent.OrderBy(s => s.Name, StringComparer.Ordinal).Select(s => (s.Name, s.Amount)));

        // The report is kept, belongs to no list of the player's, and can be asked about after another run.
        Assert.Equal(PartnerTrips.ListId, Assert.Single(t.Host.Data.ShoppingHistory).ProjectId);
        Assert.Null(ShoppingSources.Reopen(t.Host.Data.ShoppingHistory[0], []));
        t.Host.Data.ActiveRun = null;
        Assert.Equal(("finished", 8), (t.Trips.Progress(start.RunId).State, t.Trips.Progress(start.RunId).Lines.Sum(l => l.Bought)));
    }

    [Fact]
    public void A_check_starts_one_trip_and_only_the_last_check_counts()
    {
        var t = new Trial();
        var first = t.Check();
        var second = t.Check();
        Assert.False(t.Trips.Start(first.CheckId).Started);
        Assert.False(t.Trips.Start(null).Started);
        Assert.True(t.Trips.Start(second.CheckId).Started);
        Assert.Contains("under way", t.Trips.Start(second.CheckId).Reason, StringComparison.Ordinal);
        Assert.Contains("under way", t.Trips.Check(t.List([(Poetics, 250)], (Powder, 1, Poetics))).Reason, StringComparison.Ordinal);
        t.Finish();

        Assert.False(t.Trips.Start(second.CheckId).Started);
        Assert.Equal(1, t.Sim.Held(Powder));
    }

    [Theory]
    [InlineData("price")]
    [InlineData("seller")]
    [InlineData("quest")]
    [InlineData("fee")]
    [InlineData("old")]
    [InlineData("character")]
    [InlineData("balance")]
    [InlineData("beta")]
    [InlineData("logout")]
    [InlineData("garden")]
    public void Whatever_changed_since_the_check_keeps_the_trip_from_starting(string what)
    {
        var t = new Trial();
        var check = t.Check();
        Assert.True(check.CanStart);
        switch (what)
        {
            case "price": t.Shop.Dearer = 1; break;
            case "seller": t.Shop.Npc = 99; break;
            case "quest": t.Shop.Gone.Add(Powder); break;
            case "fee": t.Shop.Fee = 900; break;
            case "old": t.Now += PartnerTrips.CheckLasts + TimeSpan.FromSeconds(1); break;
            case "character": t.Shop.Character++; break;
            case "balance": t.Shop.Poor = true; break;
            case "beta": t.Beta = false; break;
            case "logout": t.Shop.Away = "No character is logged in."; break;
            case "garden": t.Shop.Busy = "EstateKeeper is busy in the garden."; break;
        }

        var start = t.Trips.Start(check.CheckId);
        Assert.Equal((false, null), (start.Started, start.RunId));
        Assert.NotNull(start.Reason);
        Assert.False(t.Run.Running);
    }

    [Fact]
    public void A_list_over_its_limit_or_without_one_cannot_start()
    {
        var t = new Trial();
        Assert.Contains("more than the limit of 499", t.Trips.Check(t.List([(Poetics, 499)], (Powder, 2, Poetics))).Reason, StringComparison.Ordinal);
        Assert.Contains("no limit", t.Trips.Check(t.List([(Gil, 5_000)], (Powder, 2, Poetics))).Reason, StringComparison.Ordinal);
        Assert.Contains("you have 2,000", t.Trips.Check(t.List([(Poetics, 9_000)], (Powder, 9, Poetics))).Reason, StringComparison.Ordinal);
        Assert.Null(t.Trips.Check(t.List([(Poetics, 9_000)], (Powder, 9, Poetics))).CheckId);
    }

    [Fact]
    public void A_list_that_makes_no_sense_is_refused()
    {
        var t = new Trial();
        (uint, long)[] limits = [(Poetics, 1_000)];
        Assert.All(
            [null, new PartnerList(null, null), new PartnerList([], []), new PartnerList([null!], []),
                t.List(limits, (Powder, 0, Poetics)), t.List(limits, (Powder, -1, Poetics)), t.List(limits, (0, 1, Poetics)), t.List(limits, (Powder, 1, 0)),
                t.List(limits, (Powder, 1, Poetics), (Powder, 1, Gil)), t.List([(Poetics, 1), (Poetics, 2)], (Powder, 1, Poetics)), t.List([(Poetics, -1)], (Powder, 1, Poetics))],
            list => Assert.Equal((false, null), (t.Trips.Check(list).CanStart, t.Trips.Check(list).CheckId)));
    }

    [Fact]
    public void What_cannot_be_bought_says_why_and_the_rest_still_can()
    {
        var t = new Trial();
        t.Shop.Gone.Add(Oil);
        var check = t.Trips.Check(t.List([(Poetics, 1_000)], (Powder, 1, Poetics), (Oil, 1, Poetics)));
        Assert.True(check.CanStart);
        Assert.Equal([null, "after a quest"], check.Lines.Select(l => l.Reason));
        Assert.Equal(250, Assert.Single(check.Totals).Total);
    }

    [Fact]
    public void The_run_itself_holds_each_currency_to_its_limit()
    {
        // As if the plan were wrong: the ledger refuses what the limits don't cover, whatever the plan says.
        var ledger = new RunLedger { Limit = 100, CurrencyLimits = new() { [Poetics] = 500 } };
        var at = DateTimeOffset.UnixEpoch;
        Assert.NotNull(ledger.Plan(Powder, "Powder", "Shop", false, 1, 250, at, Poetics, "Poetics"));
        Assert.Null(ledger.Plan(Powder, "Powder", "Shop", false, 2, 500, at, Poetics, "Poetics"));
        Assert.NotNull(ledger.Plan(Powder, "Powder", "Shop", false, 1, 250, at, Poetics, "Poetics"));
        Assert.Null(ledger.Plan(Powder, "Powder", "Shop", false, 1, 1, at, 33913, "Scrips"));
        Assert.NotNull(ledger.Plan(Powder, "Powder", "Shop", false, 1, 100, at));

        // Without limits of its own only the balance counts, as before.
        Assert.NotNull(new RunLedger().Plan(Powder, "Powder", "Shop", false, 1, 9_999, at, Poetics, "Poetics"));
        Assert.DoesNotContain("CurrencyLimits", JsonSerializer.Serialize(new RunLedger()), StringComparison.Ordinal);
    }

    [Fact]
    public void Only_its_own_trip_can_be_stopped()
    {
        var t = new Trial();
        t.Run.Start(t.Shop.Plan([new PartnerLine(Powder, 1, Poetics)]).Run, cap: 0, goHome: false);
        var own = t.Host.Data.ActiveRun!.RunId.ToString("N");
        Assert.False(t.Trips.Stop(own).Stopped);
        Assert.Equal("unknown", t.Trips.Progress(own).State);
        Assert.True(t.Run.Running);
        t.Run.Stop();

        var start = t.Trips.Start(t.Check().CheckId);
        Assert.False(t.Trips.Stop(own).Stopped);
        Assert.False(t.Trips.Stop(null).Stopped);
        Assert.All([t.Trips.Pause(own), t.Trips.Resume(own), t.Trips.Pause(null), t.Trips.Resume(null)], d => Assert.False(d.Done));
        Assert.True(t.Trips.Stop(start.RunId).Stopped);
        Assert.False(t.Run.Running);
        var end = t.Trips.Progress(start.RunId);
        Assert.Equal(("stopped", "you stopped it in Relicarium", 0), (end.State, end.Reason, end.Lines.Sum(l => l.Bought)));
    }

    [Fact]
    public void A_trip_cut_off_by_a_reload_says_so()
    {
        var t = new Trial();
        var start = t.Trips.Start(t.Check().CheckId);
        t.Run.Unload("the plugin was switched off or reloaded, or the game was closed");
        Assert.Equal("interrupted", t.Trips.Progress(start.RunId).State);
    }

    [Fact]
    public void The_retainers_are_left_alone_even_when_the_settings_use_them()
    {
        var t = new Trial(s => s.FreeBagSlots = 0);
        t.Host.Configuration.ShoppingUseRetainers = true;
        var start = t.Trips.Start(t.Check().CheckId);
        t.Finish();
        var end = t.Trips.Progress(start.RunId);
        Assert.Equal(("stopped", "your inventory is full."), (end.State, end.Reason));
        Assert.Equal(0, t.Sim.Held(Powder));
    }

    [Fact]
    public void EstateKeeper_says_nothing_itself_on_a_trip_Relicarium_follows()
    {
        var t = new Trial();
        t.Run.Start(t.Shop.Plan([new PartnerLine(Powder, 1, Poetics)]).Run, cap: 0, goHome: false);
        Assert.False(t.Run.Quiet);
        t.Finish();
        var said = t.Sim.Chat.Count;
        Assert.NotEqual(0, said);

        var start = t.Trips.Start(t.Check().CheckId);
        Assert.True(t.Run.Quiet);
        t.Finish();
        Assert.Equal("finished", t.Trips.Progress(start.RunId).State);
        Assert.Equal(said, t.Sim.Chat.Count);

        // The player's next own run is told in the chat again.
        t.Run.Start(t.Shop.Plan([new PartnerLine(Powder, 1, Poetics)]).Run, cap: 0, goHome: false);
        Assert.True(t.Sim.Chat.Count > said);
    }

    [Fact]
    public void A_trip_can_be_paused_and_resumed_from_Relicarium()
    {
        var t = new Trial();
        var start = t.Trips.Start(t.Check().CheckId);
        Assert.True(t.Trips.Pause(start.RunId).Done);
        t.Finish();
        Assert.Equal(("paused", "You paused it."), (t.Trips.Progress(start.RunId).State, t.Trips.Progress(start.RunId).Reason));
        Assert.Equal(0, t.Sim.Held(Powder));
        Assert.True(t.Trips.Resume(start.RunId).Done);
        t.Finish();
        Assert.Equal(("finished", 1), (t.Trips.Progress(start.RunId).State, t.Sim.Held(Powder)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_purchase_in_doubt_is_answered_in_Relicarium_before_anything_more_is_bought(bool arrived)
    {
        var t = new Trial(s => s.Purchases = [PurchaseOutcome.Uncertain]);
        var start = t.Trips.Start(t.Trips.Check(t.List([(Poetics, 500)], (Powder, 1, Poetics))).CheckId);
        t.Finish();
        var held = t.Trips.Progress(start.RunId);
        var doubt = Assert.Single(held.Doubts);
        Assert.Equal(("paused", Powder, 1, 250L, "Poetics", 0), (held.State, doubt.Item, doubt.Amount, doubt.Price, doubt.CurrencyName, doubt.HadBefore));
        Assert.DoesNotContain("window", held.Reason, StringComparison.Ordinal);
        Assert.Empty(t.Sim.Chat);

        // No way round the question, and no answer that isn't one.
        Assert.False(t.Trips.Resume(start.RunId).Done);
        Assert.All(
            [null, new PartnerAnswer(start.RunId, doubt.Id, null), new PartnerAnswer(null, doubt.Id, true), new PartnerAnswer("other", doubt.Id, true), new PartnerAnswer(start.RunId, "other", true)],
            a => Assert.False(t.Trips.Answer(a).Done));
        Assert.Single(t.Trips.Progress(start.RunId).Doubts);

        Assert.True(t.Trips.Answer(new PartnerAnswer(start.RunId, doubt.Id, arrived)).Done);
        Assert.False(t.Trips.Answer(new PartnerAnswer(start.RunId, doubt.Id, arrived)).Done);
        Assert.Equal("paused", t.Trips.Progress(start.RunId).State);
        Assert.True(t.Trips.Resume(start.RunId).Done);
        t.Finish();
        var end = t.Trips.Progress(start.RunId);
        Assert.Equal(("finished", 1, 250L), (end.State, end.Lines[0].Bought, end.Spent[0].Amount));
        Assert.Equal(arrived ? 0 : 1, t.Sim.Held(Powder));
    }

    [Fact]
    public void A_purchase_in_doubt_after_the_trip_ended_still_waits_for_its_answer()
    {
        var t = new Trial(s => s.Purchases = [PurchaseOutcome.Uncertain]);
        var start = t.Trips.Start(t.Check().CheckId);
        t.Finish();
        t.Trips.Stop(start.RunId);
        Assert.Contains("in doubt", t.Trips.Ready().Reason, StringComparison.Ordinal);
        Assert.Null(t.Check().CheckId);

        // Asked without its id, as after a restart of Relicarium.
        var latest = t.Trips.Progress(string.Empty);
        Assert.Equal((start.RunId, "stopped"), (latest.RunId, latest.State));
        Assert.True(t.Trips.Answer(new PartnerAnswer(latest.RunId, Assert.Single(latest.Doubts).Id, true)).Done);
        Assert.Equal(1, t.Trips.Progress(start.RunId).Lines[0].Bought);
        Assert.True(t.Trips.Ready().Ready);
        Assert.Empty(t.Sim.Chat);
    }

    [Fact]
    public void A_trip_nobody_follows_any_more_stops_and_EstateKeeper_says_so()
    {
        var t = new Trial();
        var start = t.Trips.Start(t.Check().CheckId);

        // One long frame, as on a loading screen, isn't silence; and neither is a trip that's being followed.
        long ticks = 1_000;
        t.Trips.Watch(ticks);
        t.Trips.Watch(ticks += 120_000);
        for (var i = 0; i < 100; i++)
        {
            t.Trips.Progress(start.RunId);
            t.Trips.Watch(ticks += 1_000);
        }

        Assert.True(t.Run.Running);
        Assert.Empty(t.Sim.Chat);
        for (var i = 0; i < 32; i++)
        {
            t.Trips.Watch(ticks += 1_000);
        }

        Assert.False(t.Run.Running);
        Assert.Equal("stopped", t.Trips.Progress(start.RunId).State);
        Assert.NotEmpty(t.Sim.Chat);

        // The player's own runs are never stopped for it.
        t.Run.Start(t.Shop.Plan([new PartnerLine(Powder, 1, Poetics)]).Run, cap: 0, goHome: false);
        for (var i = 0; i < 60; i++)
        {
            t.Trips.Watch(ticks += 1_000);
        }

        Assert.True(t.Run.Running);
    }

    [Theory]
    [InlineData("RelicariumDev", true)]
    [InlineData("Relicarium", false)]
    [InlineData("relicariumdev", false)]
    [InlineData("SomethingElse", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_Relicarium_gets_an_answer(string? caller, bool answered)
    {
        var asked = false;
        var words = PartnerIpc.Answer(caller, true, () => asked = true);
        Assert.Equal(answered, asked);
        Assert.Equal(!answered, words.Contains("\"refused\":true", StringComparison.Ordinal));
    }

    [Fact]
    public void A_call_that_goes_wrong_answers_instead_of_throwing()
    {
        Assert.Contains("couldn't read the list", JsonDocument.Parse(PartnerIpc.Answer<object>("RelicariumDev", true, () => JsonSerializer.Deserialize<PartnerList>("{")!)).RootElement.GetProperty("reason").GetString(), StringComparison.Ordinal);
        Assert.Contains("went wrong", PartnerIpc.Answer<object>("RelicariumDev", true, () => throw new InvalidOperationException()), StringComparison.Ordinal);
        Assert.Contains("framework thread", PartnerIpc.Answer<object>("RelicariumDev", false, () => 1), StringComparison.Ordinal);
    }

    private sealed class Trial
    {
        private long tick = 10_000_000;

        public Trial(Action<ShoppingScenario>? change = null)
        {
            Sim = new SimulatedShopping(() => tick, (_, _) => { });
            var scenario = ShoppingScenario.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Scenarios", "partner-trip" + ShoppingScenario.FileSuffix)));
            change?.Invoke(scenario);
            Sim.Load(scenario);
            foreach (var merchant in scenario.Merchants)
            {
                Host.Labels[merchant.ShopId] = [.. merchant.Menus.Select(m => m.Opens)];
            }

            var gate = new ShoppingAutomation(() => Beta);
            Run = new ShoppingRun(null!, Sim, Host, gate);
            Shop = new FakeShop(scenario, Sim);
            Trips = new PartnerTrips(() => Run, Host, gate, Shop, () => Now);
        }

        public bool Beta { get; set; } = true;

        public DateTimeOffset Now { get; set; } = new(2027, 1, 2, 0, 0, 0, TimeSpan.Zero);

        public SimulatedShopping Sim { get; }

        public FakeHost Host { get; } = new();

        public ShoppingRun Run { get; }

        public FakeShop Shop { get; }

        public PartnerTrips Trips { get; }

        public PartnerList List((uint Currency, long Most)[] limits, params (uint Item, int Amount, uint Currency)[] lines) =>
            new([.. lines.Select(l => new PartnerLine(l.Item, l.Amount, l.Currency))], [.. limits.Select(l => new PartnerLimit(l.Currency, l.Most))]);

        public PartnerCheck Check() => Trips.Check(List([(Poetics, 250)], (Powder, 1, Poetics)));

        public void Finish()
        {
            for (var end = tick + 600_000; tick < end && Run.Running && !Run.Paused;)
            {
                tick += 250;
                Run.Tick();
            }
        }
    }

    private sealed class FakeShop(ShoppingScenario scenario, SimulatedShopping sim) : IPartnerShop
    {
        public string Version => "1.2.3.4";

        public string? Away { get; set; }

        public string? Busy { get; set; }

        public ulong Character { get; set; } = sim.ContentId;

        public long Dearer { get; set; }

        public uint? Npc { get; set; }

        public long Fee { get; set; } = 100;

        public bool Poor { get; set; }

        public HashSet<uint> Gone { get; } = [];

        public PartnerPlan Plan(IReadOnlyList<PartnerLine> lines)
        {
            List<ShoppingStop<ShoppingRun.Merchant>> Stops(bool exchanges) =>
            [
                .. from m in scenario.Merchants
                   where (m.Currency != 0) == exchanges
                   let needs = lines.Where(l => l.Currency == m.Currency && !Gone.Contains(l.Item) && m.Items.Any(i => i.ItemId == l.Item))
                       .Select(l => new ShoppingNeed(l.Item, NameOf(l.Item), l.Amount, m.Items.First(i => i.ItemId == l.Item).Price + Dearer)).ToList()
                   where needs.Count > 0
                   select new ShoppingStop<ShoppingRun.Merchant>(
                       new ShoppingRun.Merchant(new ItemSources.Vendor(m.Name, "Limsa Lominsa Lower Decks", SimulatedShopping.Limsa, 0, m.X, m.Z, string.Empty, Npc ?? m.NpcId, m.Y), m.ShopId, m.Currency, m.Currency == 0 ? null : ExchangeCurrencies.Short(m.Currency, string.Empty)),
                       needs),
            ];
            return new PartnerPlan(
                new ShoppingRun.RunPlan(new Dictionary<uint, IReadOnlyList<WorldPrice>>(), new(Stops(false), []), [], [], false, [], [], 0) { Exchanges = new(Stops(true), []) },
                lines.Where(l => Gone.Contains(l.Item)).ToDictionary(l => l.Item, _ => "after a quest"));
        }

        public string NameOf(uint item) => $"Item {item}";

        public long? Held(uint currency) => Poor ? 0 : currency == 0 ? sim.Gil : sim.CurrencyCount(currency);

        public (int Needed, int? Free) Bags(ShoppingRun.RunPlan plan) => (1, (int)sim.FreeBagSlots);

        public TeleportFees Fees(ShoppingRun.RunPlan plan) => new(1, Fee);
    }
}
#endif
