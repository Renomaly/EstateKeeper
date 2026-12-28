using Dalamud.Game.ClientState.Conditions;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Travel;

namespace EstateKeeper;

/// <summary>
/// Optional travel through the Lifestream plugin. Lifestream teleports, changes world if needed, picks the
/// ward at the aetheryte and walks to the plot. EstateKeeper only hands it the address.
/// </summary>
internal static class LifestreamTravel
{
    private const string InternalName = "Lifestream";

    /// <summary>Gets a value indicating whether Lifestream is installed and loaded.</summary>
    public static bool IsAvailable => Integrations.IsLoaded(InternalName);

    /// <summary>
    /// Gets or sets what tells which kind of house of the character's own stands at a place, or null for any other plot.
    /// The plugin sets it.
    /// </summary>
    internal static Func<TravelPlace, EstateKind?>? OwnHouse { get; set; }

    /// <summary>Gets or sets what tells whether the house at a place is shared with the character. The plugin sets it.</summary>
    internal static Func<TravelPlace, bool>? IsShared { get; set; }

    // The place EstateKeeper last sent Lifestream to, and when (see IsTravellingTo).
    private static string? destination;
    private static long destinationSince;

#if QA_BUILD
    private static bool HopActive => false;

    /// <summary>Gets a value indicating whether the trip to a summoning bell is under way.</summary>
    public static bool IsTravellingToBell => false;

    /// <summary>Gets the teleport fee of the trip to a summoning bell when none is near, or null when it isn't known.</summary>
    public static uint? BellFee => null;
#else
    private static bool HopActive => WardHop.Active || SharedHouse is { Active: true };

    /// <summary>Gets a value indicating whether the trip to a summoning bell is under way.</summary>
    public static bool IsTravellingToBell => Bell is { Active: true };

    /// <summary>Gets the teleport fee of the trip to a summoning bell when none is near, or null when it isn't known.</summary>
    public static uint? BellFee => Bell?.Fee;

    /// <summary>Gets or sets the trip to a summoning bell. The plugin sets it.</summary>
    internal static BellTrip? Bell { get; set; }

    /// <summary>Gets or sets the trip to a house someone shares with the character. The plugin sets it.</summary>
    internal static SharedHouseTrip? SharedHouse { get; set; }
#endif

    /// <summary>
    /// Gets a value indicating whether a trip is under way, Lifestream's or one of EstateKeeper's own, so Travel
    /// buttons show Stop (PR 72 QA: the buttons only asked Lifestream and missed the hop).
    /// </summary>
    public static bool Travelling => IsBusy || HopActive || IsTravellingToBell;

    /// <summary>
    /// Gets the end of the "Travelling to …" chat line: " with Lifestream", or nothing when EstateKeeper's own ward hop
    /// took the trip (PR 72 QA: skipper trips said "with Lifestream").
    /// </summary>
    public static string How => HopActive ? string.Empty : " with Lifestream";

    /// <summary>Gets a value indicating whether the player is at a menu or in a conversation, where they can't teleport.</summary>
    public static bool Occupied =>
        Plugin.Condition[ConditionFlag.Occupied] || Plugin.Condition[ConditionFlag.Occupied30] || Plugin.Condition[ConditionFlag.OccupiedInEvent]
        || Plugin.Condition[ConditionFlag.OccupiedInQuestEvent] || Plugin.Condition[ConditionFlag.Occupied33] || Plugin.Condition[ConditionFlag.OccupiedInCutSceneEvent]
        || Plugin.Condition[ConditionFlag.TradeOpen] || Plugin.Condition[ConditionFlag.Occupied38] || Plugin.Condition[ConditionFlag.Occupied39]
        || Plugin.Condition[ConditionFlag.OccupiedSummoningBell];

    /// <summary>
    /// Gets why a trip can't start from where the player is, or null when it can. Lifestream waits behind an open menu
    /// until it gives up, without a word (PR 114 QA, 2026-12-23).
    /// </summary>
    public static string? InTheWay => Occupied ? "You're at a menu or window in the game. Close it to travel." : null;

    /// <summary>Gets a value indicating whether Lifestream is already travelling somewhere.</summary>
    public static bool IsBusy
    {
        get
        {
            try
            {
                return IsAvailable && Plugin.PluginInterface.GetIpcSubscriber<bool>("Lifestream.IsBusy").InvokeFunc();
            }
            catch (Exception ex)
            {
                Plugin.Log.Debug(ex, "Lifestream.IsBusy failed");
                return false;
            }
        }
    }

