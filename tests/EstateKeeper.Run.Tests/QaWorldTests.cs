#if QA_BUILD
using System.Text.Json;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Storage;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>What DalamudQA can do with a pretend world, in the words it uses, and what it can read.</summary>
public sealed class QaWorldTests
{
    private readonly DateTimeOffset computer = WorldTrial.Began;
    private readonly EstateData data = new() { Crossbreeding = [new CrossUse { Target = 50 }], Harvests = new HarvestLog() };
    private readonly List<Estate> homes = [.. Enumerable.Range(1, 3).Select(plot => new Estate { World = "Gilgamesh", District = ResidentialDistrict.Mist, Ward = 3, Plot = plot })];
    private readonly GardenTime time;
    private readonly QaGarden aside;
    private readonly QaWorld world;
    private readonly Configuration settings = new() { AutomaticGardening = true };

    public QaWorldTests()
    {
        homes[1].Garden = new Garden();
        homes[1].Garden!.Planter(PlanterKind.Round, 1).Beds[0].Plant(Crops.Find(49)!, 0, computer.AddHours(-1));
        time = new GardenTime { Computer = () => computer };
        aside = new QaGarden(data, new EstateBook(homes), () => time.Now);
        world = new QaWorld(data, () => homes, settings, time, c => GardenNames.GetValueOrDefault(c.Id, $"Crop {c.Id}"), () => true, new TrialShops(), host => new GardenWork(host));
    }

    private static Dictionary<int, string> GardenNames => new() { [49] = "Krakka Root", [50] = "Thavnairian Onion", [46] = "Mimett Gourd" };

    private JsonElement State => JsonSerializer.SerializeToElement(world.State());

    private JsonElement FirstBed(int number = 1) => State.GetProperty("beds").EnumerateArray().First(b => b.GetProperty("where").GetString() == $"Home 1, patch 1, bed {number}");

    [Fact]
    public void A_world_comes_and_goes_and_leaves_the_players_gardens_as_they_were()
    {
        var (plans, harvests) = (data.Crossbreeding, data.Harvests);
        Begin("round 50000 | oblong | deluxe deluxe");
        Assert.Equal(["Round", "Oblong", "Deluxe Deluxe"], homes.Select(h => string.Join(" ", h.Garden!.Planters.Select(p => p.Kind))));
        Assert.Equal((50_000, 4 + 6 + 16), (State.GetProperty("gil").GetInt64(), State.GetProperty("beds").GetArrayLength()));
        Assert.Null(data.Crossbreeding);

        Assert.Null(world.Do("move", "2w"));
        Assert.Equal(computer.AddDays(14), time.Now);
        Assert.True(world.End());
        Assert.True(aside.PutBack());
        Assert.Equal(computer, time.Now);
        Assert.Equal((plans, harvests, null), (data.Crossbreeding, data.Harvests, world.State()));
        Assert.Equal([null, "Round", null], homes.Select(h => h.Garden?.Planters.Single().Kind.ToString()));
        Assert.False(world.End());
    }

    [Theory]
    [InlineData("start", "square", "no patch is called square")]
    [InlineData("start", "round | round | round | round", "EstateKeeper knows 3 homes, and this world has 4")]
    [InlineData("start", "", "say which patches")]
    [InlineData("move", "24h", "no pretend world stands")]
    public void It_says_why_there_is_no_world(string what, string words, string why)
    {
        Assert.StartsWith(why, world.Do(what, words), StringComparison.Ordinal);
        Assert.False(world.Stands);
    }

