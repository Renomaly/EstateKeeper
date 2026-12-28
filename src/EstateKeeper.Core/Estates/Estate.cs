using System.Text.Json.Serialization;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Core.Estates;

/// <summary>What kind of home an estate is.</summary>
public enum EstateKind
{
    /// <summary>A personal house on a plot.</summary>
    PersonalHouse,

    /// <summary>A Free Company house on a plot.</summary>
    FreeCompanyHouse,

    /// <summary>An apartment. Exempt from demolition.</summary>
    Apartment,

    /// <summary>A private chamber in a Free Company house. Exempt from demolition.</summary>
    PrivateChamber,
}

/// <summary>A recurring upkeep job for an estate.</summary>
public sealed class Chore
{
    /// <summary>Gets or sets the chore's id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets what to do, such as "Tend the garden".</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets how often it is due.</summary>
    public TimeSpan Every { get; set; } = TimeSpan.FromDays(1);

    /// <summary>Gets or sets when it was last done, or null if never.</summary>
    public DateTimeOffset? LastDoneAt { get; set; }

    /// <summary>Gets or sets a value indicating whether to send a reminder when it becomes due.</summary>
    public bool Remind { get; set; }

    /// <summary>
    /// Gets or sets what the player does that ticks it, or null when nothing was saved for it, so that a chore EstateKeeper
    /// offered goes by its name. See <see cref="ChoreTicks.WorkOf"/>.
    /// </summary>
    public Housework? TicksOn { get; set; }

    /// <summary>Gets or sets when it was done the time before, for taking a tick away.</summary>
    public DateTimeOffset? DoneBefore { get; set; }

    /// <summary>
    /// Gets or sets what was seen without being enough to tick it, or null: half of a chore that takes two, such as the mail
    /// but not yet the retainers, or what may have been a chore the player ticks.
    /// </summary>
    public Housework? SeenWork { get; set; }

    /// <summary>Gets or sets when that was seen.</summary>
    public DateTimeOffset? SeenAt { get; set; }

    /// <summary>Gets or sets the one home it's for, or null when it's for all of them.</summary>
    public Guid? HomeId { get; set; }

    /// <summary>Gets or sets which roulettes make up a chore of roulettes, as rows of the game's ContentRoulette sheet.</summary>
    public List<byte>? Roulettes { get; set; }

    /// <summary>Gets or sets how many society quests a day are enough, or null for all the game allows.</summary>
    public int? Quests { get; set; }

    /// <summary>Gets when the chore is next due; a chore never done is due now. What the game counts by the day starts over with it.</summary>
    public DateTimeOffset DueAt(DateTimeOffset now) => LastDoneAt is not { } done ? now
        : GameDay.Counts(ChoreTicks.WorkOf(this)) ? GameDay.After(done) : done + Every;

    /// <summary>Gets a value indicating whether the chore is due.</summary>
    public bool IsDue(DateTimeOffset now) => DueAt(now) <= now;
}

/// <summary>A home one of the player's characters owns or shares.</summary>
public sealed class Estate
{
    /// <summary>Days without a visit before the game demolishes a house.</summary>
    public static readonly TimeSpan DemolitionAfter = TimeSpan.FromDays(45);

    /// <summary>Gets or sets the estate's id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the kind.</summary>
    public EstateKind Kind { get; set; }

    /// <summary>Gets or sets the content id of the owning character (or, for a Free Company house, the character who added it).</summary>
    public ulong OwnerCharacterId { get; set; }

