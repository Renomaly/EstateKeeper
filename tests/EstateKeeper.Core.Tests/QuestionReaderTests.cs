using System.Globalization;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Tests;

public class QuestionReaderTests
{
    private static readonly Guid Frostlantern = Guid.NewGuid();
    private static readonly Guid Amberdome = Guid.NewGuid();

    // As the game calls them. The player grows figs and onions.
    private static readonly AskNames Names = new(
        [
            .. new (int Id, string Name)[]
            {
                (1, "Paprika"), (2, "Wild Onion"), (3, "Coerthan Carrot"), (4, "La Noscean Lettuce"), (6, "Popoto"), (7, "Millioncorn"), (11, "La Noscean Orange"), (12, "Lowland Grapes"), (22, "Lavender"), (29, "Mandrake"), (30, "Almonds"),
                (35, "Dalamud Popoto"), (36, "Royal Kukuru Bean"), (37, "Apricot"), (38, "La Noscean Leek"), (39, "Shroud Tea Leaves"), (40, "Umbrella Fig"), (41, "Jute"), (42, "Glazenut"), (43, "Broombush"), (44, "Curiel Root"),
                (45, "Sylkis Bud"), (49, "Krakka Root"), (50, "Thavnairian Onion"), (51, "Onion Prince"), (57, "Gysahl Greens"), (65, "Old World Fig"), (69, "Blood Pepper"), (76, "Water Shard"), (77, "Althyk Lavender"), (94, "Allagan Melon"), (102, "Red Lupins"),
            }.Select(c => new AskCrop(c.Id, c.Name, c.Id is 65 or 50)),
        ],
        [new(Frostlantern, ["Frostlantern", "private house"]), new(Amberdome, ["Amberdome", "fc house"])])
    {
        Settings = ["quiet", "hours", "window", "position", "sound", "toast", "transparency", "summary"],
        Jobs =
        [
            .. new (int Id, string Name, string Short)[]
            {
                (1, "Gladiator", "GLA"), (8, "Carpenter", "CRP"), (16, "Miner", "MIN"), (18, "Fisher", "FSH"), (19, "Paladin", "PLD"), (20, "Monk", "MNK"), (21, "Warrior", "WAR"), (23, "Bard", "BRD"), (24, "White Mage", "WHM"), (25, "Black Mage", "BLM"),
                (26, "Arcanist", "ACN"), (27, "Summoner", "SMN"), (28, "Scholar", "SCH"), (32, "Dark Knight", "DRK"), (33, "Astrologian", "AST"), (34, "Samurai", "SAM"), (38, "Dancer", "DNC"), (40, "Sage", "SGE"), (42, "Pictomancer", "PCT"),
            }.Select(j => new AskJob(j.Id, j.Name, j.Short)),
        ],
    };

    internal static readonly QuestionReader Reader = new(Names);

    public static TheoryData<string, string, string> Questions()
    {
        TheoryData<string, string, string> questions = [];
        using var file = new StreamReader(typeof(QuestionReaderTests).Assembly.GetManifestResourceStream("Questions.txt")!);
        while (file.ReadLine() is { } line)
        {
            var parts = line.Split('|', StringSplitOptions.TrimEntries);
            if (line.Length > 0 && line[0] != '#')
            {
                questions.Add(parts[0], parts[1], parts.Length > 2 ? parts[2] : string.Empty);
            }
        }

        return questions;
    }

    /// <summary>The warm-up runs it in the background and only notes an error, so nobody would notice one there.</summary>
    [Fact]
    public void It_can_practise_before_it_knows_any_names() => QuestionReader.Practise();