    [Theory]
    [InlineData("move", "back")]
    [InlineData("move", "next")]
    [InlineData("luck", "good")]
    [InlineData("give", "8182")]
    [InlineData("price", "8182 free")]
    [InlineData("player", "water 1.1.1")]
    [InlineData("neighbour", "plant 1.1.9 8182")]
    [InlineData("neighbour", "plant 1.1.1")]
    [InlineData("hinder", "rain")]
    [InlineData("stand", "2")]
    [InlineData("dance", "")]
    public void What_cant_be_done_is_said_and_changes_nothing(string what, string words)
    {
        Begin("round");
        Assert.False(string.IsNullOrEmpty(world.Do(what, words)));
        Assert.Equal(computer, time.Now);
        Assert.All(State.GetProperty("beds").EnumerateArray(), b => Assert.Equal("Empty", b.GetProperty("look").GetString()));
    }

    [Fact]
    public void What_nobody_saw_is_in_the_world_and_not_in_EstateKeeper()
    {
        Begin("round");
        Assert.Null(world.Do("neighbour", "plant 1.1.1 8182"));
        Assert.Equal(("Well", "Krakka Root", "Empty", null), Bed(1));

        // It's found when somebody looks.
        Assert.Null(world.Do("look", "1"));
        Assert.Equal(("Well", "Krakka Root", "Well", "Krakka Root"), Bed(1));

        // The next thing that happens to it is that it wilts, a day later, and then it dies.
        Assert.Null(world.Do("move", "next"));
        Assert.Equal("Wilting", Bed(1).Item1);
        Assert.InRange((time.Now - computer).TotalHours, 24, 25.1);
        Assert.Null(world.Do("move", "next"));
        Assert.Equal("Withered", Bed(1).Item1);
        Assert.Contains(State.GetProperty("wrong").EnumerateArray(), w => w.GetString()!.StartsWith("a crop withered", StringComparison.Ordinal));

        (string?, string?, string?, string?) Bed(int number) =>
            (FirstBed(number).GetProperty("look").GetString(), FirstBed(number).GetProperty("crop").GetString(), FirstBed(number).GetProperty("known").GetString(), FirstBed(number).GetProperty("knownCrop").GetString());
    }

    // Renomaly, 2026-12-28: "Anything that can narrow down when something was last watered by someone?"
    [Fact]
    public void Two_visits_narrow_down_when_a_neighbour_watered()
    {
        // The bed was empty on the first visit, and something grows there on the next.
        Begin("round");
        Assert.Null(world.Do("look", "1"));
        var empty = time.Now;
        Assert.Null(world.Do("move", "5h"));
        Assert.Null(world.Do("neighbour", "plant 1.1.1 8182"));
        Assert.Null(world.Do("move", "5h"));
        Assert.Null(world.Do("look", "1"));
        Assert.Equal((null, empty), Watered());

        // It wilts on one visit, and does well on the next.
        Assert.Null(world.Do("move", "next"));
        Assert.Null(world.Do("look", "1"));
        Assert.Equal("Wilting", FirstBed(1).GetProperty("known").GetString());
        var wilting = time.Now;
        Assert.Null(world.Do("move", "2h"));
        Assert.Null(world.Do("neighbour", "water 1.1.1"));
        Assert.Null(world.Do("move", "2h"));
        Assert.Null(world.Do("look", "1"));
        Assert.Equal((null, wilting), Watered());

        (DateTimeOffset?, DateTimeOffset?) Watered() => (Time("knownWatered"), Time("knownWateredSince"));

        DateTimeOffset? Time(string name) => FirstBed(1).GetProperty(name) is { ValueKind: not System.Text.Json.JsonValueKind.Null } at ? at.GetDateTimeOffset() : null;
    }

