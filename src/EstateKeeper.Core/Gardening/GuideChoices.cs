namespace EstateKeeper.Core.Gardening;

/// <summary>Everything the player can choose about gardening.</summary>
public enum GardenChoice
{
    /// <summary>A set number, or one after the other without an end.</summary>
    Goal,

    /// <summary>Recommended, cheapest or fastest.</summary>
    Way,

    /// <summary>How much gil a plan may spend.</summary>
    Limit,

    /// <summary>Who buys a plan's seeds and soil.</summary>
    Supplies,

    /// <summary>Whether what can be gathered is gathered, and by whom.</summary>
    Gather,

    /// <summary>How a plan fertilises.</summary>
    Feeds,

    /// <summary>At how many a plan without an end pauses.</summary>
    Enough,

    /// <summary>Whether such a plan uses flowerpots too.</summary>
    PlanPots,

    /// <summary>Which gardens a plan may use.</summary>
    GrowIn,

    /// <summary>When a plan has to be done.</summary>
    ReadyBy,

    /// <summary>What one seed or soil may cost.</summary>
    Dearest,

    /// <summary>Whether a paused plan keeps its beds.</summary>
    PausedBeds,

    /// <summary>Whether EstateKeeper gardens for the player.</summary>
    Automatic,

    /// <summary>Whether a round waters.</summary>
    Water,

    /// <summary>Whether it harvests.</summary>
    Harvest,

    /// <summary>Whether it plants.</summary>
    Plant,

    /// <summary>Whether it fertilises.</summary>
    Fertilise,

    /// <summary>Who starts a round.</summary>
    Start,

    /// <summary>From which price on it asks before it uses a soil.</summary>
    SoilUpTo,

    /// <summary>What a garden's free beds get.</summary>
    FreeBeds,

    /// <summary>What automatic gardening may do in one garden, or in one bed.</summary>
    Care,

    /// <summary>Whether rounds come by one garden.</summary>
    InRounds,

    /// <summary>Whether there are reminders about one garden.</summary>
    GardenReminds,

    /// <summary>A reminder before a crop wilts.</summary>
    BeforeWilting,

    /// <summary>One when it wilts.</summary>
    Wilting,

    /// <summary>One before it dies.</summary>
    BeforeDying,

    /// <summary>One when it's ready.</summary>
    Ready,

    /// <summary>One about beds that nothing grows in.</summary>
    EmptyBeds,

    /// <summary>One reminder for a garden, or one for each crop.</summary>
    OnePerGarden,

    /// <summary>The button on the game screen.</summary>
    Button,
}

/// <summary>Where a choice belongs.</summary>
public enum ChoicePart
{
    /// <summary>To a growing plan.</summary>
    Plan,

    /// <summary>To automatic gardening.</summary>
    Automatic,

    /// <summary>To one garden.</summary>
    Garden,

    /// <summary>To the reminders.</summary>
    Reminders,

    /// <summary>To the game screen.</summary>
    Screen,
}

/// <summary>One choice, explained for someone who has never made it.</summary>
/// <param name="Id">Which one it is.</param>
/// <param name="Part">Where it belongs.</param>
/// <param name="Name">What it's called.</param>
/// <param name="Brief">What it's about, in a few words.</param>
/// <param name="Does">What it does.</param>
/// <param name="Worth">When it's worth it.</param>
/// <param name="Not">When it isn't.</param>
/// <param name="Costs">What it costs, or nothing when it's free.</param>
public sealed record ChoiceText(GardenChoice Id, ChoicePart Part, string Name, string Brief, string Does, string Worth, string Not, string Costs = "")
{
    /// <summary>Gets what there is to choose from, and what each means, or nothing when it's only on or off.</summary>
    public IReadOnlyList<(string Name, string Words)> Options { get; init; } = [];

    /// <summary>Gets what it says under these heads, without those that have nothing to say.</summary>
    public IReadOnlyList<(string Head, string Words)> Says =>
    [
        .. new[] { ("What it does", Does) }.Concat(Options).Concat([("Worth it when", Worth), ("Not worth it when", Not), ("What it costs", Costs)]).Where(s => s.Item2.Length > 0),
    ];
}

