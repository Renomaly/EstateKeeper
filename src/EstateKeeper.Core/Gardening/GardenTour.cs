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
}

/// <summary>
/// A round through several gardens: it goes to the first one, tends it, and goes on to the next. It waits when a crop is
/// about to die that couldn't be watered (Renomaly approved the mock-ups, 2026-12-25). What it does in each garden is
/// written down by <see cref="Round"/>.
/// </summary>
/// <param name="homes">The homes, in the order they're visited.</param>
public sealed class GardenTour(IReadOnlyList<Guid> homes)
{
    /// <summary>How long it shows what was done before it travels on.</summary>
    public static readonly TimeSpan Rests = TimeSpan.FromSeconds(6);

    // Crops this close to dying hold the round.
    private static readonly TimeSpan Urgent = TimeSpan.FromHours(6);

    private int at;

    // Whether the player already went over to the other half of this garden, the house or the yard. Once is enough.
    private bool wentOver;

    /// <summary>Gets the homes it visits, in order.</summary>
    public IReadOnlyList<Guid> Homes => homes;

    /// <summary>Gets which garden it's at, from 1.</summary>
    public int Stop => Math.Min(at + 1, homes.Count);

    /// <summary>Gets the home it's at or travels to, or null once it's over.</summary>
    public Guid? Now => Phase == TourPhase.Over ? null : homes[at];

    /// <summary>Gets the home after that, or null when it's the last one.</summary>
    public Guid? Next => Phase != TourPhase.Over && at + 1 < homes.Count ? homes[at + 1] : null;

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
    public void Ended(TendEnd end, GardenPage page, TourPhase? rest, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (Phase == TourPhase.Over)
        {
            return;
        }

        // The player stopped it, moved or was attacked: then it's theirs to go on.
        if (end is not (TendEnd.Done or TendEnd.BagsFull or TendEnd.NoAnswer))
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
            Done(now);
        }
    }

    /// <summary>There's nothing more to do here. It goes on in a moment, or is over after the last garden.</summary>
    /// <param name="now">The time now.</param>
    public void Done(DateTimeOffset now)
    {
        Move(Next is null ? TourPhase.Over : TourPhase.GoesOn);
        GoesOnAt = Phase == TourPhase.GoesOn ? now + Rests : null;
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
