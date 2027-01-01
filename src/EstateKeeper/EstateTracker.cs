using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Travel;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace EstateKeeper;

/// <summary>
/// Finds the current character's estates from the game, notes which characters are in the company that owns a
/// Free Company house, notices when the game stops listing a home, and resets a house's demolition timer when a
/// character whose visit counts is inside it. Read-only: it never moves the player or changes anything.
/// </summary>
internal sealed unsafe class EstateTracker
{
    private static readonly TimeSpan ScanInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan OwnedInterval = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan SaveVisitEvery = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan SaveAnywayAfter = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan BoughtInterval = TimeSpan.FromMinutes(1);

    // How many homes the game lets other people share with one character.
    private const int SharedSlots = 2;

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
    private (ResidentialDistrict District, int Ward, int Plot, DateTimeOffset Until)? bought;
    private static readonly TimeSpan GameTimerInterval = TimeSpan.FromSeconds(30);

    private DateTimeOffset lastVisitSave = DateTimeOffset.MinValue;
    private DateTimeOffset nextGameTimerRead = DateTimeOffset.MinValue;
    private GameTimerReader? gameTimers;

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

        if (bought is { } deed && now >= deed.Until)
        {
            bought = null;
        }

        if (characterId != ownedScannedFor || now >= nextOwnedScan)
        {
            ownedScannedFor = characterId;
            nextOwnedScan = now + OwnedInterval;
            ScanOwned(characterId, now);
        }
        else if (bought is not null)
        {
            ScanOwned(characterId, now, onlyFound: true);
        }

