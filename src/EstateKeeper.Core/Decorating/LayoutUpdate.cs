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
/// items are added, and items no longer in the file are removed with their choices and reservations, unless the player keeps
/// them. What the player added to the project or changed in it stays (DalamudQA on PR 126, 2026-12-24).
/// </summary>
public sealed class LayoutUpdate
{
    private readonly IReadOnlyList<LayoutLine> file;

    private LayoutUpdate(IReadOnlyList<LayoutLine> file) => this.file = file;

    /// <summary>Gets items in the file but not the project.</summary>
    public IReadOnlyList<LayoutLine> Added { get; private init; } = [];

    /// <summary>Gets items of the project whose amount changes.</summary>
    public IReadOnlyList<LayoutChange> Changed { get; private init; } = [];

    /// <summary>Gets items in the project but no longer in the file (To is 0).</summary>
    public IReadOnlyList<LayoutChange> Removed { get; private init; } = [];

    /// <summary>Gets the items of <see cref="Removed"/> that stay after all, because the player wants to keep them.</summary>
    public ISet<uint> Kept { get; } = new HashSet<uint>();

    /// <summary>Gets what the player added to the project and the file doesn't have. It stays as it is.</summary>
    public IReadOnlyList<LayoutChange> Own { get; private init; } = [];

    /// <summary>
    /// Gets a value indicating whether the project knows what came from its file. Without that, <see cref="Removed"/> can hold
    /// what the player added; projects from before it was kept learn it with their next update.
    /// </summary>
    public bool KnowsOwn { get; private init; }

    /// <summary>Gets the distinct items the file uses.</summary>
    public int FileItems => file.Count;

    /// <summary>Gets the pieces the file uses.</summary>
    public int FilePieces => file.Sum(l => l.Count);

    /// <summary>Gets the distinct items the file had when it was last read, or those of the project where that isn't known.</summary>
    public int ItemsBefore { get; private init; }

    /// <summary>Gets the pieces the file had when it was last read, or those of the project where that isn't known.</summary>
    public int PiecesBefore { get; private init; }

    /// <summary>Gets a value indicating whether there is nothing in the file to change the project for.</summary>
    public bool NoChanges => Added.Count == 0 && Changed.Count == 0 && Removed.Count == 0;

    /// <summary>Gets a value indicating whether the project has just what the file has.</summary>
    public bool Matches { get; private init; }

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
            .GroupBy(w => (w.ItemId, Id: w.ItemId == 0 ? w.Id : default))
            .Select(g => (g.Key.ItemId, g.First().Name, Quantity: g.Sum(w => w.Quantity), Known: g.Any(w => w.InLayout is not null), InLayout: g.Sum(w => w.InLayout ?? 0)))
            .ToList();
        var knows = current.Exists(c => c.Known);
        var changed = new List<LayoutChange>();
        foreach (var w in wanted)
        {
            if (current.Find(c => c.ItemId == w.ItemId) is { ItemId: not 0 } c && (knows ? Merge(c.Quantity, c.InLayout, w.Count) : w.Count) is var to && to != c.Quantity)
            {
                changed.Add(new LayoutChange(w.ItemId, c.Name.Length > 0 ? c.Name : w.Name, c.Quantity, to));
            }
        }

        // A line without an item was typed in: no file brings one.
        var (removed, own) = (new List<LayoutChange>(), new List<LayoutChange>());
        foreach (var c in current.Where(c => c.ItemId == 0 || !wanted.Exists(w => w.ItemId == c.ItemId)))
        {
            var to = c.ItemId == 0 ? c.Quantity : knows ? Merge(c.Quantity, c.InLayout, 0) : 0;
            (to == 0 ? removed : to == c.Quantity ? own : changed).Add(new LayoutChange(c.ItemId, c.Name, c.Quantity, to));
        }

        return new LayoutUpdate(wanted)
        {
            Added = [.. wanted.Where(w => !current.Exists(c => c.ItemId == w.ItemId))],
            Changed = changed,
            Removed = removed,
            Own = own,
            KnowsOwn = knows,
            ItemsBefore = knows ? current.Count(c => c.InLayout > 0) : current.Count,
            PiecesBefore = current.Sum(c => knows ? c.InLayout : c.Quantity),
            Matches = wanted.Count == current.Count && wanted.TrueForAll(w => current.Exists(c => c.ItemId == w.ItemId && c.Quantity == w.Count)),
        };
    }

    /// <summary>
    /// Gets how many of an item the project asks for after an update. What the player asked for on top of the design stays, and
    /// so does what they left out of it; an amount they never touched follows the file.
    /// </summary>
    /// <param name="now">Pieces the project asks for.</param>
    /// <param name="before">Pieces the file had when it was last read.</param>
    /// <param name="after">Pieces it has now.</param>
    /// <returns>The pieces.</returns>
    private static int Merge(int now, int before, int after) =>
        now == before ? after
        : now > before ? Math.Max(after, now - Math.Max(0, before - after))
        : after > before ? now + (after - before)
        : Math.Min(now, after);

    /// <summary>Makes the project match the file, and notes what came from it.</summary>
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

        var gone = Removed.Select(r => r.ItemId).Where(i => !Kept.Contains(i)).ToHashSet();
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

        var inFile = file.ToDictionary(l => l.ItemId, l => l.Count);
        foreach (var line in wishlist.Where(w => w.ProjectId == project.Id))
        {
            // On an item's first line only: a project can have several.
            line.InLayout = inFile.Remove(line.ItemId, out var count) ? count : null;
        }
    }
}
