using System.Text.Json;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Decorating;

/// <summary>Which side of a home a Decorate project holds.</summary>
public enum LayoutSide
{
    /// <summary>Everything.</summary>
    Both,

    /// <summary>Only what goes inside.</summary>
    Interior,

    /// <summary>Only the yard and the outside of the house.</summary>
    Exterior,
}

/// <summary>What importing a layout with an interior and an exterior makes.</summary>
public enum LayoutImportChoice
{
    /// <summary>One project with everything.</summary>
    Together,

    /// <summary>Two projects, one for each side.</summary>
    Separate,

    /// <summary>One project with the interior.</summary>
    Interior,

    /// <summary>One project with the exterior.</summary>
    Exterior,
}

/// <summary>
/// Interior and exterior as separate projects (Renomaly approved Option A of
/// estatekeeper/interior-exterior/interior-exterior-concept.png, 2026-12-22).
/// </summary>
public static class LayoutSides
{
    /// <summary>Gets whether a side holds outdoor or indoor items.</summary>
    /// <param name="side">The side.</param>
    /// <param name="outdoor">Whether the item goes outdoors.</param>
    /// <returns>Whether it belongs.</returns>
    public static bool Includes(this LayoutSide side, bool outdoor) => side switch
    {
        LayoutSide.Interior => !outdoor,
        LayoutSide.Exterior => outdoor,
        _ => true,
    };

    /// <summary>Gets the sides an import makes a project for, in list order.</summary>
    /// <param name="choice">What the player picked.</param>
    /// <returns>The sides.</returns>
    public static IReadOnlyList<LayoutSide> Of(LayoutImportChoice choice) => choice switch
    {
        LayoutImportChoice.Separate => [LayoutSide.Exterior, LayoutSide.Interior],
        LayoutImportChoice.Interior => [LayoutSide.Interior],
        LayoutImportChoice.Exterior => [LayoutSide.Exterior],
        _ => [LayoutSide.Both],
    };

    /// <summary>Gets one side's project name, such as "Maple Syrup · Exterior".</summary>
    /// <param name="name">The layout's or project's name.</param>
    /// <param name="side">The side.</param>
    /// <returns>The name.</returns>
    public static string NameOf(string name, LayoutSide side) => side == LayoutSide.Both ? name : $"{name} · {side}";

    /// <summary>
    /// Gets a name whose projects don't share a name with one already there, such as "Maple Syrup (2)", so both sides
    /// of one import get the same number (in-game check of PR 86, 2026-12-22).
    /// </summary>
    /// <param name="name">The layout's or project's name.</param>
    /// <param name="sides">The sides projects are made for.</param>
    /// <param name="projects">The projects already there.</param>
    /// <returns>The name, numbered only when it's taken.</returns>
    public static string FreeName(string name, IReadOnlyList<LayoutSide> sides, IEnumerable<DecorProject> projects)
    {
        ArgumentNullException.ThrowIfNull(sides);
        ArgumentNullException.ThrowIfNull(projects);
        var taken = projects.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var free = name;
        for (var n = 2; sides.Any(s => taken.Contains(NameOf(free, s))); n++)
        {
            free = $"{name} ({n})";
        }

        return free;
    }

    /// <summary>Gets whether a project holds both sides and so can be split. Dyes have no side of their own.</summary>
    /// <param name="project">The project.</param>
    /// <param name="wishlist">Every wishlist line.</param>
    /// <param name="isDye">Whether an item is a dye.</param>
    /// <returns>Whether it can be split.</returns>
    public static bool CanSplit(DecorProject project, IEnumerable<WishlistItem> wishlist, Func<uint, bool> isDye)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(wishlist);
        ArgumentNullException.ThrowIfNull(isDye);
        if (project.IsShoppingList || project.Side != LayoutSide.Both)
        {
            return false;
        }

