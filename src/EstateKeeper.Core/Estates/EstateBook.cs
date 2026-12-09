using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Estates;

/// <summary>Where the player's character is standing inside a house, as read from the game.</summary>
/// <param name="CharacterId">The character.</param>
/// <param name="World">The world.</param>
/// <param name="District">The district.</param>
/// <param name="Ward">The ward, 1 to 30.</param>
/// <param name="Plot">The plot, 1 to 60.</param>
public sealed record HouseVisit(ulong CharacterId, string World, ResidentialDistrict District, int Ward, int Plot);

/// <summary>A demolition warning that became due.</summary>
/// <param name="Estate">The house.</param>
/// <param name="Days">Days without a visit when the warning fires.</param>
/// <param name="FireAt">When the warning fires.</param>
public sealed record DemolitionWarning(Estate Estate, int Days, DateTimeOffset FireAt);

/// <summary>The player's estates, backed by the saved list.</summary>
public sealed class EstateBook
{
    /// <summary>Days without a visit at which EstateKeeper warns.</summary>
    public static readonly int[] WarningDays = [30, 40, 44];

    private readonly List<Estate> estates;

    /// <summary>Initializes a new instance of the <see cref="EstateBook"/> class.</summary>
    public EstateBook(List<Estate> estates)
    {
        this.estates = estates ?? throw new ArgumentNullException(nameof(estates));
    }

    /// <summary>Gets the estates: houses first, closest to demolition first.</summary>
    public IReadOnlyList<Estate> All => estates
        .OrderBy(e => e.CanBeDemolished ? 0 : 1)
        .ThenBy(e => e.CanBeDemolished ? e.DemolitionAt : DateTimeOffset.MaxValue)
        .ThenBy(e => e.Label, StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// <summary>Finds an estate.</summary>
    public Estate? Find(Guid id) => estates.FirstOrDefault(e => e.Id == id);

    /// <summary>Adds an estate. The visit clock starts now, since the player usually adds it from inside.</summary>
    /// <exception cref="InvalidOperationException">The address is out of range or already recorded.</exception>
    public Estate Add(Estate estate, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(estate);
        if (estate.Ward is < 1 or > HousingInfo.Wards)
        {
            throw new InvalidOperationException($"Ward must be between 1 and {HousingInfo.Wards}.");
        }

        if (estate.Kind != EstateKind.Apartment && estate.Plot is < 1 or > HousingInfo.PlotsPerWard)
        {
            throw new InvalidOperationException($"Plot must be between 1 and {HousingInfo.PlotsPerWard}.");
        }

        if (estates.Any(e => e.Kind == estate.Kind && SameAddress(e, estate) && e.Room == estate.Room
            && (e.Kind == EstateKind.FreeCompanyHouse || e.OwnerCharacterId == estate.OwnerCharacterId)))
        {
            throw new InvalidOperationException("That estate is already in your list.");
        }

        if (estate.Kind == EstateKind.PersonalHouse
            && estates.Any(e => e.Kind == EstateKind.PersonalHouse && e.OwnerCharacterId == estate.OwnerCharacterId))
        {
            throw new InvalidOperationException("That character already has a personal house in your list.");
        }

        estate.AddedAt = now;
        if (estate.LastVisitAt == default)
        {
            estate.LastVisitAt = now;
        }

        estates.Add(estate);
        return estate;
    }

    /// <summary>
    /// Records an estate the game says a character owns. Adds it if new (returns true), and keeps an
    /// existing record in step if the character has relocated. Free Company houses are shared, so one
    /// record covers every character in the company.
    /// </summary>
    public (Estate Estate, bool IsNew) Observe(ulong characterId, EstateKind kind, string world, HouseAddress address, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(address);
        var existing = estates.FirstOrDefault(e => e.Kind == kind
            && (kind == EstateKind.FreeCompanyHouse
                ? string.Equals(e.World, world, StringComparison.OrdinalIgnoreCase) && e.District == address.District && e.Ward == address.Ward && e.Plot == address.Plot
                : e.OwnerCharacterId == characterId));
        if (existing is not null)
        {
            existing.World = world;
            existing.District = address.District;
            existing.Ward = address.Ward;
            existing.Plot = address.Plot;
            existing.Room = address.Room;
            return (existing, false);
        }

        var estate = new Estate
        {
            Kind = kind,
            OwnerCharacterId = characterId,
            World = world,
            District = address.District,
            Ward = address.Ward,
            Plot = address.Plot,
            Room = address.Room,
            AddedAt = now,
            LastVisitAt = now,
        };
        estates.Add(estate);
        return (estate, true);
    }

    /// <summary>Removes an estate.</summary>
    public bool Remove(Guid id) => estates.RemoveAll(e => e.Id == id) > 0;

    /// <summary>Finds the house at a visit's address that the visiting character's entry counts for.</summary>
    public Estate? HouseFor(HouseVisit visit)
    {
        ArgumentNullException.ThrowIfNull(visit);
        return estates.FirstOrDefault(e =>
            e.CanBeDemolished
            && string.Equals(e.World, visit.World, StringComparison.OrdinalIgnoreCase)
            && e.District == visit.District && e.Ward == visit.Ward && e.Plot == visit.Plot
            && (e.AnyCharacterCounts || e.OwnerCharacterId == visit.CharacterId));
    }

    /// <summary>Records a visit. Returns the house whose timer was reset, if any.</summary>
    public Estate? RecordVisit(HouseVisit visit, DateTimeOffset now)
    {
        var house = HouseFor(visit);
        if (house is not null && now > house.LastVisitAt)
        {
            house.LastVisitAt = now;
        }

        return house;
    }

    /// <summary>Demolition warnings that fire in (<paramref name="since"/>, <paramref name="now"/>] for houses not yet demolished.</summary>
    public IReadOnlyList<DemolitionWarning> DueWarnings(DateTimeOffset since, DateTimeOffset now)
    {
        var due = new List<DemolitionWarning>();
        if (now <= since)
        {
            return due;
        }

        foreach (var estate in estates.Where(e => e.CanBeDemolished && e.DemolitionAt > now))
        {
            // Only the most recent warning, so a long break doesn't produce three at once.
            var latest = WarningDays
                .Select(d => new DemolitionWarning(estate, d, estate.LastVisitAt + TimeSpan.FromDays(d)))
                .Where(w => w.FireAt > since && w.FireAt <= now)
                .OrderByDescending(w => w.Days)
                .FirstOrDefault();
            if (latest is not null)
            {
                due.Add(latest);
            }
        }

        return due;
    }

    /// <summary>Chores with reminders on that became due in (<paramref name="since"/>, <paramref name="now"/>].</summary>
    public IReadOnlyList<(Estate Estate, Chore Chore)> DueChores(DateTimeOffset since, DateTimeOffset now) =>
        estates
            .SelectMany(e => e.Chores.Select(c => (Estate: e, Chore: c)))
            .Where(x => x.Chore.Remind && x.Chore.LastDoneAt is not null && x.Chore.DueAt(now) > since && x.Chore.DueAt(now) <= now)
            .ToList();

    private static bool SameAddress(Estate a, Estate b) =>
        string.Equals(a.World, b.World, StringComparison.OrdinalIgnoreCase) && a.District == b.District && a.Ward == b.Ward
        && (a.Kind == EstateKind.Apartment || a.Plot == b.Plot);
}
