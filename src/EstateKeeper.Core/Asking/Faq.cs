using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Core.Asking;

/// <summary>A question that players often have, and the answer.</summary>
/// <param name="Says">The answer, with the names in it between stars.</param>
/// <param name="Asks">How they ask it.</param>
public sealed record FaqLine(string Says, params string[] Asks)
{
    /// <summary>Gets which of the Guide's topics says more about it, or null.</summary>
    public string? Guide { get; init; }

    /// <summary>Gets which part of the lottery it's about, when it's the answer to anything about that part.</summary>
    public LotteryPart? Part { get; init; }

    /// <summary>Gets what they may want to know next.</summary>
    public IReadOnlyList<string> Then { get; init; } = [];

    /// <summary>Gets the question as it's written out, such as "Where can I buy Fish Meal?".</summary>
    public string Question => $"{HeaderWords.Capital(string.Join(' ', Asks[0].Split(' ').Select(w => w is "i" or "i'm" or "i'll" or "i've" ? HeaderWords.Capital(w) : w)))}{(Asks[0].StartsWith("explain", StringComparison.Ordinal) ? "." : "?")}";
}

/// <summary>
/// What Caretaker says to the questions that players often have about gardening, the housing lottery and EstateKeeper itself.
/// Each answer stands on its own, unlike a line of the Guide, which is read with the lines around it.
/// </summary>
public static class Faq
{
    // As alike as this, and the question is the same in other words.
    private const double SameQuestion = 0.62;

    // As many of the same words as this, and nothing else can be meant.
    private const double SameWords = 0.85;

    private const string WhatPays = "Which crops make the most money?", Onions = "I want 10 Thavnairian Onions";

    // Who else might water, and what: "Can friends water my garden?" and "Can anyone water my plants?" ask the same.
    private static readonly string[] Others = ["friends", "a friend", "somebody else", "other people", "anyone", "strangers", "my free company"], Grown = ["garden", "crops", "plants"];

    /// <summary>Finds the answer to a question, or gives null when it isn't one of these.</summary>
    /// <param name="question">What the player wrote.</param>
    /// <param name="lines">The answers to choose from.</param>
    public static FaqLine? Of(string question, IEnumerable<FaqLine> lines) => Best(question, lines, Nearest.Alike, SameQuestion);

    /// <summary>Finds the answer to a question that's asked nearly word for word, so it can't be about anything else.</summary>
    /// <param name="question">What the player wrote.</param>
    /// <param name="lines">The answers to choose from.</param>
    public static FaqLine? Literally(string question, IEnumerable<FaqLine> lines) => Best(question, lines, Nearest.Literal, SameWords);

