using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Decorating;

/// <summary>Where a decorating project came from.</summary>
public enum DecorSource
{
    /// <summary>Made by the player.</summary>
    Manual,

    /// <summary>Imported from a Re:MakePlace layout file.</summary>
    ReMakePlace,
}

/// <summary>What a list of wishlist items is for.</summary>
public enum ListKind
{
    /// <summary>A Decorate project: furnishings for a room, a garden or a layout.</summary>
    Decorate,

    /// <summary>
    /// A shopping list on the Shopping tab, for any market board item and not tied to a house (Renomaly approved
    /// estatekeeper/general-shopping-list-concept.png, 2026-12-17).
    /// </summary>
    Shopping,
}

/// <summary>
/// A decorating project (Renomaly's approved Decorate concept, 2026-12-13): a room, a garden or an imported layout,
/// holding wishlist items. Items with no project show as "Unsorted wishlist".
/// </summary>
public sealed class DecorProject
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the name, such as "Living room".</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets where it came from.</summary>
    public DecorSource Source { get; set; }

    /// <summary>Gets or sets whether it is a Decorate project or a Shopping tab list.</summary>
    public ListKind Kind { get; set; }

    /// <summary>Gets a value indicating whether it is a Shopping tab list.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsShoppingList => Kind == ListKind.Shopping;

    /// <summary>Gets or sets the imported file's name (no folder), when imported.</summary>
    public string? FileName { get; set; }

    /// <summary>
    /// Gets or sets where the imported file was, on this PC, so "Update from file" can read it again; null for
    /// projects imported before it was kept. Never leaves the player's PC.
    /// </summary>
    public string? FilePath { get; set; }

    /// <summary>
    /// Gets or sets when the imported file had been saved, as the project last read it, so one that was saved again since
    /// can be told. Null for projects imported before it was kept.
    /// </summary>
    public DateTimeOffset? LayoutSavedAt { get; set; }

    /// <summary>Gets or sets whether the layout's exterior fixtures (roof, walls, windows, doors, fence…) were imported, so an update reads the file the same way.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool IncludeFixtures { get; set; }

    /// <summary>Gets or sets which side of the layout the project holds, so an update only reads that side of the file.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public LayoutSide Side { get; set; }

    /// <summary>Gets or sets what kind of home the layout is for, or null when it isn't known or the project was made by hand.</summary>
    public LayoutHome? MadeFor { get; set; }

    /// <summary>
    /// Gets or sets which furnishings the layout dyes and in which colour, so owned pieces already that colour need no
    /// dye (Renomaly, 2026-12-21). Null for hand-made projects and layouts imported before this was kept.
    /// </summary>
    public List<DyedPiece>? DyedPieces { get; set; }

    /// <summary>Gets or sets the housing goal its cost counts towards, or null.</summary>
    public Guid? GoalId { get; set; }

    /// <summary>
    /// Gets or sets the growing plan a shopping list belongs to (<see cref="Gardening.CrossUse.Id"/>), or null. The plan
    /// writes what's on it, and its spending limit counts for every trip.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? PlanId { get; set; }

    /// <summary>Gets a value indicating whether it's a shopping list of the player's own, and not one that a growing plan writes.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsOwnList => IsShoppingList && PlanId is null;

    /// <summary>Gets or sets when it was made.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Gets or sets what this project's shopping runs change from the player's defaults, or null for none.</summary>
    public RunOverrides? Shopping { get; set; }

    /// <summary>Gets or sets the home (house, apartment or private chamber) the project decorates, so pieces placed there count as owned; null when unset.</summary>
    public Guid? EstateId { get; set; }

    /// <summary>Gets or sets the player's per-item choices (force a source or world, exclude, get it myself).</summary>
    public List<ItemOverride> Overrides { get; set; } = [];

    /// <summary>Gets or sets the player's notes on a project without a home, or null when there are none. A home has its own.</summary>
    public string? Notes { get; set; }

    /// <summary>Gets or sets when the notes were last changed, or null when they never were.</summary>
    public DateTimeOffset? NotesEditedAt { get; set; }
}

