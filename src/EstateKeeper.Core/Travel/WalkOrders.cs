using System.Numerics;

namespace EstateKeeper.Core.Travel;

/// <summary>The calls of vnavmesh that move the character.</summary>
public interface IWalkCalls
{
    /// <summary>Gets a value indicating whether a path to walk is being looked for. It's walked as soon as it's found.</summary>
    bool Searching { get; }

    /// <summary>Gets a value indicating whether a path is being walked.</summary>
    bool Running { get; }

    /// <summary>Looks for a path and walks it. False when it can't, such as while it looks for another.</summary>
    /// <param name="target">Where to.</param>
    /// <param name="range">How near is near enough.</param>
    /// <returns>Whether it looks for one.</returns>
    bool MoveCloseTo(Vector3 target, float range);

    /// <summary>Walks from point to point.</summary>
    /// <param name="points">The points.</param>
    /// <returns>Whether it does.</returns>
    bool MoveAlong(List<Vector3> points);

    /// <summary>Stops walking. A path being looked for is still walked once it's found.</summary>
    void Stop();
}

/// <summary>
/// Has vnavmesh do what it was last told and nothing else. A path it is still looking for when it's stopped is walked all
/// the same, and when the character is stuck for half a second it can look for a path to the same place by itself (its
/// setting "Retry pathing after stop"). That pulled the character back and pushed it at the same fence again (DalamudQA,
/// 2026-12-28).
/// </summary>
/// <param name="calls">vnavmesh.</param>
public sealed class WalkOrders(IWalkCalls calls)
{
    // Whether what vnavmesh is looking for isn't wanted, and what to do once it's done with that.
    private bool unwanted;
    private Func<bool>? next;

    // Whether the character is on a line it was given, for which vnavmesh looks for nothing.
    private bool onLine;

    // Whether vnavmesh was kept from trying again: the walk isn't over, it's stuck.
    private bool held;

    /// <summary>Gets a value indicating whether the character is on its way, or would be if nothing were in the way.</summary>
    public bool Moving => held || next is not null || calls.Running || calls.Searching;

    /// <summary>Gets a value indicating whether it stands still because a path is being looked for.</summary>
    public bool Searching => !held && (next is not null || calls.Searching);

    /// <summary>Gets a value indicating whether <see cref="Tick"/> has something to look at.</summary>
    public bool Watching => unwanted || onLine;

    /// <summary>Walks to within a range of a place. False when vnavmesh refuses.</summary>
    /// <param name="target">Where to.</param>
    /// <param name="range">How near is near enough.</param>
    /// <returns>Whether it will.</returns>
    public bool MoveCloseTo(Vector3 target, float range) => Order(() => calls.MoveCloseTo(target, range), line: false);

    /// <summary>Walks from point to point in straight lines. False when vnavmesh refuses.</summary>
    /// <param name="points">The points.</param>
    /// <returns>Whether it will.</returns>
    public bool MoveAlong(List<Vector3> points) => Order(() => calls.MoveAlong(points), line: true);

    /// <summary>Stops walking, for good.</summary>
    public void Stop()
    {
        calls.Stop();
        (unwanted, next, onLine, held) = (calls.Searching, null, false, false);
    }

    /// <summary>Keeps vnavmesh to it. Called every frame.</summary>
    public void Tick()
    {
        if (!unwanted && onLine && calls.Searching)
        {
            (unwanted, onLine, held) = (true, false, true);
        }

        // The line is walked to its end, so what it looks for next isn't ours.
        onLine &= calls.Running;
        if (!unwanted || calls.Searching)
        {
            return;
        }

        // It walks what it found from this frame on.
        calls.Stop();
        unwanted = false;
        if (next is { } order)
        {
            next = null;
            order();
        }
    }

    private bool Order(Func<bool> order, bool line)
    {
        (onLine, held) = (line, false);
        if (calls.Searching)
        {
            calls.Stop();
            (unwanted, next) = (true, order);
            return true;
        }

        (unwanted, next) = (false, null);
        return order();
    }
}