/// <summary>
/// Every choice in Gardening, with what it does and when it's worth it: "players would benefit from an ingame explanation (not
/// hidden away in settings) of what each setting does and how to get the most out of the growing space they have" (Renomaly,
/// 2026-12-26).
/// </summary>
public static class GuideChoices
{
    /// <summary>Gets all of them in the order they're shown.</summary>
    public static IReadOnlyList<ChoiceText> All { get; } =
    [
        new(GardenChoice.Goal, ChoicePart.Plan, "Goal", "A set number, or a crop you never run out of", "Decides when a plan is done.", string.Empty, string.Empty)
        {
            Options =
            [
                ("Set number", "The plan grows as many as you ask for, and then it's completed."),
                ("Keep growing", "The plan has no end. It gives you some every week until you finish it."),
            ],
        },
        new(GardenChoice.Way, ChoicePart.Plan, "Way of growing", "Balanced, cheapest or fastest", "There's usually more than one way to a crop. Each plan shows what it costs and when it's ready, and you can compare them before you start.", string.Empty, string.Empty)
        {
            Options =
            [
                ("Recommended", "Balances cost, time and how often you have to be there. The best choice for most players."),
                ("Cheapest", "Spends the least gil, however long it takes."),
                ("Fastest to grow", "Is ready the soonest. It costs more, and it wants more visits."),
                ("Buy instead", "Buys the crops on the market board. It's there to compare with."),
            ],
        },
        new(GardenChoice.Limit, ChoicePart.Plan, "Spending limit", "The plan asks before it spends more", "The most a plan may spend on seeds and soil. A plan that keeps growing has a limit for each month. Beyond it nothing is bought until you agree.", "Always. It starts a third above the estimated cost, because crossbreeding needs some luck.", "You set it below the estimated cost. The plan will soon stop and ask you."),
        new(GardenChoice.Supplies, ChoicePart.Plan, "Supplies", "Who buys the seeds and the soil", "Every stage of a plan has its own shopping list, so nothing is bought too early.", string.Empty, string.Empty)
        {
            Options =
            [
                ("I'll buy them", "You get a shopping list for each stage, with places and prices."),
                ("Buy them for me", "EstateKeeper buys each stage's list when it's due. You start every shopping trip yourself, and it stays under your spending limit."),
            ],
        },
        new(GardenChoice.Gather, ChoicePart.Plan, "What can be gathered", "Buy it, gather it, or have it gathered", "Botanists and miners find many of the seeds and all of the topsoil in the wild.", string.Empty, string.Empty, "Gathering costs time and no gil.")
        {
            Options =
            [
                ("Buy them", "They go on the shopping list with everything else."),
                ("I'll gather", "The plan says what to gather, where and how many. You need a level in Botany or Mining for it."),
                ("Gather for me", "Another plugin, Gather & Chill, gathers them when you press the button."),
            ],
        },
        new(GardenChoice.Feeds, ChoicePart.Plan, "Fertiliser", "Crops are ready sooner, for a little gil", "Fish Meal takes 1% off the time a crop still needs. A crop takes one an hour at most.", "You want a plan done sooner. The plan shows how much sooner each choice makes it.", "You grow crops that are ready within three days. They hardly get faster.", "21 gil each at the Material Supplier in any residential district.")
        {
            Options =
            [
                ("1 to 24 times a day", "One for each crop, that many times a day. More often is sooner, but someone has to be there each time."),
                ("First 10 hours", "One an hour right after planting, when each one saves the most. After that the crop gets none."),
            ],
        },
        new(GardenChoice.Enough, ChoicePart.Plan, "Pause by itself", "Stops when you have plenty", "A plan that keeps growing plants and buys nothing more once you have as many as you say. It goes on when you have fewer.", "You use the crops up now and then, or sell only some of them.", "You sell everything you grow. Turn it off, and the plan never pauses."),
        new(GardenChoice.PlanPots, ChoicePart.Plan, "Use flowerpots", "For a plan that keeps growing", "The crop also grows in your flowerpots, once there are seeds to spare. Crossbreeding stays in the patches.", "Your flowerpots are empty.", "You'd rather grow flowers in them."),
        new(GardenChoice.GrowIn, ChoicePart.Plan, "Grow in", "Where a plan may grow", "A plan only plants in the gardens you allow. It asks before it uses another one.", "You allow all of them. More beds at once make a plan faster.", "Someone else plants in a garden you share, or you'd like to keep one for yourself."),
        new(GardenChoice.ReadyBy, ChoicePart.Plan, "Ready by", "The plan asks before it takes longer", "The latest day a plan may be done. If bad luck takes it past that day, it stops and asks you how to go on.", "You need the crops for a certain day.", "You're in no hurry. A late day means fewer questions."),
        new(GardenChoice.Dearest, ChoicePart.Plan, "Ask before items dearer than", "Protects you from a bad price", "The most a plan pays for one seed or one soil. When prices jump, it asks you first.", "Always. It starts a quarter above today's dearest item.", string.Empty),
        new(GardenChoice.PausedBeds, ChoicePart.Plan, "Beds of a paused plan", "Lend them, or keep them empty", "What grows is still watered and harvested while a plan is paused. This is about the beds that come free.", string.Empty, string.Empty)
        {
            Options =
            [
                ("Let other plans use its free beds", "Something grows in them while you wait."),
                ("Keep its beds empty", "The plan can go on in all of its beds at once."),
            ],
        },

        new(GardenChoice.Automatic, ChoicePart.Automatic, "Automatic gardening", "EstateKeeper does the work", "Your character walks to the beds, and waters, harvests and plants what's due. You start each round yourself, unless you choose otherwise.", "You have several gardens, or not much time.", "You like to garden yourself. Today then shows you what to do, and every plan works in the same way."),
        new(GardenChoice.Water, ChoicePart.Automatic, "Water", "The whole patch, when a crop in it needs water", "A round waters every crop in a patch as soon as one of them needs it. Crops with more than 24 hours left are skipped.", "Always. A crop without water dies about a day after it wilts.", "A friend waters your garden."),
        new(GardenChoice.Harvest, ChoicePart.Automatic, "Harvest", "Every crop that's ready", "A round harvests what's ripe, while your bags have room.", "You want the next crop in the ground right away.", "You harvest with a certain character. A ripe crop keeps, so it can wait."),
        new(GardenChoice.Plant, ChoicePart.Automatic, "Plant", "Free beds, with the crop you chose", "A round plants what your plans need next, and in other free beds the crop you chose for them. Seeds and soil come from your bags. It never removes a crop.", "You have a growing plan. It goes on without you then.", "You want to choose each seed yourself."),
        new(GardenChoice.Fertilise, ChoicePart.Automatic, "Fertilise", "Crops are ready sooner, for a little gil", "Each round gives every growing crop one Fish Meal, a fertiliser that takes 1% off the time the crop still needs. A crop takes one an hour at most.", "You grow crops that take five days or more. The first ones after planting help the most.", "A crop is nearly ready. With one day left, a Fish Meal saves about 15 minutes.", "21 gil each at the Material Supplier in any residential district."),
        new(GardenChoice.Start, ChoicePart.Automatic, "Start", "Who starts a round", "A round never starts at anyone else's home. Move your character to take over at any time.", string.Empty, string.Empty)
        {
            Options =
            [
                ("When I press the button", "Nothing happens until you press \"Tend this garden\"."),
                ("As soon as I'm in the yard", "It begins by itself whenever you come home and something is due."),
            ],
        },
        new(GardenChoice.SoilUpTo, ChoicePart.Automatic, "Ask before using soil worth more than", "Protects valuable soil", "Soil is used up when a seed is planted. Before a round uses a dearer one, it asks you once for each garden. A growing plan has its own limits.", "You keep good soil in your bags for something else.", string.Empty),

        new(GardenChoice.FreeBeds, ChoicePart.Garden, "Free beds get", "A crop for the beds no plan uses", "Choose a crop and a soil for a garden's free beds. They're planted with it each time they come free, or only once.", "You always want the same crop, such as food for your chocobo.", "You want a crop that has to be crossbred. A growing plan does that."),
        new(GardenChoice.Care, ChoicePart.Garden, "Automatic care", "What a round may do in one garden", "You can allow everything, only some of it, or nothing at all. A single bed can have a rule of its own.", "You share a garden with friends, and only want to water there.", string.Empty),
        new(GardenChoice.InRounds, ChoicePart.Garden, "Part of your rounds", "Leaves a garden out", "A round through all gardens skips this one. You can still tend it from its own page.", "Someone else looks after that garden.", string.Empty),
        new(GardenChoice.GardenReminds, ChoicePart.Garden, "Reminders", "Silences one garden", "Turns off every reminder about one garden, and leaves the others as they are.", "Someone else waters it.", "You're the only one there. Its crops could die without a word."),

        new(GardenChoice.BeforeWilting, ChoicePart.Reminders, "Before a crop wilts", "While there's still time to water", "Tells you at least two hours before a crop starts to wilt.", "You play most days. One visit then keeps everything healthy.", string.Empty),
        new(GardenChoice.Wilting, ChoicePart.Reminders, "When it wilts", "There's about a day left", "Tells you when a crop starts to wilt. It goes on growing, and dies about 24 hours later.", "You want fewer reminders, and only those that matter.", "You already have the one before it wilts."),
        new(GardenChoice.BeforeDying, ChoicePart.Reminders, "Before it dies", "The last call", "Tells you three hours before a crop can die.", "Always. It saves crops that took days to grow.", string.Empty),
        new(GardenChoice.Ready, ChoicePart.Reminders, "Ready to harvest", "As soon as a garden has ripe crops", "Tells you when there's something to harvest: for each crop, or once a whole patch is ready.", "You want to plant again at once. Nothing new grows in a bed until its ripe crop is harvested.", "You're in no hurry. A ripe crop never dies."),
        new(GardenChoice.EmptyBeds, ChoicePart.Reminders, "Empty beds", "When a bed has nothing in it", "Tells you once a day that nothing grows in a bed or a flowerpot.", "You plant by hand and tend to forget it.", "You leave some beds empty on purpose."),
        new(GardenChoice.OnePerGarden, ChoicePart.Reminders, "One reminder per garden", "Not one for each crop", "Everything there is to do in a garden comes as one reminder.", "You have more than a few beds.", "You want to know about each crop."),

        new(GardenChoice.Button, ChoicePart.Screen, "Garden button", "A small button on the game screen", "Shows how your garden is doing, and opens it.", string.Empty, string.Empty)
        {
            Options =
            [
                ("Only show while on estate", "It's there when you're at one of your homes."),
                ("Always visible", "You also see it when you're out and something needs water."),
                ("Disable", "It never shows."),
            ],
        },
    ];

