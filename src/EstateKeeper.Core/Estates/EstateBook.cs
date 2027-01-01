using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Travel;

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

/// <summary>What the game listed as a character's home of one kind when EstateKeeper last asked.</summary>
/// <param name="Kind">The kind of home.</param>
/// <param name="World">The world, or null when the game listed none of this kind.</param>
/// <param name="Address">The address, or null when the game listed none of this kind.</param>
public sealed record OwnedListing(EstateKind Kind, string? World, HouseAddress? Address)
{
    /// <summary>Gets a value indicating whether the game listed a home of this kind.</summary>
    public bool Listed => World is not null && Address is not null;
}

/// <summary>The player's estates, backed by the saved list.</summary>
public sealed class EstateBook
{
    /// <summary>Days without a visit at which EstateKeeper warns.</summary>
    public static readonly int[] WarningDays = [30, 40, 44];

    /// <summary>
    /// Scans in a row (two minutes apart) in which the game must list nothing before EstateKeeper believes a home
    /// is gone or a character has left a company. Guards against data that isn't loaded yet just after login.
    /// </summary>
    public const int MissesBeforeGone = 3;

    private readonly List<Estate> estates;
    private readonly List<Estate> shared;
    private readonly List<DemolitionPause> pauses;
    private readonly Dictionary<(ulong Character, EstateKind Kind), int> misses = new();
    private readonly Dictionary<(ulong Character, Guid Home), int> sharedMisses = new();

    /// <summary>Initializes a new instance of the <see cref="EstateBook"/> class.</summary>
    /// <param name="estates">The homes the player's characters own.</param>
    /// <param name="pauses">The recorded suspensions of auto-demolition.</param>
    /// <param name="shared">The homes other people share with them.</param>
    public EstateBook(List<Estate> estates, List<DemolitionPause>? pauses = null, List<Estate>? shared = null)
    {
        this.estates = estates ?? throw new ArgumentNullException(nameof(estates));
        this.pauses = pauses ?? [];
        this.shared = shared ?? [];
        foreach (var home in this.shared)
        {
            home.Shared = true;
            home.Members ??= [];
        }

        foreach (var estate in estates)
        {
            estate.Members ??= [];
            estate.DataCentre ??= string.Empty;

            // Before membership was tracked, the character who found a company house is the one known member. One the game
            // has listed since then has no members because they left (DalamudQA on PR 128).
            if (estate.Kind == EstateKind.FreeCompanyHouse && estate.Members.Count == 0 && estate.OwnerCharacterId != 0 && estate.LastListedAt is null)
            {
                estate.Members.Add(estate.OwnerCharacterId);
            }

            // Before visit sources were kept, a clock that moved after the house was found came from a seen visit.
            if (estate.LastVisitSource == VisitSource.Assumed && estate.LastVisitAt > estate.AddedAt.AddMinutes(1))
            {
                estate.LastVisitSource = VisitSource.Seen;
            }
        }
    }

    /// <summary>Gets the recorded demolition suspensions.</summary>
    public IReadOnlyList<DemolitionPause> Pauses => pauses;

    /// <summary>
    /// Finds which of the player's homes an indoor address is: a house (room 0), one of the player's apartments
    /// (matched by ward and room), or one of the player's private chambers (plot and room). Returns null for anyone
    /// else's home. Used to remember what's placed inside, so furnishings placed in an apartment or a chamber are
    /// remembered as well as those in a house (Renomaly 2026-12-21: placed pieces were forgotten after a restart).
    /// </summary>
    /// <param name="world">The world's name.</param>
    /// <param name="address">The decoded indoor address.</param>
    /// <returns>The estate, or null.</returns>
    public Estate? HomeAt(string world, HouseAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return estates.Concat(shared).FirstOrDefault(e => IsAt(e, world, address));
    }

    /// <summary>Gets the homes a character owns, lives in with their company or has shared with them.</summary>
    public IReadOnlyList<Estate> HomesOf(ulong characterId) =>
        characterId == 0 ? [] : [.. estates.Concat(shared).Where(e => (!e.Shared && e.OwnerCharacterId == characterId) || e.Members.Contains(characterId))];

