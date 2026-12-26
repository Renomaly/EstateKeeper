using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper;

/// <summary>
/// A round through several gardens (Renomaly approved the mock-ups, 2026-12-25): it travels to the first one, has it
/// tended, and goes on to the next. The player can stop it at any time, and what's left stays on the page.
/// </summary>
/// <param name="work">All that works in the gardens.</param>
internal sealed class GardenRounds(GardenWork work)
{
    // How long a way may take to begin, or to go on after it broke off, before the round gives it up.
    private static readonly TimeSpan LostAfter = TimeSpan.FromSeconds(40);

    private DateTimeOffset leftAt;
    private bool asked, shopping;

    /// <summary>Gets the round that's going on, or the last one while its page still says how it ended.</summary>
    public GardenTour? Tour { get; private set; }

    /// <summary>Gets a value indicating whether a round is going on.</summary>
    public bool Going => Tour is { Phase: not TourPhase.Over };

    /// <summary>Gets a value indicating whether the last way broke off, so the garden wasn't reached.</summary>
    public bool Lost { get; private set; }

    /// <summary>Gets a value indicating whether the round has shopped, and there's still something it lacks. The player decides how it goes on.</summary>
    public bool FellShort { get; private set; }

    /// <summary>Starts a round.</summary>
    /// <param name="homes">The homes, in the order they're visited.</param>
    /// <param name="now">The time now.</param>
    public void Start(IReadOnlyList<Guid> homes, DateTimeOffset now)
    {
        if (homes.Count == 0 || work.Gardener is not { On: true, Working: false })
        {
            return;
        }

        Tour = new(homes);
        Plugin.Log.Information($"[garden] round through {homes.Count} gardens");

        // What a harvest of today may still change is bought after it.
        work.Supplies.Follow(now, atOnce: true);
        FellShort = false;
        if (work.Supplies.ForRound(homes).Count > 0)
        {
            Tour.ShopFirst();
            Review();
            return;
        }

        Leave(now);
    }

    /// <summary>Opens Shopping's review for what the round still needs.</summary>
    public void Review()
    {
        if (Tour is { Phase: TourPhase.Shops } tour && !work.Host.Shops.Going)
        {
            work.Host.Shops.Review([.. work.Supplies.ForRound(tour.Homes).Select(w => w.List)]);
        }
    }

    /// <summary>Goes on to the next garden now, also without what it would buy first.</summary>
    /// <param name="now">The time now.</param>
    public void GoOn(DateTimeOffset now)
    {
        if (Tour is { Phase: TourPhase.Shops })
        {
            AfterShopping(now);
        }
        else if (Tour?.GoOn() is not null)
        {
            Leave(now);
        }
    }

    /// <summary>Tends the garden it's at once more, for what couldn't be done.</summary>
    /// <param name="now">The time now.</param>
    public void Again(DateTimeOffset now)
    {
        if (Tour?.Again() is not null)
        {
            Leave(now);
        }
    }

    /// <summary>Ends it, wherever it is.</summary>
    /// <param name="now">The time now.</param>
    public void End(DateTimeOffset now)
    {
        if (!Going)
        {
            return;
        }

        if (Tour!.Phase == TourPhase.Travels)
        {
            work.Host.StopTravel();
        }

        work.Gardener.ForgetTravel();
        Tour.End();
        work.Gardener.Stop(now);
    }

    /// <summary>The player left with this character, so it doesn't go on.</summary>
    public void LeaveOff()
    {
        if (Tour?.Phase == TourPhase.Travels)
        {
            work.Host.StopTravel();
        }

        (Tour, Lost, FellShort, asked, shopping) = (null, false, false, false, false);
    }

    /// <summary>Forgets a round that's over.</summary>
    public void Clear()
    {
        if (!Going)
        {
            (Tour, Lost) = (null, false);
        }
    }

    /// <summary>The work in a garden has ended.</summary>
    /// <param name="home">The home.</param>
    /// <param name="run">The work.</param>
    public void Ended(Guid home, TendRun run)
    {
        if (Tour is not { } tour || tour.Now != home || HomeOf(home) is not { Garden: { } garden } at)
        {
            return;
        }

        var now = work.Host.Now;
        asked = false;
        tour.Ended(run.End, new GardenPage(garden, now, TimeZoneInfo.Local, work.Host.NameOf), work.Host.Standing is { } here && here.Home.Id == home ? RestOf(at, here.Outside, now) : null, now, MayShop);
        Plugin.Log.Information($"[garden] round, stop {tour.Stop} of {tour.Homes.Count}: {tour.Phase}");
    }