        var sides = wishlist.Where(w => w.ProjectId == project.Id && !isDye(w.ItemId)).Select(w => w.Outdoor).Distinct();
        return sides.Count() == 2;
    }

    /// <summary>
    /// Moves a project's outdoor items to a new project just above it; the project itself keeps the interior. Lines
    /// keep their prices and owned counts, and both keep the home, goal, file and shopping settings. Per-item choices
    /// and reservations follow their item.
    /// </summary>
    /// <param name="projects">Every project, changed in place.</param>
    /// <param name="wishlist">Every wishlist line, changed in place.</param>
    /// <param name="reservations">Every reservation, changed in place.</param>
    /// <param name="project">The project to split.</param>
    /// <param name="isDye">Whether an item is a dye.</param>
    /// <param name="exteriorDyes">How many of each dye the exterior uses; dyes not in it stay with the interior.</param>
    /// <returns>The new exterior project.</returns>
    public static DecorProject Split(
        List<DecorProject> projects,
        List<WishlistItem> wishlist,
        List<DecorReservation> reservations,
        DecorProject project,
        Func<uint, bool> isDye,
        IReadOnlyDictionary<uint, int> exteriorDyes)
    {
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(wishlist);
        ArgumentNullException.ThrowIfNull(reservations);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(isDye);
        ArgumentNullException.ThrowIfNull(exteriorDyes);

        // A copy keeps every setting, including ones added later; then each side drops what isn't its own.
        var exterior = Copy(project);
        exterior.Id = Guid.NewGuid();
        var name = FreeName(project.Name, Of(LayoutImportChoice.Separate), projects);
        exterior.Name = NameOf(name, LayoutSide.Exterior);
        exterior.Side = LayoutSide.Exterior;
        project.Name = NameOf(name, LayoutSide.Interior);
        project.Side = LayoutSide.Interior;

        var dyesLeft = exteriorDyes.ToDictionary(d => d.Key, d => d.Value);
        foreach (var line in wishlist.Where(w => w.ProjectId == project.Id).ToList())
        {
            if (!isDye(line.ItemId))
            {
                if (line.Outdoor)
                {
                    line.ProjectId = exterior.Id;
                }

                continue;
            }

            var moved = Math.Min(line.Quantity, dyesLeft.GetValueOrDefault(line.ItemId));
            if (moved <= 0)
            {
                continue;
            }

            dyesLeft[line.ItemId] -= moved;
            if (moved == line.Quantity)
            {
                line.ProjectId = exterior.Id;
                continue;
            }

            // The interior counts its owned dyes first; what's over goes with the exterior.
            line.ThisTrip = null;
            var part = Copy(line);
            part.Id = Guid.NewGuid();
            part.ProjectId = exterior.Id;
            part.Quantity = moved;
            line.Quantity -= moved;
            part.Acquired = Math.Max(0, line.Acquired - line.Quantity);
            line.Acquired -= part.Acquired;
            if (line.InLayout is { } inLayout)
            {
                part.InLayout = Math.Min(moved, inLayout);
                line.InLayout = inLayout - part.InLayout;
            }

            wishlist.Insert(wishlist.IndexOf(line) + 1, part);
        }

        HashSet<uint> ItemsOf(Guid id) => [.. wishlist.Where(w => w.ProjectId == id).Select(w => w.ItemId)];
        var inside = ItemsOf(project.Id);
        var outside = ItemsOf(exterior.Id);
        KeepChoices(project, i => inside.Contains(i) || !outside.Contains(i));
        KeepChoices(exterior, outside.Contains);

        foreach (var reservation in reservations.Where(r => r.ProjectId == project.Id && outside.Contains(r.ItemId)).ToList())
        {
            if (!inside.Contains(reservation.ItemId))
            {
                reservation.ProjectId = exterior.Id;
                continue;
            }

            // A dye both sides use: the interior keeps what it needs, the rest is held for the exterior.
            var needed = wishlist.Where(w => w.ProjectId == project.Id && w.ItemId == reservation.ItemId).Sum(w => w.Quantity);
            var over = reservation.Count - needed;
            if (over > 0)
            {
                reservation.Count = needed;
                reservations.Add(new DecorReservation { ProjectId = exterior.Id, ItemId = reservation.ItemId, Count = over });
            }
        }

        projects.Insert(Math.Max(0, projects.IndexOf(project)), exterior);
        return exterior;
    }

    private static void KeepChoices(DecorProject project, Func<uint, bool> mine)
    {
        project.Overrides.RemoveAll(o => !mine(o.ItemId));
        project.DyedPieces = project.DyedPieces?.Where(p => mine(p.ItemId)).ToList() is { Count: > 0 } dyed ? dyed : null;
        if (project.Shopping is { } shopping)
        {
            shopping.SkippedItems.RemoveAll(i => !mine(i));
            shopping.NotCollected.RemoveAll(i => !mine(i));
            shopping.BuyInstead.RemoveAll(i => !mine(i));
        }
    }

    private static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
}