    [Fact]
    public void The_player_has_what_they_are_given_and_pays_the_worlds_prices()
    {
        Begin("round 20000");
        Assert.Null(world.Do("give", "8182 2"));
        Assert.Null(world.Do("give", "8171 3 retainer"));
        Assert.Null(world.Do("price", "8183 500"));
        Assert.Null(world.Do("price", "8171 none"));
        Assert.Equal((2, 3), (State.GetProperty("bags").GetProperty("Krakka Root seeds").GetInt32(), State.GetProperty("retainer").GetProperty("Mimett Gourd seeds").GetInt32()));

        // Its shops are what the simulated shopping run gets, with the same bags and gil.
        var shops = world.Shops()!;
        Assert.Equal((20_000u, 2, 500u), (shops.Gil, shops.Owned[8182], shops.Worlds.Single().Value.Listings.First(l => l.ItemId == 8183).UnitPrice));
        Assert.DoesNotContain(shops.Worlds.Single().Value.Listings, l => l.ItemId == 8171);
        world.Bought(8183, 1, 525);
        Assert.Equal((19_475, 525), (State.GetProperty("gil").GetInt64(), State.GetProperty("spent").GetInt64()));

        Assert.Null(world.Do("fetch", null));
        Assert.Equal(3, State.GetProperty("bags").GetProperty("Mimett Gourd seeds").GetInt32());
        Assert.Equal("the game doesn't do that: no soil in the bags", world.Do("player", "plant 1.1.2 8171"));
    }

    // A whole plan in the words DalamudQA has. The rest is what a player does on the pages.
    [Fact]
    public void A_growing_plan_runs_to_its_end_and_survives_a_restart()
    {
        Begin("deluxe");
        foreach (var item in new uint[] { 8171, 7750, 16026, 7766 })
        {
            Assert.Null(world.Do("give", $"{item} 40"));
        }

        Assert.Null(world.Do("luck", "average"));
        CrossAim aim = new(50, 3, true);
        var choice = world.Work!.Plans.Ask(new(aim), time.Now).Ways().Found;
        var use = world.Work.Plans.New(choice.Best!, choice.Day, new(aim), homes, time.Now);
        world.Work.Plans.Start(use, 0, time.Now);
        for (var visit = 0; data.Crossbreeding!.Single().DoneAt is null; visit++)
        {
            Assert.InRange(visit, 0, 60);
            if (visit == 1)
            {
                // The game goes down in the middle of a round.
                Tend(until: () => State.GetProperty("beds").EnumerateArray().Any(b => b.GetProperty("look").GetString() != "Empty"));
                Assert.Null(world.Do("restart", null));
                Assert.NotSame(use, data.Crossbreeding!.Single());
            }

            Tend();
            Assert.Null(world.Do("move", "20h"));
            world.Work.Tick();
        }

        var state = State;
        Assert.Empty(state.GetProperty("wrong").EnumerateArray());
        Assert.InRange(state.GetProperty("bags").GetProperty("Thavnairian Onion").GetInt32(), 3, 20);
        var plan = Assert.Single(state.GetProperty("plans").EnumerateArray());
        Assert.Equal("3 Thavnairian Onion", plan.GetProperty("wants").GetString());
        Assert.All(plan.GetProperty("plantings").EnumerateArray(), p => Assert.NotEqual(JsonValueKind.Null, p.GetProperty("harvested").ValueKind));
        Assert.Contains(state.GetProperty("books").EnumerateArray(), l => l.GetString()!.Contains("Harvested", StringComparison.Ordinal));
    }

