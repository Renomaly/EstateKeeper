namespace EstateKeeper.Core.Gardening;

/// <summary>A part of one of the Guide's topics.</summary>
/// <param name="Head">What it's called, or nothing.</param>
public abstract record GuideBlock(string Head);

/// <summary>What to do, one after the other.</summary>
/// <param name="Head">What it's called, or nothing.</param>
/// <param name="Rows">Each step, and what it means.</param>
public sealed record GuideSteps(string Head, IReadOnlyList<(string Title, string Words)> Rows) : GuideBlock(Head);

/// <summary>A few things to know.</summary>
/// <param name="Head">What they're about, or nothing.</param>
/// <param name="Rows">Each one, and what there is to say about it.</param>
public sealed record GuidePoints(string Head, IReadOnlyList<(string Title, string Words)> Rows) : GuideBlock(Head);

/// <summary>A row of a table.</summary>
/// <param name="Cells">Its cells.</param>
public sealed record GuideRow(params string[] Cells)
{
    /// <summary>Gets the item whose picture is in front, or 0 for none.</summary>
    public uint Item { get; init; }
}

/// <summary>A small table.</summary>
/// <param name="Head">What it's called, or nothing.</param>
/// <param name="Columns">What its columns are called, or none when they need no name.</param>
/// <param name="Shares">How much of the width each has.</param>
/// <param name="Rows">Its rows.</param>
public sealed record GuideTable(string Head, IReadOnlyList<string> Columns, IReadOnlyList<float> Shares, IReadOnlyList<GuideRow> Rows) : GuideBlock(Head);

/// <summary>A deluxe patch with two crops in turn, and how often each bed gives a seed of a third one.</summary>
/// <param name="One">The crop in the first bed.</param>
/// <param name="Other">The other one.</param>
/// <param name="Gives">What they give.</param>
/// <param name="Chance">How often a bed gives one, from 0 to 1.</param>
/// <param name="Words">What to say about it.</param>
public sealed record GuidePatch(Crop One, Crop Other, Crop Gives, double Chance, string Words) : GuideBlock(string.Empty)
{
    /// <summary>Gets how many beds have a chance: all but the one that's planted first.</summary>
    public int Beds => Garden.BedsIn(PlanterKind.Deluxe) - 1;
}

/// <summary>One of the Guide's topics.</summary>
/// <param name="Name">What it's called when it's looked for by name.</param>
/// <param name="Title">What it's about.</param>
/// <param name="About">What it says, in a few words.</param>
/// <param name="Intro">What it begins with.</param>
/// <param name="Keeper">What EstateKeeper does about it.</param>
/// <param name="Blocks">What it says.</param>
public sealed record GuideTopic(string Name, string Title, string About, string Intro, string Keeper, IReadOnlyList<GuideBlock> Blocks);

/// <summary>
/// Gardening explained from the first seed on, for someone who has never planted anything (Renomaly, 2026-12-26: "ensure its
/// aimed at someone who is brand new to gardening"). Every fact was checked against the game's own data, its patch notes or
/// FFXIV Gardening's measurements. Renomaly approved the texts as mock-ups.
/// </summary>
public static class GuideTopics
{
    // The crops the texts name.
    private const int Orange = 11, Kukuru = 36, Apricot = 37, Tea = 39, Glazenut = 42, Sylkis = 45, Krakka = 49, Onion = 50, Gysahl = 57, Oldrose = 70;

    /// <summary>Gets the topics, the one to start with in front.</summary>
    /// <param name="names">What the game calls its crops.</param>
    /// <param name="onion">What a Thavnairian Onion sells for, or null when nobody knows.</param>
    /// <param name="tends">Whether EstateKeeper can work in the garden itself.</param>
    public static IReadOnlyList<GuideTopic> All(CropNames names, long? onion, bool tends = true)
    {
        ArgumentNullException.ThrowIfNull(names);
        return [First(), Patches(), Watering(names), SoilKinds(), Pots(), Fertiliser(tends), Crossing(names), Growing(names, onion)];
    }

