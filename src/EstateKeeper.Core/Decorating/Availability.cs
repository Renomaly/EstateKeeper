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

/// <summary>
/// The five steps of a project (approved with the Homes mock-ups, 2026-12-23). Every piece it needs is at one of them, and
/// the player can open them in any order.
/// </summary>
public enum ProjectStep
{
    /// <summary>What EstateKeeper can't settle: pieces another project keeps, and pieces it can't count for sure.</summary>
    Review,

    /// <summary>What the player doesn't have.</summary>
    Acquire,

    /// <summary>What's with a retainer, in a storeroom, or wherever else the settings let pieces count.</summary>
    Retrieve,

    /// <summary>What's in the player's bags.</summary>
    Ready,

    /// <summary>What stands in the project's home.</summary>
    Placed,
}

/// <summary>A place that holds some of a furnishing, and what that means for a project.</summary>
/// <param name="Location">The place, and how many are there.</param>
/// <param name="State">What state the pieces there are in for the project.</param>
public readonly record struct OwnedPlace(StockLocation Location, OwnershipState State)
{
    /// <summary>Gets whether pieces there count for the project.</summary>
    public bool Counts { get; init; } = true;

    /// <summary>Gets whether they're there for sure. They may not be with a retainer nobody has called for two weeks.</summary>
    public bool Sure { get; init; } = true;

    /// <summary>Says where that is, such as "In your bags" or "With Mira".</summary>
    /// <param name="inFull">Whether to say that a retainer is one.</param>
    /// <returns>The words.</returns>
    public string Words(bool inFull = false)
    {
        var stock = Location.Stock;
        return stock.Place switch
        {
            _ when State == OwnershipState.PlacedHere => "Placed here",
            StockPlace.PlacedIndoors or StockPlace.PlacedOutdoors => $"Placed in {stock.Label}",
            StockPlace.Storeroom => $"In {stock.Label}'s storeroom",
            StockPlace.Bags => State == OwnershipState.AvailableNow ? "In your bags" : $"In {stock.Label}'s bags",
            _ => $"With {(inFull ? "retainer " : string.Empty)}{stock.Label}",
        };
    }
}

/// <summary>Pieces of an item held back for one project (shared by default when there is none).</summary>
public sealed class DecorReservation
{
    /// <summary>Gets or sets the project; an empty id is the furnishings that are in none.</summary>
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

    /// <summary>
    /// Gets or sets since when a retainer must have been opened for the pieces there to count for sure. Older ones wait for
    /// the player to say whether they're still there. Null trusts every place, however long ago it was seen.
    /// </summary>
    public DateTimeOffset? SureSince { get; set; }

    /// <summary>
    /// Gets or sets whether pieces another project keeps are simply missing here, because the player chose to get others
    /// for this project. Otherwise they wait for that choice.
    /// </summary>
    public bool GetsOwn { get; set; }
}

/// <summary>
/// The pieces of an item a line uses, by the place they're in. In a trip for several lists, the lists after it count what's
/// left there.
/// </summary>
/// <param name="Project">The line's project; an empty id is the furnishings that are in none.</param>
/// <param name="Pieces">How many it uses from each place, by <see cref="FurnishingStock.Key"/>.</param>
public readonly record struct UsedPieces(Guid Project, IReadOnlyDictionary<string, int> Pieces);

/// <summary>What the player has of one project item, and what is missing.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="Required">Pieces the project needs.</param>
/// <param name="Counts">Pieces per state (owned states hold everything seen, counted or not).</param>
/// <param name="Counted">Owned pieces that count toward the need, at most the need.</param>
/// <param name="InFlight">Pieces bought or being bought on the active run.</param>
/// <param name="Places">Where the owned pieces are, with each place's last-seen time.</param>
public sealed record ItemAvailability(uint ItemId, int Required, IReadOnlyDictionary<OwnershipState, int> Counts, int Counted, int InFlight, IReadOnlyList<OwnedPlace> Places)
{
    private static readonly IReadOnlyDictionary<string, int> Nowhere = new Dictionary<string, int>();

    /// <summary>
    /// Gets the pieces still to get: what the plan buys. Pieces the player has to decide about first aren't among them, so
    /// nothing is bought twice.
    /// </summary>
    public int Missing => Math.Max(0, Required - Counted - InFlight - ToReview);

