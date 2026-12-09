using EstateKeeper.Core.Estates;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace EstateKeeper;

/// <summary>
/// Finds the current character's estates from the game, and resets a house's demolition timer when a
/// character whose visit counts is inside it. Read-only: it never moves the player or changes anything.
/// </summary>
internal sealed unsafe class EstateTracker
{
    private static readonly TimeSpan ScanInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan OwnedInterval = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan SaveVisitEvery = TimeSpan.FromMinutes(5);

    private static readonly (EstateType Type, EstateKind Kind)[] OwnedKinds =
    [
        (EstateType.PersonalEstate, EstateKind.PersonalHouse),
        (EstateType.FreeCompanyEstate, EstateKind.FreeCompanyHouse),
        (EstateType.PersonalChambers, EstateKind.PrivateChamber),
        (EstateType.ApartmentRoom, EstateKind.Apartment),
    ];

    private readonly Plugin plugin;
    private DateTimeOffset nextScan = DateTimeOffset.MinValue;
    private DateTimeOffset nextOwnedScan = DateTimeOffset.MinValue;
    private ulong ownedScannedFor;
    private DateTimeOffset lastVisitSave = DateTimeOffset.MinValue;

    public EstateTracker(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Tick(DateTimeOffset now)
    {
        if (now < nextScan || !Plugin.PlayerState.IsLoaded || Plugin.PlayerState.ContentId == 0)
        {
            return;
        }

        nextScan = now + ScanInterval;
        var characterId = Plugin.PlayerState.ContentId;

        if (characterId != ownedScannedFor || now >= nextOwnedScan)
        {
            ownedScannedFor = characterId;
            nextOwnedScan = now + OwnedInterval;
            ScanOwned(characterId, now);
        }

        CheckVisit(characterId, now);
    }

    /// <summary>Forgets the character, so the next tick rescans after a character switch.</summary>
    public void Reset() => ownedScannedFor = 0;

    private static string WorldName(uint id) =>
        Plugin.DataManager.GetExcelSheet<World>().GetRowOrDefault(id) is { } world ? world.Name.ToString() : string.Empty;

    private void ScanOwned(ulong characterId, DateTimeOffset now)
    {
        var changed = false;
        foreach (var (type, kind) in OwnedKinds)
        {
            var address = HouseAddress.Decode((ulong)HousingManager.GetOwnedHouseId(type));
            if (address is null || (kind == EstateKind.Apartment) != address.IsApartment)
            {
                continue;
            }

            var world = WorldName(address.WorldId);
            if (world.Length == 0)
            {
                continue;
            }

            var (estate, isNew) = plugin.Store.Estates.Observe(characterId, kind, world, address, now);
            changed = true;
            if (isNew)
            {
                Plugin.ChatGui.Print($"Found your {Estate.KindName(kind).ToLowerInvariant()}: {estate.Label}. It's on the Estates tab.", "EstateKeeper");
            }
        }

        if (changed)
        {
            plugin.Store.Save();
        }
    }

    private void CheckVisit(ulong characterId, DateTimeOffset now)
    {
        var housing = HousingManager.Instance();
        if (housing == null || !housing->IsInside())
        {
            return;
        }

        var address = HouseAddress.Decode((ulong)housing->GetCurrentIndoorHouseId());
        if (address is null || address.IsApartment)
        {
            return;
        }

        var visit = new HouseVisit(characterId, WorldName(address.WorldId), address.District, address.Ward, address.Plot);
        var house = plugin.Store.Estates.RecordVisit(visit, now);
        if (house is not null && now - lastVisitSave >= SaveVisitEvery)
        {
            lastVisitSave = now;
            plugin.Store.Save();
        }
    }
}