    /// <summary>Gets a choice's words.</summary>
    /// <param name="choice">The choice.</param>
    public static ChoiceText Of(GardenChoice choice) => All.First(c => c.Id == choice);

    /// <summary>Gets what a part is called.</summary>
    /// <param name="part">The part.</param>
    public static string NameOf(ChoicePart part) => part switch
    {
        ChoicePart.Plan => "In a growing plan",
        ChoicePart.Automatic => "Automatic gardening",
        ChoicePart.Garden => "For one garden",
        ChoicePart.Reminders => "Reminders",
        _ => "On the game screen",
    };

    /// <summary>Gets what a choice is part of, such as "Part of automatic gardening".</summary>
    /// <param name="part">The part.</param>
    public static string PartOf(ChoicePart part) => part switch
    {
        ChoicePart.Plan => "Part of a growing plan",
        ChoicePart.Automatic => "Part of automatic gardening",
        ChoicePart.Garden => "Chosen for each garden",
        ChoicePart.Reminders => "One of the reminders",
        _ => "On the game screen",
    };

    /// <summary>Finds the choices that some words are about: every word has to be there somewhere.</summary>
    /// <param name="search">The words, or nothing for all of them.</param>
    public static IReadOnlyList<ChoiceText> Find(string search)
    {
        ArgumentNullException.ThrowIfNull(search);
        var words = search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return [.. All.Where(c => Array.TrueForAll(words, w => Has(c, w)))];
    }

    private static bool Has(ChoiceText choice, string word) =>
        new[] { choice.Name, choice.Brief, NameOf(choice.Part) }.Concat(choice.Says.Select(s => s.Words)).Concat(choice.Options.Select(o => o.Name)).Any(t => t.Contains(word, StringComparison.OrdinalIgnoreCase));
}
