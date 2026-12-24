namespace EstateKeeper.Core.Decorating;

/// <summary>How one item's pieces stand, for the Furnishings filters (counts are item types, not pieces).</summary>
public enum ChecklistStatus
{
    /// <summary>No piece counts yet.</summary>
    Missing,

    /// <summary>Some pieces count, some are still missing.</summary>
    PartiallyOwned,

    /// <summary>Every required piece counts.</summary>
    Complete,
}

/// <summary>Pieces and item types in one part of the breakdown.</summary>
/// <param name="Pieces">Pieces.</param>
/// <param name="Items">Item types with at least one of those pieces.</param>
public readonly record struct BreakdownPart(int Pieces, int Items)
{
    /// <summary>Adds an item's pieces, counting the item when it has any.</summary>
    /// <param name="pieces">The item's pieces in this part.</param>
    /// <returns>The new part.</returns>
    public BreakdownPart Add(int pieces) => pieces > 0 ? new BreakdownPart(Pieces + pieces, Items + 1) : this;
}

/// <summary>
/// How a list's required pieces translate into the shopping plan (Renomaly approved estatekeeper/decorate-split-concept.png,
/// 2026-12-16). Built only from the existing <see cref="AcquisitionLine"/>s, so it can't disagree with them: every
/// required piece is owned, being bought by an active run, or missing, and every missing piece is in exactly one of
/// market, merchant, craft, special currency, manual, left out or unresolved.
/// </summary>
public sealed record ProjectBreakdown
{
    /// <summary>Gets the pieces the list requires.</summary>
    public int Required { get; init; }

    /// <summary>Gets the pieces that count as owned (retrieval included).</summary>
    public int Owned { get; init; }

    /// <summary>Gets the pieces that are where they belong: they stand in the project's own home, or need no dye.</summary>
    public int Placed { get; init; }

    /// <summary>Gets the pieces in the player's bags.</summary>
    public int Ready { get; init; }

    /// <summary>Gets whether EstateKeeper has seen all of those there. The player can say that they have some.</summary>
    public bool ReadySeen { get; init; } = true;

    /// <summary>Gets the owned pieces that must first be fetched from a retainer or storeroom.</summary>
    public BreakdownPart ToRetrieve { get; init; }

    /// <summary>Gets the owned pieces that stand in another home or are with another character.</summary>
    public int Elsewhere { get; init; }

    /// <summary>Gets the pieces another project keeps.</summary>
    public int Reserved { get; init; }

    /// <summary>Gets the pieces that can't be counted for sure, because of where they were seen or a run that stopped.</summary>
    public int Unsure { get; init; }

    /// <summary>Gets the pieces an active run has bought or is buying.</summary>
    public int InFlight { get; init; }

    /// <summary>Gets the pieces still to get.</summary>
    public int Missing { get; init; }

    /// <summary>
    /// Gets the pieces still to get that the player buys for gil, also those without a price yet and those left out of
    /// shopping. Homes counts these.
    /// </summary>
    public int ToBuy { get; init; }

    /// <summary>Gets the pieces still to get that the player crafts.</summary>
    public int ToCraft { get; init; }

    /// <summary>Gets the missing pieces the plan buys on market boards.</summary>
    public BreakdownPart Market { get; init; }

    /// <summary>Gets the missing pieces the plan buys from gil merchants.</summary>
    public BreakdownPart Merchant { get; init; }

    /// <summary>Gets the missing pieces only crafting makes.</summary>
    public BreakdownPart Craft { get; init; }

    /// <summary>Gets the missing pieces sold for scrips, tokens or other special currency.</summary>
    public BreakdownPart SpecialCurrency { get; init; }

    /// <summary>Gets the missing pieces the player chose to get by hand.</summary>
    public BreakdownPart Manual { get; init; }

    /// <summary>Gets the missing pieces left out of shopping (unticked in the planner, or excluded).</summary>
    public BreakdownPart LeftOut { get; init; }

    /// <summary>Gets the missing pieces with no usable source or price.</summary>
    public BreakdownPart Unresolved { get; init; }

    /// <summary>Gets the gil the market and merchant lines cost, tax included.</summary>
    public long Cost { get; init; }

    /// <summary>Gets the item types whose missing pieces have no gil price yet (sold, but unpriced).</summary>
    public int Unpriced { get; init; }

    /// <summary>
    /// Gets the item types with pieces missing that nothing sells or makes: not on the market board, at a merchant,
    /// for special currency or by crafting. Usually Mog Station, event or reward items (approved mock-up, 2026-12-21).
    /// </summary>
    public int NotSold { get; init; }

    /// <summary>Gets the item types by ownership.</summary>
    public IReadOnlyDictionary<ChecklistStatus, int> Statuses { get; init; } = new Dictionary<ChecklistStatus, int>();

    /// <summary>Gets the item types in the list.</summary>
    public int Items { get; init; }

    /// <summary>Gets the distinct item types a run buys (an item bought from both a market and a merchant counts once).</summary>
    public int BuyableItems { get; init; }

    /// <summary>Gets the missing pieces a shopping run can buy: market plus merchant.</summary>
    public int Buyable => Market.Pieces + Merchant.Pieces;

