using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Asking;

/// <summary>A question to Caretaker, understood.</summary>
/// <param name="Topic">What it's about.</param>
/// <param name="Text">What the player wrote.</param>
public sealed record Asked(AskTopic Topic, string Text)
{
    /// <summary>Gets the crops it names, the likeliest first. "Onions" can be Wild Onions or Thavnairian ones.</summary>
    public IReadOnlyList<int> Crops { get; init; } = [];

    /// <summary>Gets the crop it's likely about, or null.</summary>
    public int? Crop => Crops.Count > 0 ? Crops[0] : null;

    /// <summary>Gets the homes it names.</summary>
    public IReadOnlyList<Guid> Homes { get; init; } = [];

    /// <summary>Gets the furnishing projects and lists it names.</summary>
    public IReadOnlyList<Guid> Projects { get; init; } = [];

    /// <summary>Gets a number that belongs to nothing else, such as the ten in "I want ten onions".</summary>
    public int? Count { get; init; }

    /// <summary>Gets the districts it names.</summary>
    public IReadOnlyList<ResidentialDistrict> Districts { get; init; } = [];

    /// <summary>Gets the sizes it names.</summary>
    public IReadOnlyList<PlotSize> Sizes { get; init; } = [];

    /// <summary>Gets the most a plot may cost, or null.</summary>
    public long? MaxPrice { get; init; }

    /// <summary>Gets how many entries a plot has to stay under, or null.</summary>
    public int? FewerThan { get; init; }

    /// <summary>Gets whether it's about plots for a Free Company (true), for one's own (false), or both.</summary>
    public bool? Company { get; init; }

    /// <summary>Gets the ward it names.</summary>
    public int? Ward { get; init; }

    /// <summary>Gets the plot it names.</summary>
    public int? PlotNumber { get; init; }

    /// <summary>Gets a value indicating whether it's about the next lottery and not this one.</summary>
    public bool Next { get; init; }

    /// <summary>Gets when something is to happen, as in "in two hours" or "tomorrow at 9am", or null.</summary>
    public AskedTime? When { get; init; }

    /// <summary>Gets a value indicating whether it asks how much gil there is.</summary>
    public bool Purse { get; init; }

    /// <summary>Gets a value indicating whether it asks which of the districts, as in "which district has the most plots".</summary>
    public bool ByDistrict { get; init; }

    /// <summary>Gets a value indicating whether it asks how many there are, and not which.</summary>
    public bool HowMany { get; init; }

    /// <summary>Gets a value indicating whether it asks for the best, and not for all.</summary>
    public bool Best { get; init; }

    /// <summary>Gets a value indicating whether it asks for the cheapest.</summary>
    public bool Cheapest { get; init; }

    /// <summary>Gets a value indicating whether it's about seeds and not what they grow into.</summary>
    public bool Seeds { get; init; }

    /// <summary>Gets a value indicating whether it asks what something is worth.</summary>
    public bool Worth { get; init; }

    /// <summary>Gets a value indicating whether it wants something without an end: "Keep growing onions".</summary>
    public bool Keeps { get; init; }

    /// <summary>Gets what's left of it without the words around it: the item in "How much is a Glade Mansion Wall?".</summary>
    public string Rest { get; init; } = string.Empty;

    /// <summary>Gets which of the Guide's topics it's about, by name.</summary>
    public string? Guide { get; init; }

    /// <summary>Gets which part of the lottery it's about.</summary>
    public LotteryPart Lottery { get; init; }

    /// <summary>Gets what a reminder is for, or what a "Why?" is about: the topic it would be as a question.</summary>
    public AskTopic About { get; init; }

    /// <summary>Gets what it supposes, for a "What if?", or null.</summary>
    public Supposed? If { get; init; }

    /// <summary>Gets a value indicating whether it leaves out what it's about, and goes on from the question before it.</summary>
    public bool GoesOn { get; init; }

    /// <summary>Gets the crops that the answer to it spoke of, for "this" in the next question. Those it names itself come first.</summary>
    public IReadOnlyList<int> Meant { get; init; } = [];

    /// <summary>Gets a value indicating whether it says "this plot" or "it", for what's open or what was spoken of last.</summary>
    public bool This { get; init; }

    /// <summary>Gets the job to switch to, as the game numbers them, or null.</summary>
    public int? Job { get; init; }
}

/// <summary>A crop's name, so a question can be about it.</summary>
/// <param name="Id">The crop's number.</param>
/// <param name="Name">What the game calls it.</param>
/// <param name="Grows">Whether the player grows it or plans to, so it's meant sooner than another one.</param>
public sealed record AskCrop(int Id, string Name, bool Grows);

/// <summary>What the player calls a home.</summary>
/// <param name="Id">The home.</param>
/// <param name="Names">Its names: the nickname, what kind of home it is.</param>
public sealed record AskHome(Guid Id, IReadOnlyList<string> Names);

/// <summary>What the player calls a furnishing project or a shopping list.</summary>
/// <param name="Id">The project.</param>
/// <param name="Name">Its name.</param>
public sealed record AskProject(Guid Id, string Name);

/// <summary>A job or class of the game.</summary>
/// <param name="Id">The game's number for it.</param>
/// <param name="Name">What the game calls it, such as "White Mage".</param>
/// <param name="Short">Its three letters, such as "WHM".</param>
public sealed record AskJob(int Id, string Name, string Short);

/// <summary>The names a question can be about.</summary>
/// <param name="Crops">All crops.</param>
/// <param name="Homes">The player's homes.</param>
public sealed record AskNames(IReadOnlyList<AskCrop> Crops, IReadOnlyList<AskHome> Homes)
{
    /// <summary>Gets the player's furnishing projects and shopping lists.</summary>
    public IReadOnlyList<AskProject> Projects { get; init; } = [];

    /// <summary>Gets the game's jobs and classes, those that fight, craft and gather.</summary>
    public IReadOnlyList<AskJob> Jobs { get; init; } = [];

    /// <summary>Gets the words that the settings are found by.</summary>
    public IReadOnlyCollection<string> Settings { get; init; } = [];
}
