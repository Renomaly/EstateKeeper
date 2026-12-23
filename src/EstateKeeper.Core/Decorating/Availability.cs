namespace EstateKeeper.Core.Decorating;

/// <summary>Where owned pieces of a project item are, and whether they count (plan: Ownership and availability).</summary>
public enum OwnershipState
{
    /// <summary>Placed in this project's house.</summary>
    PlacedHere,

    /// <summary>In the current character's bags or saddlebag.</summary>
    AvailableNow,

    /// <summary>With the current character's retainers, or in a storeroom.</summary>
    NeedsRetrieval,

    /// <summary>Placed in another house the player owns.</summary>
    PlacedElsewhere,

    /// <summary>With another character.</summary>
    OtherCharacter,

    /// <summary>Held back for another project.</summary>
    Reserved,

    /// <summary>Not owned: what the plan buys.</summary>
    Missing,
}

/// <summary>Pieces of an item held back for one project (shared by default when there is none).</summary>
public sealed class DecorReservation
{
    /// <summary>Gets or sets the project.</summary>
    public Guid ProjectId { get; set; }

    /// <summary>Gets or sets the item.</summary>
    public uint ItemId { get; set; }

    /// <summary>Gets or sets how many pieces.</summary>
    public int Count { get; set; }
}

/// <summary>Which owned pieces reduce what a plan buys (Renomaly's decisions, 2026-12-13).</summary>
public sealed class AvailabilityOptions
{
    /// <summary>Gets or sets whether retainer and storeroom pieces count. Default yes, listed as "Needs retrieval".</summary>
    public bool RetrievalCounts { get; set; } = true;

    /// <summary>Gets or sets whether pieces placed in another of the player's houses count. Default no.</summary>
    public bool PlacedElsewhereCounts { get; set; }

    /// <summary>Gets or sets whether other characters' pieces count. Default no.</summary>
    public bool OtherCharactersCount { get; set; }
}

/// <summary>What the player has of one project item, and what is missing.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="Required">Pieces the project needs.</param>
/// <param name="Counts">Pieces per state (owned states hold everything seen, counted or not).</param>
/// <param name="Counted">Owned pieces that count toward the need, at most the need.</param>
/// <param name="InFlight">Pieces bought or being bought on the active run.</param>
/// <param name="Places">Where the owned pieces are, with each place's last-seen time.</param>
public sealed record ItemAvailability(uint ItemId, int Required, IReadOnlyDictionary<OwnershipState, int> Counts, int Counted, int InFlight, IReadOnlyList<(StockLocation Location, OwnershipState State)> Places)
{
    /// <summary>Gets the pieces still to get: what the plan buys.</summary>
    public int Missing => Math.Max(0, Required - Counted - InFlight);

    /// <summary>Gets how many of the counted pieces need fetching from a retainer or storeroom first.</summary>
    public int ToRetrieve { get; init; }

    /// <summary>
    /// Gets how many of the counted pieces are furnishings already the design's colour, which need no dye. Only a dye
    /// line has any; the rest of <see cref="Counted"/> are dyes.
    /// </summary>
    public int AlreadyDyed { get; init; }

    /// <summary>Gets how many held pieces the line uses up, so other lines of the item can't count them.</summary>
    public int SetAside => Counted - AlreadyDyed;

    /// <summary>
    /// Counts at least as many held pieces as the player said they own, up to what the line needs.
    /// </summary>
    /// <param name="acquired">What the player typed.</param>
    /// <returns>The availability.</returns>
    public ItemAvailability AtLeast(int acquired)
    {
        var marked = Math.Min(Math.Max(0, Required - AlreadyDyed), Math.Max(0, acquired));
        return marked > SetAside ? this with { Counted = AlreadyDyed + marked, ToRetrieve = Math.Min(ToRetrieve, marked) } : this;
    }
}

/// <summary>Works out <see cref="ItemAvailability"/> from remembered places, reservations and options.</summary>
public static class Availability
{
    private static readonly OwnershipState[] CountOrder =
        [OwnershipState.PlacedHere, OwnershipState.AvailableNow, OwnershipState.NeedsRetrieval, OwnershipState.PlacedElsewhere, OwnershipState.OtherCharacter];

    /// <summary>Gets the state of the pieces in one place.</summary>
    /// <param name="stock">The place.</param>
    /// <param name="currentCharacter">The logged-in character.</param>
    /// <param name="projectEstate">The project's house, or null.</param>
    /// <returns>The state.</returns>
    public static OwnershipState StateOf(FurnishingStock stock, ulong currentCharacter, Guid? projectEstate)
    {
        ArgumentNullException.ThrowIfNull(stock);
        return stock.Place switch
        {
            StockPlace.PlacedIndoors or StockPlace.PlacedOutdoors =>
                projectEstate is { } here && stock.EstateId == here ? OwnershipState.PlacedHere : OwnershipState.PlacedElsewhere,
            StockPlace.Storeroom => OwnershipState.NeedsRetrieval,
            StockPlace.Bags => stock.CharacterId == currentCharacter ? OwnershipState.AvailableNow : OwnershipState.OtherCharacter,
            StockPlace.Retainer => stock.CharacterId == currentCharacter ? OwnershipState.NeedsRetrieval : OwnershipState.OtherCharacter,
            _ => OwnershipState.OtherCharacter,
        };
    }

