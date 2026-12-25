using EstateKeeper.Core.Gardening;

namespace EstateKeeper;

/// <summary>The names and pictures of the game's crops, in the player's language.</summary>
internal sealed class CropBook
{
    private readonly Dictionary<int, (string Name, uint Icon)> known = [];

    /// <summary>Gets what the game calls a crop.</summary>
    public string Name(Crop crop) => Of(crop).Name;

    /// <summary>Gets the picture of a crop.</summary>
    public uint Icon(Crop crop) => Of(crop).Icon;

    private (string Name, uint Icon) Of(Crop crop)
    {
        if (!known.TryGetValue(crop.Id, out var found))
        {
            known[crop.Id] = found = (ItemSources.Name(crop.Item), ItemSources.Icon(crop.Item));
        }

        return found;
    }
}
