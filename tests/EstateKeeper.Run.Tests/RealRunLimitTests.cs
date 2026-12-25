#if DEV_BUILD
using System.Reflection;
using Dalamud.Plugin.Services;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using EstateKeeper.Dev;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>The limits on real shopping runs DalamudQA starts by command in the Dev build, on the real run's steps.</summary>
public sealed class RealRunLimitTests
{
    private const uint Chair = 5;
    private static readonly RealRunLimit.Settings File = new("Test Person", "Adamantoise", null);
    private RealRunLimit.Character? loggedIn = new("Test Person", "Adamantoise");

    static RealRunLimitTests() =>
        typeof(Plugin).GetProperty("Log", BindingFlags.Static | BindingFlags.NonPublic)!
            .SetValue(null, DispatchProxy.Create<IPluginLog, ShoppingRunTests.SilentLog>());

    [Fact]
    public void Commands_need_the_settings_file_and_its_character()
    {
        var limit = new RealRunLimit(() => loggedIn);
        Assert.NotNull(limit.TurnOn(null, false));
        Assert.NotNull(limit.TurnOn(new RealRunLimit.Settings(" ", "Adamantoise", null), false));
        Assert.NotNull(limit.TurnOn(File with { CharacterName = "Someone Else" }, false));
        Assert.NotNull(limit.TurnOn(File with { HomeWorld = "Faerie" }, false));
        Assert.NotNull(limit.TurnOn(File, running: true));
        Assert.False(limit.On);

        Assert.Null(limit.TurnOn(File, false));
        Assert.True(limit.On);
        loggedIn = null;
        Assert.NotNull(limit.WrongCharacter());
    }

    [Theory]
    [InlineData(null, 3_000)]
    [InlineData(500L, 500)]
    [InlineData(1_000_000L, 3_000)]
    [InlineData(-5L, 0)]
    public void The_file_can_only_lower_the_limit(long? wanted, long expected)
    {
        var limit = new RealRunLimit(() => loggedIn);
        Assert.Null(limit.TurnOn(File with { MaxGil = wanted }, false));
        Assert.Equal(expected, limit.Limit);
    }

    [Fact]
    public void A_missing_or_broken_file_is_no_file()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            Assert.Null(RealRunLimit.Load(folder.FullName));
            var path = Path.Combine(folder.FullName, RealRunLimit.FileName);
            System.IO.File.WriteAllText(path, "{ nonsense");
            Assert.Null(RealRunLimit.Load(folder.FullName));
            System.IO.File.WriteAllText(path, """{ "characterName": "Test Person", "homeWorld": "Adamantoise", "maxGil": 200 }""");
            Assert.Equal(File with { MaxGil = 200 }, RealRunLimit.Load(folder.FullName));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public void A_run_within_the_limit_buys_and_counts_what_it_spent()
    {
        var (run, game, limit) = Create();
        game.Market[Chair] = [new Shopping.MarketListing(Chair, 3, 100, 15, false)];
        run.Start(Plan(3, 100), cap: 10, goHome: false);
        Assert.True(limit.RunLimited);
        RunToEnd(run, game);

        Assert.Equal(3, game.ItemCount(Chair));
        Assert.Equal(315, limit.Counted);
        Assert.False(limit.RunLimited);
    }

    [Fact]
    public void A_plan_over_the_limit_never_starts()
    {
        var (run, game, _) = Create();
        run.Start(Plan(3, 1_000), cap: 10, goHome: false);

        Assert.False(run.Running);
        Assert.Empty(game.Actions);
        Assert.Contains(game.Chat, c => c.Contains("3,000 gil", StringComparison.Ordinal));
    }

    [Fact]
    public void A_run_started_by_hand_has_no_test_limit()
    {
        var (run, game, limit) = Create(on: false);
        game.Market[Chair] = [new Shopping.MarketListing(Chair, 3, 2_000, 300, false)];
        run.Start(Plan(3, 2_000), cap: 10, goHome: false);
        RunToEnd(run, game);

        Assert.False(limit.RunLimited);
        Assert.Equal(3, game.ItemCount(Chair));
    }

    [Fact]
    public void Gil_that_left_another_way_counts_too()
    {
        var (run, game, _) = Create();
        game.Market[Chair] = [new Shopping.MarketListing(Chair, 3, 100, 15, false)];
        run.Start(Plan(3, 100), cap: 10, goHome: false);
        game.Gil -= 2_800;
        RunToEnd(run, game);

        Assert.Equal(0, game.ItemCount(Chair));
        Assert.Equal(1_000_000u - 2_800u, game.Gil);
    }

    [Fact]
    public void Another_character_never_buys()
    {
        var (run, game, _) = Create();
        game.Market[Chair] = [new Shopping.MarketListing(Chair, 3, 100, 15, false)];
        run.Start(Plan(3, 100), cap: 10, goHome: false);
        loggedIn = new("Someone Else", "Adamantoise");
        RunToEnd(run, game);

        Assert.Equal(1_000_000u, game.Gil);
    }

    [Theory]
    [InlineData(2_600u, true)]
    [InlineData(2_700u, false)]
    public void Teleport_fees_count_towards_the_limit(uint fee, bool buys)
    {
        // To another world the run goes by way of Limsa Lominsa, and pays that teleport. 315 gil of chairs follow.
        var (run, game, limit) = Create(away: true);
        game.Fees[8] = fee;
        game.Market[Chair] = [new Shopping.MarketListing(Chair, 3, 100, 15, false)];
        run.Start(Plan(3, 100, "Midgardsormr"), cap: 10, goHome: false);
        for (var i = 0; i < 400 && run.Running; i++)
        {
            if (game.Territory != 129 && game.Actions.Contains("teleport 8"))
            {
                game.Territory = 129;
                game.CurrentWorld = "Midgardsormr";
                game.Gil -= fee;
            }

            game.Now += 300;
            run.Tick();
        }

        Assert.Contains("teleport 8", game.Actions);
        Assert.Equal(buys ? 3 : 0, game.ItemCount(Chair));
        Assert.True(1_000_000u - game.Gil <= RealRunLimit.MostGil);
        Assert.Equal(1_000_000u - game.Gil, limit.Counted);
    }