/// <summary>How far along a project (or the unsorted wishlist) is.</summary>
/// <param name="Items">Distinct items in it.</param>
/// <param name="Needed">Total pieces wanted.</param>
/// <param name="Have">Pieces already owned, up to what is wanted per item.</param>
/// <param name="GilLeft">Estimated cost of what is still needed.</param>
public sealed record DecorProgress(int Items, int Needed, int Have, long GilLeft)
{
    /// <summary>Gets the share owned, from 0 to 1.</summary>
    public double Fraction => Needed == 0 ? 0 : Math.Clamp((double)Have / Needed, 0, 1);
}

/// <summary>Project helpers: what is owned, progress and duplicates.</summary>
public static class DecorProjects
{
    /// <summary>Puts older saves' projects newest first, once, so the list order is the order the player sees.</summary>
    public static void EnsureOrdered(EstateKeeper.Core.Storage.EstateData data)
    {
        if (data.DecorProjectsOrdered)
        {
            return;
        }

        var sorted = data.DecorProjects.OrderByDescending(p => p.CreatedAt).ToList();
        data.DecorProjects.Clear();
        data.DecorProjects.AddRange(sorted);
        data.DecorProjectsOrdered = true;
    }

    /// <summary>Moves a project one place up (-1) or down (+1); returns whether it moved.</summary>
    public static bool Move(List<DecorProject> projects, Guid id, int step)
    {
        var from = projects.FindIndex(p => p.Id == id);
        if (from < 0 || step == 0)
        {
            return false;
        }

        // Decorate projects and Shopping tab lists share one list but show apart: step past the other kind.
        var to = from + step;
        while (to >= 0 && to < projects.Count && projects[to].Kind != projects[from].Kind)
        {
            to += Math.Sign(step);
        }

        if (to < 0 || to >= projects.Count)
        {
            return false;
        }

        (projects[from], projects[to]) = (projects[to], projects[from]);
        return true;
    }

    /// <summary>Lets two projects change places; returns whether they did.</summary>
    public static bool Swap(List<DecorProject> projects, Guid one, Guid other)
    {
        ArgumentNullException.ThrowIfNull(projects);
        var (first, second) = (projects.FindIndex(p => p.Id == one), projects.FindIndex(p => p.Id == other));
        if (first < 0 || second < 0 || first == second)
        {
            return false;
        }

        (projects[first], projects[second]) = (projects[second], projects[first]);
        return true;
    }

    /// <summary>Gets the items of a project, or of the unsorted wishlist when <paramref name="projectId"/> is null.</summary>
    /// <param name="wishlist">The whole wishlist.</param>
    /// <param name="projectId">The project, or null for unsorted.</param>
    /// <param name="projects">Every project, so items of a removed project count as unsorted.</param>
    /// <returns>The items.</returns>
    public static IEnumerable<WishlistItem> ItemsOf(IEnumerable<WishlistItem> wishlist, Guid? projectId, IReadOnlyCollection<DecorProject> projects)
    {
        ArgumentNullException.ThrowIfNull(wishlist);
        ArgumentNullException.ThrowIfNull(projects);
        if (projectId is { } id)
        {
            return wishlist.Where(w => w.ProjectId == id);
        }

        var ids = projects.Select(p => p.Id).ToHashSet();
        return wishlist.Where(w => w.ProjectId is not { } p || !ids.Contains(p));
    }