    /// <summary>Asks Lifestream to go to a plot. Returns false (and says why in chat) if it couldn't.</summary>
    public static bool GoTo(string world, ResidentialDistrict district, int ward, int plot)
    {
        if (!IsAvailable)
        {
            Plugin.ChatGui.PrintError("Travelling to a plot needs the Lifestream plugin.", "EstateKeeper");
            return false;
        }

        if (!CanLeave())
        {
            return false;
        }

        try
        {
            var place = new TravelPlace(world, district, ward, plot);
            var address = place.Address;
#if !QA_BUILD
            // The character's own house, or one shared with them, is a teleport away, right to its plot, so only a trip
            // inside its ward goes without. To any other plot, inside its district, change ward at the ferry skipper or stay in the ward,
            // instead of Lifestream's trip back to the city aetheryte (Renomaly, 2026-12-20). WardHop hands back to
            // Lifestream when it can't.
            if ((!HasTeleport(place) || EstateTracker.InWardOf(place)) && WardHop.TryStart(world, district, ward, plot))
            {
                destination = address;
                destinationSince = Environment.TickCount64;
                return true;
            }

#endif
            HandOver(place);
            destination = address;
            destinationSince = Environment.TickCount64;
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Lifestream travel failed");
            Plugin.ChatGui.PrintError("Lifestream couldn't start the trip. Check that it's up to date.", "EstateKeeper");
            return false;
        }
    }

    /// <summary>
    /// Travels for a to-do, a home or a saved house: to the plot, or to the ward for an apartment. Says in chat where
    /// it's going, or why it couldn't start. <see cref="IsTravellingTo"/> is true until it arrives.
    /// </summary>
    /// <param name="place">Where to go.</param>
    /// <param name="name">What to call it in chat, or null for its address.</param>
    public static void Start(TravelPlace place, string? name = null)
    {
        // Lifestream picks a ward at a city's aetheryte, so it would pay to teleport out and come straight back (PR 114
        // QA, 2026-12-23).
        if (place.Plot is null && EstateTracker.InWardOf(place))
        {
            Plugin.ChatGui.Print("You're already in the ward. Walk to the apartment building from here.", "EstateKeeper");
            return;
        }

        var started = place.Plot is { } plot
            ? GoTo(place.World, place.District, place.Ward, plot)
            : CanLeave() && GoToWard(place.World, place.District, place.Ward);
        if (!started)
        {
            return;
        }

        // GoToWard forgets the destination, because a shopping run's trips have no Travel button to turn into Stop.
        destination = place.Address;
        destinationSince = Environment.TickCount64;
        Plugin.ChatGui.Print($"Travelling to {name ?? place.Label}{How}.", "EstateKeeper");
    }

    /// <summary>Travels to a summoning bell, or says in chat why it can't start.</summary>
    public static void StartToBell()
    {
#if !QA_BUILD
        if (CanLeave())
        {
            destination = null;
            Bell?.Start();
        }
#endif
    }

    /// <summary>Gets ready for the player's next trip. Returns false (and says why in chat) if it can't start from here.</summary>
    private static bool CanLeave()
    {
        if (InTheWay is { } why)
        {
            Plugin.ChatGui.PrintError(why, "EstateKeeper");
            return false;
        }

#if !QA_BUILD
        TripStopper.Forget();
        Bell?.Stop();
        SharedHouse?.Stop();
#endif
        return true;
    }

    /// <summary>Hands a plot straight to Lifestream (the ward hop's way back to Lifestream).</summary>
    internal static void Send(TravelPlace place)
    {
        // The hop is over and Lifestream needs a moment before it's busy: the trip still counts as under way until then.
        destinationSince = Environment.TickCount64;
        HandOver(place);
    }

    /// <summary>Gets whether the game's teleport list has the house at a place: the character's own, or one shared with them.</summary>
    private static bool HasTeleport(TravelPlace place) => OwnHouse?.Invoke(place) is not null || IsShared?.Invoke(place) == true;

    private static bool OnPlot(TravelPlace place) => EstateTracker.InWardOf(place) && EstateTracker.PlotOutside()?.Address.Plot == place.Plot;

    /// <summary>
    /// Gives a trip to a plot to Lifestream. The character's own house goes by the estate teleport in the game's teleport
    /// list, which lands right outside it (Renomaly, 2026-12-28). Lifestream takes an address through the city's aetheryte
    /// and the ward list even then, because it doesn't look whose house it is.
    /// </summary>
    private static void HandOver(TravelPlace place)
    {
#if !QA_BUILD
        // One shared with them EstateKeeper teleports to itself: Lifestream only knows the one set in its settings.
        if (SharedHouse is { } trip && IsShared?.Invoke(place) == true && !OnPlot(place))
        {
            trip.Start(place);
            return;
        }

#endif
        // Already on the plot, the teleport would only cost gil.
        if (!OnPlot(place) && OwnHouse?.Invoke(place) is { } kind)
        {
            try
            {
                // The names of Lifestream's own PropertyType and HouseEnterMode, which Dalamud turns into them. Without
                // "None" it could walk in, when the player has set that up in Lifestream. From another world it goes
                // home first.
                var property = kind == EstateKind.FreeCompanyHouse ? "FC" : "Home";
                Plugin.PluginInterface.GetIpcSubscriber<string, string, object>("Lifestream.EnqueuePropertyShortcut").InvokeAction(property, "None");
                Plugin.Log.Information($"[travel] estate teleport to the character's own house ({property})");
                return;
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "Lifestream.EnqueuePropertyShortcut failed; travelling by address");
            }
        }

