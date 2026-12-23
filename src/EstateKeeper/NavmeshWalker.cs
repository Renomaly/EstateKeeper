using System.Numerics;

namespace EstateKeeper;

/// <summary>
/// Walking through the vnavmesh plugin's IPC (names and signatures checked against vnavmesh's IPCProvider.cs,
/// 2026-12-13). One place for the shopping run's walks to merchants and market boards.
/// </summary>
internal static class NavmeshWalker
{
    /// <summary>Gets a value indicating whether vnavmesh is loaded.</summary>
    public static bool IsAvailable => Integrations.IsLoaded(Integrations.Vnavmesh);

    /// <summary>Gets a value indicating whether the current zone's navmesh is ready.</summary>
    public static bool IsReady => Call(() => Plugin.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady").InvokeFunc(), false);

    /// <summary>Gets how far the navmesh for this zone has loaded, from 0 to 1, or null when unknown.</summary>
    public static float? BuildProgress => Call<float?>(() => Plugin.PluginInterface.GetIpcSubscriber<float>("vnavmesh.Nav.BuildProgress").InvokeFunc(), null);

    /// <summary>Gets a value indicating whether vnavmesh is walking or still working out a path.</summary>
    public static bool IsMoving => Call(
        () => Plugin.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning").InvokeFunc()
            || Plugin.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.SimpleMove.PathfindInProgress").InvokeFunc(),
        false);

    /// <summary>Asks vnavmesh to walk to within <paramref name="range"/> of a point. Returns false if it refused.</summary>
    public static bool MoveCloseTo(Vector3 target, float range) => Call(
        () => Plugin.PluginInterface.GetIpcSubscriber<Vector3, bool, float, bool>("vnavmesh.SimpleMove.PathfindAndMoveCloseTo").InvokeFunc(target, false, range),
        false);

    /// <summary>Asks vnavmesh to go in a straight line to a point, without looking for a path. Returns false if it can't.</summary>
    public static bool MoveStraight(Vector3 target) => MoveAlong([target]);

    /// <summary>Asks vnavmesh to go from point to point in straight lines. Returns false if it can't.</summary>
    public static bool MoveAlong(List<Vector3> points) => Call(
        () =>
        {
            Plugin.PluginInterface.GetIpcSubscriber<List<Vector3>, bool, object>("vnavmesh.Path.MoveTo").InvokeAction(points, false);
            return true;
        },
        false);

    /// <summary>Asks vnavmesh for the path between two points in this zone without walking it, or null when it can't be asked.</summary>
    public static Task<List<Vector3>>? FindPath(Vector3 from, Vector3 to) => Call<Task<List<Vector3>>?>(
        () => Plugin.PluginInterface.GetIpcSubscriber<Vector3, Vector3, bool, Task<List<Vector3>>>("vnavmesh.Nav.Pathfind").InvokeFunc(from, to, false),
        null);

    /// <summary>Stops any walk in progress.</summary>
    public static void Stop()
    {
        if (!IsAvailable)
        {
            return;
        }

        try
        {
            Plugin.PluginInterface.GetIpcSubscriber<object>("vnavmesh.Path.Stop").InvokeAction();
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "vnavmesh Path.Stop failed");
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
}