    private static GuideTopic First() => new(
        "first",
        "Your first garden",
        "Start here if you're new",
        "Gardening means growing crops at your home. You plant a seed, give it water, and harvest it a few days later.",
        "Today shows what needs water and what's ready, so you don't have to remember any of it.",
        [
            new GuideSteps(string.Empty,
            [
                ("Get something to plant in", "With a house, buy a garden patch for its yard. The Round Garden Patch costs 3,000 gil at the Housing Merchant in any residential district. No yard? A flowerpot for 1,200 gil stands indoors, in an apartment too."),
                ("Get a seed and soil for each bed", "Potting Soil costs 120 gil at the Material Supplier. For a start, take La Noscean Orange Seeds: botanists gather them, and they cost next to nothing on the market board."),
                ("Plant", "Click an empty bed and choose \"Plant Seeds\". Then put in one soil and one seed."),
                ("Water once a day", "Click the crop and choose \"Tend Crop\". A crop without water turns purple after a day or two, and about a day later it dies."),
                ("Harvest", "Oranges are ready after five days, and each bed gives twelve. Click the crop and choose \"Harvest Crop\". A ripe crop never dies, so take your time."),
            ]),
            new GuideTable("Words you'll see", [], [0.25f, 0.75f],
            [
                new("Bed", "Room for one plant"),
                new("Patch", "Four, six or eight beds, side by side"),
                new("Tend", "The game's word for watering"),
                new("Wilting", "The crop has turned purple and needs water now"),
                new("Crossbreeding", "Growing two crops side by side to get the seed of another one"),
            ]),
        ]);

    private static GuideTopic Patches() => new(
        "patches",
        "Patches and beds",
        "What to buy, and how many fit",
        "A garden patch stands in the yard of a house. Each of its beds holds one plant.",
        "Suggestions for your gardens tell you when a bed has stood empty for a while.",
        [
            new GuideTable("Which patch", [string.Empty, "Beds", "Price"], [0.56f, 0.22f, 0.22f],
            [
                new("Round Garden Patch", "4", "3,000 gil") { Item = GrowPage.RoundPatch },
                new("Oblong Garden Patch", "6", "12,000 gil") { Item = GrowPage.OblongPatch },
                new("Deluxe Garden Patch", "8", "48,000 gil") { Item = GrowPage.DeluxePatch },
            ]),
            new GuidePoints(string.Empty,
            [
                ("Where to buy one", "The Housing Merchant in any residential district sells all three."),
                ("Which one to choose", "The largest you can afford. A house has room for a number of patches, not beds, so a deluxe patch gives you twice as much as a round one."),
                ("Changing to a larger one", "Right after a harvest is the best time. Put the old patch in the outdoor storeroom, and then place the new one. Crops you leave in a stored patch stay alive, but they don't grow."),
            ]),
            new GuideTable("How many fit", [string.Empty, "Patches", "Flowerpots"], [0.56f, 0.22f, 0.22f],
            [
                new("Small house", "1", "2"),
                new("Medium house", "2", "3"),
                new("Large house", "3", "4"),
                new("Apartment or private chambers", "None", "2"),
            ]),
        ]);

    private static GuideTopic Watering(CropNames names)
    {
        string Kinds(int hours, int[] shown)
        {
            var others = Crops.All.Count(c => c.WiltHours == hours) - shown.Length;
            return $"{string.Join(", ", shown.Select(c => names.Many(Crops.Find(c)!)))} and {others} others";
        }

        return new(
            "watering",
            "Watering",
            "How long each crop can wait",
            "Water keeps a crop alive. It doesn't make it grow any faster, and you can't give too much.",
            "Today lists what needs water next, and a reminder comes before a crop wilts.",
            [
                new GuideTable("How long a crop can wait", ["Water every", "Crops"], [0.25f, 0.75f],
                [
                    new("24 hours", Kinds(24, Often)),
                    new("36 hours", Kinds(36, Between)),
                    new("48 hours", $"{Crops.All.Count(c => c.WiltHours == 48)} crops, such as oranges, figs, carrots and cabbages"),
                    new("Never", "Flowers, and a few crops that are ready within two days"),
                ]),
                new GuidePoints("When it's late",
                [
                    ("It turns purple", "The crop is wilting. Water it and it's well again. It hasn't stopped growing, so nothing is lost."),
                    ("A day later it dies", "Remove it to free the bed. Its seed is gone."),
                    ("Once it's ripe", "It needs no water any more, and it stays until you harvest it."),
                ]),
                new GuidePoints("Away for a few days?",
                [
                    ("Ask a friend", "Anyone can water the crops in anyone's yard."),
                    ("Or store the patch", "In the outdoor storeroom its crops need no water, and they don't grow until it's back."),
                ]),
            ]);
    }

