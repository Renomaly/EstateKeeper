#if QA_BUILD
using System.Reflection;
using Dalamud.Plugin.Services;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// The real shopping run at exchanges for Poetics and scrips in the QA build's simulated game (general shopping
/// step 3, 2026-12-18): the balance limits what it buys, a price it didn't plan is refused, and no gil is spent.
/// Simulated results: they show what the run does with the exchange each scenario describes.
/// </summary>
public sealed class ExchangeRunTests
{
    private const uint Poetics = 28;
    private const uint PurpleCrafters = 33913;
    private const uint NamazuKoban = 22525;
    private const uint Bracelet = 23000;
    private const uint Choker = 23001;
    private const uint Materia = 41000;
    private const uint Ingot = 5530;
    private const long Start = 10_000_000;

    static ExchangeRunTests()
    {
        typeof(Plugin).GetProperty("Log", BindingFlags.Static | BindingFlags.NonPublic)!
            .SetValue(null, DispatchProxy.Create<IPluginLog, ShoppingRunTests.SilentLog>());
    }

    [Fact]
    public void Poetics_are_exchanged_for_each_line_and_no_gil_is_spent()
    {
        var t = Run("exchange-poetics", (Bracelet, 2), (Choker, 2));

        Assert.False(t.Run.Running);
        Assert.Equal((2, 2), (t.Sim.Held(Bracelet), t.Sim.Held(Choker)));
        Assert.Equal(2000 - 1750, t.Sim.CurrencyCount(Poetics));
        Assert.Equal(1_000_000u, t.Sim.Gil);
        Assert.Equal(["Tomestone Exchange: Allagan Tomestones of Poetics"], t.Menus);
        Assert.All(t.Run.Report!, l => Assert.Equal(("Poetics", (string?)null), (l.Currency, l.Problem)));
        Assert.Equal(1750, t.Run.Report!.Sum(l => l.Spent));
        Assert.Equal(0, t.Run.SpentThisRun);
        Assert.Equal(0, t.Run.LastRecord!.Spent);
        Assert.All(t.Run.LastRecord.Lines, l => Assert.Equal("Poetics", l.Currency));

        // The chat line says what it cost in Poetics, not "for 0 gil" (PR 37 QA).
        Assert.Contains(t.Sim.Chat, c => c.StartsWith("Shopping run finished: bought all 4 pieces for 1,750 Poetics.", StringComparison.Ordinal));
    }

    [Fact]
    public void A_merchant_out_of_sight_is_talked_to_without_the_line_of_sight_check()
    {
        var t = Run("exchange-out-of-sight", (Bracelet, 2), (Choker, 2));

        Assert.False(t.Run.Running);
        Assert.Equal((2, 2), (t.Sim.Held(Bracelet), t.Sim.Held(Choker)));
        Assert.True(t.Sim.Actions.Count(a => a.What == "interact") >= 2);
        Assert.DoesNotContain(t.Sim.Chat, c => c.Contains("Open Tomestone Exchange's shop", StringComparison.Ordinal));
    }

    [Fact]
    public void An_inclusion_shop_page_is_picked_before_exchanging()
    {
        var t = Run("exchange-inclusion", (Bracelet, 2));

        Assert.False(t.Run.Running);
        Assert.Equal(2, t.Sim.Held(Bracelet));
        Assert.Equal(2000 - 560, t.Sim.CurrencyCount(Poetics));
        Assert.Equal(1_000_000u, t.Sim.Gil);
        Assert.All(t.Run.Report!, l => Assert.Equal(("Poetics", (string?)null), (l.Currency, l.Problem)));
        Assert.False(t.Sim.IsOpen("InclusionShop"));

        // Bought on the home world, so there was no trip home to show (DalamudQA recheck of PR 25).
        Assert.False(t.Run.LastRecord!.ReturnedHome);
    }

