#if !QA_BUILD
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Travel;
using EstateKeeper.Shopping;

namespace EstateKeeper;

/// <summary>
/// The trip to a house someone shares with the character, by its own entry in the game's teleport list, which lands right
/// outside it (Renomaly, 2026-12-28). EstateKeeper teleports itself, because Lifestream only goes to the one shared house set
/// in its settings. The list only has the character's houses on their home world, so a visitor goes home first, with
/// Lifestream. A teleport that's called off isn't cast again. Not in the QA build, which never travels.
/// </summary>
/// <param name="game">The game.</param>
/// <param name="teleport">Casts the teleport to a shared house. False when the game doesn't list it or refuses.</param>
/// <param name="leaving">Whether a loading screen has started.</param>
internal sealed class SharedHouseTrip(IShoppingGame game, Func<TravelPlace, bool> teleport, Func<bool> leaving)
{
    private const string Tag = "[shared house]";

    // How long the game may refuse the teleport, for instance while the character still runs, and how often it's asked.
    private const long KeepAsking = 8_000;
    private const long AskAgain = 1_000;

    private readonly StallWatch travel = new();

    private Step step;
    private long stepAt;
    private long settledFrom;
    private long? askedAt;
    private bool sent;
    private bool left;

    private enum Step
    {
        None,
        Home,
        Teleport,
    }

    /// <summary>Gets where the trip under way goes, or null when there is none.</summary>
    public TravelPlace? Place { get; private set; }

    /// <summary>Gets a value indicating whether the trip is under way.</summary>
    public bool Active => step != Step.None;

    /// <summary>Sets off.</summary>
    /// <param name="place">The shared house.</param>
    public void Start(TravelPlace place)
    {
        Place = place;
        settledFrom = 0;
        Plugin.Log.Information($"{Tag} to {place.Address}{(IsHome ? string.Empty : ", from another world")}");
        Go(IsHome ? Step.Teleport : Step.Home);
    }

    /// <summary>Calls the trip off without a word.</summary>
    public void Stop() => (step, Place) = (Step.None, null);

    /// <summary>Moves the trip on. Called every frame; does nothing when none is under way.</summary>
    public void Tick()
    {
        if (step == Step.None)
        {
            return;
        }

        // A trip to another data centre logs the character out and in again.
        var now = game.Now;
        var busy = game.BetweenAreasOrCasting || game.TravelBusy || !game.IsLoggedIn || game.Position is null;
        if (busy)
        {
            settledFrom = now;
        }

        if (step == Step.Home)
        {
            GoHome(busy, now);
        }
        else
        {
            Teleport(busy, now);
        }
    }

    private bool IsHome => game.HomeWorld.Equals(game.CurrentWorld, StringComparison.OrdinalIgnoreCase);

    private void Go(Step next)
    {
        step = next;
        stepAt = game.Now;
        askedAt = null;
        (sent, left) = (false, false);
        travel.Reset();
    }

    private void GoHome(bool busy, long now)
    {
        if (!busy && IsHome)
        {
            if (now - settledFrom >= 1_500)
            {
                Go(Step.Teleport);
            }
        }
        else if (now - stepAt > 360_000)
        {
            End("The trip to your home world took too long, so it stopped.");
        }
        else if (sent)
        {
            if (travel.Stalled(busy, now))
            {
                End("The trip to your home world was interrupted, so it stopped.");
            }
        }
        else if (!busy)
        {
            sent = true;
            if (!game.ChangeWorldViaLimsa(game.HomeWorld))
            {
                End("Lifestream couldn't start the trip to your home world. Check that it's up to date.");
            }
        }
    }

    private void Teleport(bool busy, long now)
    {
        if (sent)
        {
            left |= leaving();
            if (left && !busy)
            {
                End(null);
            }
            else if (!left && travel.Stalled(busy, now))
            {
                End("The teleport was interrupted, so the trip stopped.");
            }
            else if (now - stepAt > 180_000)
            {
                End(null);
            }

            return;
        }

        if (game.InCombat || game.InDuty)
        {
            End("You can't teleport right now, so the trip stopped.");
            return;
        }

        if (busy || now - askedAt < AskAgain)
        {
            return;
        }

        if (now - stepAt > KeepAsking)
        {
            End("The teleport to the shared house didn't start. Stand still and try again in a moment.");
            return;
        }

        askedAt = now;
        sent = teleport(Place!);
    }

    private void End(string? why)
    {
        Plugin.Log.Information($"{Tag} over at {step}{(why is null ? string.Empty : $": {why}")}");
        Stop();
        if (why is not null)
        {
            game.PrintError(why, "EstateKeeper");
        }
    }
}
#endif