    /// <summary>Gets what players ask about gardening. The game's rules were checked against FFXIV Gardening and the wikis.</summary>
    /// <param name="names">What the game calls its crops.</param>
    public static IReadOnlyList<FaqLine> Gardening(CropNames names)
    {
        ArgumentNullException.ThrowIfNull(names);
        string Many(int crop) => names.Many(Crops.Find(crop)!);
        const int Orange = 11, Glazenut = 42, Onion = 50;
        var (first, second, third) = (Soils.ForCrossing[0].CrossesIn100, Soils.ForCrossing[1].CrossesIn100, Soils.ForCrossing[2].CrossesIn100);
        return
        [
            // The first steps.
            new("Put a garden patch in your yard, or a flowerpot indoors. Plant a seed in soil, water it *once a day*, and harvest it a few days later. My Guide shows each step.", "how do i start gardening", "how does gardening work", "what is gardening", "explain gardening", "i'm new to gardening")
            {
                Guide = "first", Then = ["Where can I buy a garden patch?", "What should I grow?"],
            },
            new("Click an empty bed and choose *Plant Seeds*. Then put in one soil and one seed, and that's it.", "how do i plant something", "how to plant seeds", "how do i sow")
            {
                Guide = "first", Then = ["Which soil should I use?", "What should I grow?"],
            },
            new("Click the crop and choose *Tend Crop*. That's the game's word for watering.", "how do i water my crops", "how do i water", "how to water a plant", "how do i tend a crop")
            {
                Guide = "first", Then = ["How often do I need to water?"],
            },
            new("Click the crop and choose *Harvest Crop*. A ripe crop never dies, so take your time.", "how do i harvest my crops", "how to harvest", "how do i pick my crops")
            {
                Guide = "first", Then = ["What's ready to harvest?"],
            },
            new("Click it and choose *Remove Crop*. The bed is free again, but the crop and its seed are gone.", "how do i remove a crop", "how do i remove a dead plant", "how to get rid of a plant", "how do i clear a bed")
            {
                Guide = "watering", Then = ["Which beds are empty?"],
            },
            new($"It can be! It takes a few minutes a day, and crops such as *{Many(Onion)}* sell for a lot, because their seeds take weeks of crossbreeding.", "is gardening worth it", "should i start gardening", "is gardening profitable", "can i make money with gardening")
            {
                Guide = "growing", Then = [WhatPays, "How do I start gardening?"],
            },
            new("It grows even while it's wilting, but the game brings crops up to date only about once an hour. In a patch that's in the storeroom, nothing grows until you place it again.", "why isn't my crop growing", "why does my plant not grow", "my crops don't grow", "why is my garden stuck")
            {
                Guide = "watering", Then = ["When are my crops ready?"],
            },
            new($"Between 18 hours and ten days, depending on the crop. *{Many(Orange)}* take five days, for example, and *{Many(Onion)}* ten.", "how long do crops take to grow", "how long does a plant need", "how long until a crop is ready to harvest")
            {
                Guide = "growing", Then = ["When are my crops ready?"],
            },

            // Watering.
            new("Every 24, 36 or 48 hours, depending on the crop. Once a day is always enough, and flowers need no water at all.", "how often do i need to water", "how often should i water my crops", "how long can crops go without water", "do i have to water every day")
            {
                Guide = "watering", Then = ["What needs water?"],
            },
            new("They went too long without water. A crop wilts after a day or two, and about a day later it dies. I can tell you before that happens.", "why did my plants die", "why are my crops dead", "why did my crop wither", "what killed my plants")
            {
                Guide = "watering", Then = ["Remind me to water my garden", "What needs water?"],
            },
            new("It's wilting. Water it within a day, and it's well again. It hasn't stopped growing, so nothing is lost.", "why is my crop purple", "why are my plants wilting", "what does wilting mean", "my crop has seen better days")
            {
                Guide = "watering", Then = ["What needs water?"],
            },
            new("No. Water only keeps a crop alive. It doesn't make it grow any faster, and you can't give too much.", "does water make crops grow faster", "can i water too much", "can i overwater my crops")
            {
                Guide = "watering", Then = ["What does fertiliser do?"],
            },
            new("Yes, anyone can water the crops in anyone's yard. That's handy when you're away.", ["can a friend water my plants", "can i water a friend's garden", "can i water somebody else's crops", .. Others.SelectMany(o => Grown.Select(g => $"can {o} water my {g}"))])
            {
                Guide = "watering", Then = ["What needs water?"],
            },
            new("Strangers can only water your crops, not harvest them. In a Free Company's yard, the company's ranks decide who may harvest.", "can other people steal my crops", "can someone else harvest my plants", "can strangers harvest my garden", "are my crops safe from thieves")
            {
                Guide = "watering",
            },
            new("Ask a friend: anyone can water the crops in your yard. Or put the patch in the outdoor storeroom. Its crops need no water there, and they grow on once you place it again.", "what if i go on holiday", "i'm away for a few days", "who waters my garden while i'm away", "how do i keep my crops alive on vacation")
            {
                Guide = "watering",
            },
            new("Nothing happens to it. A ripe crop needs no water, and it stays until you harvest it.", "what if i don't harvest", "does a ripe crop die", "how long does a ready crop last", "do ripe crops go bad", "do i need to water a ready crop")
            {
                Guide = "watering", Then = ["What's ready to harvest?"],
            },

            // Soils.
            new("That depends on what you want. *Thanalan Topsoil* is for crossbreeding, *Shroud Topsoil* gives more crops from each bed, and *Potting Soil* does for the rest.", "which soil should i use", "what's the best soil", "what soil do i need", "does soil matter", "what does soil do")
            {
                Guide = "soils", Then = ["What do the grades mean?", "How does crossbreeding work?"],
            },
            new("*Thanalan Topsoil* makes crossbreeding work far more often. *Shroud Topsoil* gives you more crops from each bed, up to twice as many.", "what is the difference between thanalan and shroud topsoil", "thanalan or shroud soil", "what does thanalan topsoil do", "what does shroud topsoil do")
            {
                Guide = "soils", Then = ["What do the grades mean?"],
            },
            new($"Grade 3 works best and costs the most. With Thanalan Topsoil, a new seed forms *{first} times out of 100* in Grade 3, {second} times in Grade 2 and {third} in Grade 1. That's why growing plans cross in Grade 3.", "what do the grades mean", "is grade 3 soil better", "grade 1 or grade 3 topsoil", "which grade of soil")
            {
                Guide = "soils",
            },
            new("Miners gather *topsoil*, and the market board sells it. *Potting Soil* costs 120 gil at the Material Supplier in any residential district.", "where do i get soil", "where can i buy topsoil", "where to buy potting soil", "how do i get grade 3 soil")
            {
                Guide = "soils",
            },
            new("It raises the chance of high quality, which hardly matters for crops today. I'd leave it.", "what does la noscean topsoil do", "is la noscean soil good")
            {
                Guide = "soils",
            },

            // Fertiliser.
            new("Each *Fish Meal* takes 1% off the time a crop still needs. So it helps most just after planting, and hardly at all near the end.", "what does fertiliser do", "how does fertiliser work", "what is fish meal for", "what's the point of fertiliser")
            {
                Guide = "fertiliser", Then = ["Is Fish Meal worth it?", "How often can I fertilise?"],
            },
            new("For crops that take five days or more, yes. One a day makes a ten-day crop ready about 12 hours sooner, for 21 gil a time. Quick crops hardly get faster.", "is fish meal worth it", "should i fertilise", "is fertiliser worth it", "should i use fish meal")
            {
                Guide = "fertiliser", Then = ["How is my plan going?"],
            },
            new("Once an hour for each crop, as long as it grows. They add up, but each one takes a little less off than the one before.", "how often can i use fish meal", "does fertiliser stack", "how many fish meal can i use", "can i fertilise more than once", "how often can i fertilise")
            {
                Guide = "fertiliser", Then = ["Is Fish Meal worth it?"],
            },
            new("Click the crop and choose *Fertilize Crop*.", "how do i fertilise", "how do i use fish meal", "how to use fertiliser")
            {
                Guide = "fertiliser", Then = ["How often can I fertilise?"],
            },
            new("*Fish Meal* costs 21 gil at the Material Supplier in any residential district.", "where can i buy fish meal", "how much does fish meal cost", "where do i get fertiliser", "how much is fertiliser")
            {
                Guide = "fertiliser", Then = ["Is Fish Meal worth it?"],
            },
            new("No, it only makes a crop ready sooner. For more crops from a bed, use *Shroud Topsoil*. For new seeds, use *Thanalan Topsoil*.", "does fertiliser give more crops", "does fish meal help with crossbreeding", "does fertiliser increase my yield")
            {
                Guide = "fertiliser", Then = ["Which soil should I use?"],
            },

            // Patches.
            new("At the *Housing Merchant* in any residential district. The round one with four beds costs 3,000 gil, the oblong one with six 12,000, and the deluxe one with eight 48,000.", "where can i buy a garden patch", "how much does a garden patch cost", "what patches are there", "how do i get a garden patch")
            {
                Guide = "patches", Then = ["Which patch should I buy?"],
            },
            new("The largest you can afford. A house has room for a number of patches, not beds, so a *Deluxe Garden Patch* gives you twice as much as a round one.", "which patch should i buy", "which garden patch is best", "what is the best garden patch")
            {
                Guide = "patches", Then = ["How many patches fit?"],
            },
            new("A *Deluxe Garden Patch* has eight beds and costs 48,000 gil at the Housing Merchant.", "how much is a deluxe garden patch", "how many beds does a deluxe patch have") { Guide = "patches" },
            new("An *Oblong Garden Patch* has six beds and costs 12,000 gil at the Housing Merchant.", "how much is an oblong garden patch", "how many beds does an oblong patch have") { Guide = "patches" },
            new("A *Round Garden Patch* has four beds and costs 3,000 gil at the Housing Merchant.", "how much is a round garden patch", "how many beds does a round patch have") { Guide = "patches" },
            new("A small house has room for *one patch*, a medium one for *two*, and a large one for *three*. Flowerpots come on top: two, three or four.", "how many patches fit", "how many patches can i have", "how many garden patches can i place", "how big can my garden be") { Guide = "patches" },
            new("A small house has room for *one patch* in its yard, and two flowerpots indoors.", "how many patches can i have in a small house", "how many flowerpots fit in a small house") { Guide = "patches" },
            new("A medium house has room for *two patches* in its yard, and three flowerpots indoors.", "how many patches can i have in a medium house", "how many flowerpots fit in a medium house") { Guide = "patches" },
            new("A large house has room for *three patches* in its yard, and four flowerpots indoors.", "how many patches can i have in a large house", "how many flowerpots fit in a large house") { Guide = "patches" },
            new("Put it in the outdoor storeroom, and then place it where you'd like it. Its crops stay alive in there, but they don't grow until it's back in the yard.", "how do i move my garden patch", "can i move a patch with crops in it", "can i store a garden patch", "what happens to the crops when i store a patch")
            {
                Guide = "patches",
            },
            new("Put the old patch in the outdoor storeroom, and place the new one. Right after a harvest is the best time, because nothing grows in the storeroom.", "how do i change to a larger patch", "how do i replace my garden patch", "how do i upgrade my patch") { Guide = "patches" },

            // Flowerpots.
            new("Yes, in flowerpots. An apartment has room for *two*, and each holds one plant. Every crop grows in them, but they can't crossbreed.", "can i garden in an apartment", "can i grow crops without a house", "do i need a house to garden", "can i garden in my private chambers")
            {
                Guide = "flowerpots", Then = ["What can I grow in a flowerpot?"],
            },
            new("Every crop that grows in a patch, and also *flowers* for your vases. Those grow only in a flowerpot, and they're ready in one day.", "what can i grow in a flowerpot", "what grows in a flowerpot", "what can i plant in a pot")
            {
                Guide = "flowerpots", Then = ["Where can I buy a flowerpot?"],
            },
            new("A flowerpot stands indoors and holds one plant. You plant, water and harvest it just like a bed in a patch.", "how do flowerpots work", "what is a flowerpot for", "what are flowerpots")
            {
                Guide = "flowerpots", Then = ["What can I grow in a flowerpot?", "Where can I buy a flowerpot?"],
            },
            new("At the *Housing Merchant* in any residential district, for 1,200 gil.", "where can i buy a flowerpot", "how much is a flowerpot", "how do i get a flowerpot") { Guide = "flowerpots" },
            new("An apartment and private chambers have room for *two flowerpots*. A small house takes two as well, a medium one three, and a large one four.", "how many flowerpots can i have", "how many flowerpots fit in an apartment") { Guide = "flowerpots" },

            // Crossbreeding.
            new($"Plant two different crops side by side, and you may find the seed of a third one when you harvest. Some seeds, such as *{names.Seeds(Crops.Find(Onion)!)}*, can only be made this way.", "how does crossbreeding work", "what is crossbreeding", "explain intercrossing", "how do i cross two crops", "how do i crossbreed")
            {
                Guide = "crossbreeding", Then = [Onions, "Which soil should I use?"],
            },
            new($"It takes some luck. Even in Grade 3 Thanalan Topsoil a new seed forms {first} times out of 100, and many pairs can give one of two seeds. The bed you plant first never has a chance, because nothing grows beside it yet.", "why didn't i get a seed", "why did crossbreeding not work", "why did my cross fail", "i didn't get the seed i wanted")
            {
                Guide = "crossbreeding", Then = ["Which soil should I use?"],
            },
            new("When you plant. The game then looks at what grows in the beds beside it. So plant one crop first, and the other one next to it.", "when does crossbreeding happen", "do the crops have to be ripe to cross", "when is a cross decided", "in which order do i plant for crossbreeding")
            {
                Guide = "crossbreeding",
            },
            new("No. That takes two crops side by side, and a flowerpot holds only one.", "can i crossbreed in flowerpots", "do flowerpots cross with each other") { Guide = "flowerpots" },
            new($"*{Many(Onion)}*. It needs one for each rank from 11 to 20, so ten in all.", "what does my chocobo need", "what do i grow for my chocobo", "how do i get my chocobo past rank 10", "how many onions does my chocobo need")
            {
                Guide = "growing", Then = [Onions],
            },
            new($"Some crops always give one from a bed, whatever the soil: *{Many(Onion)}*, *{Many(Glazenut)}* and a few others. Most give more in Shroud Topsoil, up to twice as many.", "how do i get more crops from a bed", "how do i increase my yield", "how many crops does a bed give")
            {
                Guide = "soils",
            },
        ];
    }