    [Fact]
    public void Gear_the_job_cant_wear_is_exchanged_after_ticking_proceed()
    {
        var t = Run("exchange-equip-warning", (Bracelet, 1));

        Assert.False(t.Run.Running);
        Assert.Equal(1, t.Sim.Held(Bracelet));
        Assert.Equal(2000 - 280, t.Sim.CurrencyCount(Poetics));
        Assert.Null(t.Run.Report!.Single().Problem);
        Assert.Null(t.Run.LastRecord!.StoppedBecause);
    }

    [Fact]
    public void A_subcategory_counted_from_zero_is_tried_once()
    {
        var t = Run("exchange-inclusion-from-zero", (Bracelet, 1));

        Assert.Equal(1, t.Sim.Held(Bracelet));
        Assert.Equal(2000 - 280, t.Sim.CurrencyCount(Poetics));
        Assert.Null(t.Run.Report!.Single().Problem);
    }

    [Fact]
    public void An_item_missing_from_the_inclusion_page_is_skipped_without_spending()
    {
        var t = Run("exchange-inclusion-missing", (Choker, 1));

        Assert.Equal(0, t.Sim.Held(Choker));
        Assert.Equal(2000, t.Sim.CurrencyCount(Poetics));
        Assert.Equal("couldn't find it in Agora merchant's exchange", t.Run.Report!.Single().Problem);
        Assert.False(t.Sim.IsOpen("InclusionShop"));
    }

    [Fact]
    public void A_short_balance_buys_what_it_covers_and_reports_the_rest()
    {
        var t = Run("exchange-short", (Bracelet, 2), (Choker, 2));

        Assert.Equal((2, 1), (t.Sim.Held(Bracelet), t.Sim.Held(Choker)));
        Assert.Equal(1640 - 750 - 500, t.Sim.CurrencyCount(Poetics));
        var choker = t.Run.Report!.Single(l => l.Name == $"Item {Choker}");
        Assert.Equal((2, 1), (choker.Wanted, choker.Bought));
        Assert.Equal("not enough Poetics: you have 390, one costs 500", choker.Problem);
    }

    [Fact]
    public void An_exchange_with_nothing_to_pay_is_skipped_before_travelling()
    {
        var t = Run("exchange-none-held", (Bracelet, 2), (Choker, 2));

        Assert.False(t.Run.Running);
        Assert.Equal((0, 0), (t.Sim.Held(Bracelet), t.Sim.Held(Choker)));
        Assert.DoesNotContain(t.Sim.Actions, a => a.What is "walk" or "interact" or "teleport");
        Assert.Equal(2, t.Run.Report!.Count(l => l.Problem == "not enough Poetics: you have 0, one costs 375"));
    }

    [Fact]
    public void A_window_price_the_plan_did_not_expect_is_skipped()
    {
        var t = Run("exchange-price-differs", (Bracelet, 2), (Choker, 1));

        Assert.Equal((0, 1), (t.Sim.Held(Bracelet), t.Sim.Held(Choker)));
        Assert.Equal(2000 - 500, t.Sim.CurrencyCount(Poetics));
        Assert.Equal("the exchange asks 400 Poetics, not the 375 EstateKeeper planned", t.Run.Report!.Single(l => l.Name == $"Item {Bracelet}").Problem);
    }

    [Fact]
    public void A_menu_of_several_exchanges_opens_the_one_named_for_the_shop()
    {
        // Renomaly's run, 2026-12-19: Hismena's menu lists eight Poetics exchanges by name and the run had no label for
        // them, so it waited a minute and skipped her.
        var t = Run("exchange-category-menu", (Bracelet, 1));

        Assert.False(t.Run.Running);
        Assert.Equal(1, t.Sim.Held(Bracelet));
        Assert.Equal(["Hismena: Allagan Tomestones of Poetics (Other)"], t.Menus);
        Assert.Equal(2000 - 375, t.Sim.CurrencyCount(Poetics));
    }