    /// <summary>A short question goes on from the one before it.</summary>
    [Fact]
    public void It_goes_on_from_the_question_before()
    {
        var plots = Reader.Read("Show me plots with less than 3 bids");
        var larger = Reader.Read("Only medium and large", plots);
        Assert.Equal((AskTopic.Plots, 3, true), (larger.Topic, larger.FewerThan, larger.GoesOn));
        Assert.Equal([PlotSize.Medium, PlotSize.Large], larger.Sizes);
        var cheaper = Reader.Read("under 4 million", larger);
        Assert.Equal((4_000_000, 3), (cheaper.MaxPrice, cheaper.FewerThan));
        Assert.Equal([PlotSize.Medium, PlotSize.Large], cheaper.Sizes);
        var mist = Reader.Read("and in the Mist?", cheaper);
        Assert.Equal([ResidentialDistrict.Mist], mist.Districts);
        Assert.Equal(4_000_000, mist.MaxPrice);

        Asks("And my figs?", "When are my onions ready?", AskTopic.Ready, 65);
        Asks("what about onions", "What can I cross with my figs?", AskTopic.CrossWith, 50);
        Asks("and glazenuts?", "how do i get onions", AskTopic.HowToGet, 42);
        Assert.Equal(Frostlantern, Assert.Single(Reader.Read("and in Frostlantern?", Reader.Read("What needs water?")).Homes));

        static void Asks(string text, string before, AskTopic topic, int crop)
        {
            var read = Reader.Read(text, Reader.Read(before));
            Assert.Equal((topic, crop), (read.Topic, read.Crop));
        }
    }

    /// <summary>"Why?" asks for the reason of what was just said, and names nothing of it.</summary>
    [Theory]
    [InlineData("Why?", "When are my onions ready?", AskTopic.Ready)]
    [InlineData("how do you know that", "What needs water?", AskTopic.Water)]
    [InlineData("why does it take so long", "How is my plan going?", AskTopic.Plans)]
    [InlineData("why is it so low?", "What are my chances?", AskTopic.Chances)]
    [InlineData("But why do they cost that much?", "How much is a Glade Mansion Wall?", AskTopic.Price)]
    [InlineData("why that one", "What should I do now?", AskTopic.WhatNow)]
    [InlineData("Are you sure?", "Why?", AskTopic.Unknown)]
    public void Why_goes_on_from_the_question_before(string text, string before, AskTopic about)
    {
        var first = Reader.Read(before);
        var why = Reader.Read(text, first);
        Assert.Equal((AskTopic.Why, about, true), (why.Topic, why.About, why.GoesOn));
        Assert.Equal((first.Crops, first.Rest, text), (why.Crops, why.Rest, why.Text));

        // Asked once more, it's still about the same.
        Assert.Equal(about, Reader.Read("why?", why).About);
    }

    /// <summary>"This" and "it" are the furnishing or the crop that was spoken of.</summary>
    [Theory]
    [InlineData("Can I buy this from an NPC?", "How much is a Glade Mansion Wall?", AskTopic.FromMerchant, "Glade Mansion Wall")]
    [InlineData("What's the cheapest place to buy this?", "Where did I put my Queens Rest?", AskTopic.Price, "Queens Rest")]
    [InlineData("How much is it?", "Which retainer has my Glade Mansion Wall?", AskTopic.Price, "Glade Mansion Wall")]
    [InlineData("What are they worth?", "Where did I put my paper partitions?", AskTopic.Price, "paper partitions")]
    [InlineData("Is it worth changing data centres?", "How much is a Glade Mansion Wall?", AskTopic.DataCentres, "Glade Mansion Wall")]
    [InlineData("Can I buy a paper partition from an NPC?", "How much is a Glade Mansion Wall?", AskTopic.FromMerchant, "paper partition")]
    public void This_is_the_furnishing_spoken_of_before(string text, string before, AskTopic topic, string name)
    {
        var read = Reader.Read(text, Reader.Read(before));
        Assert.Equal((topic, name), (read.Topic, read.Rest));
    }

    /// <summary>"Can I grow this in an apartment?" is about the crop before.</summary>
    [Theory]
    [InlineData("Can I grow this in an apartment?", AskTopic.InApartment)]
    [InlineData("What's the cheapest way to grow this?", AskTopic.CheapestGrow)]
    public void This_is_the_crop_spoken_of_before(string text, AskTopic topic)
    {
        var read = Reader.Read(text, Reader.Read("Tell me about Thavnairian Onions"));
        Assert.Equal((topic, 50), (read.Topic, Assert.Single(read.Crops)));

        // The answer to "What should I grow?" recommended one, and it stays the subject from there on.
        var asked = Reader.Read("What can I grow with the seeds I already have?");
        Assert.Empty(Reader.Read(text, asked).Crops);
        read = Reader.Read(text, asked with { Meant = [50] });
        Assert.Equal((topic, 50), (read.Topic, Assert.Single(read.Crops)));
        Assert.Equal(50, Assert.Single(Reader.Read("What's the cheapest way to grow this?", read).Crops));

        // One that's named comes before it.
        Assert.Equal(50, Assert.Single(Reader.Read(text, Reader.Read("Tell me about Thavnairian Onions") with { Meant = [11] }).Crops));
    }