        Plugin.PluginInterface.GetIpcSubscriber<string, object>("Lifestream.ExecuteCommand").InvokeAction(place.Address);
    }

    /// <summary>
    /// Asks Lifestream to teleport to a ward without walking to a plot (the Directory's Teleport, Renomaly 2026-12-12).
    /// Returns false (and says why in chat) if it couldn't.
    /// </summary>
    public static bool GoToWard(string world, ResidentialDistrict district, int ward)
    {
        destination = null;
        if (!IsAvailable)
        {
            Plugin.ChatGui.PrintError("Teleporting to a ward needs the Lifestream plugin.", "EstateKeeper");
            return false;
        }

        try
        {
            Plugin.PluginInterface.GetIpcSubscriber<string, object>("Lifestream.ExecuteCommand")
                .InvokeAction(TravelAddress.Ward(world, district, ward));
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Lifestream ward teleport failed");
            Plugin.ChatGui.PrintError("Lifestream couldn't start the trip. Check that it's up to date.", "EstateKeeper");
            return false;
        }
    }

    /// <summary>
    /// Asks Lifestream to change to a world, on this data centre or another (its ChangeWorld IPC, which teleports to an
    /// aetheryte first when needed). Returns false when Lifestream is busy, can't reach the world or isn't loaded.
    /// </summary>
    public static bool ChangeWorld(string world)
    {
        destination = null;
        if (!IsAvailable)
        {
            return false;
        }

        try
        {
            return Plugin.PluginInterface.GetIpcSubscriber<string, bool>("Lifestream.ChangeWorld").InvokeFunc(world);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Lifestream.ChangeWorld failed");
            return false;
        }
    }

    /// <summary>Lifestream's gateway aetheryte for Limsa Lominsa (its WorldChangeAetheryte enum value, = Aetheryte row 8).</summary>
    public const int LimsaGateway = 8;

    /// <summary>
    /// Changes world through a chosen city's aetheryte instead of Lifestream's own setting, which is Ul'dah by default
    /// (Renomaly's run 2026-12-14 came home via Ul'dah). Uses Lifestream's TPAndChangeWorld IPC: no "after arrival"
    /// teleport, no desktop notice, and back to the gateway after a data centre trip. Falls back to <see cref="ChangeWorld"/>.
    /// </summary>
    public static bool ChangeWorldVia(string world, int gateway)
    {
        destination = null;
        if (!IsAvailable || IsBusy)
        {
            return false;
        }

        var (sameDc, crossDc) = CanVisitParts(world);
        if (sameDc is null && crossDc is null)
        {
            return ChangeWorld(world);
        }

        // Same order as Lifestream's own ChangeWorld: another data centre first.
        var dcTransfer = crossDc == true;
        if (!dcTransfer && sameDc != true)
        {
            return false;
        }

        try
        {
            Plugin.PluginInterface.GetIpcSubscriber<string, bool, string?, bool, int?, bool?, bool?, object>("Lifestream.TPAndChangeWorld")
                .InvokeAction(world, dcTransfer, null, true, gateway, false, true);
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Lifestream.TPAndChangeWorld failed; using ChangeWorld");
            return ChangeWorld(world);
        }
    }

    /// <summary>
    /// Gets whether Lifestream says it can visit a world: true for this data centre or another, false when it can't,
    /// null when Lifestream isn't loaded or didn't answer.
    /// </summary>
    public static bool? CanVisit(string world)
    {
        if (!IsAvailable)
        {
            return null;
        }

        try
        {
            return Plugin.PluginInterface.GetIpcSubscriber<string, bool>("Lifestream.CanVisitSameDC").InvokeFunc(world)
                || Plugin.PluginInterface.GetIpcSubscriber<string, bool>("Lifestream.CanVisitCrossDC").InvokeFunc(world);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Lifestream.CanVisit failed");
            return null;
        }
    }

    /// <summary>Gets Lifestream's answers for one world, for /estate shopcheck: same DC, other DC.</summary>
    public static (bool? SameDc, bool? CrossDc) CanVisitParts(string world)
    {
        if (!IsAvailable)
        {
            return (null, null);
        }

        bool? Ask(string name)
        {
            try
            {
                return Plugin.PluginInterface.GetIpcSubscriber<string, bool>(name).InvokeFunc(world);
            }
            catch (Exception ex)
            {
                Plugin.Log.Debug(ex, $"{name} failed");
                return null;
            }
        }

        return (Ask("Lifestream.CanVisitSameDC"), Ask("Lifestream.CanVisitCrossDC"));
    }

    /// <summary>
    /// Asks Lifestream to take a residential aethernet shard (HousingAethernet sheet row). Lifestream needs the player
    /// within range of a shard or the district's aetheryte. Returns false when it refused or isn't loaded.
    /// </summary>
    /// <param name="housingAethernetRow">The shard.</param>
    /// <param name="onTheWay">
    /// Whether it's part of the player's trip to a plot. That trip goes on after the shard, so its button stays on Stop
    /// (PR 116 QA, 2026-12-23: it turned back into a grey Travel and nothing could stop the rest of the way).
    /// </param>
    public static bool HousingShard(uint housingAethernetRow, bool onTheWay = false)
    {
        if (!onTheWay)
        {
            destination = null;
        }

        if (!IsAvailable)
        {
            return false;
        }

        try
        {
            return Plugin.PluginInterface.GetIpcSubscriber<uint, bool>("Lifestream.HousingAethernetTeleportById").InvokeFunc(housingAethernetRow);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Lifestream.HousingAethernetTeleportById failed");
            return false;
        }
    }

    /// <summary>
    /// Asks Lifestream to take an aethernet shard (by Aetheryte sheet row). Lifestream needs the player within range of
    /// an aetheryte or shard. Returns false when it refused or isn't loaded.
    /// </summary>
    public static bool AethernetTeleport(uint aetheryteRow)
    {
        destination = null;
        if (!IsAvailable)
        {
            return false;
        }

        try
        {
            return Plugin.PluginInterface.GetIpcSubscriber<uint, bool>("Lifestream.AethernetTeleportById").InvokeFunc(aetheryteRow);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Lifestream.AethernetTeleportById failed");
            return false;
        }
    }

    /// <summary>
    /// Gets the spot in front of a plot's entrance from Lifestream's housing paths (plot 1 to 60), or null when
    /// Lifestream isn't loaded or has no path for it.
    /// </summary>
    public static System.Numerics.Vector3? PlotEntrance(uint territory, int plot)
    {
        if (!IsAvailable)
        {
            return null;
        }

        try
        {
            return Plugin.PluginInterface.GetIpcSubscriber<uint, int, System.Numerics.Vector3?>("Lifestream.GetPlotEntrance").InvokeFunc(territory, plot - 1);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Lifestream.GetPlotEntrance failed");
            return null;
        }
    }

    /// <summary>
    /// Gets whether the trip Lifestream is on now is the one EstateKeeper started to this place, so its Travel button
    /// can turn into Stop (Renomaly, 2026-12-14). Counts the first few seconds too, before Lifestream reports busy.
    /// </summary>
    public static bool IsTravellingTo(TravelPlace place)
    {
#if !QA_BUILD
        // Its way home from another world forgets the destination, as every change of world does.
        if (SharedHouse?.Place is { } shared)
        {
            return shared.Address == place.Address;
        }

#endif
        if (destination is null)
        {
            return false;
        }

        if (Environment.TickCount64 - destinationSince > 4_000 && !IsBusy && !HopActive)
        {
            destination = null;
            return false;
        }

        return destination == place.Address;
    }

    /// <summary>
    /// Stops the player's trip: <see cref="Abort"/>, then <see cref="TripStopper"/> calls off a teleport that's still being
    /// cast, closes the trip's menus and says in chat what became of it.
    /// </summary>
    public static void Stop()
    {
        Abort();
#if !QA_BUILD
        TripStopper.Begin();
#endif
    }

    /// <summary>
    /// Stops a trip in progress, EstateKeeper's own included. On its own for a shopping run, which goes straight on to its
    /// next step.
    /// </summary>
    public static void Abort()
    {
        destination = null;
#if QA_BUILD
        return;
#endif
#pragma warning disable CS0162 // Unreachable in QA builds only.
#if !QA_BUILD
        WardHop.Stop(null);
        Bell?.Stop();
        SharedHouse?.Stop();
#endif
        try
        {
            Plugin.PluginInterface.GetIpcSubscriber<object>("Lifestream.Abort").InvokeAction();
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Lifestream.Abort failed");
        }
#pragma warning restore CS0162
    }
}
