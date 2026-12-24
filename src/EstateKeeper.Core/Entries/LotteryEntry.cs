using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Entries;

/// <summary>Where a lottery entry stands.</summary>
public enum EntryOutcome
{
    /// <summary>Entered; the result is not known yet.</summary>
    Entered,

    /// <summary>Won; the plot still needs to be claimed.</summary>
    Won,

    /// <summary>Lost; the deposit still needs to be refunded.</summary>
    Lost,

    /// <summary>Won and claimed. The deposit paid for the plot.</summary>
    Claimed,

    /// <summary>Won but not claimed in time; half the deposit was kept as a fee.</summary>
    Forfeited,

    /// <summary>Lost and the deposit was collected.</summary>
    Refunded,
}

/// <summary>One character's entry in one lottery cycle.</summary>
public sealed class LotteryEntry
{
    /// <summary>Gets or sets the entry's id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the content id of the character who entered.</summary>
    public ulong CharacterId { get; set; }

    /// <summary>Gets or sets the world the plot is on.</summary>
    public string World { get; set; } = string.Empty;

    /// <summary>Gets or sets the district.</summary>
    public ResidentialDistrict District { get; set; }

    /// <summary>Gets or sets the ward, 1 to 30.</summary>
    public int Ward { get; set; } = 1;

    /// <summary>Gets or sets the plot, 1 to 60.</summary>
    public int Plot { get; set; } = 1;

    /// <summary>Gets or sets the plot size.</summary>
    public PlotSize Size { get; set; }

    /// <summary>Gets or sets who the plot is for.</summary>
    public BuyerType Buyer { get; set; }

    /// <summary>Gets or sets the deposit paid, in gil.</summary>
    public long Deposit { get; set; }

    /// <summary>Gets or sets the start of the entry period this entry belongs to.</summary>
    public DateTimeOffset CycleStart { get; set; }

    /// <summary>Gets or sets the outcome.</summary>
    public EntryOutcome Outcome { get; set; }

    /// <summary>Gets or sets when the entry was recorded.</summary>
    public DateTimeOffset RecordedAt { get; set; }

    /// <summary>Gets or sets the lottery number the game gave this entry, when EstateKeeper saw it.</summary>
    public int? LotteryNumber { get; set; }

    /// <summary>Gets or sets a value indicating whether EstateKeeper recorded this entry itself from the game's message.</summary>
    public bool Detected { get; set; }

    /// <summary>Gets or sets when the player saw this win celebrated, or null while they haven't.</summary>
    public DateTimeOffset? WinSeenAt { get; set; }

    /// <summary>Gets a short label such as "Mist, Ward 12, Plot 19".</summary>
    public string PlotLabel => HousingInfo.Address(District, Ward, Plot);
}