    /// <summary>What the player says is their favourite crop is found as in a question, with nothing else around it.</summary>
    [Theory]
    [InlineData("oldworld figs", 65)]
    [InlineData("lanoscean lettuce", 4)]
    [InlineData("Krakka Roots", 49)]
    [InlineData("mandrakes", 29)]
    [InlineData("pizza", null)]
    public void A_crop_is_found_by_its_name_alone(string name, int? crop) => Assert.Equal(crop, Reader.Read(name, null).Crop);

    /// <summary>
    /// What his rows and buttons ask about an item is about that, whatever its name has in it. "Chocobo Mansion Walls" from a list
    /// was answered with "That's beyond me" (DalamudQA, 2027-01-02).
    /// </summary>
    [Theory]
    [InlineData("Chocobo Mansion Walls")]
    [InlineData("Country Mansion Wall")]
    [InlineData("Astrologicum Star Map")]
    [InlineData("Aery Painting")]
    [InlineData("Dandelion Plot")]
    [InlineData("Glade Hanging Placard")]
    [InlineData("Company Chest")]
    [InlineData("Camping Furniture")]
    [InlineData("Potion Rack")]
    [InlineData("Onion Prince Flower Vase")]
    [InlineData("Classical Water Jug")]
    [InlineData("Wakesoul Buggy")]
    [InlineData("A Knight to Remember")]
    [InlineData("Adventurers' Guild Aduyses")]
    [InlineData("The Lover")]
    [InlineData("Ala Mhigan Quarter #2 Oil Painting")]
    public void A_question_with_an_items_whole_name_is_about_the_item(string name)
    {
        var reader = new QuestionReader(Names with { IsItem = n => n.Equals(name, StringComparison.OrdinalIgnoreCase) });
        foreach (var before in new[] { null, reader.Read("When are my onions ready?"), reader.Read("how much is a Glade Mansion Wall") })
        {
            Is($"how much is a {name}", AskTopic.Price);
            Is($"How much is the {name}?", AskTopic.Price);
            Is($"what does a {name} cost", AskTopic.Price);
            Is($"where can I find the cheapest {name}", AskTopic.Price);
            Is($"do i have a {name}", AskTopic.Owned);
            Is($"how many {name} do I have?", AskTopic.Owned);
            Is($"where did i put my {name}", AskTopic.Owned);
            Is($"which retainer has my {name}", AskTopic.WithRetainers);
            Is($"does a merchant sell {name}", AskTopic.FromMerchant);
            Is($"can I buy a {name} from an NPC?", AskTopic.FromMerchant);
            Is($"why is a {name} so expensive", AskTopic.Why);
            Is($"what if i craft a {name}", AskTopic.WhatIf);
            Is($"add a {name} to my shopping list", AskTopic.AddToList);
            Is($"add 12 {name} to my shopping list", AskTopic.AddToList, 12);

            // "Put a Chocobo Mansion Walls on my list" was still beyond him (DalamudQA, 2027-01-03).
            Is($"put a {name} on my list", AskTopic.AddToList);
            Is($"Can you put 3 {name} on my shopping list please?", AskTopic.AddToList, 3);
            Is($"add {name}", AskTopic.AddToList);
            Is($"buy a {name}", AskTopic.AddToList);
            Is($"I need 2 {name}", AskTopic.AddToList, 2);

            void Is(string text, AskTopic topic, int? count = null)
            {
                var read = reader.Read(text, before);
                Assert.Equal((topic, name, count, text), (read.Topic, read.Rest, read.Count, read.Text));
            }
        }
    }

