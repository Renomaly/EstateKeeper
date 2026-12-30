namespace EstateKeeper.Core.Asking;

/// <summary>Something the player can do now. What can wait stands in this order.</summary>
public enum NowKind
{
    /// <summary>A plot was won, and has to be claimed.</summary>
    Claim,

    /// <summary>The results are out, and an entry's hasn't been looked at.</summary>
    Check,

    /// <summary>Crops need water.</summary>
    Water,

    /// <summary>Crops are ready to harvest.</summary>
    Harvest,

    /// <summary>A bed is free for what a plan grows next.</summary>
    Plant,

    /// <summary>A character has a plot, and hasn't entered for it.</summary>
    Enter,

    /// <summary>The gil for a house is there, and no plot is chosen.</summary>
    Choose,

    /// <summary>A home needs a visit.</summary>
    Visit,

    /// <summary>A deposit can be collected.</summary>
    Refund,

    /// <summary>A lottery is over, and its result was never seen.</summary>
    Record,

    /// <summary>A chore at a home is due.</summary>
    Chore,

    /// <summary>A growing plan needs seeds or soil.</summary>
    Supplies,

    /// <summary>A project or a list has something left to buy.</summary>
    Buy,
}

/// <summary>How much something presses.</summary>
public enum NowPress
{
    /// <summary>It can be lost at any moment.</summary>
    Now,

    /// <summary>It has to be done within a day.</summary>
    Today,

    /// <summary>It has to be done within a few days, or a won plot may hang on it.</summary>
    Soon,

    /// <summary>It can be done at any time.</summary>
    Anytime,
}

/// <summary>One thing for "What should I do now?".</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Due">When it has to be done by, or null when there's no such time.</param>
/// <param name="Failing">Whether it's going wrong already, such as a crop that's wilting.</param>
public sealed record NowThing(NowKind Kind, DateTimeOffset? Due = null, bool Failing = false)
{
    // A deadline further away than this is no reason to hurry.
    private static readonly TimeSpan Near = TimeSpan.FromDays(3);

    /// <summary>Gets how much it presses.</summary>
    /// <param name="now">The time now.</param>
    public NowPress Press(DateTimeOffset now) =>
        Failing || Due <= now ? NowPress.Now
        : Due - now <= TimeSpan.FromDays(1) ? NowPress.Today
        : Kind is NowKind.Claim or NowKind.Check || Due - now <= Near ? NowPress.Soon
        : NowPress.Anytime;

    /// <summary>
    /// Puts everything there is to do in the order to do it in: what can be lost first, then by its time, and what can wait
    /// at the end.
    /// </summary>
    /// <typeparam name="T">What goes with each of them.</typeparam>
    /// <param name="all">All of them.</param>
    /// <param name="thing">Gets the thing itself.</param>
    /// <param name="now">The time now.</param>
    public static IReadOnlyList<T> InOrder<T>(IEnumerable<T> all, Func<T, NowThing> thing, DateTimeOffset now) =>
    [
        .. from one in all
           let about = thing(one)
           let press = about.Press(now)
           orderby press, press == NowPress.Anytime ? about.Kind : 0, about.Due ?? DateTimeOffset.MaxValue, about.Kind
           select one,
    ];
}
