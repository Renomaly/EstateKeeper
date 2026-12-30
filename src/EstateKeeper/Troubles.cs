using System.Diagnostics;

namespace EstateKeeper;

/// <summary>Remembers EstateKeeper's last error, so the player can put it in a bug report. It goes nowhere by itself.</summary>
internal static class Troubles
{
    private static readonly Lock Gate = new();

    /// <summary>Gets the last error: its type and where it happened, when that was, and how often it came one after the other.</summary>
    public static (string What, DateTimeOffset At, int Times)? Last { get; private set; }

    /// <summary>Remembers an error.</summary>
    /// <param name="error">The error.</param>
    /// <returns>Always false, so it can stand in the "when" of a catch and leaves the error to whoever is meant to get it.</returns>
    public static bool Note(Exception error)
    {
        lock (Gate)
        {
            var what = Describe(error);
            Last = (what, DateTimeOffset.UtcNow, Last is { } before && before.What == what ? before.Times + 1 : 1);
        }

        return false;
    }

    /// <summary>Gets an error as its type and where it happened. Its message is left out, because it can hold the player's name in a path.</summary>
    /// <param name="error">The error.</param>
    public static string Describe(Exception error)
    {
        var first = error is AggregateException { InnerExceptions: [var inner, ..] } ? inner : error;
        var frames = new StackTrace(first, false).GetFrames()
            .Select(f => f.GetMethod())
            .Where(m => m?.DeclaringType?.Namespace?.StartsWith("EstateKeeper", StringComparison.Ordinal) == true)
            .Select(m => $"{m!.DeclaringType!.Name}.{m.Name}")
            .Take(6);
        return $"{first.GetType().FullName} at {string.Join(" < ", frames)}";
    }
}