    /// <summary>Goes on with it. Called every frame, after the gardener.</summary>
    /// <param name="here">The home with a garden the player stands at and whether that's in its yard, or null.</param>
    /// <param name="now">The time now.</param>
    public void Tick((Estate Home, bool Outside)? here, DateTimeOffset now)
    {
        if (Tour is not { Phase: not TourPhase.Over } tour)
        {
            return;
        }

        if (!work.Gardener.On)
        {
            End(now);
            return;
        }

        switch (tour.Phase)
        {
            case TourPhase.Travels when work.Gardener.Working:
                tour.Began();
                break;
            case TourPhase.Travels when here is { } at && at.Home.Id == tour.Now && !work.Host.Travelling:
                Arrive(tour, at, now);
                break;
            case TourPhase.Travels when work.Host.Travelling:
                leftAt = now;
                break;
            case TourPhase.Travels when now - leftAt > LostAfter:
                // The way broke off. The player goes there by themselves, or ends the round.
                Lost = true;
                break;
            case TourPhase.Inside or TourPhase.Outside when here is { } over && over.Home.Id == tour.Now && over.Outside == (tour.Phase == TourPhase.Outside) && !work.Gardener.Working:
                if (!asked)
                {
                    asked = true;
                    work.Gardener.Start(over.Home, indoors: !over.Outside, now);
                    if (!work.Gardener.Working)
                    {
                        tour.Done(now, MayShop);
                    }
                }

                break;
            case TourPhase.GoesOn when tour.Next is null:
                Decide(tour, now);
                break;
            case TourPhase.GoesOn when now >= tour.GoesOnAt:
                GoOn(now);
                break;
            case TourPhase.Shops when work.Host.Shops.Going:
                shopping = true;
                break;
            case TourPhase.Shops when !work.Plans.Thinking:
                // Once everything is there it goes on by itself. After a trip that fell short, the player decides.
                var shopped = shopping;
                if (shopped)
                {
                    shopping = false;
                    work.Supplies.Follow(now, atOnce: true);
                }

                if (work.Supplies.ForRound(tour.Homes).Count == 0)
                {
                    AfterShopping(now);
                }
                else if (shopped)
                {
                    FellShort = true;
                }

                break;
        }
    }

    // Whether there's anything Shopping buys for the plans while the round goes on.
    private bool MayShop => work.Host.Configuration.GardeningChoices().Plant && work.Plans.All.Any(u => !u.Away && work.Supplies.BuysFor(u));

    // After the last garden: what the harvests made room for is bought and planted, or that's the end of it.
    private void Decide(GardenTour tour, DateTimeOffset now)
    {
        if (work.Plans.Thinking)
        {
            return;
        }

        work.Supplies.Follow(now, atOnce: true);
        if (work.Supplies.ForRound(tour.Homes) is { Count: > 0 } wanted)
        {
            FellShort = false;
            tour.ShopThen(wanted.SelectMany(w => w.Homes).Distinct());
            Review();
        }
        else
        {
            tour.End();
        }
    }

    private void AfterShopping(DateTimeOffset now)
    {
        shopping = false;
        if (Tour!.Shopped(id => HomeOf(id) is { } home && work.Gardener.Any(home, now)) is not null)
        {
            Leave(now);
        }
    }

    // What's to do there may be in the yard, in the house, or both.
    private void Arrive(GardenTour tour, (Estate Home, bool Outside) at, DateTimeOffset now)
    {
        if (asked)
        {
            return;
        }

        asked = true;
        work.Gardener.ForgetTravel();
        work.Gardener.Start(at.Home, !at.Outside, now);
        if (work.Gardener.Working)
        {
            tour.Began();
        }
        else if (RestOf(at.Home, at.Outside, now) is { } rest)
        {
            tour.GoOver(rest);
            asked = false;
        }
        else
        {
            tour.Done(now, MayShop);
        }
    }

    // Where there's more to do than where the player stands: in the house, or in the yard.
    private TourPhase? RestOf(Estate home, bool outside, DateTimeOffset now) =>
        work.Gardener.ToDo(home, indoors: outside, now).Count == 0 ? null : outside ? TourPhase.Inside : TourPhase.Outside;

    private void Leave(DateTimeOffset now)
    {
        (leftAt, asked, Lost) = (now, false, false);
        if (Tour?.Now is not { } next || HomeOf(next) is not { } home)
        {
            Tour?.End();
            return;
        }

        if (work.Host.Standing is { } here && here.Home.Id == next)
        {
            return;
        }

        Lost = !work.Host.GoTo(home);
    }

    private Estate? HomeOf(Guid id) => work.Host.Homes.FirstOrDefault(h => h.Id == id);
}
