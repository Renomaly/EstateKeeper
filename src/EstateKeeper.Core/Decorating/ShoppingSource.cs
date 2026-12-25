using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Decorating;

/// <summary>What a Shopping tab source is.</summary>
public enum ShoppingSourceKind
{
    /// <summary>A Decorate project, read live from Decorate.</summary>
    Project,

    /// <summary>The unsorted wishlist: Decorate items in no project.</summary>
    Unsorted,

    /// <summary>A list made on the Shopping tab.</summary>
    List,
}

/// <summary>
/// One thing the Shopping tab can shop for: a Decorate project, the unsorted wishlist or a shopping list. It names its
/// items by reference, so nothing is copied out of Decorate (Decorate and Shopping restructure, Renomaly 2026-12-18:
/// "Decorate tells me what I need. Shopping helps me get it.").
/// </summary>
/// <param name="Kind">What it is.</param>
/// <param name="Id">The project or list id; <see cref="Guid.Empty"/> for the unsorted wishlist.</param>
public readonly record struct ShoppingSource(ShoppingSourceKind Kind, Guid Id)
{
    /// <summary>Gets the unsorted wishlist.</summary>
    public static ShoppingSource Unsorted { get; } = new(ShoppingSourceKind.Unsorted, Guid.Empty);

    /// <summary>Gets the project id its items carry, or null for the unsorted wishlist.</summary>
    public Guid? ProjectId => Kind == ShoppingSourceKind.Unsorted ? null : Id;

    /// <summary>Gets a value indicating whether it comes from Decorate (a project or the unsorted wishlist).</summary>
    public bool FromDecorate => Kind != ShoppingSourceKind.List;

    /// <summary>Gets the source for a project or list, or the unsorted wishlist for null.</summary>
    /// <param name="project">The project or list, or null.</param>
    /// <returns>The source.</returns>
    public static ShoppingSource Of(DecorProject? project) =>
        project is null ? Unsorted : new(project.IsShoppingList ? ShoppingSourceKind.List : ShoppingSourceKind.Project, project.Id);
}

/// <summary>A source with what it is and its items, as read now.</summary>
/// <param name="Source">The source.</param>
/// <param name="Project">The project or list; null for the unsorted wishlist.</param>
/// <param name="Items">Its wishlist items (the same objects, not copies).</param>
public sealed record SourceItems(ShoppingSource Source, DecorProject? Project, List<WishlistItem> Items)
{
    /// <summary>Gets the name shown for it.</summary>
    public string Name => Project?.Name ?? "Unsorted wishlist";
}

/// <summary>Finds the sources the Shopping tab shows and keeps its open source valid.</summary>
public static class ShoppingSources
{
    /// <summary>
    /// Gets the "From Decorate" sources: Decorate projects in their order, then the unsorted wishlist, that still have
    /// pieces missing. The open and ticked sources stay listed when they're done, so the page doesn't jump away and a
    /// ticked source can still be unticked.
    /// </summary>
    /// <param name="projects">Every project and list.</param>
    /// <param name="wishlist">The whole wishlist.</param>
    /// <param name="left">Pieces still missing of an item.</param>
    /// <param name="keep">The sources open or ticked in the Shopping tab, listed even when done.</param>
    /// <returns>The sources.</returns>
    public static List<SourceItems> FromDecorate(IReadOnlyCollection<DecorProject> projects, IReadOnlyCollection<WishlistItem> wishlist, Func<WishlistItem, int> left, IReadOnlyCollection<ShoppingSource> keep)
    {
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(wishlist);
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(keep);
        var sources = new List<SourceItems>();
        foreach (var project in projects.Where(p => !p.IsShoppingList))
        {
            var source = ShoppingSource.Of(project);
            var items = DecorProjects.ItemsOf(wishlist, project.Id, projects).ToList();
            if (keep.Contains(source) || items.Any(i => left(i) > 0))
            {
                sources.Add(new(source, project, items));
            }
        }

        var loose = DecorProjects.ItemsOf(wishlist, null, projects).ToList();
        if (keep.Contains(ShoppingSource.Unsorted) || loose.Any(i => left(i) > 0))
        {
            sources.Add(new(ShoppingSource.Unsorted, null, loose));
        }

        return sources;
    }

    /// <summary>Gets the Shopping tab's own lists, in their order.</summary>
    /// <param name="projects">Every project and list.</param>
    /// <param name="wishlist">The whole wishlist.</param>
    /// <returns>The lists with their items.</returns>
    public static List<SourceItems> Lists(IReadOnlyCollection<DecorProject> projects, IReadOnlyCollection<WishlistItem> wishlist)
    {
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(wishlist);
        return [.. projects.Where(p => p.IsShoppingList).Select(p => new SourceItems(ShoppingSource.Of(p), p, DecorProjects.ItemsOf(wishlist, p.Id, projects).ToList()))];
    }

