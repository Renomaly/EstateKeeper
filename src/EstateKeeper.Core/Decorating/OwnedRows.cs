using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Decorating;

/// <summary>Which of the player's furnishings "Everything you own" shows: those in one kind of place, or those to look at again.</summary>
public enum OwnedView
{
    /// <summary>All of them.</summary>
    Everywhere,

    /// <summary>What the player's characters carry, in their saddlebags too.</summary>
    Bags,

    /// <summary>What retainers keep.</summary>
    Retainers,

    /// <summary>What's in the storerooms of homes.</summary>
    Storerooms,

    /// <summary>What stands in homes and their yards.</summary>
    Placed,

    /// <summary>What may not be where it was: with a retainer nobody has opened lately, or from a purchase that wasn't confirmed.</summary>
    NotSeenLately,

    /// <summary>What a project keeps for itself.</summary>
    Reserved,
}

/// <summary>What the player's furnishings can be sorted by.</summary>
public enum OwnedSort
{
    /// <summary>The furnishing's name.</summary>
    Name,

    /// <summary>How many there are.</summary>
    Count,

    /// <summary>Where they are.</summary>
    Where,

    /// <summary>How many of them projects keep.</summary>
    Reserved,

    /// <summary>When they were last seen.</summary>
    Seen,
}

/// <summary>What the player looks for among their furnishings.</summary>
/// <param name="Search">Words that have to be in the name.</param>
/// <param name="Kind">The kind of furnishing, or null for all.</param>
/// <param name="Character">The character whose bags, retainers and homes count, or 0 for everyone's.</param>
public readonly record struct OwnedFilter(string? Search = null, string? Kind = null, ulong Character = 0);

/// <summary>A furnishing the player owns.</summary>
/// <param name="ItemId">The furnishing.</param>
/// <param name="Name">Its name.</param>
/// <param name="Icon">Its picture.</param>
/// <param name="Kind">What kind it is.</param>
/// <param name="Places">Where they are, the most first.</param>
public sealed record OwnedRow(uint ItemId, string Name, uint Icon, string Kind, IReadOnlyList<OwnedPlace> Places)
{
    /// <summary>Gets how many there are.</summary>
    public int Count => Places.Sum(p => p.Location.Count);

    /// <summary>Gets how many of those may be gone: they're with a retainer nobody has opened lately.</summary>
    public int Unsure => Places.Where(p => !p.Sure).Sum(p => p.Location.Count);

    /// <summary>Gets how many more a shopping run may have bought. It stopped before the purchase was confirmed, so they aren't counted.</summary>
    public int InDoubt { get; init; }

    /// <summary>Gets how many every project and wish needs together.</summary>
    public int Needed { get; init; }

    /// <summary>Gets the projects that keep some, the one with the most first. An empty id is the furnishings that are in none.</summary>
    public IReadOnlyList<(Guid ProjectId, int Pieces)> Holders { get; init; } = [];

    /// <summary>Gets how many of them projects keep.</summary>
    public int Reserved => Holders.Sum(h => h.Pieces);

    /// <summary>Gets how many more there are than the projects that use them need. Nothing is spare that no project uses.</summary>
    public int Spare => Needed > 0 ? Math.Max(0, Count - Needed) : 0;

    /// <summary>
    /// Gets when they were last seen: at the place that may be out of date, or else at the one that wasn't seen for longest.
    /// Null when none were seen at all.
    /// </summary>
    public DateTimeOffset? Seen => (Unsure > 0 ? Places.Where(p => !p.Sure) : Places).Select(p => (DateTimeOffset?)p.Location.Stock.SeenAt).Min();

    /// <summary>Says where they are in a few words, such as "Bags 3, not sure 2".</summary>
    /// <param name="character">The logged-in character, whose bags are just "bags".</param>
    /// <returns>The words.</returns>
    public string Where(ulong character)
    {
        var places = FurnishingInventory.Brief([.. Places.Select(p => p.Location)], character);
        return InDoubt <= 0 ? places : places.Length == 0 ? $"Not sure {InDoubt}" : $"{places}, not sure {InDoubt}";
    }

    /// <summary>Gets how many pieces a view has of it.</summary>
    /// <param name="view">The view.</param>
    /// <returns>The pieces.</returns>
    public int In(OwnedView view) => view switch
    {
        OwnedView.Everywhere => Count,
        OwnedView.NotSeenLately => Unsure + InDoubt,
        OwnedView.Reserved => Reserved,
        _ => Places.Where(p => OwnedRows.Holds(view, p)).Sum(p => p.Location.Count),
    };
}