    /// <summary>Gets what players ask about the housing lottery. The rules were checked against the FFXIV wiki on 27 Dec 2026.</summary>
    public static IReadOnlyList<FaqLine> Lottery { get; } =
    [
        new("You enter for a plot at its placard, and pay its whole price as a deposit. After five days one entry is drawn, and then there are four days to see the result. Everybody who doesn't win gets all of it back.", "how does the housing lottery work", "explain the lottery", "lottery rules")
        {
            Part = LotteryPart.All, Then = ["What do I need to enter?", "When does the lottery end?"],
        },
        new("Go to the plot while entries are open, click its *placard*, and enter the lottery there. You pay the whole price as a deposit, so have that much gil with you.", "how do i enter the lottery", "how do i bid on a plot", "how do i buy a house", "how to get a house")
        {
            Part = LotteryPart.Entering, Then = ["What do I need to enter?", "Which plot has the best odds?"],
        },
        new("Each character can enter for *one plot* in each lottery. Your other characters can enter too.", "can i enter twice", "how many plots can i bid on", "how often can i enter", "can my alt enter too", "can i enter with more than one character")
        {
            Part = LotteryPart.HowOften, Then = ["What do I need to enter?", "What did I enter?"],
        },
        new("No. Once an entry is in, it can't be taken back or changed before the results are out.", "can i cancel my bid", "can i withdraw my entry", "can i change my entry", "can i switch to another plot")
        {
            Then = ["When are the results?"],
        },
        new("Yes, all of it. Collect it at the *same placard* within 90 days after the results, because after that it's lost.", "do i get my gil back if i lose", "what if i lose", "do i lose my deposit", "how do i get my refund", "how long do i have to collect my refund")
        {
            Part = LotteryPart.Refunds, Then = ["Did I win?"],
        },
        new("Go to the plot's *placard* before the results period ends, which takes four days, and complete the purchase there. If you miss that, the plot is gone, and so is half of your deposit.", "how do i claim my house", "how long do i have to claim my plot", "what do i do if i win", "what happens if i don't claim my plot")
        {
            Part = LotteryPart.Claiming, Then = ["When does the lottery end?"],
        },
        new("One job at *level 50* and the rank of *Second Lieutenant* in your Grand Company. You can own one personal house on each world, beside your Free Company's.", "what do i need to enter", "what level do i need to be to buy a house", "do i need to be level 50 to buy a plot", "what are the requirements for a house", "can i buy a house if i already own one", "how many houses can i own")
        {
            Part = LotteryPart.Needs, Then = ["How do I enter the lottery?"],
        },
        new("Yes, if it's *rank 6* or higher and has at least four members. Whoever enters needs the company's permission to buy land, and must have been a member for 30 days.", "can my free company enter the lottery", "what does a free company need for a house", "how do i buy a house for my fc")
        {
            Part = LotteryPart.Companies, Then = ["Show me plots for my FC"],
        },
        new("Then the plot is for sale again in the next lottery. The same happens when nobody claims a win.", "what happens if nobody wins", "what happens if nobody enters", "what happens to plots without entries", "what if the winner doesn't claim")
        {
            Then = ["Which plots have no entries?"],
        },
        new("Yes. If you win, you move, and about 15% of your old plot's price comes off the new one.", "can i move to another plot", "can i enter if i already have a house", "how does relocating work", "what do i get back for my old plot when i move") { Then = ["How do I enter the lottery?"] },
        new("A house is demolished after *45 days* in which nobody of its owners went inside. The game writes to you after 35 and 42 days, and I can remind you too. Going in once starts the 45 days again.", "how does demolition work", "when is a house demolished", "what is auto demolition", "how often do i have to visit my house") { Then = ["Which house do I need to visit first?"] },
        new("The resident caretaker gives you back 80% of the plot's price, if you ask within 35 days.", "what do i get back after demolition", "my house was demolished", "do i get gil back for a demolished house"),
    ];