    /// <summary>Gets or sets an optional name, such as the Free Company's.</summary>
    public string Nickname { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the estate's name as its placard last showed it, or null when it hasn't yet. <see cref="Nickname"/>
    /// follows it until the player gives the home a name of their own.
    /// </summary>
    public string? PlacardName { get; set; }

    /// <summary>Gets or sets the world.</summary>
    public string World { get; set; } = string.Empty;

    /// <summary>Gets or sets the district.</summary>
    public ResidentialDistrict District { get; set; }

    /// <summary>Gets or sets the ward, 1 to 30.</summary>
    public int Ward { get; set; } = 1;

    /// <summary>Gets or sets the plot, 1 to 60 (houses and private chambers).</summary>
    public int Plot { get; set; } = 1;

    /// <summary>Gets or sets the room number (apartments and private chambers).</summary>
    public int Room { get; set; }

    /// <summary>Gets or sets when it was added.</summary>
    public DateTimeOffset AddedAt { get; set; }

    /// <summary>
    /// Gets or sets when the demolition clock last restarted: a visit EstateKeeper saw, or (see
    /// <see cref="LastVisitSource"/>) when it found the house and had to assume.
    /// </summary>
    public DateTimeOffset LastVisitAt { get; set; }

    /// <summary>Gets or sets whether <see cref="LastVisitAt"/> is a visit EstateKeeper saw or only an assumption.</summary>
    public VisitSource LastVisitSource { get; set; }

    /// <summary>Gets or sets the data centre, used to match recorded demolition suspensions.</summary>
    public string DataCentre { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets, for a Free Company house, the characters the game last listed as in the company that owns it.
    /// Only their visits reset its timer.
    /// </summary>
    public List<ulong> Members { get; set; } = [];

    /// <summary>Gets or sets when the game last listed the home for one of the player's characters.</summary>
    public DateTimeOffset? LastListedAt { get; set; }

    /// <summary>Gets or sets when the game's Timers window says the house will be demolished, while that notice stands.</summary>
    public DateTimeOffset? GameDeadline { get; set; }

    /// <summary>Gets or sets when EstateKeeper last read the game's demolition notice for this house.</summary>
    public DateTimeOffset? GameNoticeSeenAt { get; set; }

    /// <summary>Gets or sets when the game's Timers window was last read for this house, notice or not.</summary>
    public DateTimeOffset? GameCheckedAt { get; set; }

    /// <summary>Gets or sets since when the game has stopped listing the home for its owner, or null while it does.</summary>
    public DateTimeOffset? NotListedSince { get; set; }

    /// <summary>Gets or sets the upkeep chores.</summary>
    public List<Chore> Chores { get; set; } = [];

    /// <summary>Gets or sets the player's own notes about this home (Renomaly, 2026-12-12: notes, not a log of changes).</summary>
    public string Notes { get; set; } = string.Empty;

    /// <summary>Gets or sets when the notes were last changed.</summary>
    public DateTimeOffset? NotesEditedAt { get; set; }

    /// <summary>Gets or sets its garden, or null while no patch or flowerpot has been seen there.</summary>
    public Garden? Garden { get; set; }

    /// <summary>Gets or sets how its page looks where that differs from Settings, or null when it doesn't.</summary>
    public HomeLook? Look { get; set; }

    /// <summary>
    /// Gets a value indicating whether someone else owns it and shares it with the player's characters, who are its
    /// <see cref="Members"/>. Those homes are saved in a list of their own (<see cref="EstateBook.Shared"/>), so this isn't.
    /// </summary>
    [JsonIgnore]
    public bool Shared { get; internal set; }

    /// <summary>Gets a value indicating whether it's a house on a plot, with a yard.</summary>
    [JsonIgnore]
    public bool IsHouse => Kind is EstateKind.PersonalHouse or EstateKind.FreeCompanyHouse;

    /// <summary>Gets a value indicating whether the game can demolish it for not being visited by the player's characters.</summary>
    public bool CanBeDemolished => IsHouse && !Shared;

    /// <summary>
    /// Gets a value indicating whether a character going inside resets the timer: the owner of a personal house,
    /// or a character the game lists as in the company that owns a Free Company house.
    /// </summary>
    public bool VisitCounts(ulong characterId) => CanBeDemolished && (Kind == EstateKind.FreeCompanyHouse
        ? Members.Contains(characterId)
        : OwnerCharacterId == characterId);

    /// <summary>Gets a label such as "Mist, Ward 12, Plot 19" or "Goblet, Ward 3, Apartment 42".</summary>
    public string Label => Kind switch
    {
        EstateKind.Apartment => $"{HousingInfo.ShortName(District)}, Ward {Ward}, Apartment {Room}",
        EstateKind.PrivateChamber => $"{HousingInfo.Address(District, Ward, Plot)}, Room {Room}",
        _ => HousingInfo.Address(District, Ward, Plot),
    };

    /// <summary>Gets the kind's display name.</summary>
    public static string KindName(EstateKind kind) => kind switch
    {
        EstateKind.PersonalHouse => "Personal house",
        EstateKind.FreeCompanyHouse => "Free Company house",
        EstateKind.Apartment => "Apartment",
        EstateKind.PrivateChamber => "Private chamber",
        _ => kind.ToString(),
    };
}