/// <summary>
/// Everything the player owns, a row for each furnishing (approved with the Homes mock-ups, 2026-12-23): how many, where, for
/// which project, and when they were last seen.
/// </summary>
public static class OwnedRows
{
    // No project has this id, and the furnishings that are in none have another, so every reservation is someone else's.
    private static readonly Guid Nobody = Guid.AllBitsSet;

    /// <summary>Gets the views that are kinds of places, the first with all of them.</summary>
    public static IReadOnlyList<OwnedView> Places { get; } = [OwnedView.Everywhere, OwnedView.Bags, OwnedView.Retainers, OwnedView.Storerooms, OwnedView.Placed];

    /// <summary>Gets the views with what the player should look at.</summary>
    public static IReadOnlyList<OwnedView> Review { get; } = [OwnedView.NotSeenLately, OwnedView.Reserved];

    /// <summary>Gets a row for each furnishing in the places EstateKeeper remembers.</summary>
    /// <param name="stocks">The places.</param>
    /// <param name="find">Gets a furnishing's name, picture and kind, or null when it isn't one.</param>
    /// <param name="character">The logged-in character.</param>
    /// <param name="sureSince">Since when a retainer must have been opened for the pieces there to be sure.</param>
    /// <param name="wishlist">What every project and wish needs.</param>
    /// <param name="reservations">What projects keep.</param>
    /// <param name="doubted">Purchases that weren't confirmed.</param>
    /// <returns>The rows, in no order.</returns>
    public static List<OwnedRow> Of(
        IEnumerable<FurnishingStock> stocks,
        Func<uint, (string Name, uint Icon, string Kind)?> find,
        ulong character,
        DateTimeOffset sureSince,
        IEnumerable<WishlistItem> wishlist,
        IEnumerable<DecorReservation> reservations,
        IEnumerable<LedgerEntry> doubted)
    {
        ArgumentNullException.ThrowIfNull(stocks);
        ArgumentNullException.ThrowIfNull(find);
        ArgumentNullException.ThrowIfNull(wishlist);
        var places = new Dictionary<uint, List<OwnedPlace>>();
        foreach (var stock in stocks)
        {
            var state = Availability.StateOf(stock, character, null);
            foreach (var (item, count) in stock.Items.Where(i => i.Value > 0))
            {
                PlacesOf(item).Add(new OwnedPlace(new StockLocation(stock, count), state) { Sure = Availability.IsSure(stock, item, sureSince) });
            }
        }

        var needed = wishlist.GroupBy(w => w.ItemId).ToDictionary(g => g.Key, g => g.Sum(w => w.Quantity));
        var kept = reservations.ToLookup(r => r.ItemId);
        var inDoubt = doubted.GroupBy(e => e.ItemId).ToDictionary(g => g.Key, g => g.Sum(e => e.Quantity));
        foreach (var item in inDoubt.Keys)
        {
            PlacesOf(item);
        }

        List<OwnedRow> rows = [];
        foreach (var (item, where) in places)
        {
            if (find(item) is { } known)
            {
                rows.Add(new OwnedRow(item, known.Name, known.Icon, known.Kind, [.. where.OrderByDescending(p => p.Location.Count).ThenBy(p => p.Location.Stock.Label, StringComparer.OrdinalIgnoreCase)])
                {
                    InDoubt = inDoubt.GetValueOrDefault(item),
                    Needed = needed.GetValueOrDefault(item),
                    Holders = Reservations.Holders(kept[item], Nobody, item, where.Sum(p => p.Location.Count)),
                });
            }
        }

        return rows;

        List<OwnedPlace> PlacesOf(uint item) => places.TryGetValue(item, out var some) ? some : places[item] = [];
    }