    /// <summary>Gets the missing pieces a run doesn't buy.</summary>
    public int NotBought => Missing - Buyable;

    /// <summary>Gets the gil the materials cost for the pieces the player crafts, without those no price is known for.</summary>
    public long CraftCost { get; init; }

    /// <summary>Gets the pieces at a step. The five add up to what the list requires.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The pieces.</returns>
    public int At(ProjectStep step) => step switch
    {
        ProjectStep.Review => Reserved + Unsure,
        ProjectStep.Acquire => Missing + InFlight,
        ProjectStep.Retrieve => ToRetrieve.Pieces + Elsewhere,
        ProjectStep.Ready => Ready,
        _ => Placed,
    };

    /// <summary>Gets an item's ownership status.</summary>
    /// <param name="availability">The item's availability.</param>
    /// <returns>The status.</returns>
    public static ChecklistStatus StatusOf(ItemAvailability availability)
    {
        ArgumentNullException.ThrowIfNull(availability);
        return availability.Counted + availability.InFlight >= availability.Required ? ChecklistStatus.Complete
            : availability.Counted + availability.InFlight > 0 ? ChecklistStatus.PartiallyOwned
            : ChecklistStatus.Missing;
    }

    /// <summary>Adds up the lines.</summary>
    /// <param name="lines">Each item's plan line, and whether the list leaves it out of shopping.</param>
    /// <returns>The breakdown.</returns>
    public static ProjectBreakdown Of(IEnumerable<(AcquisitionLine Line, bool LeftOut)> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var b = new ProjectBreakdown();
        var statuses = Enum.GetValues<ChecklistStatus>().ToDictionary(s => s, _ => 0);
        int required = 0, owned = 0, placed = 0, ready = 0, elsewhere = 0, reserved = 0, unsure = 0, inFlight = 0, missing = 0, toBuy = 0, toCraft = 0, items = 0, unpriced = 0, notSold = 0, buyableItems = 0;
        long cost = 0, craftCost = 0;
        var readySeen = true;
        BreakdownPart retrieve = default, market = default, merchant = default, craft = default, special = default, manual = default, leftOut = default, unresolved = default;
        foreach (var (line, left) in lines)
        {
            var a = line.Availability;
            items++;
            statuses[StatusOf(a)]++;
            required += a.Required;
            owned += a.Counted;
            placed += a.At(ProjectStep.Placed);
            ready += a.At(ProjectStep.Ready);
            readySeen &= a.Typed == 0 || a.At(ProjectStep.Ready) == 0;
            elsewhere += a.Elsewhere;
            reserved += a.Reserved;
            unsure += a.Unsure + a.InDoubt;
            inFlight += a.InFlight;
            missing += a.Missing;
            toBuy += line.Way == GetBy.Buy ? a.At(ProjectStep.Acquire) : 0;
            toCraft += line.Way == GetBy.Craft ? a.At(ProjectStep.Acquire) : 0;
            retrieve = retrieve.Add(a.ToRetrieve);
            if (a.Missing == 0)
            {
                continue;
            }

            if (left)
            {
                // Unticked in the planner: the whole need is left out, whatever the line would buy.
                leftOut = leftOut.Add(a.Missing);
                continue;
            }

            int Sum(SourceKind kind) => line.Lines.Where(l => l.Kind == kind).Sum(l => l.Quantity);
            var onMarket = Sum(SourceKind.Market);
            var atMerchant = Sum(SourceKind.Merchant);
            market = market.Add(onMarket);
            merchant = merchant.Add(atMerchant);
            if (onMarket + atMerchant > 0)
            {
                buyableItems++;
            }

            craft = craft.Add(Sum(SourceKind.Craft));
            special = special.Add(Sum(SourceKind.SpecialCurrency));
            manual = manual.Add(Sum(SourceKind.Manual));
            cost += line.Cost;
            craftCost += line.CraftCost ?? 0;
            if (line.Unresolved is { } gap)
            {
                if (gap.Reason == UnresolvedReason.Excluded)
                {
                    leftOut = leftOut.Add(gap.Quantity);
                }
                else
                {
                    unresolved = unresolved.Add(gap.Quantity);
                }
            }

            if (line.Unresolved is { Reason: UnresolvedReason.NoSource })
            {
                notSold++;
            }
            else if (line.HasUnpriced && line.Unresolved is not { Reason: UnresolvedReason.SourceOff })
            {
                unpriced++;
            }
        }

        return b with
        {
            Required = required,
            Owned = owned,
            Placed = placed,
            Ready = ready,
            ReadySeen = readySeen,
            Elsewhere = elsewhere,
            Reserved = reserved,
            Unsure = unsure,
            InFlight = inFlight,
            Missing = missing,
            ToBuy = toBuy,
            ToCraft = toCraft,
            ToRetrieve = retrieve,
            Market = market,
            Merchant = merchant,
            Craft = craft,
            SpecialCurrency = special,
            Manual = manual,
            LeftOut = leftOut,
            Unresolved = unresolved,
            Cost = cost,
            CraftCost = craftCost,
            Unpriced = unpriced,
            NotSold = notSold,
            Statuses = statuses,
            Items = items,
            BuyableItems = buyableItems,
        };
    }
}
