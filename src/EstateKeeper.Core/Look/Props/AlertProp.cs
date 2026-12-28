namespace EstateKeeper.Core.Look.Props;

/// <summary>The things that move on EstateKeeper's cards.</summary>
public enum AlertProp
{
    /// <summary>An hourglass, for something that closes soon. Its sand is the card's time.</summary>
    Hourglass,

    /// <summary>A raffle drum that a ticket jumps out of: entries are open.</summary>
    RaffleDrum,

    /// <summary>A box that the player's ticket drops into: an entry was recorded.</summary>
    BallotBox,

    /// <summary>A sealed letter that opens: results are in.</summary>
    Letter,

    /// <summary>The new home under fireworks: a win.</summary>
    Fireworks,

    /// <summary>A ticket that drifts down: no win.</summary>
    FallingTicket,

    /// <summary>The key beside a candle: a win that has to be claimed.</summary>
    KeyAndCandle,

    /// <summary>A sign that gets "Yours" over it: the plot was claimed.</summary>
    YoursSign,

    /// <summary>Coins that fall into a jar: a deposit came back.</summary>
    SavingsJar,

    /// <summary>A jar of coins that rattles: a refund runs out.</summary>
    RattlingJar,

    /// <summary>A stamp on a ticket: this character has entered already.</summary>
    Stamp,

    /// <summary>A sign whose notes, one for each entry, are blown away: a plot looks good.</summary>
    NotesBlownAway,

    /// <summary>A sign that gets more and more notes: a plot got busier.</summary>
    NotesPinnedOn,

    /// <summary>A telescope that finds a home: a plot that suits the player.</summary>
    Telescope,

    /// <summary>A star that waits on the sign of a plot: whether to watch it.</summary>
    StarOnSign,

    /// <summary>A camera whose picture develops: whether to keep a screenshot.</summary>
    Camera,

    /// <summary>A price tag on a stall that turns around: something got cheaper.</summary>
    PriceTag,

    /// <summary>A storm at the window, with the house out there: it can be demolished.</summary>
    StormyWindow,

    /// <summary>A broom that sweeps by itself: something to do at home.</summary>
    Broom,

    /// <summary>A book from which a district's island folds up: a home was found, or written down.</summary>
    PopUpBook,

    /// <summary>Curtains that open on a new day: the login summary.</summary>
    Curtains,

    /// <summary>A cat that wakes up: quiet hours are over.</summary>
    Cat,

    /// <summary>A bell that rings: reminders came on.</summary>
    Bell,

    /// <summary>A chest that is too full to close: saving doesn't work.</summary>
    FullChest,

    /// <summary>A flower that opens: a bed is ready to harvest.</summary>
    FlowerOpens,

    /// <summary>A drooping flower that gets its water and stands up: the garden needs water.</summary>
    Watering,
}
