using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>Where a round is.</summary>
public enum TourPhase
{
    /// <summary>On the way to a garden.</summary>
    Travels,

    /// <summary>At work in a garden.</summary>
    Tends,

    /// <summary>Done there. It goes on to the next garden in a moment.</summary>
    GoesOn,

    /// <summary>Something needs the player's choice before it goes on: a crop dies soon and couldn't be watered.</summary>
    Holds,

    /// <summary>What's left to do is inside the house, and the player has to go in.</summary>
    Inside,

    /// <summary>What's left to do is in the yard, and the player has to go out.</summary>
    Outside,

    /// <summary>It's over.</summary>
    Over,

    /// <summary>Something that's planted today is still to be bought. It goes on after the shopping trip.</summary>
    Shops,

    /// <summary>Another plugin gathers something that's planted today. Then the rest is bought, and it goes on.</summary>
    Gathers,
}

/// <summary>
/// A round through several gardens: it goes to the first one, tends it, and goes on to the next. It waits when a crop is
/// about to die that couldn't be watered (Renomaly approved the mock-ups, 2026-12-25). What it does in each garden is
/// written down by <see cref="Round"/>.
/// </summary>
/// <param name="homes">The homes, in the order they're visited.</param>
public sealed class GardenTour(IReadOnlyList<Guid> homes)
{
    private readonly List<Guid> homes = [.. homes];

    /// <summary>How long it shows what was done before it travels on.</summary>
    public static readonly TimeSpan Rests = TimeSpan.FromSeconds(6);

    // Crops this close to dying hold the round.
    private static readonly TimeSpan Urgent = TimeSpan.FromHours(6);

    private int at;

    // Whether the player already went over to the other half of this garden, the house or the yard. Once is enough.
    private bool wentOver;

    // Whether it goes to the gardens only to plant what comes in, so none of them is visited for nothing.
    private bool onlyPlants;

    /// <summary>Gets the homes it visits, in order.</summary>
    public IReadOnlyList<Guid> Homes => homes;

    /// <summary>Gets which garden it's at, from 1.</summary>
    public int Stop => Math.Min(at + 1, homes.Count);

    /// <summary>Gets how many gardens it has been to.</summary>
    public int Behind => at;

    /// <summary>Gets a value indicating whether it's between two gardens, while its supplies come in.</summary>
    public bool Supplies => Phase is TourPhase.Shops or TourPhase.Gathers;

    /// <summary>Gets the home it's at or travels to, or null while its supplies come in and once it's over.</summary>
    public Guid? Now => Phase == TourPhase.Over || Supplies ? null : homes[at];

    /// <summary>Gets the home after that, or null when it's the last one.</summary>
    public Guid? Next => Phase == TourPhase.Over ? null : homes.Skip(Supplies ? at : at + 1).Select(h => (Guid?)h).FirstOrDefault();

    /// <summary>Gets a value indicating whether it has been through all gardens, and comes back only to plant what the harvests made room for.</summary>
    public bool ComesBack { get; private set; }

    /// <summary>Gets where it is.</summary>
    public TourPhase Phase { get; private set; } = homes.Count == 0 ? TourPhase.Over : TourPhase.Travels;

    /// <summary>Gets when it goes on by itself, while it shows what it did.</summary>
    public DateTimeOffset? GoesOnAt { get; private set; }

    /// <summary>It has begun to work in the garden.</summary>
    public void Began() => Move(TourPhase.Tends);

    /// <summary>The work in a garden has ended.</summary>
    /// <param name="end">Why.</param>
    /// <param name="page">The garden now.</param>
    /// <param name="rest">Where there's more to do: inside the house, in the yard, or null when that was all.</param>
    /// <param name="now">The time now.</param>
    /// <param name="shops">Whether it may gather or shop after the last garden (<see cref="Done"/>).</param>
    public void Ended(TendEnd end, GardenPage page, TourPhase? rest, DateTimeOffset now, bool shops = false)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (Phase == TourPhase.Over)
        {
            return;
        }

        // The player stopped it, moved or was attacked: then it's theirs to go on.
        if (end is TendEnd.Stopped or TendEnd.Moved or TendEnd.Fight or TendEnd.Left)
        {
            Move(TourPhase.Over);
            return;
        }

