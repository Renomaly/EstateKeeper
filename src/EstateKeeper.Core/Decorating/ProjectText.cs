using System.Globalization;

namespace EstateKeeper.Core.Decorating;

/// <summary>What a project is for, what it holds and how far it is, in the words of the approved Homes screens (2026-12-23).</summary>
public static class ProjectText
{
    /// <summary>Says which kind of home a layout is made for, such as "for a small house", or nothing when that isn't known.</summary>
    public static string For(LayoutHome? home) => home switch
    {
        LayoutHome.Small => "for a small house",
        LayoutHome.Medium => "for a medium house",
        LayoutHome.Large => "for a large house",
        LayoutHome.Apartment => "for an apartment",
        _ => string.Empty,
    };

    /// <summary>Counts pieces: "1 piece", "312 pieces".</summary>
    public static string Pieces(int pieces) => $"{pieces.ToString("N0", CultureInfo.InvariantCulture)} {(pieces == 1 ? "piece" : "pieces")}";

    /// <summary>Says which side of a home a project is for and how much is in it, such as "Interior, 268 pieces". Nothing while it's empty.</summary>
    public static string Holds(LayoutSide side, int pieces) => pieces <= 0 ? string.Empty : side switch
    {
        LayoutSide.Interior => $"Interior, {Pieces(pieces)}",
        LayoutSide.Exterior => $"Yard, {Pieces(pieces)}",
        _ => Pieces(pieces),
    };

    /// <summary>Says what a project is for and how much is in it, such as "For a small house, 312 pieces".</summary>
    public static string About(DecorProject project, DecorProgress progress)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(progress);
        var holds = progress.Needed > 0 ? Pieces(progress.Needed) : "nothing in it yet";
        return Capital(For(project.MadeFor) is { Length: > 0 } home ? $"{home}, {holds}" : Holds(project.Side, progress.Needed) is { Length: > 0 } side ? side : holds);
    }

    /// <summary>Says how much of a project the player has, for the row in a list: "for a small house, 81%" or "312 pieces, 81%".</summary>
    /// <param name="project">The project, or null for the furnishings that aren't in one.</param>
    /// <param name="progress">How far it is.</param>
    /// <returns>The words.</returns>
    public static string Row(DecorProject? project, DecorProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        return progress.Needed <= 0 ? "Empty" : $"{(For(project?.MadeFor) is { Length: > 0 } home ? home : Pieces(progress.Needed))}, {Percent(progress)}";
    }

    /// <summary>Gets how much of a project the player has as a percentage, which is only 100 when there's nothing left to get.</summary>
    public static string Percent(DecorProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        return $"{Math.Floor(progress.Fraction * 100).ToString("0", CultureInfo.InvariantCulture)}%";
    }

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