    [Fact]
    public void Mathematics_are_paid_at_their_own_line_of_the_menu()
    {
        // Zircon in Solution Nine lists three Mathematics exchanges between those for Mnemonics.
        var t = Run("exchange-mathematics", (Materia, 30), (Choker, 2));

        Assert.False(t.Run.Running);
        Assert.Equal((30, 1), (t.Sim.Held(Materia), t.Sim.Held(Choker)));
        Assert.Equal(["Zircon: Allagan Tomestones of Mathematics (Other)"], t.Menus);
        Assert.Equal((450L, 2000L), (t.Sim.CurrencyCount(ExchangeCurrencies.Mathematics), t.Sim.CurrencyCount(Poetics)));
        Assert.Equal(1_000_000u, t.Sim.Gil);
        Assert.Equal(new Dictionary<string, long> { ["Mathematics"] = 1250 }, t.Run.CurrencySpentThisRun);
        Assert.Equal("not enough Mathematics: you have 450, one costs 950", t.Run.Report!.Single(l => l.Name == $"Item {Choker}").Problem);
    }

    [Fact]
    public void The_amount_window_is_confirmed()
    {
        var t = Run("exchange-amount-dialog", (Bracelet, 2));

        Assert.Equal(2, t.Sim.Held(Bracelet));
        Assert.Contains(t.Sim.Actions, a => a.What == "exchange dialog");
    }

    [Fact]
    public void Gil_goes_to_the_merchant_and_scrips_to_the_exchange()
    {
        var t = Run("exchange-and-gil", (Ingot, 3), (Materia, 2));

        Assert.False(t.Run.Running);
        Assert.Equal((3, 2), (t.Sim.Held(Ingot), t.Sim.Held(Materia)));
        Assert.Equal(1_000_000u - (3 * 14), t.Sim.Gil);
        Assert.Equal(100, t.Sim.CurrencyCount(PurpleCrafters));
        Assert.Equal(3 * 14, t.Run.SpentThisRun);
        Assert.Equal(3 * 14, t.Run.LastRecord!.Spent);
        var materia = t.Run.Report!.Single(l => l.Name == $"Item {Materia}");
        Assert.Equal(("Purple Crafters' Scrips", 500L), (materia.Currency, materia.Spent));
    }

    [Fact]
    public void The_run_window_counts_currency_against_its_plan()
    {
        // DalamudQA recheck of PR 58: a currency run's window said "0 of 0 gil" and "pays up to 5 each" with no currency.
        var t = Run("exchange-and-gil", (Ingot, 3), (Materia, 2));

        Assert.Equal(new Dictionary<string, long> { ["Purple Crafters' Scrips"] = 500 }, t.Run.PlannedCurrency);
        Assert.Equal(new Dictionary<string, long> { ["Purple Crafters' Scrips"] = 500 }, t.Run.CurrencySpentThisRun);
        Assert.Equal(3 * 14, t.Run.SpentThisRun);
    }

    [Fact]
    public void Seals_gemstones_and_society_currencies_each_pay_at_their_own_exchange()
    {
        var t = Run("exchange-seals-and-gemstones", (Bracelet, 2), (Materia, 3), (Choker, 2));

        Assert.False(t.Run.Running);
        Assert.Equal((2, 3, 1), (t.Sim.Held(Bracelet), t.Sim.Held(Materia), t.Sim.Held(Choker)));
        Assert.Equal((0L, 350L, 10L), (t.Sim.CurrencyCount(ExchangeCurrencies.BicolorGemstone), t.Sim.CurrencyCount(ExchangeCurrencies.AlliedSeal), t.Sim.CurrencyCount(NamazuKoban)));
        Assert.Equal(1_000_000u, t.Sim.Gil);
        Assert.Equal(new Dictionary<string, long> { ["Bicolor Gemstones"] = 700, ["Allied Seals"] = 150, ["Namazu Koban"] = 30 }, t.Run.CurrencySpentThisRun);
        Assert.Equal("not enough Namazu Koban: you have 10, one costs 30", t.Run.Report!.Single(l => l.Name == $"Item {Choker}").Problem);
    }

