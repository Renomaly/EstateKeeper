using System.Numerics;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Travel;

namespace EstateKeeper;

/// <summary>
/// Walking through the vnavmesh plugin's IPC (names and signatures checked against vnavmesh's IPCProvider.cs,
/// 2026-12-13). One place for the shopping run's walks to merchants and market boards. MappingTheRealm, which takes
/// vnavmesh's place, answers the same calls while vnavmesh is off (its LegacyNavigationIpc.cs, 2026-12-26). Its author
/// means to drop them with patch 8.0.
/// </summary>
internal static class NavmeshWalker
{
    /// <summary>Gets the name of the plugin that does the walking: vnavmesh, else MappingTheRealm, or null for none.</summary>
    public static string? Provider =>
        Integrations.IsLoaded(Integrations.Vnavmesh) ? Integrations.Vnavmesh
        : Integrations.IsLoaded(Integrations.MappingTheRealm) && StandsIn ? Integrations.MappingTheRealm
        : null;

    /// <summary>Gets a value indicating whether a plugin that can walk is loaded.</summary>
    public static bool IsAvailable => Provider is not null;

    // Older versions of MappingTheRealm need vnavmesh themselves, and its player can turn the stand-in off.
    private static bool StandsIn => Plugin.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady").HasFunction;

    /// <summary>
    /// Gets a value indicating whether MappingTheRealm is loaded and could walk, but doesn't answer vnavmesh's calls. It
    /// can miss that vnavmesh was just turned off (DalamudQA on PR 150, 2026-12-27).
    /// </summary>
    public static bool StandInOff =>
        Provider is null && Integrations.IsLoaded(Integrations.MappingTheRealm);

    /// <summary>Gets what the player does to have EstateKeeper walk, for the start of a sentence.</summary>
    public static string HowToWalk =>
        StandInOff ? $"Type {StandInCommand} in chat" : "Install vnavmesh or MappingTheRealm";

    /// <summary>MappingTheRealm's command that has it answer vnavmesh's calls.</summary>
    public const string StandInCommand = "/mtr vnavipc on";

    /// <summary>
    /// Gets a value indicating whether paths lead out of a plot's yard. Yards are holes in vnavmesh's mesh; MappingTheRealm
    /// knows them and what stands in them.
    /// </summary>
    public static bool KnowsYards => Provider == Integrations.MappingTheRealm;