    private static GuideTopic SoilKinds() => new(
        "soils",
        "Soils",
        "Which one to use",
        "Every seed is planted with one soil, which is used up. Which one you need depends on what you want from the harvest.",
        "A growing plan chooses the soil for every bed.",
        [
            new GuideTable(string.Empty, [string.Empty, "What it does", "Use it when"], [0.3f, 0.4f, 0.3f],
            [
                new("Potting Soil", "Nothing special. 120 gil at the Material Supplier", "You simply want the crop") { Item = Soils.Potting },
                new("Thanalan Topsoil", "Makes crossbreeding work far more often", "You want a new seed") { Item = 7766 },
                new("Shroud Topsoil", "Most crops give more from each bed, up to twice as many", "You want plenty of a crop") { Item = 7763 },
                new("La Noscean Topsoil", "Raises the chance of high quality, which hardly matters today", "You need high quality") { Item = 7760 },
            ]),
            new GuidePoints(string.Empty,
            [
                ("Grades", "Each topsoil comes in Grade 1, 2 and 3. Grade 3 works best and costs the most. Growing plans always cross in Grade 3 Thanalan Topsoil, unless nobody sells it."),
                ("Where topsoil comes from", "Miners gather it, and the market board sells it."),
                ("When Shroud is wasted", "Thavnairian Onions, Glazenuts and a few others always give one crop from a bed, whatever the soil."),
            ]),
        ]);

    private static GuideTopic Pots() => new(
        "flowerpots",
        "Flowerpots",
        "Growing without a yard",
        "A flowerpot stands indoors and holds one plant. It's all you need to start without a yard.",
        "Your flowerpots are on Today, beside your patches.",
        [
            new GuidePoints(string.Empty,
            [
                ("What grows in one", "Every crop that grows in a patch, and flowers for your vases. Those grow only here, and they're ready in one day."),
                ("What doesn't work", "Crossbreeding. That takes two crops side by side."),
                ("Watering", "Crops need water as often as they do in a patch. Flowers are ready before they need any."),
                ("Where to buy one", "The Housing Merchant in any residential district sells them for 1,200 gil."),
            ]),
            new GuideTable("How many fit", [string.Empty, "Flowerpots"], [0.7f, 0.3f],
            [
                new("Apartment or private chambers", "2"),
                new("Small house", "2"),
                new("Medium house", "3"),
                new("Large house", "4"),
            ]),
        ]);

    private static GuideTopic Fertiliser(bool tends) => new(
        "fertiliser",
        "Fertiliser",
        "Ready a little sooner",
        "Fertiliser makes a crop ready sooner. There's one kind for every crop: Fish Meal.",
        tends ? "With \"Fertilise\" on, automatic gardening does it in every round." : "In a growing plan you choose how often, and see how much sooner it's done.",
        [
            new GuidePoints(string.Empty,
            [
                ("What it does", "Each one takes 1% off the time the crop still needs. So it helps most just after planting, and hardly at all near the end."),
                ("How to use it", "Click the crop and choose \"Fertilize Crop\". Each crop takes one an hour, for as long as it grows."),
                ("When to use it", "In the first hours after planting, if you can stay around. Ten in a row, one an hour, do as much for a ten-day crop as two a day until it's ready."),
                ("What it costs", "21 gil at the Material Supplier in any residential district."),
                ("What it doesn't do", "It gives no more crops, and it doesn't help with crossbreeding."),
            ]),
            new GuideTable("How much sooner a crop is ready", ["Growing time", "One a day", "Two a day", "Ten in a row"], [0.28f, 0.24f, 0.24f, 0.24f],
            [
                new("5 days", "3½ hours", "6 hours", "11 hours") { Item = Crops.Find(Orange)!.Item },
                new("7 days", "6½ hours", "11½ hours", "15½ hours") { Item = Crops.Find(Glazenut)!.Item },
                new("10 days", "12 hours", "22 hours", "22 hours") { Item = Crops.Find(Onion)!.Item },
            ]),
            new GuidePoints(string.Empty, [("What helps even more", "Harvest on the day a crop is ripe, and plant again at once.")]),
        ]);

