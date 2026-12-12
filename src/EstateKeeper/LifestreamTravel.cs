using EstateKeeper.Core.Housing;

namespace EstateKeeper;

/// <summary>
/// Optional travel through the Lifestream plugin. Lifestream teleports, changes world if needed, picks the
/// ward at the aetheryte and walks to the plot. EstateKeeper only hands it the address.
/// </summary>
internal static class LifestreamTravel
{
    private const string InternalName = "Lifestream";

    /// <summary>Gets a value indicating whether Lifestream is installed and loaded.</summary>
    public static bool IsAvailable =>
        Plugin.PluginInterface.InstalledPlugins.Any(p => p.InternalName == InternalName && p.IsLoaded);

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

        try
        {
            Plugin.PluginInterface.GetIpcSubscriber<string, object>("Lifestream.ExecuteCommand")
                .InvokeAction(TravelAddress.For(world, district, ward, plot));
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
    /// Asks Lifestream to teleport to a ward without walking to a plot (the Directory's Teleport, Renomaly 2026-12-12).
    /// Returns false (and says why in chat) if it couldn't.
    /// </summary>
    public static bool GoToWard(string world, ResidentialDistrict district, int ward)
    {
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

    /// <summary>Stops a trip in progress.</summary>
    public static void Abort()
    {
        try
        {
            Plugin.PluginInterface.GetIpcSubscriber<object>("Lifestream.Abort").InvokeAction();
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Lifestream.Abort failed");
        }
    }
}