    // A plan without an end, with a flowerpot: a round goes into the house for it, and the player uses up what it grew.
    [Fact]
    public void A_plan_that_keeps_growing_goes_on_until_the_player_finishes_it()
    {
        Begin("flowerpot deluxe");
        Assert.Equal(["Deluxe", "Flowerpot"], homes[0].Garden!.Planters.Select(p => p.Kind.ToString()));
        Assert.Contains("storeroom", world.Do("store", "1.2")!, StringComparison.Ordinal);
        foreach (var item in new uint[] { 8171, 7750, 16026, 7766, 8183 })
        {
            Assert.Null(world.Do("give", $"{item} 60"));
        }

        CrossAim aim = new(50, 0, true) { Keeps = true };
        var choice = world.Work!.Plans.Ask(new(aim, Pots: true), time.Now).Ways().Found;
        world.Work.Plans.Start(world.Work.Plans.New(choice.Best!, choice.Day, new(aim, Pots: true), homes, time.Now, enough: 3), 0, time.Now);
        Visit(until: () => Plan().GetProperty("keeps").GetProperty("full").GetBoolean());
        Assert.Equal("always more Thavnairian Onion", Plan().GetProperty("wants").GetString());
        var grown = Plan().GetProperty("keeps").GetProperty("grown").GetInt32();
        Assert.Equal((grown, true), (State.GetProperty("bags").GetProperty("Thavnairian Onion").GetInt32(), grown >= 3));
        Assert.Contains(State.GetProperty("books").EnumerateArray(), l => l.GetString()!.Contains("Home 1, patch 2, bed 1", StringComparison.Ordinal));

        // It goes on once some are gone, and ends when they finish it.
        Assert.Contains("aren't", world.Do("use", "8166 99")!, StringComparison.Ordinal);
        Assert.Null(world.Do("use", $"8166 {grown}"));
        Visit(until: () => !Plan().GetProperty("keeps").GetProperty("full").GetBoolean() && Stands() > 0);
        data.Crossbreeding!.Single().Ends = true;
        world.Work.Plans.Changed(time.Now);
        Visit(until: () => data.Crossbreeding!.Single().DoneAt is not null);
        Assert.Equal(0, Stands());
        Assert.Empty(State.GetProperty("wrong").EnumerateArray());

        // In the house and back in the yard.
        Assert.Null(world.Do("stand", "1 inside"));
        Assert.Equal((homes[0], false), world.Standing);
        Assert.Null(world.Do("stand", "1"));
        Assert.Equal((homes[0], true), world.Standing);

        JsonElement Plan() => State.GetProperty("plans").EnumerateArray().Single();
        int Stands() => State.GetProperty("beds").EnumerateArray().Count(b => b.GetProperty("look").GetString() != "Empty");
        void Visit(Func<bool> until)
        {
            for (var visit = 0; !until(); visit++)
            {
                Assert.InRange(visit, 0, 80);
                Tend();
                Assert.Null(world.Do("move", "20h"));
                world.Work!.Tick();
            }
        }
    }

    // What DalamudQA needs for a shopping trip: the plan's list, what it may still spend, and shops that follow the world.
    [Fact]
    public void A_plan_that_shops_shows_its_list_and_the_shops_follow_the_world()
    {
        DecorProject own = new() { Name = "My plan's list", Kind = ListKind.Shopping, PlanId = Guid.NewGuid() };
        data.DecorProjects.Add(own);
        data.Wishlist.Add(new WishlistItem { ItemId = 7, Quantity = 2, ProjectId = own.Id });
        Begin("deluxe 500000");
        Assert.Empty(data.DecorProjects);

        CrossAim aim = new(50, 3, true);
        var choice = world.Work!.Plans.Ask(new(aim), time.Now).Ways().Found;
        var use = world.Work.Plans.New(choice.Best!, choice.Day, new(aim), homes, time.Now);
        use.Shops = true;
        world.Work.Plans.Start(use, 0, time.Now);
        world.Work.Tick();
        aside.NoteLists();

        var plan = Assert.Single(State.GetProperty("plans").EnumerateArray());
        var items = plan.GetProperty("list").GetProperty("items").EnumerateArray().ToList();
        Assert.NotEmpty(items);
        Assert.All(items, i => Assert.InRange(i.GetProperty("buys").GetInt32(), 1, i.GetProperty("wanted").GetInt32()));
        Assert.Equal((true, 0, use.Limits!.Gil), (plan.GetProperty("shops").GetBoolean(), plan.GetProperty("spent").GetInt64(), plan.GetProperty("left").GetInt64()));

        // The shops only open again when something in the world has changed.
        var (basis, bought) = (world.ShopsBasis, data.Wishlist[0].ItemId);
        world.Work.Tick();
        Assert.Equal(basis, world.ShopsBasis);
        Assert.Null(world.Do("give", $"{bought} 40"));
        Assert.NotEqual(basis, world.ShopsBasis);
        Assert.Equal(40, world.Shops()!.Owned[bought]);
        Assert.Null(world.Do("move", "1h"));
        world.Work.Tick();
        Assert.DoesNotContain(data.Wishlist, w => w.ItemId == bought && world.Work.Supplies.Of(data.Crossbreeding![0]).Lines.First(l => l.Item == bought).Buys > 0);

        // The list of a stopped plan stays with the player, but not when the plan was a test's.
        world.Work.Plans.Put([], time.Now);
        Assert.Null(world.Do("move", "1h"));
        world.Work.Tick();
        Assert.Null(Assert.Single(data.DecorProjects).PlanId);
        Assert.True(world.End());
        Assert.True(aside.PutBack());
        Assert.Equal((own, 7u), (Assert.Single(data.DecorProjects), Assert.Single(data.Wishlist).ItemId));
    }