    [Fact]
    public void Gil_is_not_named_when_only_another_currency_is_paid()
    {
        // DalamudQA on PR 157: "0 gil, 600 Allied Seals".
        var coin = Windows.Lettering.Coin;
        Assert.Equal("600 Allied Seals", Windows.ShoppingWindow.Paid(0, [("Allied Seals", 600)]));
        Assert.Equal($"1,200{coin}, 600 Allied Seals", Windows.ShoppingWindow.Paid(1200, [("Allied Seals", 600)]));
        Assert.Equal($"0{coin}", Windows.ShoppingWindow.Paid(0, []));
    }

    [Fact]
    public void The_plan_says_how_much_of_a_currency_is_missing() =>
        Assert.Equal("You're 100 Allied Seals short. The trip buys what your 500 cover and reports the rest.", Windows.MainWindow.ShortBy(500, 600, "Allied Seals"));

    [Fact]
    public void A_plan_without_gil_leaves_out_what_only_matters_to_gil()
    {
        // DalamudQA on PR 157: "No prices yet", "Pay up to 10% over" and "Keep 100,000 gil" on a trip paid in seals.
        var none = new ShoppingRun.RunPlan(new Dictionary<uint, IReadOnlyList<WorldPrice>>(), new ShoppingRoute<ShoppingRun.Merchant>([], []), [], [], false, [], [], 0);
        var seals = none with { NotBuyable = [new("Coated Grindstone", 2, "exchange for 50 Allied Seals each, you have 0", ShortOf: "Allied Seals")] };
        Assert.True(seals.PaysNoGil);
        Assert.False(none.PaysNoGil);
        Assert.False((seals with { MarketCost = 100 }).PaysNoGil);
        Assert.False((seals with { Unpriced = ["Oak Counter"] }).PaysNoGil);
        Assert.False((none with { NotBuyable = [new("Festival Banner", 1, "from an event")] }).PaysNoGil);
    }

    [Fact]
    public void The_review_says_when_there_is_too_little_of_a_currency()
    {
        List<ShoppingRun.CurrencyNeed> needs = [new(ExchangeCurrencies.AlliedSeal, "Allied Seals", 600), new(ExchangeCurrencies.BicolorGemstone, "Bicolor Gemstones", 700)];
        Assert.StartsWith("You have 500 of the 600 Allied Seals this trip needs.", Windows.ShoppingWindow.TooFew(needs, id => id == ExchangeCurrencies.AlliedSeal ? 500 : 700), StringComparison.Ordinal);
        Assert.Null(Windows.ShoppingWindow.TooFew(needs, _ => 700));
        Assert.Null(Windows.ShoppingWindow.TooFew(needs, _ => null));
    }

    [Fact]
    public void Only_what_the_balance_still_pays_for_is_offered_again()
    {
        // DalamudQA on PR 157: Retry with 0 seals left opened a review with nothing in it.
        var record = Run("exchange-short", (Bracelet, 2), (Choker, 2)).Run.LastRecord!;
        var left = record.Unresolved().Select(m => m.ItemId).Distinct().ToList();
        Assert.NotEmpty(left);

        var none = Windows.ShoppingWindow.OutOfReach(record, _ => ("Poetics", 100, 0));
        Assert.Equal(left.Order(), none.Keys.Order());
        Assert.Equal("You have 0 Poetics, too few for one more piece. Retry comes back once you have enough.", Windows.ShoppingWindow.WhyOutOfReach(none, true, "Retry"));

        Assert.Empty(Windows.ShoppingWindow.OutOfReach(record, _ => ("Poetics", 100, 100)));
        Assert.Empty(Windows.ShoppingWindow.OutOfReach(record, _ => ("Poetics", 100, null)));
        Assert.Empty(Windows.ShoppingWindow.OutOfReach(record, _ => null));
        Assert.Null(Windows.ShoppingWindow.WhyOutOfReach(new Dictionary<uint, (string, long)>(), true, "Retry"));

        // A piece meant for a market board is paid in gil.
        record.Lines.ForEach(l => l.Currency = null);
        Assert.Empty(Windows.ShoppingWindow.OutOfReach(record, _ => ("Poetics", 100, 0)));
    }