    /// <summary>Adds one more piece to a project, or to the unsorted wishlist. What asks for it already asks for one more.</summary>
    /// <param name="wishlist">The whole wishlist.</param>
    /// <param name="projects">Every project.</param>
    /// <param name="piece">The piece, with the project it's for. It joins the wishlist when nothing there asks for it yet.</param>
    /// <param name="count">How many pieces.</param>
    /// <returns>What asks for it now, and what takes these pieces back.</returns>
    public static (WishlistItem Line, Action Back) Add(List<WishlistItem> wishlist, IReadOnlyCollection<DecorProject> projects, WishlistItem piece, int count)
    {
        ArgumentNullException.ThrowIfNull(wishlist);
        ArgumentNullException.ThrowIfNull(piece);
        var line = ItemsOf(wishlist, piece.ProjectId, projects).FirstOrDefault(w => w.ItemId == piece.ItemId);
        var before = line?.Quantity ?? 0;
        if (line is null)
        {
            line = piece;
            wishlist.Add(line);
        }

        line.Quantity = Math.Clamp(before + count, 1, EstateKeeper.Core.Shopping.ShoppingLists.MaxQuantity);
        var added = line.Quantity - before;
        return (line, () =>
        {
            // The player may have asked for more or fewer of them since.
            line.Quantity -= added;
            if (line.Quantity <= 0)
            {
                line.Quantity = 1;
                wishlist.Remove(line);
            }
        });
    }