    /// <summary>One of it or several, as players write it, and "it" after that is the same item.</summary>
    [Fact]
    public void An_item_is_known_in_the_singular_and_the_plural()
    {
        var reader = new QuestionReader(Names with { IsItem = n => n.ToUpperInvariant() is "CHOCOBO MANSION WALLS" or "AERY PAINTING" });
        Assert.Equal((AskTopic.AddToList, "chocobo mansion wall"), Of(reader.Read("put a chocobo mansion wall on my list")));
        Assert.Equal((AskTopic.Price, "aery paintings"), Of(reader.Read("how much are aery paintings?")));
        Assert.Equal((AskTopic.Price, "Aery Painting"), Of(reader.Read("How much is it?", reader.Read("do i have an Aery Painting"))));
        Assert.Equal(AskTopic.Water, reader.Read("What needs water?", reader.Read("do i have an Aery Painting")).Topic);

        static (AskTopic Topic, string Name) Of(Asked asked) => (asked.Topic, asked.Rest);
    }

    /// <summary>What a garden needs keeps its own answers, and a name that isn't an item's is read as before.</summary>
    [Theory]
    [InlineData("how much is a Thavnairian Onion")]
    [InlineData("how much is a Deluxe Garden Patch")]
    [InlineData("Is Fish Meal worth it?")]
    [InlineData("how much are Thavnairian Onion Seeds")]
    [InlineData("do i have any Grade 3 Thanalan Topsoil")]
    [InlineData("add 5 Thavnairian Onion to my shopping list")]
    public void Garden_things_are_read_as_before(string text)
    {
        var (with, without) = (new QuestionReader(Names with { IsItem = n => n.ToUpperInvariant() is "THAVNAIRIAN ONION" or "THAVNAIRIAN ONION SEEDS" or "DELUXE GARDEN PATCH" or "GRADE 3 THANALAN TOPSOIL" or "FISH MEAL" }).Read(text), Reader.Read(text));
        Assert.Equal((without.Topic, without.Rest, without.Crop, without.Count), (with.Topic, with.Rest, with.Crop, with.Count));
        Assert.Equal(AskTopic.Foreign, Reader.Read("how much is a chocobo").Topic);
    }

    /// <summary>Without the game's jobs there's nothing to switch to.</summary>
    [Fact]
    public void Three_letters_are_only_a_job_when_the_game_has_it()
    {
        var reader = new QuestionReader(new AskNames([], []));
        Assert.NotEqual(AskTopic.SwitchJob, reader.Read("smn").Topic);
        Assert.NotEqual(AskTopic.SwitchJob, Reader.Read("smm").Topic);
    }

    /// <summary>"What if I craft it?" is about what was asked before, and "And twice a day?" goes on supposing.</summary>
    [Fact]
    public void What_if_goes_on_from_the_question_before()
    {
        var wall = Reader.Read("how much is a Glade Mansion Wall");
        Assert.Equal((SupposedKind.Craft, wall.Rest), (Reader.Read("What if I craft it myself?", wall).If!.Kind, Reader.Read("What if I craft it myself?", wall).Rest));

        var onions = Reader.Read("When are my onions ready?");
        var fed = Reader.Read("what if i fertilise once a day", onions);
        Assert.Equal((onions.Crops, 1), (fed.Crops, fed.If!.Number));
        var more = Reader.Read("And every hour?", fed);
        Assert.Equal((onions.Crops, 24, "And every hour?"), (more.Crops, more.If!.Number, more.Text));

        var plot = Reader.Read("what are my chances for ward 5 plot 30 in the mist");
        var busy = Reader.Read("what if 5 more people enter", plot);
        Assert.Equal((plot.PlotNumber, plot.Ward, plot.Districts, 5), (busy.PlotNumber, busy.Ward, busy.Districts, busy.If!.Number));
        Assert.Equal((plot.PlotNumber, 20), (Reader.Read("and 20 more?", busy).PlotNumber, Reader.Read("and 20 more?", busy).If!.Number));

        var away = Reader.Read("What if I'm away for 5 days?");
        Assert.Equal(TimeSpan.FromDays(14), Reader.Read("and for two weeks?", away).If!.Time);

        // Something else is something else.
        Assert.Equal(AskTopic.Ready, Reader.Read("When are my onions ready?", away).Topic);
        Assert.Null(Reader.Read("When are my onions ready?", fed).If);
    }

