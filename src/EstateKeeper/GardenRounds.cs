using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Travel;

namespace EstateKeeper;

/// <summary>
/// A round through several gardens (Renomaly approved the mock-ups, 2026-12-25): it travels to the first one, has it
/// tended, and goes on to the next. The player can stop it at any time, and what's left stays on the page.
/// </summary>
/// <param name="plugin">The plugin.</param>
internal sealed class GardenRounds(Plugin plugin)
{
    // How long a way may take to begin, or to go on after it broke off, before the round gives it up.
    private static readonly TimeSpan LostAfter = TimeSpan.FromSeconds(40);

    private DateTimeOffset leftAt;
    private bool asked;

    /// <summary>Gets the round that's going on, or the last one while its page still says how it ended.</summary>
    public GardenTour? Tour { get; private set; }

    /// <summary>Gets a value indicating whether a round is going on.</summary>
    public bool Going => Tour is { Phase: not TourPhase.Over };

    /// <summary>Gets a value indicating whether the last way broke off, so the garden wasn't reached.</summary>
    public bool Lost { get; private set; }

    /// <summary>Starts a round.</summary>
    /// <param name="homes">The homes, in the order they're visited.</param>
    /// <param name="now">The time now.</param>
    public void Start(IReadOnlyList<Guid> homes, DateTimeOffset now)
    {
        if (homes.Count == 0 || plugin.Gardener is not { On: true, Agreed: true, Working: false })
        {
            return;
        }

        Tour = new(homes);
        Plugin.Log.Information($"[garden] round through {homes.Count} gardens");
        Leave(now);
    }

    /// <summary>Goes on to the next garden now.</summary>
    /// <param name="now">The time now.</param>
    public void GoOn(DateTimeOffset now)
    {
        if (Tour?.GoOn() is not null)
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
            LifestreamTravel.Stop();
        }

        plugin.Gardener.ForgetTravel();
        Tour.End();
        plugin.Gardener.Stop(now);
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

        var now = DateTimeOffset.UtcNow;
        asked = false;
        tour.Ended(run.End, new GardenPage(garden, now, TimeZoneInfo.Local, plugin.Crops.Name), plugin.GardenStanding is { } here && here.Home.Id == home ? RestOf(at, here.Outside, now) : null, now);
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

        if (!plugin.Gardener.On)
        {
            End(now);
            return;
        }

        switch (tour.Phase)
        {
            case TourPhase.Travels when plugin.Gardener.Working:
                tour.Began();
                break;
            case TourPhase.Travels when here is { } at && at.Home.Id == tour.Now && !LifestreamTravel.Travelling:
                Arrive(tour, at, now);
                break;
            case TourPhase.Travels when LifestreamTravel.Travelling:
                leftAt = now;
                break;
            case TourPhase.Travels when now - leftAt > LostAfter:
                // The way broke off. The player goes there by themselves, or ends the round.
                Lost = true;
                break;
            case TourPhase.Inside or TourPhase.Outside when here is { } over && over.Home.Id == tour.Now && over.Outside == (tour.Phase == TourPhase.Outside) && !plugin.Gardener.Working:
                if (!asked)
                {
                    asked = true;
                    plugin.Gardener.Start(over.Home, indoors: !over.Outside, now);
                    if (!plugin.Gardener.Working)
                    {
                        tour.Done(now);
                    }
                }

                break;
            case TourPhase.GoesOn when now >= tour.GoesOnAt:
                GoOn(now);
                break;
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
        plugin.Gardener.ForgetTravel();
        plugin.Gardener.Start(at.Home, !at.Outside, now);
        if (plugin.Gardener.Working)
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
            tour.Done(now);
        }
    }

    // Where there's more to do than where the player stands: in the house, or in the yard.
    private TourPhase? RestOf(Estate home, bool outside, DateTimeOffset now) =>
        plugin.Gardener.ToDo(home, indoors: outside, now).Count == 0 ? null : outside ? TourPhase.Inside : TourPhase.Outside;

    private void Leave(DateTimeOffset now)
    {
        (leftAt, asked, Lost) = (now, false, false);
        if (Tour?.Now is not { } next || HomeOf(next) is not { } home)
        {
            Tour?.End();
            return;
        }

        if (plugin.GardenStanding is { } here && here.Home.Id == next)
        {
            return;
        }

        if (Trip.For(home) is not { } trip)
        {
            Lost = true;
            return;
        }

        LifestreamTravel.Start(trip.Place);
    }

    private Estate? HomeOf(Guid id) => plugin.Store.Estates.All.Concat(plugin.Store.Estates.Shared).FirstOrDefault(h => h.Id == id);
}