    private static GuideTopic Crossing(CropNames names)
    {
        var (one, other, gives) = (Crops.Find(Kukuru)!, Crops.Find(Sylkis)!, Crops.Find(Onion)!);
        var chance = CrossOutlook.Even(new(one.Id, other.Id, [gives.Id]), Soils.Best.Item, gives.Id);
        return new(
            "crossbreeding",
            "Crossbreeding",
            "New seeds from two crops",
            $"Plant two different crops side by side, and you may find the seed of a third one when you harvest. Some seeds, such as {names.Seeds(gives)}, can only be made this way.",
            "A growing plan does all of this for you. It finds the pairs, the beds and the soil.",
            [
                new GuidePatch(one, other, gives, chance, $"{names.Seeds(one)} and {names.Seeds(other)} in Grade 3 Thanalan Topsoil. Each bed has a {GuidePage.Percent(chance)} chance of an onion seed, because half of the time this pair gives another seed instead."),
                new GuideSteps(string.Empty,
                [
                    ("Choose two crops that go together", "Research shows which pairs give which seed."),
                    ("Plant one bed first", "Nothing grows beside it yet, so this bed can't give a new seed."),
                    ("Go round with the two crops in turn", "Now every bed has the other crop beside it. In a patch with eight beds, seven have a chance."),
                    ("Use Thanalan Topsoil", $"A new seed forms {Soils.ForCrossing[0].CrossesIn100} times out of 100 in Grade 3, {Soils.ForCrossing[1].CrossesIn100} times in Grade 2 and {Soils.ForCrossing[2].CrossesIn100} in Grade 1. In other soil that's rare."),
                    ("Harvest", "You get the crop as usual. When it worked, the new seed comes with it."),
                ]),
            ]);
    }

    private static GuideTopic Growing(CropNames names, long? onion) => new(
        "growing",
        "What to grow",
        "To learn, to sell or for your chocobo",
        "That depends on what you'd like to have. These are good places to begin.",
        "Choose a crop in Create growing plan, and it works out the whole way there.",
        [
            new GuideTable(string.Empty, [string.Empty, "What to grow", "Good to know"], [0.23f, 0.31f, 0.46f],
            [
                new("To learn", names.Many(Crops.Find(Orange)!), "Five days, water every other day, and twelve from a bed") { Item = Crops.Find(Orange)!.Item },
                new("To sell", names.Many(Crops.Find(Onion)!), onion is { } gil ? $"About {CrossPage.Nearly(gil)} gil each, after several weeks of crossbreeding" : "Several weeks of crossbreeding, and each one sells for a lot") { Item = Crops.Find(Onion)!.Item },
                new("For your home", "Oldroses, tulips and more", "Flowers for your vases, one day in a flowerpot") { Item = Crops.Find(Oldrose)!.Item },
            ]),
            new GuidePoints("For your chocobo companion",
            [
                ("Thavnairian Onions", "It needs one for each rank from 11 to 20, ten in all."),
                ("Curiel Roots and Sylkis Buds", "Curiel Roots give it more experience, and Sylkis Buds a stronger attack."),
            ]),
        ]);

    // The crops the watering table names. Someone who grows them should know.
    private static int[] Often => [Onion, Krakka, Gysahl, Glazenut];

    private static int[] Between => [Apricot, Kukuru, Tea];
}