    /// <summary>Gets the pieces the project would use, but another project keeps them.</summary>
    public int Reserved { get; init; }

    /// <summary>Gets the pieces it would use from a retainer nobody has called for a while.</summary>
    public int Unsure { get; init; }

    /// <summary>Gets the pieces a shopping run may have bought: it stopped before the purchase was confirmed.</summary>
    public int InDoubt { get; init; }

    /// <summary>Gets the pieces only the player can settle.</summary>
    public int ToReview => Reserved + Unsure + InDoubt;

    /// <summary>Gets whether every piece is there.</summary>
    public bool Complete => Counted >= Required;

    /// <summary>Gets how many of the counted pieces need fetching from a retainer or storeroom first.</summary>
    public int ToRetrieve { get; init; }

    /// <summary>Gets how many of the counted pieces stand in another home or are with another character. They count only when the settings say so.</summary>
    public int Elsewhere { get; init; }

    /// <summary>Gets how many of the counted pieces already stand in the project's home.</summary>
    public int Placed { get; init; }

    /// <summary>
    /// Gets how many of the counted pieces are furnishings already the design's colour, which need no dye. Only a dye
    /// line has any; the rest of <see cref="Counted"/> are dyes.
    /// </summary>
    public int AlreadyDyed { get; init; }

    /// <summary>Gets how many held pieces the line uses up: the counted ones that aren't furnishings of the design's colour.</summary>
    public int SetAside => Counted - AlreadyDyed;

    /// <summary>
    /// Gets how many pieces the line uses from each place, so other lines of the item can't count them. What the player
    /// typed without EstateKeeper having seen it is in no place.
    /// </summary>
    public IReadOnlyDictionary<string, int> Used { get; init; } = Nowhere;

    /// <summary>Gets which places the unsure pieces are in.</summary>
    public IReadOnlyDictionary<string, int> UnsureIn { get; init; } = Nowhere;

    /// <summary>Gets how many of the counted pieces EstateKeeper hasn't seen: the player said they have them.</summary>
    public int Typed { get; init; }

    /// <summary>Gets how many of the counted pieces EstateKeeper has seen.</summary>
    public int Seen => Counted - Typed;

    /// <summary>Gets how many pieces are at a step. The five add up to what the project needs.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The pieces.</returns>
    public int At(ProjectStep step) => step switch
    {
        ProjectStep.Review => ToReview,
        ProjectStep.Acquire => Math.Max(0, Required - Counted - ToReview),
        ProjectStep.Retrieve => ToRetrieve + Elsewhere,
        ProjectStep.Ready => Math.Max(0, SetAside - ToRetrieve - Elsewhere - Placed),
        _ => Placed + AlreadyDyed,
    };

