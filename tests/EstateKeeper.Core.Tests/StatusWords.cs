using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Core.Tests;

/// <summary>What the tests compare of a status: its words and what its colour means.</summary>
internal static class StatusWords
{
    /// <summary>Gets a status' words and tone.</summary>
    public static (string Words, Tone Tone) Say(this StatusText text) => (text.Words, text.Tone);

    /// <summary>Gets those of what stands beside a Travel button, or null.</summary>
    public static (string Words, Tone Tone)? Say(this StatusText? text) => text?.Say();

    /// <summary>Gets those of a plot's tags.</summary>
    public static IReadOnlyList<(string Words, Tone Tone)> Say(this IEnumerable<(PlotTie Tie, StatusText Text)> tags) => [.. tags.Select(t => t.Text.Say())];
}
