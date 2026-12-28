using System.Numerics;

namespace EstateKeeper.Core.Travel;

/// <summary>
/// Notices when a walk isn't getting on. A character that goes on pushing at a fence is in plain sight of everyone there
/// (Renomaly, 2026-12-28), so it's noticed within a second and a half; walks used to push on for up to eight.
/// </summary>
public sealed class WalkWatch
{
    /// <summary>How long the character may go without getting on before it's stuck.</summary>
    public const long StuckMs = 1_500;

    // A character covers some 6 yalms a second, or 2.4 when the player has it walk.
    private const float Nearer = 1f;
    private const float Ground = 3f;

    // Longer without a look and nobody was watching: a loading screen, or another part of the trip.
    private const long GapMs = 1_000;

    // A walk that ends this much short of where it stops, after it set off, ran into something.
    private const float Short = 3f;
    private const float SetOff = 1f;

    private (Vector3 From, Vector3 To, bool WayRound)? sent;
    private Vector3? from;
    private float nearest = float.MaxValue;
    private long since;
    private long last;

    /// <summary>Forgets the walk before: another one begins.</summary>
    /// <param name="now">The time in milliseconds.</param>
    public void Begin(long now)
    {
        (from, nearest, sent) = (null, float.MaxValue, null);
        Wait(now);
    }

    /// <summary>Notes that the character was sent off.</summary>
    /// <param name="me">Where it was then.</param>
    /// <param name="target">Where it goes.</param>
    /// <param name="wayRound">Whether on a way past what it got stuck on. It has a path, so when it's over without a step, that way is blocked too.</param>
    public void Sent(Vector3 me, Vector3 target, bool wayRound = false) => sent = (me, target, wayRound);

    /// <summary>Notes that the character was stopped on purpose.</summary>
    public void Stopped() => sent = null;

    /// <summary>
    /// Whether a walk that's over ended on its way. vnavmesh ends it by itself when the character is stuck, if the player has
    /// that turned on. Asked for the same walk again, it leads into the same thing.
    /// </summary>
    /// <param name="me">Where the character is.</param>
    /// <param name="target">Where it is to go now: a walk to another place says nothing about this one.</param>
    /// <param name="left">How far it still is, in yalms.</param>
    /// <param name="range">How near the walk was to go.</param>
    /// <returns>True when something stopped it.</returns>
    public bool EndedEarly(Vector3 me, Vector3 target, float left, float range) =>
        sent is { } walk && left > range + Short && (walk.WayRound || Vector3.Distance(me, walk.From) > SetOff) && Vector3.Distance(target, walk.To) < 1f;

    /// <summary>Notes that the character isn't meant to move right now.</summary>
    /// <param name="now">The time in milliseconds.</param>
    public void Wait(long now) => since = last = now;

    /// <summary>Looks at the walk. Called every frame of it.</summary>
    /// <param name="me">Where the character is.</param>
    /// <param name="left">How far it still is, in yalms.</param>
    /// <param name="now">The time in milliseconds.</param>
    /// <param name="searching">Whether the way is still being looked for, so the character stands still for good reason.</param>
    /// <returns>True when the character isn't getting on.</returns>
    public bool Stuck(Vector3 me, float left, long now, bool searching)
    {
        // Held rather than started again: a walk that is refused and asked for over and over is stuck too.
        if (searching || now - last > GapMs)
        {
            since += now - last;
        }

        last = now;

        // The way there can lead away from it first, round a terrace, so covering ground counts as getting on too. Pushing
        // at a fence doesn't.
        if (left < nearest - Nearer || from is not { } at || Vector3.Distance(me, at) > Ground)
        {
            (from, nearest, since) = (me, Math.Min(nearest, left), now);
            return false;
        }

        return now - since >= StuckMs;
    }
}
