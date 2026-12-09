using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Storage;

namespace EstateKeeper;

/// <summary>Owns the player's tracked data and the objects built on it.</summary>
internal sealed class EstateStore
{
    private readonly JsonFileStore<EstateData> file;

    public EstateStore(string directory)
    {
        file = new JsonFileStore<EstateData>(Path.Combine(directory, "estate-data.json"));

        var result = file.Load();
        if (result.RecoveredFrom is not null)
        {
            // Only the file name is logged; full paths contain the local user name.
            Plugin.Log.Warning($"Saved data could not be read and was moved aside as {Path.GetFileName(result.RecoveredFrom)}.");
        }

        Data = result.Value;
        Characters = new CharacterRegistry(Data.Characters);
        Clock = new LotteryClock(Data.LotteryAnchor);
    }

    public EstateData Data { get; }

    public CharacterRegistry Characters { get; }

    public LotteryClock Clock { get; }

    public void Save()
    {
        Data.LotteryAnchor = Clock.Anchor == LotteryClock.DefaultAnchor ? null : Clock.Anchor;
        try
        {
            file.Save(Data);
        }
        catch (IOException ex)
        {
            Plugin.Log.Error($"Could not save EstateKeeper data: {ex.GetType().Name}");
        }
        catch (UnauthorizedAccessException ex)
        {
            Plugin.Log.Error($"Could not save EstateKeeper data: {ex.GetType().Name}");
        }
    }
}