    /// <summary>
    /// Gets the character's own house at a place, theirs or their Free Company's, or null. A house someone shares with them
    /// and one of the player's other characters' isn't: this character's teleport list has no such entry for those.
    /// </summary>
    public Estate? OwnHouseAt(TravelPlace place, ulong characterId)
    {
        ArgumentNullException.ThrowIfNull(place);
        return estates.Find(e => e.VisitCounts(characterId) && e.District == place.District && e.Ward == place.Ward && e.Plot == place.Plot
            && string.Equals(e.World, place.World, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Gets whether the house at a place is one someone shares with the character.</summary>
    public bool IsSharedAt(TravelPlace place, ulong characterId)
    {
        ArgumentNullException.ThrowIfNull(place);
        return shared.Exists(e => e.Members.Contains(characterId) && e.District == place.District && e.Ward == place.Ward && e.Plot == place.Plot
            && string.Equals(e.World, place.World, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Gets a character's apartment in a ward, or null.</summary>
    public Estate? ApartmentIn(string world, ResidentialDistrict district, int ward, ulong characterId) =>
        estates.Find(e => e.Kind == EstateKind.Apartment && e.OwnerCharacterId == characterId && e.District == district && e.Ward == ward
            && string.Equals(e.World, world, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Notes the name on a house's placard, and calls the home that when the player hasn't named it (Renomaly, 2026-12-25).
    /// A name the player typed stays, and so does one they took away.
    /// </summary>
    /// <param name="world">The world's name.</param>
    /// <param name="address">Where the placard stands.</param>
    /// <param name="name">The estate's name there, or empty when it has none.</param>
    /// <returns>The home and what it was called before, or null when the placard says nothing new about one of theirs.</returns>
    public (Estate Home, string Was)? ReadName(string world, HouseAddress address, string name)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length == 0 || address.IsApartment || HomeAt(world, address with { Room = 0 }) is not { IsHouse: true } home || (home.PlacardName ?? string.Empty) == name)
        {
            return null;
        }

        var was = home.Nickname ?? string.Empty;
        if (was == (home.PlacardName ?? string.Empty))
        {
            home.Nickname = name;
        }

        home.PlacardName = name;
        return (home, was);
    }

    /// <summary>Gets the homes other people share with the player's characters, by address.</summary>
    public IReadOnlyList<Estate> Shared => shared
        .OrderBy(e => e.World, StringComparer.OrdinalIgnoreCase)
        .ThenBy(e => e.District).ThenBy(e => e.Ward).ThenBy(e => e.Plot)
        .ToList();

    /// <summary>Gets the homes the player's characters own: houses first, fewest days left first.</summary>
    public IReadOnlyList<Estate> All => estates
        .OrderBy(e => e.CanBeDemolished ? 0 : 1)
        .ThenBy(e => e.CanBeDemolished ? e.LastVisitAt : DateTimeOffset.MaxValue)
        .ThenBy(e => e.Label, StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// <summary>Finds a home, one of the player's or one that's shared with them.</summary>
    public Estate? Find(Guid id) => estates.Concat(shared).FirstOrDefault(e => e.Id == id);

    /// <summary>Works out an estate's demolition status.</summary>
    public DemolitionStatus Status(Estate estate, DateTimeOffset now) => DemolitionClock.StatusOf(estate, pauses, now);

    /// <summary>Gets every estate's demolition status, most serious first.</summary>
    public IReadOnlyList<DemolitionStatus> Statuses(DateTimeOffset now) => estates
        .Select(e => Status(e, now))
        .OrderBy(s => s.Rank)
        .ThenByDescending(s => s.Counted)
        .ThenBy(s => s.Estate.Label, StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// <summary>Records a suspension.</summary>
    public void AddPause(DemolitionPause pause)
    {
        ArgumentNullException.ThrowIfNull(pause);
        pauses.Add(pause);
    }

    /// <summary>Removes a suspension.</summary>
    public bool RemovePause(Guid id) => pauses.RemoveAll(p => p.Id == id) > 0;

    /// <summary>
    /// Adds an estate. The clock starts now but is only an assumption until EstateKeeper sees a visit.
    /// </summary>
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
            estate.LastVisitSource = VisitSource.Assumed;
        }

        if (estate.Kind == EstateKind.FreeCompanyHouse && estate.Members.Count == 0 && estate.OwnerCharacterId != 0)
        {
            estate.Members.Add(estate.OwnerCharacterId);
        }

        estates.Add(estate);
        return estate;
    }

    /// <summary>
    /// Records an estate the game says a character owns. Adds it if new (returns true), and keeps an
    /// existing record in step if the character has relocated. Free Company houses are shared, so one
    /// record covers every character in the company, and the character is noted as a member.
    /// A new record's clock is an assumption until a visit is seen.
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
            var moved = !string.Equals(existing.World, world, StringComparison.OrdinalIgnoreCase) || existing.District != address.District
                || existing.Ward != address.Ward || existing.Plot != address.Plot || existing.Room != address.Room;
            if (moved && existing.NotListedSince is not null)
            {
                // The old home went away and this is a different one: nothing is known about its visits.
                existing.LastVisitAt = now;
                existing.LastVisitSource = VisitSource.Assumed;
            }

            existing.World = world;
            existing.District = address.District;
            existing.Ward = address.Ward;
            existing.Plot = address.Plot;
            existing.Room = address.Room;
            existing.LastListedAt = now;
            existing.NotListedSince = null;
            AddMember(existing, characterId);
            return (existing, false);
        }

        // One of the player's characters may have shared it with another before EstateKeeper met its owner. It's the same
        // home, so it keeps its projects, notes and chores.
        var estate = kind == EstateKind.PersonalHouse && shared.FirstOrDefault(e => IsAt(e, world, address)) is { } known ? known : new Estate();
        shared.Remove(estate);
        estate.Shared = false;
        estate.Members.Clear();
        estate.Kind = kind;
        estate.OwnerCharacterId = characterId;
        estate.World = world;
        estate.District = address.District;
        estate.Ward = address.Ward;
        estate.Plot = address.Plot;
        estate.Room = address.Room;
        estate.AddedAt = now;
        estate.LastVisitAt = now;
        estate.LastVisitSource = VisitSource.Assumed;
        estate.LastListedAt = now;
        estate.NotListedSince = null;
        AddMember(estate, characterId);
        estates.Add(estate);
        return (estate, true);
    }

    /// <summary>
    /// Brings the homes shared with a character in line with what the game lists for them. A house that belongs to another
    /// of the player's characters is theirs already, so it isn't a shared one. One that's missing from
    /// <see cref="MissesBeforeGone"/> scans in a row is no longer shared with that character.
    /// </summary>
    /// <param name="characterId">The character.</param>
    /// <param name="listed">The houses the game lists as shared with them.</param>
    /// <param name="now">The time now.</param>
    /// <param name="atHome">Whether the character is on their home world. Elsewhere, what's missing says nothing.</param>
    /// <returns>The homes found for the first time.</returns>
    public IReadOnlyList<Estate> ReconcileShared(ulong characterId, IReadOnlyCollection<(string World, HouseAddress Address)> listed, DateTimeOffset now, bool atHome = true)
    {
        ArgumentNullException.ThrowIfNull(listed);
        var found = new List<Estate>();
        foreach (var (world, address) in listed.Where(l => !estates.Any(e => IsAt(e, l.World, l.Address))))
        {
            var home = shared.FirstOrDefault(e => IsAt(e, world, address));
            if (home is null)
            {
                home = new Estate
                {
                    Shared = true,
                    World = world,
                    District = address.District,
                    Ward = address.Ward,
                    Plot = address.Plot,
                    AddedAt = now,
                    LastVisitAt = now,
                };
                shared.Add(home);
                found.Add(home);
            }

            home.LastListedAt = now;
            home.NotListedSince = null;
            sharedMisses.Remove((characterId, home.Id));
            if (!home.Members.Contains(characterId))
            {
                home.Members.Add(characterId);
            }
        }

        foreach (var home in shared.Where(e => e.Members.Contains(characterId) && !listed.Any(l => IsAt(e, l.World, l.Address))))
        {
            var key = (characterId, home.Id);
            if (!atHome)
            {
                sharedMisses.Remove(key);
                continue;
            }

            sharedMisses[key] = sharedMisses.GetValueOrDefault(key) + 1;
            if (sharedMisses[key] < MissesBeforeGone)
            {
                continue;
            }

            home.Members.Remove(characterId);
            if (home.Members.Count == 0)
            {
                home.NotListedSince = now;
            }
        }

        return found;
    }

    /// <summary>
    /// Brings the records in line with what the game lists for <paramref name="characterId"/>. Each listing is one kind
    /// the game answered for (leave out kinds it couldn't be asked about). Listed homes are observed; a company house the
    /// character no longer belongs to stops counting their visits; a home the owner's listing has dropped is marked as
    /// possibly gone. Nothing is believed gone until it has been missing for <see cref="MissesBeforeGone"/> scans.
    /// Away from the character's home world nothing is believed gone at all: on another data centre the game lists no
    /// company house, and that took the player for someone who had left the company (DalamudQA, 2026-12-25).
    /// Returns the homes found for the first time.
    /// </summary>
    public IReadOnlyList<Estate> Reconcile(ulong characterId, IEnumerable<OwnedListing> listings, DateTimeOffset now, bool atHome = true)
    {
        ArgumentNullException.ThrowIfNull(listings);
        var found = new List<Estate>();
        foreach (var listing in listings)
        {
            var key = (characterId, listing.Kind);
            if (listing.Listed)
            {
                misses.Remove(key);
                var (estate, isNew) = Observe(characterId, listing.Kind, listing.World!, listing.Address!, now);
                if (isNew)
                {
                    found.Add(estate);
                }

                if (listing.Kind == EstateKind.FreeCompanyHouse)
                {
                    // In a company that owns a different house: definitely not a member of any other.
                    foreach (var other in estates.Where(e => e.Kind == EstateKind.FreeCompanyHouse && e != estate))
                    {
                        Leave(other, characterId);
                    }
                }

                continue;
            }

            if (!atHome)
            {
                misses.Remove(key);
                continue;
            }

            misses[key] = misses.GetValueOrDefault(key) + 1;
            if (misses[key] < MissesBeforeGone)
            {
                continue;
            }

            if (listing.Kind == EstateKind.FreeCompanyHouse)
            {
                foreach (var house in estates.Where(e => e.Kind == EstateKind.FreeCompanyHouse))
                {
                    Leave(house, characterId);
                }
            }
            else
            {
                foreach (var home in estates.Where(e => e.Kind == listing.Kind && e.OwnerCharacterId == characterId && e.NotListedSince is null))
                {
                    home.NotListedSince = now;
                }
            }
        }

        return found;
    }

    // A house from before listings were kept gets the day it was found, so that it's known to have had members.
    private static void Leave(Estate house, ulong characterId)
    {
        if (house.Members.Remove(characterId))
        {
            house.LastListedAt ??= house.AddedAt;
        }
    }

    /// <summary>
    /// Gets what the game's lists say about the homes, as text to compare before and after a scan. When they were last
    /// listed isn't in it, because every scan changes that.
    /// </summary>
    public string Listing() => string.Join('\n', estates.Concat(shared).Select(e => FormattableString.Invariant(
        $"{e.Id} {e.Kind} {e.Shared} {e.OwnerCharacterId} {string.Join(',', e.Members)} {e.World}/{e.DataCentre} {e.District} {e.Ward} {e.Plot} {e.Room} {e.LastVisitAt.UtcTicks} {e.LastVisitSource} {e.NotListedSince?.UtcTicks}")));

    /// <summary>Removes a home, one of the player's or one that's shared with them.</summary>
    public bool Remove(Guid id) => estates.RemoveAll(e => e.Id == id) + shared.RemoveAll(e => e.Id == id) > 0;

    /// <summary>Finds the house at a visit's address whose timer the visiting character's entry resets.</summary>
    public Estate? HouseFor(HouseVisit visit)
    {
        ArgumentNullException.ThrowIfNull(visit);
        return estates.FirstOrDefault(e =>
            e.CanBeDemolished
            && string.Equals(e.World, visit.World, StringComparison.OrdinalIgnoreCase)
            && e.District == visit.District && e.Ward == visit.Ward && e.Plot == visit.Plot
            && e.VisitCounts(visit.CharacterId));
    }

    /// <summary>
    /// Records a visit. Returns the house whose timer was reset, if any: one to a home someone shares resets nothing, and
    /// is only remembered.
    /// </summary>
    public Estate? RecordVisit(HouseVisit visit, DateTimeOffset now)
    {
        var house = HouseFor(visit);
        if (house is not null && now >= house.LastVisitAt)
        {
            house.LastVisitAt = now;
            house.LastVisitSource = VisitSource.Seen;
            house.GameDeadline = null; // Going inside cancels the game's notice.
        }

        if (house is null && shared.FirstOrDefault(e => string.Equals(e.World, visit.World, StringComparison.OrdinalIgnoreCase)
            && e.District == visit.District && e.Ward == visit.Ward && e.Plot == visit.Plot) is { } theirs && now >= theirs.LastVisitAt)
        {
            theirs.LastVisitAt = now;
            theirs.LastVisitSource = VisitSource.Seen;
        }

        return house;
    }

    /// <summary>
    /// Applies what the game's Timers window says for the logged-in character's personal or Free Company house.
    /// A scheduled demolition is the game's own answer: its date wins, and the last visit (by anyone) is worked back
    /// from it. A notice that has gone away only counts as a visit when the Timers window was open (so the data is
    /// fresh), and then from the last time the notice was seen, so the timer is never made to look later than it is.
    /// Returns the house it applied to, if any.
    /// </summary>
    public Estate? ApplyGameNotice(ulong characterId, GameNotice notice, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(notice);
        if (notice.State == GameNoticeState.Unknown || notice.Kind is not (EstateKind.PersonalHouse or EstateKind.FreeCompanyHouse))
        {
            return null;
        }

        var house = estates.FirstOrDefault(e => e.Kind == notice.Kind && e.NotListedSince is null && e.VisitCounts(characterId));
        if (house is null)
        {
            return null;
        }

        if (notice.State == GameNoticeState.Scheduled)
        {
            if (notice.Deadline is not { } deadline || deadline < now.AddDays(-1) || deadline > now + Estate.DemolitionAfter + TimeSpan.FromDays(15))
            {
                return null; // Not a believable date: ignore the reading rather than trust it.
            }

            house.GameDeadline = deadline;
            house.GameNoticeSeenAt = now;
            house.GameCheckedAt = now;
            var lastVisit = deadline - Estate.DemolitionAfter;
            if (house.LastVisitSource == VisitSource.Assumed || lastVisit > house.LastVisitAt)
            {
                house.LastVisitAt = lastVisit < now ? lastVisit : now;
                house.LastVisitSource = VisitSource.Game;
            }

            return house;
        }

        if (!notice.WindowOpen)
        {
            return house;
        }

        house.GameCheckedAt = now;
        if (house.GameDeadline is not null && house.GameNoticeSeenAt is { } seen)
        {
            // Someone went inside since the notice was last seen: count from then, the earliest it could have been.
            if (seen > house.LastVisitAt)
            {
                house.LastVisitAt = seen;
                house.LastVisitSource = VisitSource.Game;
            }

            house.GameDeadline = null;
        }

        return house;
    }

    /// <summary>
    /// Demolition warnings that fire in (<paramref name="since"/>, <paramref name="now"/>]. Days are counted the way the
    /// game counts them (suspensions left out). Houses the game no longer lists get no more warnings.
    /// </summary>
    public IReadOnlyList<DemolitionWarning> DueWarnings(DateTimeOffset since, DateTimeOffset now)
    {
        var due = new List<DemolitionWarning>();
        if (now <= since)
        {
            return due;
        }

        foreach (var estate in estates.Where(e => e.CanBeDemolished && e.NotListedSince is null))
        {
            var covering = pauses.Where(p => p.Covers(estate.DataCentre)).ToList();
            if (DemolitionClock.Counted(estate.LastVisitAt, covering, now) >= Estate.DemolitionAfter)
            {
                continue;
            }

            // Only the most recent warning, so a long break doesn't produce three at once.
            var latest = WarningDays
                .Select(d => (Days: d, At: DemolitionClock.WhenCounted(estate.LastVisitAt, covering, TimeSpan.FromDays(d))))
                .Where(w => w.At is { } at && at > since && at <= now)
                .Select(w => new DemolitionWarning(estate, w.Days, w.At!.Value))
                .OrderByDescending(w => w.Days)
                .FirstOrDefault();
            if (latest is not null)
            {
                due.Add(latest);
            }
        }

        return due;
    }

    private static void AddMember(Estate estate, ulong characterId)
    {
        if (estate.Kind == EstateKind.FreeCompanyHouse && characterId != 0 && !estate.Members.Contains(characterId))
        {
            estate.Members.Add(characterId);
        }
    }

    private static bool IsAt(Estate home, string world, HouseAddress address) =>
        string.Equals(home.World, world, StringComparison.OrdinalIgnoreCase) && home.District == address.District && home.Ward == address.Ward
        && (address.IsApartment
            ? home.Kind == EstateKind.Apartment && home.Room == address.Room
            : address.Room == 0
                ? home.IsHouse && home.Plot == address.Plot
                : home.Kind == EstateKind.PrivateChamber && home.Plot == address.Plot && home.Room == address.Room);

    private static bool SameAddress(Estate a, Estate b) =>
        string.Equals(a.World, b.World, StringComparison.OrdinalIgnoreCase) && a.District == b.District && a.Ward == b.Ward
        && (a.Kind == EstateKind.Apartment || a.Plot == b.Plot);
}