    // The same plan by hand: it only takes "hand", which does what the pages ask for.
    [Fact]
    public void The_player_can_do_all_of_a_plan_by_hand()
    {
        settings.AutomaticGardening = false;
        Begin("deluxe | oblong");
        foreach (var item in new uint[] { 8171, 7750, 16026, 7766 })
        {
            Assert.Null(world.Do("give", $"{item} 40"));
        }

        CrossAim aim = new(50, 3, true);
        var choice = world.Work!.Plans.Ask(new(aim), time.Now).Ways().Found;
        world.Work.Plans.Start(world.Work.Plans.New(choice.Best!, choice.Day, new(aim), homes, time.Now), 0, time.Now);

        // With a home's number only that one, and nothing until they do it.
        world.Work.Tick();
        Assert.Equal((0, 0), (Planted(1), Planted(2)));
        Assert.Null(world.Do("hand", "2"));
        Assert.Equal((0, true), (Planted(1), Planted(2) > 0));
        for (var visit = 0; data.Crossbreeding!.Single().DoneAt is null; visit++)
        {
            Assert.InRange(visit, 0, 60);
            Assert.Null(world.Do("hand", null));
            Assert.Null(world.Do("move", "20h"));
            world.Work.Tick();
        }

        Assert.Empty(State.GetProperty("wrong").EnumerateArray());
        Assert.InRange(State.GetProperty("bags").GetProperty("Thavnairian Onion").GetInt32(), 3, 20);
        Assert.NotNull(world.Do("hand", "9"));

        int Planted(int home) => State.GetProperty("beds").EnumerateArray().Count(b => b.GetProperty("where").GetString()!.StartsWith($"Home {home},", StringComparison.Ordinal) && b.GetProperty("look").GetString() != "Empty");
    }

    // DalamudQA saw a "Cheapest" for 7 gil beside a Balanced that cost nothing, with all of this in the bags (pull request 235).
    [Theory]
    [InlineData("13765 60;7728 60;7720 60;8572 60;7751 24", 10)]
    [InlineData("13765 60;7728 60;7720 60;8572 60;7751 24", 8)]
    [InlineData("13765 60;7728 60;7720 60;8572 60;7751 8", 10)]
    [InlineData("13765 20;7728 20", 10)]
    [InlineData("", 10)]
    public void No_plan_that_grows_costs_less_than_the_cheapest(string bags, int wanted)
    {
        Begin("deluxe flowerpot 10000000");
        foreach (var item in bags.Split(';', StringSplitOptions.RemoveEmptyEntries).Concat(["16026 95", "7766 200"]))
        {
            Assert.Null(world.Do("give", item));
        }

        foreach (var gathers in new[] { false, true })
        {
            var ways = world.Work!.Plans.Ask(new(new(50, wanted, true), gathers), time.Now).Ways().Found;
            var cheapest = ways[CrossWayKind.Cheapest].Spend;
            Assert.All([CrossWayKind.Balanced, CrossWayKind.Fastest], k => Assert.True(cheapest <= ways[k].Spend, $"{cheapest} gil, and {k} {ways[k].Spend}"));
            var keeps = world.Work.Plans.Ask(new(new(50, 0, true) { Keeps = true }, gathers, Pots: true), time.Now).Ways().Found;
            Assert.All(keeps.All, w => Assert.True(keeps[CrossWayKind.Cheapest].Dates!.Flow!.Each <= w.Dates!.Flow!.Each * 1.001, $"{w.Kind}"));
        }
    }