    /// <summary>Gets a value indicating whether the current zone's navmesh is ready.</summary>
    public static bool IsReady => Call(() => Plugin.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady").InvokeFunc(), false);

    /// <summary>Gets how far the navmesh for this zone has loaded, from 0 to 1, or null when unknown.</summary>
    public static float? BuildProgress => Call<float?>(() => Plugin.PluginInterface.GetIpcSubscriber<float>("vnavmesh.Nav.BuildProgress").InvokeFunc(), null);

    // Every walk goes through here, so vnavmesh does what it was last told and nothing else.
    private static readonly WalkOrders orders = new(new Calls(), () => KnowsYards);

    /// <summary>Gets a value indicating whether vnavmesh is walking or still working out a path.</summary>
    public static bool IsMoving => IsAvailable && orders.Moving;

    /// <summary>Gets a value indicating whether vnavmesh is still working out a path, so the character stands still.</summary>
    public static bool IsSearching => IsAvailable && orders.Searching;

    /// <summary>Gets a value indicating whether vnavmesh got stuck and was kept from taking the same path again.</summary>
    public static bool IsHeld => IsAvailable && orders.Held;

    /// <summary>Keeps vnavmesh to what it was last told. Called every frame.</summary>
    public static void Tick()
    {
        if (orders.Watching && IsAvailable)
        {
            orders.Tick();
        }
    }

    /// <summary>Asks vnavmesh to walk to within <paramref name="range"/> of a point. Returns false if it refused.</summary>
    public static bool MoveCloseTo(Vector3 target, float range) => IsAvailable && orders.MoveCloseTo(target, range);

    /// <summary>
    /// Asks vnavmesh to go in a straight line to a point, without looking for a path. Returns false if it can't.
    /// MappingTheRealm gives up a straight line at once when furniture touches it, so it looks for its own way there
    /// (its RouteFollower.cs, 2026-12-27).
    /// </summary>
    public static bool MoveStraight(Vector3 target) => KnowsYards ? MoveCloseTo(target, 0.5f) : MoveAlong([target]);

    /// <summary>Asks vnavmesh to go from point to point in straight lines. Returns false if it can't.</summary>
    public static bool MoveAlong(List<Vector3> points) => IsAvailable && orders.MoveAlong(points);

    /// <summary>Asks vnavmesh for the path between two points in this zone without walking it, or null when it can't be asked.</summary>
    public static Task<List<Vector3>>? FindPath(Vector3 from, Vector3 to) => Call<Task<List<Vector3>>?>(
        () => Provider == Integrations.MappingTheRealm
            ? WithGoalAdded(
                Plugin.PluginInterface.GetIpcSubscriber<Vector3, Vector3, bool, float, Task<List<Vector3>>>("vnavmesh.Nav.PathfindWithTolerance").InvokeFunc(from, to, false, NearEnough),
                to,
                IsOnMesh(to))
            : Plugin.PluginInterface.GetIpcSubscriber<Vector3, Vector3, bool, Task<List<Vector3>>>("vnavmesh.Nav.Pathfind").InvokeFunc(from, to, false),
        null);

    // Asked for the very spot of a merchant behind a counter, MappingTheRealm says there's no way; the walk itself only goes
    // this near and found one (DalamudQA on PR 150, 2026-12-28: four shards given up for nothing).
    private const float NearEnough = 2.5f;

    private static async Task<List<Vector3>> WithGoalAdded(Task<List<Vector3>> path, Vector3 goal, bool onMesh) =>
        MerchantApproach.WithGoalAdded(await path.ConfigureAwait(false), goal, onMesh);

    // MappingTheRealm walks right up to a goal with ground at most 2 yalms above or below it, else to the nearest ground.
    private static bool IsOnMesh(Vector3 place) => Call<Vector3?>(
        () => Plugin.PluginInterface.GetIpcSubscriber<Vector3, float, float, Vector3?>("vnavmesh.Query.Mesh.NearestPoint").InvokeFunc(place, 0.5f, 2f),
        null) is { } ground && Vector2.Distance(new Vector2(ground.X, ground.Z), new Vector2(place.X, place.Z)) < 0.1f;

    /// <summary>
    /// Gets the floors vnavmesh knows at a place on the ground plane (x, z), at most three from the top down. None when it
    /// can't say.
    /// </summary>
    public static List<Vector3> FloorsAt(Vector2 place)
    {
        List<Vector3> floors = [];
        var under = 1_000f;
        while (floors.Count < 3 && FloorBelow(new Vector3(place.X, under, place.Y)) is { } floor)
        {
            floors.Add(floor);
            under = floor.Y - 2.5f;
        }

        return floors;
    }

    private static Vector3? FloorBelow(Vector3 point) => Call<Vector3?>(
        () => Plugin.PluginInterface.GetIpcSubscriber<Vector3, bool, float, Vector3?>("vnavmesh.Query.Mesh.PointOnFloor").InvokeFunc(point, false, 5f),
        null);

    /// <summary>Stops any walk in progress.</summary>
    public static void Stop()
    {
        if (IsAvailable)
        {
            orders.Stop();
        }
    }

    private static T Call<T>(Func<T> call, T fallback)
    {
        if (!IsAvailable)
        {
            return fallback;
        }

        try
        {
            return call();
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "vnavmesh IPC failed");
            return fallback;
        }
    }

    private sealed class Calls : IWalkCalls
    {
        public bool Searching => Call(() => Plugin.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.SimpleMove.PathfindInProgress").InvokeFunc(), false);

        public bool Running => Call(() => Plugin.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning").InvokeFunc(), false);

        public bool MoveCloseTo(Vector3 target, float range) => Call(
            () => Plugin.PluginInterface.GetIpcSubscriber<Vector3, bool, float, bool>("vnavmesh.SimpleMove.PathfindAndMoveCloseTo").InvokeFunc(target, false, range),
            false);

        public bool MoveAlong(List<Vector3> points) => Call(
            () =>
            {
                Plugin.PluginInterface.GetIpcSubscriber<List<Vector3>, bool, object>("vnavmesh.Path.MoveTo").InvokeAction(points, false);
                return true;
            },
            false);

        public void Stop() => Call(
            () =>
            {
                Plugin.PluginInterface.GetIpcSubscriber<object>("vnavmesh.Path.Stop").InvokeAction();
                return true;
            },
            false);
    }
}