    /// <summary>
    /// Counts at least as many held pieces as the player said they own, up to what the line needs. The ones EstateKeeper
    /// isn't sure about are the first it takes their word for.
    /// </summary>
    /// <param name="acquired">What the player typed.</param>
    /// <returns>The availability.</returns>
    public ItemAvailability AtLeast(int acquired)
    {
        var marked = Math.Min(Math.Max(0, Required - AlreadyDyed), Math.Max(0, acquired));
        if (marked <= SetAside)
        {
            return this;
        }

        var said = marked - SetAside;
        var unsure = Math.Max(0, Unsure - said);
        var inDoubt = Math.Max(0, InDoubt - Math.Max(0, said - Unsure));
        var (used, unsureIn) = (new Dictionary<string, int>(Used), new Dictionary<string, int>(UnsureIn));
        var there = Unsure - unsure;
        foreach (var (place, pieces) in UnsureIn)
        {
            var take = Math.Min(there, pieces);
            there -= take;
            unsureIn[place] = pieces - take;
            used[place] = used.GetValueOrDefault(place) + take;
        }

        return this with
        {
            Counted = AlreadyDyed + marked,
            Typed = Typed + said,
            Used = used,
            UnsureIn = unsureIn,
            Unsure = unsure,
            InDoubt = inDoubt,
            Reserved = Math.Min(Reserved, Math.Max(0, Required - AlreadyDyed - marked - unsure - inDoubt)),
        };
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

    /// <summary>Gets whether the pieces in a place are there for sure.</summary>
    /// <param name="stock">The place.</param>
    /// <param name="itemId">The item.</param>
    /// <param name="since">Since when a retainer must have been opened, or null to trust every place.</param>
    /// <returns>False for a retainer that wasn't, unless the player said the pieces are there.</returns>
    public static bool IsSure(FurnishingStock stock, uint itemId, DateTimeOffset? since)
    {
        ArgumentNullException.ThrowIfNull(stock);
        return since is not { } from || stock.Place != StockPlace.Retainer || stock.SeenAt >= from || stock.Vouched?.Contains(itemId) == true;
    }

    /// <summary>
    /// Counts one item for a project. Pieces count in the order placed here, in bags, needs retrieval, placed
    /// elsewhere, other characters, each only when its option allows. Pieces that aren't there for sure come last, and wait
    /// for the player to say so. Pieces other projects keep come off the ones that would count, so two projects never both
    /// count the same one: the project that kept them first has them, and pieces that already stand in its home are its own.
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <param name="required">Pieces the project needs.</param>
    /// <param name="stocks">Remembered places.</param>
    /// <param name="currentCharacter">The logged-in character.</param>
    /// <param name="projectId">The project, or null for the unsorted wishlist.</param>
    /// <param name="projectEstate">The project's house, or null.</param>
    /// <param name="reservations">Every reservation, in the order they were made.</param>
    /// <param name="options">Which states count.</param>
    /// <param name="inFlight">Pieces bought or being bought on the active run.</param>
    /// <param name="before">The pieces other lines of the item use, when those come first.</param>
    /// <param name="inDoubt">Pieces a run may have bought for the project.</param>
    /// <param name="homeOf">Gets the home of a project that keeps pieces, or null when it has none.</param>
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
        int inFlight = 0,
        IReadOnlyList<UsedPieces>? before = null,
        int inDoubt = 0,
        Func<Guid, Guid?>? homeOf = null)
    {
        ArgumentNullException.ThrowIfNull(stocks);
        ArgumentNullException.ThrowIfNull(reservations);
        ArgumentNullException.ThrowIfNull(options);
        var counts = Enum.GetValues<OwnershipState>().ToDictionary(s => s, _ => 0);
        var places = new List<OwnedPlace>();
        var standing = new Dictionary<Guid, int>();
        var pools = new Pools();
        var gone = (before ?? []).SelectMany(u => u.Pieces.Select(p => (u.Project, Place: p.Key, Pieces: p.Value))).ToList();
        var countable = new HashSet<string>();
        foreach (var stock in stocks)
        {
            if (!stock.Items.TryGetValue(itemId, out var count) || count <= 0)
            {
                continue;
            }

            var state = StateOf(stock, currentCharacter, projectEstate);
            var (countsHere, sure) = (Counts(state, options), IsSure(stock, itemId, options.SureSince));
            counts[state] += count;
            places.Add(new OwnedPlace(new StockLocation(stock, count), state) { Counts = countsHere, Sure = sure });
            var free = Math.Max(0, count - gone.Where(g => g.Place == stock.Key).Sum(g => g.Pieces));
            if (countsHere)
            {
                pools.Add(state, sure, stock.Key, free);
                countable.Add(stock.Key);
            }

            if (stock is { Place: StockPlace.PlacedIndoors or StockPlace.PlacedOutdoors, EstateId: { } home })
            {
                standing[home] = standing.GetValueOrDefault(home) + free;
            }
        }

        var held = 0;
        var kept = 0;
        foreach (var reservation in reservations.Where(r => r.ItemId == itemId && r.Count > 0))
        {
            // A line of the project that keeps them may come before this one, and have counted some of them already.
            var (rest, here) = (reservation.Count, 0);
            for (var i = 0; i < gone.Count; i++)
            {
                if (gone[i].Project == reservation.ProjectId)
                {
                    var its = Math.Min(rest, gone[i].Pieces);
                    rest -= its;
                    here += countable.Contains(gone[i].Place) ? its : 0;
                    gone[i] = gone[i] with { Pieces = gone[i].Pieces - its };
                }
            }

            // What this project keeps, nobody who kept some later can hold back from it.
            if (reservation.ProjectId == (projectId ?? Guid.Empty))
            {
                kept += Math.Min(rest, pools.Total - kept);
                continue;
            }

            held += here;

            // Pieces that stand in its own home are the first a project has.
            if (homeOf?.Invoke(reservation.ProjectId) is { } home && standing.GetValueOrDefault(home) is > 0 and var there)
            {
                var atHome = Math.Min(rest, there);
                rest -= atHome;
                standing[home] = there - atHome;
                held += pools.Take(home == projectEstate ? OwnershipState.PlacedHere : OwnershipState.PlacedElsewhere, Math.Min(atHome, pools.Total - kept));
            }

            held += pools.TakeFurthest(Math.Min(rest, pools.Total - kept));
        }

        var need = Math.Max(0, required);
        var taken = CountOrder.ToDictionary(s => s, _ => 0);
        var counted = 0;
        var used = new Dictionary<string, int>();
        foreach (var state in CountOrder)
        {
            taken[state] = pools.Take(state, need - counted, sure: true, used);
            counted += taken[state];
        }

        // With pieces still to find, only the ones that aren't there for sure are left.
        var unsure = 0;
        var unsureIn = new Dictionary<string, int>();
        foreach (var state in CountOrder)
        {
            unsure += pools.Take(state, need - counted - unsure, sure: false, unsureIn);
        }

        var reserved = options.GetsOwn ? 0 : Math.Min(need - counted - unsure, held);
        counts[OwnershipState.Reserved] = held;
        var result = new ItemAvailability(itemId, need, counts, counted, Math.Max(0, inFlight), places)
        {
            Placed = taken[OwnershipState.PlacedHere],
            ToRetrieve = taken[OwnershipState.NeedsRetrieval],
            Elsewhere = taken[OwnershipState.PlacedElsewhere] + taken[OwnershipState.OtherCharacter],
            Used = used,
            UnsureIn = unsureIn,
            Unsure = unsure,
            Reserved = reserved,
            InDoubt = Math.Clamp(inDoubt, 0, Math.Max(0, need - counted - unsure - reserved)),
        };
        counts[OwnershipState.Missing] = result.Missing;
        return result;
    }