    // Shards from seeds that botanists gather, and a crop whose seeds only come for Allied Seals.
    [Theory]
    [InlineData(71, 15865, true)]
    [InlineData(59, 8175, false)]
    public void The_player_can_gather_or_trade_for_what_a_plan_leaves_to_them(int crop, int seed, bool gathers)
    {
        settings.AutomaticGardening = false;
        Begin("deluxe");
        Assert.Null(world.Do("give", "16026 10"));
        GrowWish wish = new(new(crop, 90, true), gathers);
        var choice = world.Work!.Plans.Ask(wish, time.Now).Ways().Found;
        var plan = world.Work.Plans.New(choice[CrossWayKind.Balanced], choice.Day, wish, homes, time.Now);
        world.Work.Plans.Start(plan, 0, time.Now);
        world.Work.Tick();
        Assert.Equal(0, Held());
        Assert.Null(world.Do("gather", null));
        Assert.InRange(Held(), 1, 8);
        for (var visit = 0; plan.DoneAt is null; visit++)
        {
            Assert.InRange(visit, 0, 20);
            Assert.Null(world.Do("gather", null));
            Assert.Null(world.Do("hand", null));
            Assert.Null(world.Do("move", "20h"));
            world.Work.Tick();
        }

        Assert.Empty(State.GetProperty("wrong").EnumerateArray());

        int Held() => State.GetProperty("bags").TryGetProperty(QA.GardenBooks.Name((uint)seed), out var many) ? many.GetInt32() : 0;
    }

