using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Decorating;

/// <summary>A furnishing as a layout file asks for it, already matched to an item.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="Name">Its name.</param>
/// <param name="Outdoor">Whether it goes outdoors.</param>
/// <param name="Count">Pieces the layout uses.</param>
public sealed record LayoutLine(uint ItemId, string Name, bool Outdoor, int Count);

/// <summary>An item whose amount differs between the project and the file.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="Name">Its name.</param>
/// <param name="From">Pieces the project asks for now.</param>
/// <param name="To">Pieces the file asks for.</param>
public sealed record LayoutChange(uint ItemId, string Name, int From, int To);

/// <summary>
/// What updating a Re:MakePlace project from its file would change (Renomaly approved
/// estatekeeper/update-from-file/update-from-file-concept.png, 2026-12-21). Items in both keep their line (and so
/// their price, quality and "owned by hand" count) and the project's per-item choices; only the amount changes. New
/// items are added, and items no longer in the file are removed with their choices and reservations.
/// </summary>
public sealed class LayoutUpdate
{
    private LayoutUpdate(IReadOnlyList<LayoutLine> added, IReadOnlyList<LayoutChange> changed, IReadOnlyList<LayoutChange> removed, int fileItems, int filePieces, int projectItems, int projectPieces)
    {
        Added = added;
        Changed = changed;
        Removed = removed;
        FileItems = fileItems;
        FilePieces = filePieces;
        ProjectItems = projectItems;
        ProjectPieces = projectPieces;
    }

    /// <summary>Gets items in the file but not the project.</summary>
    public IReadOnlyList<LayoutLine> Added { get; }

    /// <summary>Gets items in both, with a different amount.</summary>
    public IReadOnlyList<LayoutChange> Changed { get; }

    /// <summary>Gets items in the project but no longer in the file (To is 0).</summary>
    public IReadOnlyList<LayoutChange> Removed { get; }

    /// <summary>Gets the distinct items the file uses.</summary>
    public int FileItems { get; }

    /// <summary>Gets the pieces the file uses.</summary>
    public int FilePieces { get; }

    /// <summary>Gets the distinct items the project has now.</summary>
    public int ProjectItems { get; }

    /// <summary>Gets the pieces the project asks for now.</summary>
    public int ProjectPieces { get; }

    /// <summary>Gets a value indicating whether the file matches the project.</summary>
    public bool NoChanges => Added.Count == 0 && Changed.Count == 0 && Removed.Count == 0;

    /// <summary>Compares a project's lines with a file.</summary>
    /// <param name="wishlist">Every wishlist line.</param>
    /// <param name="projectId">The project.</param>
    /// <param name="file">The file's lines; the same item may appear more than once.</param>
    /// <returns>The differences.</returns>
    public static LayoutUpdate Compare(IEnumerable<WishlistItem> wishlist, Guid projectId, IEnumerable<LayoutLine> file)
    {
        ArgumentNullException.ThrowIfNull(wishlist);
        ArgumentNullException.ThrowIfNull(file);
        var wanted = new List<LayoutLine>();
        foreach (var line in file.Where(l => l.ItemId != 0 && l.Count > 0))
        {
            var at = wanted.FindIndex(w => w.ItemId == line.ItemId);
            if (at >= 0)
            {
                wanted[at] = wanted[at] with { Count = wanted[at].Count + line.Count };
            }
            else
            {
                wanted.Add(line);
            }
        }

        var current = wishlist.Where(w => w.ProjectId == projectId)
            .GroupBy(w => w.ItemId)
            .Select(g => (ItemId: g.Key, g.First().Name, Quantity: g.Sum(w => w.Quantity)))
            .ToList();
        var added = wanted.Where(w => current.All(c => c.ItemId != w.ItemId)).ToList();
        var changed = new List<LayoutChange>();
        foreach (var w in wanted)
        {
            if (current.FirstOrDefault(c => c.ItemId == w.ItemId) is { ItemId: not 0 } c && c.Quantity != w.Count)
            {
                changed.Add(new LayoutChange(w.ItemId, c.Name.Length > 0 ? c.Name : w.Name, c.Quantity, w.Count));
            }
        }

        var removed = current.Where(c => wanted.All(w => w.ItemId != c.ItemId))
            .Select(c => new LayoutChange(c.ItemId, c.Name, c.Quantity, 0))
            .ToList();
        return new LayoutUpdate(added, changed, removed, wanted.Count, wanted.Sum(w => w.Count), current.Count, current.Sum(c => c.Quantity));
    }

    /// <summary>Makes the project match the file.</summary>
    /// <param name="wishlist">Every wishlist line, changed in place.</param>
    /// <param name="project">The project, whose choices for removed items are dropped.</param>
    /// <param name="reservations">Every reservation; the project's for removed items are dropped.</param>
    public void Apply(List<WishlistItem> wishlist, DecorProject project, List<DecorReservation> reservations)
    {
        ArgumentNullException.ThrowIfNull(wishlist);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(reservations);
        foreach (var change in Changed)
        {
            // Lines of one item fold into the first, which keeps its price and quality.
            var lines = wishlist.Where(w => w.ProjectId == project.Id && w.ItemId == change.ItemId).ToList();
            lines[0].Quantity = change.To;
            lines[0].Acquired = Math.Min(lines.Sum(l => l.Acquired), change.To);
            foreach (var extra in lines.Skip(1))
            {
                wishlist.Remove(extra);
            }

            foreach (var reservation in reservations.Where(r => r.ProjectId == project.Id && r.ItemId == change.ItemId))
            {
                reservation.Count = Math.Min(reservation.Count, change.To);
            }
        }

        var gone = Removed.Select(r => r.ItemId).ToHashSet();
        wishlist.RemoveAll(w => w.ProjectId == project.Id && gone.Contains(w.ItemId));
        project.Overrides.RemoveAll(o => gone.Contains(o.ItemId));
        reservations.RemoveAll(r => r.ProjectId == project.Id && gone.Contains(r.ItemId));

        foreach (var line in Added)
        {
            wishlist.Add(new WishlistItem
            {
                ItemId = line.ItemId,
                Name = line.Name,
                Outdoor = line.Outdoor,
                Quantity = line.Count,
                ProjectId = project.Id,
                GoalId = project.GoalId,
            });
        }
    }
}