    /// <summary>Gets the source a project id names now, or null when that project or list is gone.</summary>
    /// <param name="projectId">The project id; null for the unsorted wishlist.</param>
    /// <param name="projects">Every project and list.</param>
    /// <returns>The source, or null.</returns>
    public static ShoppingSource? Find(Guid? projectId, IEnumerable<DecorProject> projects)
    {
        ArgumentNullException.ThrowIfNull(projects);
        if (projectId is not { } id || id == Guid.Empty)
        {
            return ShoppingSource.Unsorted;
        }

        return projects.FirstOrDefault(p => p.Id == id) is { } project ? ShoppingSource.Of(project) : null;
    }

    /// <summary>
    /// Gets the source to open: the wanted one while it is still shown, else the first of your lists (as before the
    /// restructure), else the first Decorate source, else null.
    /// </summary>
    /// <param name="wanted">The source last open, if any.</param>
    /// <param name="fromDecorate">The From Decorate sources.</param>
    /// <param name="lists">Your lists.</param>
    /// <returns>The source to open, or null when there's nothing to show.</returns>
    public static ShoppingSource? Pick(ShoppingSource? wanted, IReadOnlyList<SourceItems> fromDecorate, IReadOnlyList<SourceItems> lists)
    {
        ArgumentNullException.ThrowIfNull(fromDecorate);
        ArgumentNullException.ThrowIfNull(lists);
        if (wanted is { } w && (lists.Any(l => l.Source == w) || fromDecorate.Any(s => s.Source == w)))
        {
            return w;
        }

        return lists.FirstOrDefault()?.Source ?? fromDecorate.FirstOrDefault()?.Source;
    }

    /// <summary>
    /// Gets the source that Shopping opens on by itself (Renomaly, 2026-12-24: "Add all 6 of these shortcuts"): the one
    /// last open, unless neither it nor what's ticked with it has anything left to buy while something else has.
    /// </summary>
    /// <param name="open">The source last open.</param>
    /// <param name="ticked">The sources ticked, the open one among them.</param>
    /// <param name="fromDecorate">The From Decorate sources.</param>
    /// <param name="lists">Your lists.</param>
    /// <param name="buys">Whether a source has something left to buy.</param>
    /// <returns>The source to open: the first of your lists, else the first Decorate source, with something to buy.</returns>
    public static ShoppingSource WithSomethingToBuy(ShoppingSource open, IReadOnlyCollection<ShoppingSource> ticked, IReadOnlyList<SourceItems> fromDecorate, IReadOnlyList<SourceItems> lists, Func<SourceItems, bool> buys)
    {
        ArgumentNullException.ThrowIfNull(ticked);
        ArgumentNullException.ThrowIfNull(fromDecorate);
        ArgumentNullException.ThrowIfNull(lists);
        ArgumentNullException.ThrowIfNull(buys);
        List<SourceItems> all = [.. lists, .. fromDecorate];
        return all.Exists(s => (s.Source == open || ticked.Contains(s.Source)) && buys(s)) ? open : all.Find(s => buys(s))?.Source ?? open;
    }

    /// <summary>Reads the source saved in the settings (last list id and the unsorted flag).</summary>
    /// <param name="lastList">The saved id.</param>
    /// <param name="lastUnsorted">Whether the unsorted wishlist was open.</param>
    /// <param name="projects">Every project and list.</param>
    /// <returns>The saved source, or null when it's gone or nothing was saved.</returns>
    public static ShoppingSource? Restore(Guid lastList, bool lastUnsorted, IEnumerable<DecorProject> projects)
    {
        ArgumentNullException.ThrowIfNull(projects);
        if (lastUnsorted)
        {
            return ShoppingSource.Unsorted;
        }

        return lastList == Guid.Empty ? null : Find(lastList, projects);
    }

    /// <summary>
    /// Gets the sources to reopen for a past run's Retry, Continue or Back to planner (restructure phase 5): the run's
    /// sources that still exist, in the run's order, the first one open and the rest ticked with it. A run whose first
    /// list was deleted reopens on the next one. Null when none of its sources is left.
    /// </summary>
    /// <param name="record">The run.</param>
    /// <param name="projects">Every project and list.</param>
    /// <returns>The source to open and the others to tick, or null.</returns>
    public static (ShoppingSource Open, IReadOnlyList<ShoppingSource> Extras)? Reopen(ShoppingRunRecord record, IReadOnlyCollection<DecorProject> projects)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(projects);
        var left = new List<ShoppingSource>();
        foreach (var id in ShoppingHistory.SourcesOf(record))
        {
            if (Find(id, projects) is { } source && !left.Contains(source))
            {
                left.Add(source);
            }
        }

        return left.Count == 0 ? null : (left[0], left.Skip(1).ToList());
    }
}