    // The same with the pretend Gather & Chill, and what the snapshot says about it.
    [Fact]
    public void Gather_and_Chill_can_gather_for_a_plan()
    {
        var seeds = QA.GardenBooks.Name(15865);
        settings.AutomaticGardening = false;
        Begin("deluxe");
        Assert.Null(world.Do("give", "16026 10"));
        GrowWish wish = new(new(71, 400, true), Gathers: true);
        var choice = world.Work!.Plans.Ask(wish, time.Now).Ways().Found;
        var plan = world.Work.Plans.New(choice[CrossWayKind.Balanced], choice.Day, wish, homes, time.Now);
        plan.GathersForMe = true;
        world.Work.Plans.Start(plan, 0, time.Now);
        world.Work.Tick();
        var mine = State.GetProperty("plans")[0];
        Assert.Equal("Gather & Chill", mine.GetProperty("gathers").GetString());
        var wanted = int.Parse(Assert.Single(mine.GetProperty("gathersNow").EnumerateArray()).GetString()!.Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(wanted, 4, 16);

        Assert.StartsWith("say works", world.Do("gatherer", "sings"), StringComparison.Ordinal);
        foreach (var (mood, why) in new[] { ("busy", "Gather & Chill couldn't start. It may be busy."), ("gone", "Needs Gather & Chill.") })
        {
            Assert.Null(world.Do("gatherer", mood));
            Assert.Equal(why, world.Do("gathernow", null));
            Assert.Equal(why, Gathering().GetProperty("refused").GetString());
        }

        // The player stops it after two. A new start only asks for the rest.
        Assert.Null(world.Do("gatherer", "works"));
        Assert.Null(world.Do("gathernow", null));
        Assert.Equal("something is being gathered already", world.Do("gathernow", null));
        Later(45);
        Assert.Equal((true, 2, wanted, seeds), (Gathering().GetProperty("works").GetBoolean(), Order("got").GetInt32(), Order("wanted").GetInt32(), Order("lines")[0].GetString()!.Split(' ', 2)[1]));
        Assert.Null(world.Do("gatherstop", null));
        Later(5);
        Assert.Equal(("Stopped", false), (Order("end").GetString(), Gathering().GetProperty("works").GetBoolean()));
        Assert.Null(world.Do("gathernow", null));
        Assert.Equal(wanted - 2, Order("wanted").GetInt32());

        // EstateKeeper closes its own order when it's closed itself.
        Assert.Null(world.Do("restart", null));
        world.Work.Tick();
        Assert.Equal((false, JsonValueKind.Null), (Gathering().GetProperty("works").GetBoolean(), Gathering().GetProperty("order").ValueKind));
        Assert.Null(world.Do("gathernow", null));
        Later(600);
        Assert.Equal(("Done", wanted), (Order("end").GetString(), State.GetProperty("bags").GetProperty(seeds).GetInt32()));
        Assert.Empty(State.GetProperty("plans")[0].GetProperty("gathersNow").EnumerateArray());

        JsonElement Gathering() => State.GetProperty("gathering");

        JsonElement Order(string what) => Gathering().GetProperty("order").GetProperty(what);

        void Later(int seconds)
        {
            for (var second = 0; second < seconds; second++)
            {
                time.MoveOn(TimeSpan.FromSeconds(1));
                world.Work!.Tick();
            }
        }
    }

    [Fact]
    public void A_patch_can_be_stored_and_another_character_can_come()
    {
        Begin("round | round | round");
        Assert.Null(world.Do("store", "1.1"));
        Assert.Single(homes[0].Garden!.Stored);
        Assert.NotNull(world.Do("store", "1.1"));
        Assert.Null(world.Do("back", "1.1 unseen"));
        Assert.Single(homes[0].Garden!.Stored);
        Assert.Null(world.Do("store", "2.1"));
        Assert.Null(world.Do("forget", "2.1"));
        Assert.Empty(homes[1].Garden!.Stored);
        Assert.NotNull(world.Do("forget", "2.1"));

        // A larger patch takes the place of one, once the player has it.
        Assert.NotNull(world.Do("swap", "3.1"));
        Assert.Null(world.Do("give", "7130 1"));
        Assert.Null(world.Do("swap", "3.1"));
        Assert.Equal((PlanterKind.Deluxe, 0), (Assert.Single(homes[2].Garden!.Planters).Kind, homes[2].Garden!.Stored.Count));
        Assert.Null(world.Do("look", "3"));

        // Each character has bags of their own.
        Assert.Null(world.Do("give", "8182 4"));
        Assert.Null(world.Do("character", "2 50000"));
        Assert.Equal((2, 50_000), (State.GetProperty("character").GetInt32(), State.GetProperty("gil").GetInt64()));
        Assert.Empty(State.GetProperty("bags").EnumerateObject());
        Assert.NotNull(world.Do("character", "9"));
        Assert.Null(world.Do("character", "1"));
        Assert.Single(State.GetProperty("bags").EnumerateObject());
    }

    private void Begin(string words)
    {
        _ = WorldTrial.Began;
        aside.SetAside();
        Assert.Null(world.Do("start", words));
    }

    private void Tend(Func<bool>? until = null)
    {
        var rounds = world.Work!.Rounds;
        rounds.Start([homes[0].Id], time.Now);
        for (var second = 0; second < 600 && rounds.Going && until?.Invoke() != true; second++)
        {
            time.MoveOn(TimeSpan.FromSeconds(1));
            world.Work.Tick();
        }
    }
}
#endif