    // The pieces that count for a project, by how handy they are: the sure ones first, from its own home to other
    // characters, then the ones that aren't there for sure. Each kind with the places it's in.
    private sealed class Pools
    {
        private readonly List<(string Place, int Pieces)>[] pools = [.. Enumerable.Range(0, CountOrder.Length * 2).Select(_ => new List<(string, int)>())];

        public int Total => pools.Sum(p => p.Sum(x => x.Pieces));

        public void Add(OwnershipState state, bool sure, string place, int count) => pools[At(state, sure)].Add((place, count));

        /// <summary>Takes pieces in one state, and returns how many there were to take.</summary>
        /// <param name="state">The state.</param>
        /// <param name="count">How many are wanted.</param>
        /// <param name="sure">Whether they're the ones that are there for sure.</param>
        /// <param name="from">Gets the places they were in, when that matters.</param>
        public int Take(OwnershipState state, int count, bool sure, Dictionary<string, int>? from = null) => Take(pools[At(state, sure)], count, from);

        /// <summary>Takes pieces in one state, the sure ones first.</summary>
        public int Take(OwnershipState state, int count)
        {
            var first = Take(state, count, sure: true);
            return first + Take(state, count - first, sure: false);
        }

        /// <summary>Takes the least handy pieces, so the project keeps what's closest.</summary>
        public int TakeFurthest(int count)
        {
            var taken = 0;
            for (var at = pools.Length - 1; at >= 0; at--)
            {
                taken += Take(pools[at], count - taken, null);
            }

            return taken;
        }

        private static int Take(List<(string Place, int Pieces)> pool, int count, Dictionary<string, int>? from)
        {
            var taken = 0;
            for (var i = 0; i < pool.Count && taken < count; i++)
            {
                var (place, pieces) = pool[i];
                var take = Math.Min(count - taken, pieces);
                pool[i] = (place, pieces - take);
                taken += take;
                if (from is not null && take > 0)
                {
                    from[place] = from.GetValueOrDefault(place) + take;
                }
            }

            return taken;
        }

        private static int At(OwnershipState state, bool sure) => Array.IndexOf(CountOrder, state) + (sure ? 0 : CountOrder.Length);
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
