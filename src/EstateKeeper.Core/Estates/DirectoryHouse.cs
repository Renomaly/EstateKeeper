using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Estates;

/// <summary>How the Directory groups a saved house.</summary>
public enum DirectoryGroup
{
    /// <summary>A friend's house.</summary>
    Friend,

    /// <summary>A Free Company's house.</summary>
    FreeCompany,

    /// <summary>A place worth going back to (shown as "Places"): venues, shops, gardens. Saved data keeps the name Favourite.</summary>
    Favourite,
}

/// <summary>
/// A house in the Directory (Renomaly's approved concept, 2026-12-12): someone else's home the player wants to travel to
/// quickly. Kept on the player's PC only.
/// </summary>
public sealed class DirectoryHouse
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the name the player gave it, such as "Lyra's house".</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets its group.</summary>
    public DirectoryGroup Group { get; set; }

    /// <summary>Gets or sets the world.</summary>
    public string World { get; set; } = string.Empty;

    /// <summary>Gets or sets the district.</summary>
    public ResidentialDistrict District { get; set; }

    /// <summary>Gets or sets the ward, 1 to 30.</summary>
    public int Ward { get; set; } = 1;

    /// <summary>Gets or sets the plot, 1 to 60.</summary>
    public int Plot { get; set; } = 1;

    /// <summary>Gets or sets a short note, such as "Open Fri 9pm".</summary>
    public string Note { get; set; } = string.Empty;

    /// <summary>Gets or sets the friend it came from (their content id), or 0. Lets the Friend List offer "Remove".</summary>
    public ulong FriendContentId { get; set; }

    /// <summary>Gets or sets the player's own estate it shows (their Free Company house), or null.</summary>
    public Guid? EstateId { get; set; }

    /// <summary>Gets or sets whether it is pinned to the top of the Address Book.</summary>
    public bool Pinned { get; set; }

    /// <summary>Gets or sets when it was added.</summary>
    public DateTimeOffset AddedAt { get; set; }

    /// <summary>Gets the group's name as a heading.</summary>
    public static string GroupName(DirectoryGroup group) => group switch
    {
        DirectoryGroup.Friend => "Friends",
        DirectoryGroup.FreeCompany => "Free Companies",
        _ => "Places",
    };

    /// <summary>Gets the group's name as a tag on one house.</summary>
    public static string TagName(DirectoryGroup group) => group switch
    {
        DirectoryGroup.Friend => "Friend",
        DirectoryGroup.FreeCompany => "FC",
        _ => "Place",
    };

    /// <summary>Gets whether it is at this address.</summary>
    public bool IsAt(string world, ResidentialDistrict district, int ward, int plot) =>
        District == district && Ward == ward && Plot == plot && string.Equals(World, world, StringComparison.OrdinalIgnoreCase);

    /// <summary>Gets whether the house matches a search: words in its name, note, world or address, any case.</summary>
    public bool Matches(string search)
    {
        var words = search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
        {
            return true;
        }

        var text = $"{Name} {Note} {World} {HousingInfo.Name(District)} W{Ward} P{Plot} ward {Ward} plot {Plot}";
        return words.All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));
    }
}