    /// <summary>Gets what players ask about EstateKeeper itself.</summary>
    public static IReadOnlyList<FaqLine> EstateKeeper { get; } =
    [
        new("From *PaissaDB*, a community project. Players with the PaissaHouse plugin share what they see in the wards, and I read it. I never send anything there myself.", "where do the plots come from", "where does the plot data come from", "where do you get the entries from", "what is paissadb", "what is paissa"),
        new("Nobody with PaissaHouse has looked at that plot's placard yet. Once somebody has, the number appears by itself.", "why does a plot have no count", "why is there no count", "why is there no count for this plot", "why are there no entries shown", "why is the number of entries missing"),
        new("Nothing. What you enter, own, grow and buy stays on this computer. I only look things up: plots, prices and furnishings.", "what do you send", "do you share my data", "is my data private", "what happens to my data", "do you upload anything", "do you update paissa") { Then = ["Where does the plot data come from?"] },
        new("One winner is drawn from all the entries, and each has the same chance. I take the latest count, and add what usually still comes in by the end, going by earlier lotteries.", "how does estatekeeper calculate my odds", "how do you calculate my odds", "how do you work out my chances", "how are my odds calculated", "how is my chance worked out", "where do the odds come from", "how do you know my odds") { Then = ["What are my chances?", "Which plot has the best odds?"] },
        new("I only know what I last saw: your bags as you play, your retainers once you open them at a bell, and your homes while you're inside. Open the one that's out of date, and I'll catch up.", "why isn't my inventory updating", "why is my inventory wrong", "why is my inventory out of date", "my inventory isn't updating", "why don't you see my items", "why is the number i own wrong", "how do i update my inventory", "why does it say i don't own something i have") { Then = ["What furniture do I own?"] },
        new("EstateKeeper is free, and its code is open for everybody to read.", "is estatekeeper free", "does estatekeeper cost anything", "is it open source"),
        new("*Renomaly* made EstateKeeper, and me too.", "who made you", "who made estatekeeper", "who is renomaly", "who created this plugin", "who built this"),
        new("I'm an assistant that works on this computer alone. I don't use an online AI, and nothing you write leaves it.", "are you an ai", "are you chatgpt", "are you a robot", "are you a bot", "do you use ai"),
        new("Teleporting uses *Lifestream*, and walking to a door or a placard uses *vnavmesh*. Without them I still show you the way.", "what do i need to travel", "what is lifestream", "what is vnavmesh", "which plugins do you need"),
        new("Only when you ask me to. Automatic shopping goes round the worlds and buys what's on your lists, after you've seen the plan and started it. I never enter a lottery or buy a house by myself.", "can you buy things for me", "do you buy things for me", "can you shop for me", "can you buy furniture for me", "does automatic shopping buy things for me") { Then = ["What do I still need to buy?", "Open Shopping"] },
        new("No. You enter a lottery at the placard yourself, and I write down that you did. I can take you there, though.", "can you enter the lottery for me", "do you enter the lottery for me", "can you bid for me", "can you buy a house for me") { Then = ["Which plot has the best odds?"] },
        new("My text follows Dalamud's own size. Type */xlsettings*, and change the global font scale under *Look & Feel*.", "how do i make the text bigger", "can i make the text bigger", "make the text bigger", "the text is too small", "the text is too big", "the font is too small", "change the font size", "how do i change the text size"),
        new("Pull the window's lower right corner. For a really small one, use the mini window: its button is in the header.", "can i make the window bigger", "can i make the window smaller", "the window is too big", "the window is too small", "how do i resize the window", "make the window smaller") { Then = ["Where are the display options?"] },
    ];

    private static FaqLine? Best(string question, IEnumerable<FaqLine> lines, Func<string, string, double> alike, double least)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(lines);
        var best = lines.Select(l => (Line: l, Alike: l.Asks.Max(a => alike(question, a)))).OrderByDescending(l => l.Alike).ThenByDescending(l => l.Line.Asks.Max(a => Nearest.Literal(question, a))).FirstOrDefault();
        return best.Alike >= least ? best.Line : null;
    }
}
