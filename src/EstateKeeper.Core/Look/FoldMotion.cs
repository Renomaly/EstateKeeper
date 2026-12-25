using System.Numerics;

namespace EstateKeeper.Core.Look;

/// <summary>
/// How a window turns into its small bar and back (Renomaly, 2026-12-25: "When clicking the minimise/maximise buttons create
/// a smooth animation rather than an abrupt open and close"). The window draws in to where its bar goes while what's on it
/// fades out. Halfway only the bar is left, and it draws in the rest of the way while its name comes up.
/// </summary>
public sealed class FoldMotion
{
    /// <summary>How long it takes, in seconds.</summary>
    public const float Seconds = 0.26f;

    // The longest step at once, so that a frame that took long doesn't skip the whole way.
    private const float LongestStep = 1 / 30f;

    // How far it is in time, from 0 for the window to 1 for the bar.
    private float time;

    /// <summary>Gets a value indicating whether it ends as the bar.</summary>
    public bool ToBar { get; private set; }

    /// <summary>Gets a value indicating whether it's on its way.</summary>
    public bool Moving => time != (ToBar ? 1 : 0);

    /// <summary>Gets a value indicating whether only the bar is left.</summary>
    public bool Small => time >= 0.5f;

    /// <summary>Gets how far it is from the window to the bar, 0 to 1. It starts and ends gently.</summary>
    public float Share => time < 0.5f ? 4 * time * time * time : 1 - (4 * (1 - time) * (1 - time) * (1 - time));

    /// <summary>Gets how much of what's on the window, or on the bar, shows: 0 to 1.</summary>
    public float Shown => Math.Abs((2 * Share) - 1);

    /// <summary>Sends it to the bar or to the window, from where it is now.</summary>
    /// <param name="bar">Whether to the bar.</param>
    public void Go(bool bar) => ToBar = bar;

    /// <summary>Takes it to the bar or to the window at once.</summary>
    /// <param name="bar">Whether to the bar.</param>
    public void Jump(bool bar) => (ToBar, time) = (bar, bar ? 1 : 0);

    /// <summary>Moves it on.</summary>
    /// <param name="seconds">How long the last frame took.</param>
    public void Step(float seconds)
    {
        var step = Math.Clamp(seconds, 0, LongestStep) / Seconds;
        time = Math.Clamp(ToBar ? time + step : time - step, 0, 1);
    }

    /// <summary>Gets where the window's edges are on the way.</summary>
    /// <param name="window">The window's upper left corner and its size.</param>
    /// <param name="bar">The bar's.</param>
    public (Vector2 At, Vector2 Size) Between((Vector2 At, Vector2 Size) window, (Vector2 At, Vector2 Size) bar) =>
        (Vector2.Lerp(window.At, bar.At, Share), Vector2.Lerp(window.Size, bar.Size, Share));
}
