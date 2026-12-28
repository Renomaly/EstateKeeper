#if !QA_BUILD
using EstateKeeper.Core.Travel;

namespace EstateKeeper;

/// <summary>
/// Finishes a trip in the game after the player presses Stop: calls off the teleport while it's still being cast, closes
/// the menus the trip opened, and says in chat what became of it once that's certain. The rules are
/// <see cref="TripStop"/>. Not in the QA build, which never travels.
/// </summary>
internal static class TripStopper
{
    // The aetheryte's menu, its ward list, its list of shards and its list of worlds.
    private static readonly string[] Menus = ["SelectString", "HousingSelectBlock", "TelepotTown", "WorldTravelSelect"];

    // "Travel to this ward?" stands on top of those. It's also how the game asks everything else, so it's only closed with them.
    private const string Question = "SelectYesno";

    private static Shopping.GameShopping? game;
    private static TripStop? stop;

    /// <summary>Gives it the game. Called once by the plugin.</summary>
    public static void Init(Shopping.GameShopping gameSeam) => game = gameSeam;

    /// <summary>Lets go of the game. Called when the plugin unloads.</summary>
    public static void Shutdown() => (game, stop) = (null, null);

    /// <summary>Starts seeing to a trip that was just stopped.</summary>
    public static void Begin()
    {
        if (game is not null)
        {
            stop = new TripStop(game.Now);
        }
    }

    /// <summary>Lets go of the last trip, because the next one starts.</summary>
    public static void Forget() => stop = null;

    /// <summary>Called every frame; does nothing when no trip was just stopped.</summary>
    public static void Tick()
    {
        if (stop is null || game is null)
        {
            return;
        }

        var now = game.Now;
        var step = stop.Next(now, new TripMoment(game.CastLeft, game.Leaving, LifestreamTravel.Occupied));
        if (step.CancelCast)
        {
            Plugin.Log.Information($"[travel] calling off the cast, {game.CastLeft} ms before its end");
            game.CancelCast();
        }

        if (step.CloseMenus)
        {
            CloseMenus(game);
        }

        if (step.End is { } end)
        {
            Plugin.Log.Information($"[travel] stopped: {end}");
            Plugin.ChatGui.Print(
                end == TripEnd.Stopped ? "Travel stopped." : "Travel stopped, but it was too late to call off the teleport, so you'll still arrive there.",
                "EstateKeeper");
        }

        if (stop.IsOver(now))
        {
            stop = null;
        }
    }

    private static void CloseMenus(Shopping.GameShopping game)
    {
        var open = Menus.Where(game.IsOpen).ToList();
        if (open.Count == 0)
        {
            return;
        }

        Plugin.Log.Information($"[travel] closing {string.Join(", ", open)}");
        game.Close(Question);
        open.ForEach(game.Close);
    }
}
#endif