        CheckVisit(characterId, now);
        ReadGameTimers(characterId, now);
    }

    /// <summary>Describes what the game's Timers data holds, for /estate timers.</summary>
    public string DescribeGameTimers() => (gameTimers ??= new GameTimerReader()).Describe();

    /// <summary>Forgets the character, so the next tick rescans after a character switch.</summary>
    public void Reset()
    {
        ownedScannedFor = 0;
        bought = null;
    }

    /// <summary>
    /// A plot was just bought: looks for it at every tick until the game lists it (for a minute at most), so it is on
    /// Homes with its timer running within seconds.
    /// </summary>
    public void LookFor(ResidentialDistrict district, int ward, int plot, DateTimeOffset now) => bought = (district, ward, plot, now + BoughtInterval);

    /// <summary>Gets the house the player is standing inside, if any (not apartments).</summary>
    /// <summary>Gets the indoor address the player is standing in (a house, apartment or chamber), or null outside.</summary>
    internal static (string World, HouseAddress Address)? HomeInside()
    {
        var housing = HousingManager.Instance();
        if (housing == null || !housing->IsInside())
        {
            return null;
        }

        return HouseAddress.Decode((ulong)housing->GetCurrentIndoorHouseId()) is { } a ? (WorldName(a.WorldId), a) : null;
    }

    /// <summary>Gets the address of the plot the player is standing on in a ward, or null elsewhere.</summary>
    internal static (string World, HouseAddress Address)? PlotOutside()
    {
        var housing = HousingManager.Instance();
        if (housing == null || !housing->IsOutside()
            || PaissaMapping.DistrictWithId((int)Plugin.ClientState.TerritoryType) is not { } district
            || Plugin.ObjectTable.LocalPlayer is not { } player || !player.CurrentWorld.IsValid)
        {
            return null;
        }

        // Both count from 0; the plot is negative off a plot and at an apartment building.
        var ward = housing->GetCurrentWard() + 1;
        var plot = housing->GetCurrentPlot() + 1;
        return ward is < 1 or > HousingInfo.Wards || plot is < 1 or > HousingInfo.PlotsPerWard
            ? null
            : (player.CurrentWorld.Value.Name.ToString(), new HouseAddress(player.CurrentWorld.RowId, district, ward, plot, 0, false, false));
    }

    /// <summary>Gets the ward the player is standing in, on a plot or not, or null elsewhere.</summary>
    internal static (string World, ResidentialDistrict District, int Ward)? WardOutside()
    {
        var housing = HousingManager.Instance();
        return housing != null && housing->IsOutside()
            && PaissaMapping.DistrictWithId((int)Plugin.ClientState.TerritoryType) is { } district
            && housing->GetCurrentWard() + 1 is >= 1 and <= HousingInfo.Wards and var ward
            && Plugin.ObjectTable.LocalPlayer is { } player && player.CurrentWorld.IsValid
                ? (player.CurrentWorld.Value.Name.ToString(), district, ward)
                : null;
    }

    /// <summary>Gets whether the player is standing outside in a place's ward.</summary>
    internal static bool InWardOf(TravelPlace place)
    {
        var housing = HousingManager.Instance();
        return housing != null && housing->IsOutside() && housing->GetCurrentWard() + 1 == place.Ward
            && PaissaMapping.DistrictWithId((int)Plugin.ClientState.TerritoryType) == place.District
            && Plugin.ObjectTable.LocalPlayer is { } player && player.CurrentWorld.IsValid
            && string.Equals(player.CurrentWorld.Value.Name.ToString(), place.World, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Gets which kind of house of the character's own stands at a place: their personal house or their Free Company's,
    /// the ones the game's teleport list goes to. Null for any other plot, and for a house someone shares with them.
    /// </summary>
    internal EstateKind? OwnHouseAt(TravelPlace place)
    {
        if (!Plugin.PlayerState.IsLoaded)
        {
            return null;
        }

        // Abroad the game may leave out their homes, so what was saved at home counts there.
        if (!AtHome)
        {
            return plugin.Store.Estates.OwnHouseAt(place, Plugin.PlayerState.ContentId)?.Kind;
        }

        foreach (var (type, kind) in OwnedKinds)
        {
            if (kind is EstateKind.PersonalHouse or EstateKind.FreeCompanyHouse
                && HouseAddress.Decode((ulong)HousingManager.GetOwnedHouseId(type)) is { IsApartment: false } a
                && (a.District, a.Ward, (int?)a.Plot) == (place.District, place.Ward, place.Plot)
                && string.Equals(WorldName(a.WorldId), place.World, StringComparison.OrdinalIgnoreCase))
            {
                return kind;
            }
        }

        return null;
    }

    /// <summary>Gets whether the house at a place is one someone shares with the character, which their teleport list has too.</summary>
    internal bool IsSharedAt(TravelPlace place)
    {
        if (!Plugin.PlayerState.IsLoaded || place.Plot is null)
        {
            return false;
        }

        // As for the character's own house, what was saved at home counts abroad.
        return AtHome
            ? SharedHomes()?.Any(h => (h.Address.District, h.Address.Ward, (int?)h.Address.Plot) == (place.District, place.Ward, place.Plot)
                && string.Equals(h.World, place.World, StringComparison.OrdinalIgnoreCase)) == true
            : plugin.Store.Estates.IsSharedAt(place, Plugin.PlayerState.ContentId);
    }

    internal static string WorldName(uint id) =>
        Plugin.DataManager.GetExcelSheet<World>().GetRowOrDefault(id) is { } world ? world.Name.ToString() : string.Empty;

    /// <summary>
    /// Gets whether the character is on their home world. Elsewhere the game may leave out their homes and its demolition
    /// notice, so nothing is concluded from what's missing there.
    /// </summary>
    private static bool AtHome => Plugin.PlayerState.HomeWorld.RowId is > 0 and var home && Plugin.PlayerState.CurrentWorld.RowId == home;

    /// <summary>Asks the game for the character's homes. A kind it lists none of is passed over with <paramref name="onlyFound"/>.</summary>
    private void ScanOwned(ulong characterId, DateTimeOffset now, bool onlyFound = false)
    {
        var listings = new List<OwnedListing>();
        foreach (var (type, kind) in OwnedKinds)
        {
            var raw = (ulong)HousingManager.GetOwnedHouseId(type);
            if (raw == 0 || raw == ulong.MaxValue)
            {
                // The game lists none of this kind. EstateBook only believes it after several scans in a row, and those
                // have to be minutes apart: scans in quick succession don't count.
                if (!onlyFound)
                {
                    listings.Add(new OwnedListing(kind, null, null));
                }

                continue;
            }

            var address = HouseAddress.Decode(raw);
            if (address is null || (kind == EstateKind.Apartment) != address.IsApartment)
            {
                continue; // Can't read it: say nothing either way.
            }

            var world = WorldName(address.WorldId);
            if (world.Length == 0)
            {
                continue;
            }

            listings.Add(new OwnedListing(kind, world, address));
            if (bought is { } deed && (address.District, address.Ward, address.Plot) == (deed.District, deed.Ward, deed.Plot))
            {
                bought = null;
            }
        }

        var estates = plugin.Store.Estates;
        var atHome = AtHome;
        var before = estates.Listing();
        var claimed = false;
        foreach (var estate in estates.Reconcile(characterId, listings, now, atHome))
        {
            // Only houses have a demolition timer; apartments and private chambers never get one.
            Announce(estate, "Your home", $"Found your {Estate.KindName(estate.Kind).ToLowerInvariant()}", estate.CanBeDemolished ? " Go inside once so EstateKeeper can confirm its demolition timer." : string.Empty);
        }

        if (!onlyFound && SharedHomes() is { } theirs)
        {
            foreach (var home in estates.ReconcileShared(characterId, theirs, now, atHome))
            {
                Announce(home, "Shared with you", "Found a house someone shares with you", string.Empty);
            }
        }

        // A won plot that is now one of these homes has been claimed, even if the claim message was missed.
        foreach (var entry in plugin.Store.Entries.ClaimOwned(estates.All))
        {
            Plugin.Log.Information($"Marked the win for {entry.PlotLabel} claimed: the game lists it as your home.");
            claimed = true;
        }

        // Refreshed every time: builds before 0.1.0.316 saved the region's first data centre instead of the world's own.
        foreach (var estate in estates.All)
        {
            if (plugin.Worlds.DataCenterOf(estate.World) is { Length: > 0 } centre && centre != estate.DataCentre)
            {
                estate.DataCentre = centre;
            }
        }

        // A save holds the game up for a moment, so one only for when the homes were last listed waits. It can't wait for
        // good: when the player was last here is saved along with it.
        if (claimed || before != estates.Listing() || (now - plugin.Store.SavedAt).Duration() >= SaveAnywayAfter)
        {
            plugin.Store.Save();
        }
    }

    /// <summary>Gets the houses other people share with the character, or null when one of them can't be read.</summary>
    private static List<(string World, HouseAddress Address)>? SharedHomes()
    {
        var homes = new List<(string World, HouseAddress Address)>();
        for (var slot = 0; slot < SharedSlots; slot++)
        {
            var raw = (ulong)HousingManager.GetOwnedHouseId(EstateType.SharedEstate, slot);
            if (raw == 0 || raw == ulong.MaxValue)
            {
                continue;
            }

            if (HouseAddress.Decode(raw) is not { IsApartment: false, Room: 0 } address || WorldName(address.WorldId) is not { Length: > 0 } world)
            {
                return null;
            }

            homes.Add((world, address));
        }

        return homes;
    }

    /// <summary>Says that a home has been found, in the chat and in a pop-up, as the player wants alerts.</summary>
    private void Announce(Estate home, string about, string found, string hint)
    {
        if (plugin.Configuration.AlertsInChat || !plugin.Configuration.AlertsAsToast)
        {
            Plugin.ChatGui.Print($"{found}: {home.Label}.{hint}", "EstateKeeper");
        }

        if (plugin.Configuration.AlertsAsToast)
        {
            var target = Core.Dashboard.NavTarget.Estate(home.Id);
            var open = new Windows.AlertButton("Open Homes", () => plugin.OpenAt(target), Primary: true, Closes: false);
            plugin.Toasts.Add(new Windows.AlertToast(Windows.AlertTone.Info, home.IsHouse ? Dalamud.Interface.FontAwesomeIcon.Home : Dalamud.Interface.FontAwesomeIcon.Building, about, found, $"{home.Label}.{hint}", target)
            {
                Buttons = home.IsHouse ? DeadlineNotifier.WithTravel(plugin, open, Trip.For(home)) : [open],
                Duration = TimeSpan.FromSeconds(20),
                Prop = Core.Look.Props.AlertProp.PopUpBook,
                District = home.District,
                Display = plugin.Configuration.LookOf(home.Look).Display,
            });
        }
    }

    private void ReadGameTimers(ulong characterId, DateTimeOffset now)
    {
        // Every 30 seconds, and on every scan while the Timers window is open (the game refreshes it then).
        // Not abroad: an open Timers window without the notice would count as a visit.
        var open = GameTimerReader.WindowOpen;
        if (!AtHome || (!open && now < nextGameTimerRead))
        {
            return;
        }

        nextGameTimerRead = now + GameTimerInterval;
        gameTimers ??= new GameTimerReader();
        var changed = false;
        foreach (var notice in gameTimers.Read())
        {
            var before = Snapshot(plugin.Store.Estates, characterId, notice.Kind);
            plugin.Store.Estates.ApplyGameNotice(characterId, notice, now);
            changed |= before != Snapshot(plugin.Store.Estates, characterId, notice.Kind);
        }

        if (changed)
        {
            plugin.Store.Save();
        }
    }

    private static (DateTimeOffset?, DateTimeOffset, VisitSource)? Snapshot(EstateBook book, ulong characterId, EstateKind kind) =>
        book.All.FirstOrDefault(e => e.Kind == kind && e.VisitCounts(characterId)) is { } e
            ? (e.GameDeadline, e.LastVisitAt, e.LastVisitSource)
            : null;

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

        // A visit to a home someone else shares resets nothing, but it's remembered as well.
        var visit = new HouseVisit(characterId, WorldName(address.WorldId), address.District, address.Ward, address.Plot);
        var house = plugin.Store.Estates.HouseFor(visit) ?? (plugin.Store.Estates.HomeAt(visit.World, address) is { Shared: true } theirs ? theirs : null);
        var before = house?.LastVisitSource;
        plugin.Store.Estates.RecordVisit(visit, now);
        if (house is not null && (before == VisitSource.Assumed || now - lastVisitSave >= SaveVisitEvery))
        {
            lastVisitSave = now;
            plugin.Store.Save();
        }
    }
}