    [Fact]
    public void A_refused_exchange_spends_nothing()
    {
        var t = Run("exchange-refused", (Bracelet, 1));

        Assert.False(t.Run.Running);
        Assert.Equal(0, t.Sim.Held(Bracelet));
        Assert.Equal(2000, t.Sim.CurrencyCount(Poetics));
        Assert.NotNull(Assert.Single(t.Run.Report!).Problem);
    }

    [Fact]
    public void An_exchange_that_landed_just_before_Stop_is_in_the_record()
    {
        var t = Run("exchange-poetics", stopAtFirst: true, (Bracelet, 2), (Choker, 2));
        t.Run.Stop();
        var entry = Assert.Single(t.Host.Data.ActiveRun!.Entries);
        Assert.Equal(PurchaseState.Confirmed, entry.State);
        Assert.Equal((entry.Got, entry.Paid), (t.Run.LastRecord!.Bought, t.Run.LastRecord.Lines.Sum(l => l.Spent)));
    }

    private static Trial Run(string scenario, params (uint Item, int Quantity)[] wants) => Run(scenario, stopAtFirst: false, wants);

    private static Trial Run(string scenario, bool stopAtFirst, params (uint Item, int Quantity)[] wants)
    {
        var trial = new Trial();
        var loaded = ShoppingScenario.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Scenarios", scenario + ShoppingScenario.FileSuffix)));
        trial.Sim.Load(loaded);
        var merchants = new List<ShoppingStop<ShoppingRun.Merchant>>();
        var exchanges = new List<ShoppingStop<ShoppingRun.Merchant>>();
        foreach (var merchant in loaded.Merchants)
        {
            trial.Host.Labels[merchant.ShopId] = merchant.Labels.Count > 0 ? merchant.Labels : [.. merchant.Menus.Select(m => m.Opens)];
            var needs = wants
                .Where(w => merchant.Items.Any(i => i.ItemId == w.Item))
                .Select(w => new ShoppingNeed(w.Item, $"Item {w.Item}", w.Quantity, merchant.Items.First(i => i.ItemId == w.Item).Price))
                .ToList();
            if (needs.Count == 0)
            {
                continue;
            }

            var vendor = new ItemSources.Vendor(merchant.Name, "Limsa Lominsa Lower Decks", SimulatedShopping.Limsa, 0, merchant.X, merchant.Z, string.Empty, merchant.NpcId, merchant.Y);
            var name = merchant.Currency == 0 ? null : ExchangeCurrencies.Short(merchant.Currency, "Purple Crafters' Scrip");
            (merchant.Currency == 0 ? merchants : exchanges).Add(new ShoppingStop<ShoppingRun.Merchant>(new ShoppingRun.Merchant(vendor, merchant.ShopId, merchant.Currency, name, merchant.Inclusion is { Length: 2 } page ? (page[0], page[1]) : null), needs));
        }

        var plan = new ShoppingRun.RunPlan(
            new Dictionary<uint, IReadOnlyList<WorldPrice>>(),
            new ShoppingRoute<ShoppingRun.Merchant>(merchants, []),
            [],
            [],
            false,
            [],
            [],
            0)
        {
            Exchanges = new ShoppingRoute<ShoppingRun.Merchant>(exchanges, []),
        };
        trial.Run = new ShoppingRun(null!, trial.Sim, trial.Host, new ShoppingAutomation(true));
        trial.Run.Start(plan, cap: 10, goHome: true, keepAtLeast: 100_000);
        trial.AdvanceUntil(() => !trial.Run.Running || trial.Run.Paused || (stopAtFirst && trial.Host.Data.ActiveRun!.Entries.Count > 0), 600_000);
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

        public List<string> Menus => [.. Sim.Actions.Where(a => a.What == "menu").Select(a => a.Detail)];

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