    /// <summary>Gets how many of an item the player has: the larger of what they typed and what EstateKeeper has seen.</summary>
    /// <param name="item">The wishlist item.</param>
    /// <param name="owned">Owned totals from <see cref="FurnishingInventory.Totals"/>.</param>
    /// <returns>The count.</returns>
    public static int Have(WishlistItem item, IReadOnlyDictionary<uint, int> owned)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(owned);
        return Math.Max(item.Acquired, item.ItemId != 0 ? owned.GetValueOrDefault(item.ItemId) : 0);
    }

    /// <summary>Gets how many are still needed.</summary>
    /// <param name="item">The wishlist item.</param>
    /// <param name="owned">Owned totals.</param>
    /// <returns>The count still to get.</returns>
    public static int Left(WishlistItem item, IReadOnlyDictionary<uint, int> owned) => Math.Max(0, item.Quantity - Have(item, owned));

    /// <summary>Gets the extra pieces owned beyond what the item asks for (a duplicate warning), or 0.</summary>
    /// <param name="item">The wishlist item.</param>
    /// <param name="owned">Owned totals.</param>
    /// <param name="needless">Pieces of the need that take none of the item: furnishings already dyed, for a dye.</param>
    /// <returns>How many more are owned than needed.</returns>
    public static int Surplus(WishlistItem item, IReadOnlyDictionary<uint, int> owned, int needless = 0)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(owned);
        return item.ItemId == 0 ? 0 : Math.Max(0, owned.GetValueOrDefault(item.ItemId) - Math.Max(0, item.Quantity - needless));
    }

    /// <summary>Gets a project's progress.</summary>
    /// <param name="items">Its items.</param>
    /// <param name="owned">Owned totals.</param>
    /// <param name="cost">
    /// What an item still costs; the plugin passes the same figure goal budgets use. Defaults to the pieces left
    /// times <see cref="WishlistItem.EstimatedPrice"/>.
    /// </param>
    /// <returns>The progress.</returns>
    public static DecorProgress Progress(IEnumerable<WishlistItem> items, IReadOnlyDictionary<uint, int> owned, Func<WishlistItem, long>? cost = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        var list = items.ToList();
        var needed = list.Sum(i => Math.Max(0, i.Quantity));
        var have = list.Sum(i => Math.Min(Math.Max(0, i.Quantity), Have(i, owned)));
        var gil = cost is null ? list.Sum(i => Left(i, owned) * Math.Max(0, i.EstimatedPrice)) : list.Sum(cost);
        return new DecorProgress(list.Count, needed, have, gil);
    }

    /// <summary>Gets a project's progress from plan figures (Phase 2: owned pieces counted by the acquisition plan).</summary>
    /// <param name="items">Its items.</param>
    /// <param name="have">Pieces counted as owned for an item.</param>
    /// <param name="cost">What an item still costs.</param>
    /// <returns>The progress.</returns>
    public static DecorProgress Progress(IEnumerable<WishlistItem> items, Func<WishlistItem, int> have, Func<WishlistItem, long> cost)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(have);
        ArgumentNullException.ThrowIfNull(cost);
        var list = items.ToList();
        var needed = list.Sum(i => Math.Max(0, i.Quantity));
        var owned = list.Sum(i => Math.Min(Math.Max(0, i.Quantity), have(i)));
        return new DecorProgress(list.Count, needed, owned, list.Sum(cost));
    }

    /// <summary>
    /// Keeps every project item's housing goal the same as its project's, so goal budgets count exactly the items of
    /// the projects linked to them: linking, moving to another goal and unlinking (no goal) all reach the items.
    /// When <paramref name="goalIds"/> is given, a project linked to a goal that no longer exists is unlinked first.
    /// Returns true when anything changed.
    /// </summary>
    /// <param name="projects">Every project.</param>
    /// <param name="wishlist">The whole wishlist.</param>
    /// <param name="goalIds">Every housing goal that exists, or null to leave project links alone.</param>
    /// <returns>True when a project's or an item's goal changed.</returns>
    public static bool SyncGoals(IEnumerable<DecorProject> projects, IEnumerable<WishlistItem> wishlist, IEnumerable<Guid>? goalIds = null)
    {
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(wishlist);
        var list = projects.ToList();
        var changed = false;
        if (goalIds is not null)
        {
            var existing = goalIds.ToHashSet();
            foreach (var project in list.Where(p => p.GoalId is { } id && !existing.Contains(id)))
            {
                project.GoalId = null;
                changed = true;
            }
        }

        var goals = list.ToDictionary(p => p.Id, p => p.GoalId);
        foreach (var item in wishlist)
        {
            if (item.ProjectId is { } id && goals.TryGetValue(id, out var goal) && item.GoalId != goal)
            {
                item.GoalId = goal;
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>
    /// Deletes a project. Its items are removed with it, or kept in the Unsorted wishlist, where they keep the housing
    /// goal the project counted towards (none if it had none).
    /// </summary>
    /// <param name="projects">Every project.</param>
    /// <param name="wishlist">The whole wishlist.</param>
    /// <param name="project">The project to delete.</param>
    /// <param name="keepItems">Whether to keep its items.</param>
    public static void Delete(List<DecorProject> projects, List<WishlistItem> wishlist, List<DecorReservation> reservations, DecorProject project, bool keepItems)
    {
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(wishlist);
        ArgumentNullException.ThrowIfNull(reservations);
        ArgumentNullException.ThrowIfNull(project);

        // What it kept for itself is free for the other projects again, wherever its furnishings go.
        reservations.RemoveAll(r => r.ProjectId == project.Id);
        foreach (var item in wishlist.Where(w => w.ProjectId == project.Id).ToList())
        {
            if (keepItems)
            {
                (item.ProjectId, item.InLayout, item.ThisTrip) = (null, null, null);
                item.GoalId = project.GoalId;
            }
            else
            {
                wishlist.Remove(item);
            }
        }

        projects.Remove(project);
    }
}

/// <summary>Pieces of one furnishing a layout dyes one colour, and the dye item that colour takes.</summary>
public sealed class DyedPiece
{
    /// <summary>Gets or sets the furnishing's item id.</summary>
    public uint ItemId { get; set; }

    /// <summary>Gets or sets the game's dye colour (Stain row).</summary>
    public uint Stain { get; set; }

    /// <summary>Gets or sets the dye item the colour takes, such as a spectrum dye.</summary>
    public uint DyeItemId { get; set; }

    /// <summary>Gets or sets how many pieces use the colour.</summary>
    public int Count { get; set; }
}
