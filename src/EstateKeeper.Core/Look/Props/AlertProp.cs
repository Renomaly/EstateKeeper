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
}