        // A crop that's dying in the other half is still going to be watered.
        rest = wentOver ? null : rest;
        if (end != TendEnd.Done || Dying(page, now, rest) is not null)
        {
            Move(TourPhase.Holds);
        }
        else if (rest is { } half)
        {
            GoOver(half);
        }
        else
        {
            Done(now, shops);
        }
    }

    /// <summary>There's nothing more to do here. It goes on in a moment, or is over after the last garden.</summary>
    /// <param name="now">The time now.</param>
    /// <param name="shops">Whether it may gather or shop after the last garden, for what the harvests made room for. That's decided once the plans have been worked out again.</param>
    public void Done(DateTimeOffset now, bool shops = false)
    {
        var last = Next is null;
        Move(last && (!shops || ComesBack) ? TourPhase.Over : TourPhase.GoesOn);
        GoesOnAt = Phase == TourPhase.GoesOn ? last ? now : now + Rests : null;
    }

    /// <summary>Something is to be bought before it goes on to the next garden.</summary>
    public void ShopFirst() => Move(TourPhase.Shops);

    /// <summary>Something is to be gathered before it goes on to the next garden.</summary>
    public void GatherFirst()
    {
        onlyPlants = true;
        Move(TourPhase.Gathers);
    }

    /// <summary>Something is to be bought after the last garden, and planted then.</summary>
    /// <param name="then">The homes it goes back to.</param>
    public void ShopThen(IEnumerable<Guid> then) => ComeBack(then, TourPhase.Shops);

    /// <summary>Something is to be gathered after the last garden, and planted then.</summary>
    /// <param name="then">The homes it goes back to.</param>
    public void GatherThen(IEnumerable<Guid> then) => ComeBack(then, TourPhase.Gathers);

    private void ComeBack(IEnumerable<Guid> then, TourPhase phase)
    {
        homes.AddRange(then);
        (at, wentOver, ComesBack) = (at + 1, false, true);
        Move(phase);
    }

    /// <summary>It goes on once its supplies are there. Returns the home to travel to, or null when that was all.</summary>
    /// <param name="still">Whether there's something to do at a home. Gardens it set out for with something else to do are visited anyway.</param>
    public Guid? Shopped(Func<Guid, bool> still)
    {
        ArgumentNullException.ThrowIfNull(still);
        if (!Supplies)
        {
            return null;
        }

        if (ComesBack || onlyPlants)
        {
            List<Guid> rest = [.. homes.Skip(at).Where(still)];
            homes.RemoveRange(at, homes.Count - at);
            homes.AddRange(rest);
        }

        Move(at < homes.Count ? TourPhase.Travels : TourPhase.Over);
        return Now;
    }

    /// <summary>The rest is inside the house or in the yard, and the player has to go there themselves.</summary>
    /// <param name="rest">Where it is.</param>
    public void GoOver(TourPhase rest)
    {
        wentOver = true;
        Move(rest);
    }

    /// <summary>Tends the garden it's at once more. Returns its home, or null when it's over.</summary>
    public Guid? Again()
    {
        if (Phase == TourPhase.Over)
        {
            return null;
        }

        wentOver = false;
        Move(TourPhase.Travels);
        return homes[at];
    }

    /// <summary>Gets a bed whose crop dies within hours, or null.</summary>
    /// <param name="page">The garden.</param>
    /// <param name="now">The time now.</param>
    /// <param name="but">The half that's left out: inside the house, or the yard.</param>
    public static BedSpot? Dying(GardenPage page, DateTimeOffset now, TourPhase? but = null)
    {
        ArgumentNullException.ThrowIfNull(page);
        return page.Spots.Where(s => s.Reading.State == BedState.Wilting && !(s.Reading.DiesAt - now > Urgent) && but != (s.Pot ? TourPhase.Inside : TourPhase.Outside)).MinBy(s => s.Reading.DiesAt);
    }

    /// <summary>Goes on to the next garden, or ends when there is none. Returns the home to travel to.</summary>
    public Guid? GoOn()
    {
        if (Next is null)
        {
            Move(TourPhase.Over);
            return null;
        }

        at++;
        wentOver = false;
        Move(TourPhase.Travels);
        return homes[at];
    }

    /// <summary>Ends it.</summary>
    public void End() => Move(TourPhase.Over);

    private void Move(TourPhase to) => (Phase, GoesOnAt) = (to, null);
}