    /// <summary>
    /// Counts one item for a project. Pieces count in the order placed here, in bags, needs retrieval, placed
    /// elsewhere, other characters, each only when its option allows. Other projects' reservations come off the
    /// pieces that would count, so two projects never both count the same reserved piece.
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <param name="required">Pieces the project needs.</param>
    /// <param name="stocks">Remembered places.</param>
    /// <param name="currentCharacter">The logged-in character.</param>
    /// <param name="projectId">The project, or null for the unsorted wishlist.</param>
    /// <param name="projectEstate">The project's house, or null.</param>
    /// <param name="reservations">Every reservation.</param>
    /// <param name="options">Which states count.</param>
    /// <param name="inFlight">Pieces bought or being bought on the active run.</param>
    /// <returns>The availability.</returns>
    public static ItemAvailability For(
        uint itemId,
        int required,
        IEnumerable<FurnishingStock> stocks,
        ulong currentCharacter,
        Guid? projectId,
        Guid? projectEstate,
        IEnumerable<DecorReservation> reservations,
        AvailabilityOptions options,
        int inFlight = 0)
    {
        ArgumentNullException.ThrowIfNull(stocks);
        ArgumentNullException.ThrowIfNull(reservations);
        ArgumentNullException.ThrowIfNull(options);
        var counts = Enum.GetValues<OwnershipState>().ToDictionary(s => s, _ => 0);
        var places = new List<(StockLocation, OwnershipState)>();
        foreach (var stock in stocks)
        {
            if (!stock.Items.TryGetValue(itemId, out var count) || count <= 0)
            {
                continue;
            }

            var state = StateOf(stock, currentCharacter, projectEstate);
            counts[state] += count;
            places.Add((new StockLocation(stock, count), state));
        }

        var reservedElsewhere = reservations.Where(r => r.ItemId == itemId && r.ProjectId != projectId).Sum(r => Math.Max(0, r.Count));
        var need = Math.Max(0, required);
        var counted = 0;
        var retrieve = 0;
        var heldBack = 0;

        // Reserved pieces come off the least handy counting states first, so the project keeps what is closest.
        var countable = CountOrder.Where(s => Counts(s, options)).ToList();
        var pool = countable.ToDictionary(s => s, s => counts[s]);
        var toHold = reservedElsewhere;
        foreach (var state in Enumerable.Reverse(countable))
        {
            var take = Math.Min(toHold, pool[state]);
            pool[state] -= take;
            toHold -= take;
            heldBack += take;
        }

        foreach (var state in countable)
        {
            var take = Math.Min(need - counted, pool[state]);
            counted += take;
            if (state == OwnershipState.NeedsRetrieval)
            {
                retrieve += take;
            }
        }

        counts[OwnershipState.Reserved] = heldBack;
        var result = new ItemAvailability(itemId, need, counts, counted, Math.Max(0, inFlight), places) { ToRetrieve = retrieve };
        counts[OwnershipState.Missing] = result.Missing;
        return result;
    }

    /// <summary>
    /// Counts a dye line: pieces already the design's colour come off the need first, and only the rest takes dyes. The
    /// other way round, a finished house set aside (and asked to retrieve) dyes it had no use for (DalamudQA on PR 79,
    /// 2026-12-22).
    /// </summary>
    /// <param name="required">Pieces the design dyes with it.</param>
    /// <param name="alreadyDyed">How many of those are owned in the right colour.</param>
    /// <param name="dyes">Counts the held dyes for a need.</param>
    /// <returns>The availability for the whole line.</returns>
    public static ItemAvailability ForDye(int required, int alreadyDyed, Func<int, ItemAvailability> dyes)
    {
        ArgumentNullException.ThrowIfNull(dyes);
        var need = Math.Max(0, required);
        var dyed = Math.Clamp(alreadyDyed, 0, need);
        var rest = dyes(need - dyed);
        return dyed == 0 ? rest : rest with { Required = need, Counted = rest.Counted + dyed, AlreadyDyed = dyed };
    }

    /// <summary>Gets how many pieces count from what EstateKeeper has seen, without what the player typed in.</summary>
    /// <param name="have">What the player has.</param>
    /// <param name="options">Which states count.</param>
    /// <returns>The pieces, at most what the line needs.</returns>
    public static int Seen(ItemAvailability have, AvailabilityOptions options)
    {
        ArgumentNullException.ThrowIfNull(have);
        var held = CountOrder.Where(s => Counts(s, options)).Sum(s => have.Counts.GetValueOrDefault(s)) - have.Counts.GetValueOrDefault(OwnershipState.Reserved);
        return have.AlreadyDyed + Math.Clamp(held, 0, Math.Max(0, have.Required - have.AlreadyDyed));
    }

    /// <summary>Gets whether pieces in a state count toward the project.</summary>
    /// <param name="state">The state.</param>
    /// <param name="options">The options.</param>
    /// <returns>True when they count.</returns>
    public static bool Counts(OwnershipState state, AvailabilityOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return state switch
        {
            OwnershipState.PlacedHere or OwnershipState.AvailableNow => true,
            OwnershipState.NeedsRetrieval => options.RetrievalCounts,
            OwnershipState.PlacedElsewhere => options.PlacedElsewhereCounts,
            OwnershipState.OtherCharacter => options.OtherCharactersCount,
            _ => false,
        };
    }
}
