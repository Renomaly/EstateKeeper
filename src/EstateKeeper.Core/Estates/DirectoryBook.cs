using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Storage;

namespace EstateKeeper.Core.Estates;

/// <summary>
/// Keeps the Directory: houses come from the Friend List, house placards and the player's own Free Company house,
/// never typed in by hand (Renomaly, 2026-12-12). The Free Company house is listed by default; removing it hides it
/// until the player adds it back.
/// </summary>
public static class DirectoryBook
{
    /// <summary>Gets the saved house at an address, if any.</summary>
    public static DirectoryHouse? Find(EstateData data, string world, ResidentialDistrict district, int ward, int plot) =>
        data.Directory.Find(h => h.IsAt(world, district, ward, plot));

    /// <summary>Adds a house unless one at the same address is already saved. Returns the saved house and whether it is new.</summary>
    public static (DirectoryHouse House, bool Added) Add(EstateData data, DirectoryHouse house)
    {
        if (Find(data, house.World, house.District, house.Ward, house.Plot) is { } existing)
        {
            if (existing.FriendContentId == 0)
            {
                existing.FriendContentId = house.FriendContentId;
            }

            return (existing, false);
        }

        data.Directory.Add(house);
        return (house, true);
    }

    /// <summary>Removes a house. The player's own Free Company house stays hidden until it is added back.</summary>
    public static void Remove(EstateData data, DirectoryHouse house)
    {
        data.Directory.Remove(house);
        if (house.EstateId is { } id && !data.DirectoryHidden.Contains(id))
        {
            data.DirectoryHidden.Add(id);
        }
    }

    /// <summary>Removes every house that came from this friend. Returns how many.</summary>
    public static int RemoveFriend(EstateData data, ulong contentId)
    {
        var houses = contentId == 0 ? [] : data.Directory.FindAll(h => h.FriendContentId == contentId);
        houses.ForEach(h => Remove(data, h));
        return houses.Count;
    }

    /// <summary>Gets whether any saved house came from this friend.</summary>
    public static bool HasFriend(EstateData data, ulong contentId) =>
        contentId != 0 && data.Directory.Exists(h => h.FriendContentId == contentId);

    /// <summary>The player's own Free Company houses that were removed from the Directory.</summary>
    public static List<Estate> Hidden(EstateData data) =>
        data.Estates.Where(e => e.Kind == EstateKind.FreeCompanyHouse && data.DirectoryHidden.Contains(e.Id)).ToList();

    /// <summary>Adds a hidden Free Company house back.</summary>
    public static void Restore(EstateData data, Guid estateId, DateTimeOffset now)
    {
        data.DirectoryHidden.Remove(estateId);
        SyncOwned(data, now);
    }

    /// <summary>Lists the player's Free Company houses unless removed. Returns true when the Directory changed.</summary>
    public static bool SyncOwned(EstateData data, DateTimeOffset now)
    {
        var changed = false;
        foreach (var estate in data.Estates)
        {
            if (estate.Kind != EstateKind.FreeCompanyHouse || estate.World.Length == 0 || data.DirectoryHidden.Contains(estate.Id)
                || data.Directory.Exists(h => h.EstateId == estate.Id))
            {
                continue;
            }

            if (Find(data, estate.World, estate.District, estate.Ward, estate.Plot) is { } same)
            {
                same.EstateId = estate.Id;
            }
            else
            {
                data.Directory.Add(new DirectoryHouse
                {
                    Name = NameOf(estate),
                    Group = DirectoryGroup.FreeCompany,
                    World = estate.World,
                    District = estate.District,
                    Ward = estate.Ward,
                    Plot = estate.Plot,
                    EstateId = estate.Id,
                    AddedAt = now,
                });
            }

            changed = true;
        }

        return changed;
    }

    /// <summary>Gives the player's own house its new name here as well, unless they call it something else in the Address Book.</summary>
    /// <param name="data">The player's data.</param>
    /// <param name="estate">The home, with its new name.</param>
    /// <param name="was">What it was called before.</param>
    public static void Rename(EstateData data, Estate estate, string was)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(estate);
        if (data.Directory.Find(h => h.EstateId == estate.Id) is { } house && house.Name == (was.Length > 0 ? was : Unnamed))
        {
            house.Name = NameOf(estate);
        }
    }

    private const string Unnamed = "Your Free Company house";

    private static string NameOf(Estate estate) => estate.Nickname.Length > 0 ? estate.Nickname : Unnamed;

    /// <summary>The name a friend's house gets: "Lyra's house", "Lyra's Free Company".</summary>
    public static string FriendHouseName(string friendName, bool freeCompany)
    {
        var first = friendName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? friendName;
        var owner = first.EndsWith('s') ? $"{first}'" : $"{first}'s";
        return freeCompany ? $"{owner} Free Company" : $"{owner} house";
    }
}