    /// <summary>A question about one project is about no other (DalamudQA, 2026-12-29).</summary>
    [Fact]
    public void It_knows_the_players_projects()
    {
        AskProject first = new(Guid.NewGuid(), "QA first"), floor = new(Guid.NewGuid(), "QA first floor"), kitchen = new(Guid.NewGuid(), "Kitchen"), home = new(Guid.NewGuid(), "Home"), onions = new(Guid.NewGuid(), "10 Thavnairian Onions"), cellar = new(Guid.NewGuid(), "Onion cellar");
        QuestionReader reader = new(Names with { Projects = [first, floor, kitchen, home, onions, cellar] });
        void Is(string text, AskTopic topic, params Guid[] projects)
        {
            var read = reader.Read(text);
            Assert.Equal((topic, string.Join(',', projects)), (read.Topic, string.Join(',', read.Projects)));
        }

        Is("how far along is QA first", AskTopic.Projects, first.Id);
        Is("How far is QA first floor?", AskTopic.Projects, floor.Id);
        Is("how is qa first going", AskTopic.Projects, first.Id);
        Is("how far is my kitchen", AskTopic.Projects, kitchen.Id);
        Is("how far is my kitchn", AskTopic.Projects, kitchen.Id);
        Is("how far are QA first and the kitchen", AskTopic.Projects, first.Id, kitchen.Id);
        Is("how far is the onion cellar", AskTopic.Projects, cellar.Id);
        Is("what do i still need to buy for QA first", AskTopic.ToBuy, first.Id);

        // Without a name it's about all of them, and "Home" is only a project when it's called one.
        Is("how are my projects going", AskTopic.Projects);
        Is("how far along are my projects", AskTopic.Projects);
        Is("when do i have to visit my home", AskTopic.Visits);
        Is("how far is the project home", AskTopic.Projects, home.Id);
        Assert.Equal(AskTopic.Ready, reader.Read("when are my onions ready").Topic);
        Assert.Equal(AskTopic.Grow, reader.Read("I want 10 Thavnairian Onions").Topic);
        Assert.Equal(50, reader.Read("when are my 10 Thavnairian Onions ready").Crop);

        // Every other question means the same as without them.
        List<string> wrong = [];
        foreach (var question in Questions())
        {
            var (text, topic) = ((string)question[0], (string)question[1]);
            if (reader.Read(text).Topic is var read && read.ToString() != topic)
            {
                wrong.Add($"{text}: {read}, not {topic}");
            }
        }

        Assert.Empty(wrong);
    }

    /// <summary>A whole question is its own, whatever came before.</summary>
    [Fact]
    public void A_new_question_starts_anew()
    {
        var before = new[] { "When are my onions ready?", "Show me plots with less than 3 bids", "How do I enter the lottery?" }.Select(q => Reader.Read(q)).ToList();
        List<string> wrong = [];
        foreach (var question in Questions())
        {
            var (text, topic) = ((string)question[0], (string)question[1]);

            // A few words that only name something take their meaning from before, which is right.
            if (text.Split(' ').Length >= 4)
            {
                wrong.AddRange(before.Where(b => Reader.Read(text, b).Topic.ToString() != topic).Select(b => $"{b.Text} {text}: {Reader.Read(text, b).Topic}"));
            }
        }

        Assert.Empty(wrong);
    }

    /// <summary>A number isn't a time, and a question with a time in it stays one.</summary>
    [Theory]
    [InlineData("at 5 million")]
    [InlineData("10")]
    [InlineData("9 medium plots")]
    [InlineData("under 4 million")]
    [InlineData("w5 p9")]
    [InlineData("tomorrow")]
    [InlineData("tonight")]
    [InlineData("every day")]
    [InlineData("does it need water every day at 9am?")]
    [InlineData("what closes at 9pm")]
    public void Not_every_time_asks_for_a_reminder(string text) => Assert.NotEqual(AskTopic.Remind, Reader.Read(text).Topic);