    [Theory]
    [InlineData(3_001u)]
    [InlineData(null)]
    public void A_teleport_over_the_limit_never_starts(uint? fee)
    {
        // With no known fee the run assumes 2,000 gil, which this limit doesn't leave.
        var (run, game, _) = Create(away: true, maxGil: fee is null ? 1_999 : null);
        if (fee is { } known)
        {
            game.Fees[8] = known;
        }

        run.Start(Plan(3, 100, "Midgardsormr"), cap: 10, goHome: false);
        RunToEnd(run, game);

        Assert.Contains(game.Chat, c => c.StartsWith("Trip not started", StringComparison.Ordinal));
        Assert.DoesNotContain(game.Actions, a => a.StartsWith("teleport", StringComparison.Ordinal) || a.StartsWith("world", StringComparison.Ordinal));
    }

    [Fact]
    public void A_test_run_spends_no_other_currency()
    {
        var limit = new RealRunLimit(() => loggedIn);
        limit.TurnOn(File, false);
        Assert.Null(limit.Begin(0, 0, 10_000));
        Assert.NotNull(limit.Buy(1, 28, 10_000));
        Assert.Null(limit.Buy(1, 0, 10_000));
    }

    [Fact]
    public void A_continued_run_has_only_what_the_first_part_left()
    {
        var limit = new RealRunLimit(() => loggedIn);
        limit.TurnOn(File, false);
        Assert.NotNull(limit.Begin(600, 2_500, 10_000));
        Assert.Null(limit.Begin(500, 2_500, 10_000));
        Assert.Equal(500, limit.Lower(5_000));
        Assert.Null(limit.Buy(500, 0, 10_000));
        Assert.NotNull(limit.Buy(1, 0, 9_500));
    }

    [Fact]
    public void Turning_commands_off_stops_the_run_they_started()
    {
        var (run, game, limit) = Create();
        run.Start(Plan(3, 100), cap: 10, goHome: false);
        Assert.Null(Ask("""{"op":"background","on":false}""", limit, run));

        Assert.False(run.Running);
        Assert.False(limit.On);
        Assert.Equal(1_000_000u, game.Gil);
        Assert.NotNull(Ask("""{"op":"press","id":"run.start"}""", limit, run));
    }

    [Fact]
    public void Turning_commands_off_leaves_a_run_started_by_hand_alone()
    {
        var (run, _, limit) = Create(on: false);
        run.Start(Plan(3, 100), cap: 10, goHome: false);
        Assert.NotNull(Ask("""{"op":"background","on":true}""", limit, run));
        Assert.Null(Ask("""{"op":"background","on":false}""", limit, run));
        Assert.True(run.Running);
    }

    [Theory]
    [InlineData("places.Shopping", true)]
    [InlineData("buy.want", true)]
    [InlineData("shopping-run.start", true)]
    [InlineData("question.Delete", true)]
    [InlineData("question.Delete permanently", false)]
    [InlineData("question.Clear history", false)]
    [InlineData("shopping-beta.turn-on", false)]
    [InlineData("tabs.Planner", false)]
    [InlineData("setup.apply", false)]
    [InlineData(null, false)]
    public void Only_takes_the_names_a_small_run_needs(string? id, bool may)
    {
        Assert.Equal(may, DevIpc.MayUse(id));
        var (run, _, limit) = Create();
        var json = System.Text.Json.JsonSerializer.Serialize(new { op = "press", id });
        Assert.Equal(may ? null : "the Dev build doesn't take that name", Ask(json, limit, run));
    }

    private static string? Ask(string json, RealRunLimit limit, ShoppingRun run) =>
        DevIpc.Refuse(QaCommandRequest.Parse(json), limit, () => File, run.Running, why => run.Stop(why));

    private (ShoppingRun Run, FakeGame Game, RealRunLimit Limit) Create(bool on = true, bool away = false, long? maxGil = null)
    {
        var game = new FakeGame();
        if (away)
        {
            game.Territory = 999;
            game.CanChangeWorld = true;
        }

        var limit = new RealRunLimit(() => loggedIn);
        if (on)
        {
            Assert.Null(limit.TurnOn(File with { MaxGil = maxGil }, false));
        }

        return (new ShoppingRun(null!, game, new FakeHost(), new ShoppingAutomation(true)) { TestLimit = limit }, game, limit);
    }

    private static ShoppingRun.RunPlan Plan(int quantity, long price, string world = "Adamantoise") => new(
        new Dictionary<uint, IReadOnlyList<WorldPrice>>(),
        new ShoppingRoute<ShoppingRun.Merchant>([], []),
        [new MarketStop(world, "Aether", [new MarketNeed(Chair, "Chair", quantity, price, world)])],
        [],
        false,
        [],
        [],
        MarketListing.TaxOn(quantity * price) + (quantity * price));

    private static void RunToEnd(ShoppingRun run, FakeGame game)
    {
        for (var i = 0; i < 400 && run.Running; i++)
        {
            game.Now += 300;
            run.Tick();
        }
    }
}
#endif
