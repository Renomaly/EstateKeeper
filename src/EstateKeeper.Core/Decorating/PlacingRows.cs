using System.Globalization;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Decorating;

/// <summary>A furnishing in Ready to place or in Placed.</summary>
/// <param name="Row">The furnishing.</param>
/// <param name="Pieces">How many of its pieces are at the step.</param>
/// <param name="Note">Where they go, or where they are. Empty when there's nothing to add.</param>
public sealed record PlacingRow(FurnishingRow Row, int Pieces, string Note);

/// <summary>The rows of Ready to place and Placed (approved with the Homes mock-ups, 2026-12-23).</summary>
public static class PlacingRows
{
    // The way through a house: in by the ground floor, then up, then down.
    internal static readonly HouseFloor[] Way = [HouseFloor.Ground, HouseFloor.Upper, HouseFloor.Basement];

    /// <summary>Gets what is ready to place, one floor after the other.</summary>
    /// <param name="rows">The project's furnishings.</param>
    /// <param name="last">The kinds that come last, because nobody walks somewhere to place them.</param>
    /// <param name="open">A furnishing that stays without pieces, because its row is open.</param>
    /// <returns>The rows. They say where the pieces go, unless that's the same place for all of them.</returns>
    public static IReadOnlyList<PlacingRow> Ready(IEnumerable<FurnishingRow> rows, IReadOnlyList<string> last, Guid? open = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(last);
        var ready = At(rows, ProjectStep.Ready, open).Select(r => (r.Row, r.Pieces, Last: last.Contains(r.Row.Kind), Place: last.Contains(r.Row.Kind) ? string.Empty : PlaceOf(r.Row.Item, r.Pieces))).ToList();
        var one = ready.Where(r => !r.Last).Select(r => PlaceOf(r.Row.Item)).Distinct().Count() < 2;
        return
        [
            .. ready.OrderBy(r => r.Last).ThenBy(r => Turn(r.Row.Item)).ThenBy(r => r.Row.Item.Name, StringComparer.OrdinalIgnoreCase)
                .Select(r => new PlacingRow(r.Row, r.Pieces, one ? string.Empty : r.Place)),
        ];
    }

    /// <summary>Gets what is placed, by name.</summary>
    /// <param name="rows">The project's furnishings.</param>
    /// <param name="search">Words that are in the names of those that are asked for.</param>
    /// <param name="open">A furnishing that stays without pieces, because its row is open.</param>
    /// <returns>The rows.</returns>
    public static IReadOnlyList<PlacingRow> Placed(IEnumerable<FurnishingRow> rows, string? search = null, Guid? open = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var asked = new FurnishingFilter(search);
        return
        [
            .. At(rows, ProjectStep.Placed, open).Where(r => r.Row.Fits(asked)).OrderBy(r => r.Row.Item.Name, StringComparer.OrdinalIgnoreCase)
                .Select(r => new PlacingRow(r.Row, r.Pieces, r.Row.Have.AlreadyDyed > 0 ? "on pieces you own" : string.Empty)),
        ];
    }

    /// <summary>Says how many pieces are ready, and what happens to them.</summary>
    /// <param name="rows">The project's furnishings.</param>
    /// <param name="home">Whether the project has a home.</param>
    /// <returns>Two sentences, for where both fit, and each alone for where only one does.</returns>
    public static (string Many, string Then) ReadyWords(IEnumerable<FurnishingRow> rows, bool home)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var (pieces, seen) = (0, true);
        foreach (var have in rows.Select(r => r.Have).Where(h => h.At(ProjectStep.Ready) > 0))
        {
            pieces += have.At(ProjectStep.Ready);
            seen &= have.Typed == 0;
        }

        var one = pieces == 1;
        return ($"{Counted(pieces)} {(one ? "is" : "are")} {(seen ? "in your bags" : "ready to place")}.",
            !home ? $"{(one ? "It's" : "They're")} ready for when you choose a home."
            : one ? "It ticks itself off when you place it."
            : "They tick themselves off as you place them.");
    }

    /// <summary>Says how much of a project is placed.</summary>
    /// <param name="project">The project's pieces.</param>
    /// <param name="home">Whether it has a home.</param>
    /// <param name="seen">When the pieces in its home were last counted, such as "yesterday", or null when they never were.</param>
    /// <param name="indoors">Whether it has pieces for inside: a visit counts those.</param>
    /// <param name="yard">Whether it has pieces for the yard: the game says what's there only once its list is open.</param>
    /// <returns>What there is to say, and how the count is made. The second is empty when there's nothing to count.</returns>
    public static (string Many, string Then) PlacedWords(ProjectBreakdown project, bool home, string? seen, bool indoors = true, bool yard = false)
    {
        ArgumentNullException.ThrowIfNull(project);
        var placed = project.At(ProjectStep.Placed);
        if (!home)
        {
            // Only dyes get here without a home: a piece the player owns in the right colour needs none.
            return ($"{Counted(placed, "dye")} {(placed == 1 ? "is" : "are")} on pieces you own already, so you don't need {(placed == 1 ? "it" : "them")}.", string.Empty);
        }

        // A visit alone counts nothing in the yard (DalamudQA, 2026-12-25).
        var then = !yard ? "Counted each time you visit."
            : indoors ? "Counted when you visit. For the yard, open its furnishing list."
            : "Counted when you open the furnishing list there.";
        return placed == 0 ? ("Nothing is placed yet.", then)
            : ($"{placed.ToString("N0", CultureInfo.InvariantCulture)} of {Counted(project.Required)} {(project.Required == 1 ? "is" : "are")} placed{(seen is null ? string.Empty : $", as of {seen}")}.", then);
    }

    /// <summary>Says where a furnishing goes, such as "ground floor and basement", or nothing when no layout says so.</summary>
    /// <param name="item">The furnishing.</param>
    /// <param name="pieces">How many of its pieces are meant: fewer than its floors go to one of them or the other. Null for all of them.</param>
    /// <returns>The words.</returns>
    public static string PlaceOf(WishlistItem item, int? pieces = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Outdoor)
        {
            return "yard";
        }

        var floors = Way.Where(f => GoesOn(item, f)).Select(f => FurnishingRows.NameOf(f).ToLowerInvariant()).ToList();
        return floors.Count < 2 ? string.Concat(floors) : $"{string.Join(", ", floors[..^1])} {(pieces < floors.Count ? "or" : "and")} {floors[^1]}";
    }

    private static string Counted(int number, string what = "piece") => $"{number.ToString("N0", CultureInfo.InvariantCulture)} {what}{(number == 1 ? string.Empty : "s")}";

    private static IEnumerable<(FurnishingRow Row, int Pieces)> At(IEnumerable<FurnishingRow> rows, ProjectStep step, Guid? open) =>
        rows.Select(r => (Row: r, Pieces: r.Have.At(step))).Where(r => r.Pieces > 0 || r.Row.Item.Id == open);

    private static bool GoesOn(WishlistItem item, HouseFloor floor) => item.Floors?.Exists(f => f.Floor == floor && f.Count > 0) == true;

    // When the walk gets to it. What no layout knows about comes after the floors, and the yard is outside.
    private static int Turn(WishlistItem item) =>
        item.Outdoor ? Way.Length + 1 : Array.FindIndex(Way, f => GoesOn(item, f)) is >= 0 and var turn ? turn : Way.Length;
}