    /// <summary>What's left without the time is what it's about.</summary>
    [Theory]
    [InlineData("Every day at 9am", "", true)]
    [InlineData("every day at 9am, water the garden!", "water the garden!", true)]
    [InlineData("water my plants every day at 9 pm", "water my plants", true)]
    [InlineData("At 9pm check the placard", "check the placard", false)]
    public void A_time_says_when_without_remind_me(string text, string about, bool again)
    {
        var read = Reader.Read(text);
        Assert.Equal((AskTopic.Remind, about, again), (read.Topic, read.Rest.Trim(' ', ',', '.'), read.When?.Again));
    }

    /// <summary>Whatever is typed, it's read without a fault.</summary>
    [Fact]
    public void Anything_can_be_typed()
    {
        foreach (var text in new[] { string.Empty, " ", "?", "...", "999999999999 million", "ward 99 plot 99", "W5P", "10", "ten", "🌱🌱🌱", "Ünïcode tëxt", new string('a', 5000), string.Join(' ', Enumerable.Repeat("onion", 400)), "less than bids", "''", "less than 99999999999 bids", "99999999999999999999 gil", "\\d+(", "of of of the", "add", "remind me", "buy 5" })
        {
            Assert.Equal(text.Trim(), Reader.Read(text, Reader.Read("Show me plots")).Text);
        }
    }

    [Theory]
    [MemberData(nameof(Questions))]
    public void It_understands(string text, string topic, string also)
    {
        var read = Reader.Read(text);
        Assert.Equal(topic, read.Topic.ToString());
        Assert.Equal(text, read.Text);
        if (also.Length > 0)
        {
            // An item's name comes last, as it has spaces.
            var rest = also.IndexOf("rest=", StringComparison.Ordinal);
            if (rest >= 0)
            {
                Assert.Equal(also[(rest + 5)..], read.Rest, ignoreCase: true);
                also = also[..rest];
            }

            Assert.All(also.Split(' ', StringSplitOptions.RemoveEmptyEntries), Check);
        }

        void Check(string part)
        {
            var value = part[(part.IndexOf('=', StringComparison.Ordinal) + 1)..];
            var is_ = part.Split('=')[0] switch
            {
                "crop" => read.Crop?.ToString(CultureInfo.InvariantCulture),
                "count" => read.Count?.ToString(CultureInfo.InvariantCulture),
                "home" => read.Homes.Count == 1 && read.Homes[0] == Frostlantern ? "Frostlantern" : "another",
                "under" => read.FewerThan?.ToString(CultureInfo.InvariantCulture),
                "price" => read.MaxPrice?.ToString(CultureInfo.InvariantCulture),
                "size" => string.Join('+', read.Sizes),
                "district" => string.Join('+', read.Districts),
                "ward" => read.Ward?.ToString(CultureInfo.InvariantCulture),
                "plot" => read.PlotNumber?.ToString(CultureInfo.InvariantCulture),
                "guide" => read.Guide,
                "job" => read.Job?.ToString(CultureInfo.InvariantCulture) ?? "none",
                "purse" => read.Purse ? value : "no",
                "this" => read.This ? value : "no",
                "nothing" => read.Rest.Length == 0 ? value : read.Rest,
                "part" => read.Lottery.ToString(),
                "about" => read.About.ToString(),
                "if" => read.If?.Kind.ToString(),
                "of" => read.If?.Number?.ToString(CultureInfo.InvariantCulture) ?? "none",
                "days" => read.If?.Time?.TotalDays.ToString("0.##", CultureInfo.InvariantCulture) ?? "none",
                "until" => read.If?.Until?.ToString() ?? (read.If?.UntilDate is { } date ? $"{date.Day}.{date.Month}" : "none"),
                "all" => read.If?.All.ToString(),
                "together" => read.If?.Together?.ToString() ?? "none",
                "seeds" => read.Seeds ? value : "no",
                "worth" => read.Worth ? value : "no",
                "keeps" => read.Keeps ? value : "no",
                "many" => read.HowMany ? value : "no",
                "best" => read.Best ? value : "no",
                "cheapest" => read.Cheapest ? value : "no",
                "company" => read.Company == true ? value : "no",
                "personal" => read.Company == false ? value : "no",
                _ => "not a known sign",
            };
            Assert.True(value == is_, $"{part}: it understood {is_ ?? "nothing"}");
        }
    }
}
