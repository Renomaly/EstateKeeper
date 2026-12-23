using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Travel;

/// <summary>
/// The trip a to-do or a home offers: where it goes, and which characters it's any use to. A refund can only be
/// collected by the character who entered, so Travel on anybody else would be a wasted journey.
/// </summary>
/// <param name="Place">Where it goes.</param>
public sealed record Trip(TravelPlace Place)
{
    /// <summary>Gets the characters who have to make it, or an empty list when any character can.</summary>
    public IReadOnlyList<ulong> Only { get; private init; } = [];

    /// <summary>Gets what to call them when they are too many to name, or not tracked any more.</summary>
    public string Others { get; private init; } = string.Empty;

    /// <summary>Gets why it has to be them.</summary>
    public string Why { get; private init; } = string.Empty;

    /// <summary>
    /// Gets the trip for a lottery to-do: the placard, on the character who entered. Null when the entry has no usable address.
    /// </summary>
    public static Trip? For(LotteryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return To(entry.World, entry.District, entry.Ward, entry.Plot) is not { } trip ? null : trip with
        {
            Only = [entry.CharacterId],
            Others = "the character who entered",
            Why = "Only the character who entered can check, claim or collect at the placard.",
        };
    }

    /// <summary>
    /// Gets the trip for a visit that resets a demolition timer: the door, on a character whose visit counts
    /// (<see cref="Estate.VisitCounts"/>). A house that may be gone is only looked at, so anyone can go. Null when none
    /// of the player's characters can reset it.
    /// </summary>
    public static Trip? For(DemolitionStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        var estate = status.Estate;
        if (For(estate) is not { } trip || !estate.CanBeDemolished || status.State == DemolitionState.NoMembers)
        {
            return null;
        }

        return status.State == DemolitionState.NotListed ? trip
            : estate.Kind == EstateKind.FreeCompanyHouse
                ? trip with { Only = [.. estate.Members], Others = "a company member", Why = "Only a company member going inside resets the timer." }
                : trip with { Only = [estate.OwnerCharacterId], Others = "its owner", Why = "Only its owner going inside resets the timer." };
    }

    /// <summary>
    /// Gets the trip home, for any character: the door, the company house for a private chamber, or only the ward for an
    /// apartment, which has no plot to walk to. Null when the home has no usable address.
    /// </summary>
    public static Trip? For(Estate estate)
    {
        ArgumentNullException.ThrowIfNull(estate);
        return To(estate.World, estate.District, estate.Ward, estate.Kind == EstateKind.Apartment ? null : estate.Plot);
    }

    /// <summary>Gets a value indicating whether the trip is any use to this character.</summary>
    public bool Suits(ulong characterId) => Only.Count == 0 || Only.Contains(characterId);

    /// <summary>Gets who has to go: "Rho", "Kai or Rho", or "a company member" when there are more.</summary>
    public string Who(IReadOnlyCollection<TrackedCharacter> known)
    {
        ArgumentNullException.ThrowIfNull(known);
        var names = known.Where(c => Only.Contains(c.ContentId)).Select(c => CharacterNames.Short(c, known)).ToList();
        return names.Count switch
        {
            1 => names[0],
            2 => $"{names[0]} or {names[1]}",
            _ => Others,
        };
    }

    private static Trip? To(string world, ResidentialDistrict district, int ward, int? plot) =>
        string.IsNullOrWhiteSpace(world) || ward < 1 || plot < 1 ? null : new Trip(new TravelPlace(world.Trim(), district, ward, plot));
}