    /// <summary>Gets the furnishings that match what the player looks for, each with only that character's places.</summary>
    /// <param name="all">Every furnishing.</param>
    /// <param name="filter">What to look for.</param>
    /// <param name="homes">Every home, to tell whose the ones with furnishings are.</param>
    /// <returns>The rows, in the same order.</returns>
    public static List<OwnedRow> Found(IEnumerable<OwnedRow> all, OwnedFilter filter, IReadOnlyCollection<Estate> homes)
    {
        ArgumentNullException.ThrowIfNull(all);
        var words = (filter.Search ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var rows = all.Where(r => (filter.Kind is null || r.Kind == filter.Kind) && Array.TrueForAll(words, w => r.Name.Contains(w, StringComparison.OrdinalIgnoreCase)));
        if (filter.Character != 0)
        {
            // Nobody knows which character a purchase that wasn't confirmed is with.
            rows = rows.Select(r => r with { Places = [.. r.Places.Where(p => IsOf(p.Location.Stock, filter.Character, homes))], InDoubt = 0 });
        }

        return [.. rows.Where(r => r.Count > 0 || r.InDoubt > 0)];
    }

    /// <summary>Gets a view's rows, sorted. A row there has only the places that belong to the view.</summary>
    /// <param name="found">The furnishings the player looks for.</param>
    /// <param name="view">The view.</param>
    /// <param name="by">What to sort them by. Equal ones go by name.</param>
    /// <param name="down">Whether the largest comes first.</param>
    /// <param name="character">The logged-in character.</param>
    /// <returns>The rows.</returns>
    public static List<OwnedRow> Shown(IEnumerable<OwnedRow> found, OwnedView view, OwnedSort by, bool down, ulong character)
    {
        ArgumentNullException.ThrowIfNull(found);
        var rows = found.Where(r => r.In(view) > 0);
        if (view is not (OwnedView.Everywhere or OwnedView.Reserved))
        {
            rows = rows.Select(r => r with { Places = [.. r.Places.Where(p => Holds(view, p))], InDoubt = view == OwnedView.NotSeenLately ? r.InDoubt : 0 });
        }

        // One that nobody has seen yet comes before what wasn't seen for longest.
        var byName = rows.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase);
        return by switch
        {
            OwnedSort.Name => down ? [.. byName.Reverse()] : [.. byName],
            OwnedSort.Where => Sorted(r => r.Where(character), StringComparer.OrdinalIgnoreCase),
            OwnedSort.Reserved => Sorted(r => r.Reserved),
            OwnedSort.Seen => Sorted(r => r.InDoubt > 0 ? DateTimeOffset.MinValue : r.Seen ?? DateTimeOffset.MinValue),
            _ => Sorted(r => Figure(r, view)),
        };

        List<OwnedRow> Sorted<T>(Func<OwnedRow, T> of, IComparer<T>? with = null) => down ? [.. byName.OrderByDescending(of, with)] : [.. byName.OrderBy(of, with)];
    }

    /// <summary>Gets the number a row shows in a view: what's owned there, or what the player should look at.</summary>
    /// <param name="row">The row.</param>
    /// <param name="view">The view.</param>
    /// <returns>The pieces.</returns>
    public static int Figure(OwnedRow row, OwnedView view)
    {
        ArgumentNullException.ThrowIfNull(row);
        return view == OwnedView.NotSeenLately ? row.In(view) : row.Count;
    }

    /// <summary>Gets whether a sort starts with the largest: counts do, and names and dates don't.</summary>
    /// <param name="by">The sort.</param>
    /// <returns>True for counts.</returns>
    public static bool StartsDown(OwnedSort by) => by is OwnedSort.Count or OwnedSort.Reserved;

    /// <summary>Gets a view's name.</summary>
    /// <param name="view">The view.</param>
    /// <returns>The name.</returns>
    public static string NameOf(OwnedView view) => view switch
    {
        OwnedView.Everywhere => "Everywhere",
        OwnedView.Bags => "In your bags",
        OwnedView.Retainers => "Retainers",
        OwnedView.Storerooms => "Storerooms",
        OwnedView.Placed => "Placed in homes",
        OwnedView.NotSeenLately => "Not seen lately",
        _ => "Reserved",
    };

    /// <summary>Gets whether a place is a character's: their bags, a retainer of theirs, or a home they own or belong to.</summary>
    /// <param name="stock">The place.</param>
    /// <param name="character">The character.</param>
    /// <param name="homes">Every home.</param>
    /// <returns>Whether it is.</returns>
    public static bool IsOf(FurnishingStock stock, ulong character, IEnumerable<Estate> homes)
    {
        ArgumentNullException.ThrowIfNull(stock);
        ArgumentNullException.ThrowIfNull(homes);
        return stock.EstateId is { } id
            ? homes.Any(h => h.Id == id && (h.OwnerCharacterId == character || h.Members.Contains(character)))
            : stock.CharacterId == character;
    }

    /// <summary>Gets whether a place belongs to a view.</summary>
    internal static bool Holds(OwnedView view, OwnedPlace place) => view switch
    {
        OwnedView.Bags => place.Location.Stock.Place == StockPlace.Bags,
        OwnedView.Retainers => place.Location.Stock.Place == StockPlace.Retainer,
        OwnedView.Storerooms => place.Location.Stock.Place == StockPlace.Storeroom,
        OwnedView.Placed => place.Location.Stock.Place is StockPlace.PlacedIndoors or StockPlace.PlacedOutdoors,
        OwnedView.NotSeenLately => !place.Sure,
        _ => true,
    };
}
