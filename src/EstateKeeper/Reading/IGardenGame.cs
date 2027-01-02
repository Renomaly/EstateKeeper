namespace EstateKeeper.Reading;

/// <summary>What the game shows of a garden while the player works in it. It only reads.</summary>
internal interface IGardenGame : IDisposable
{
    /// <summary>Raised with the number of each message the game writes.</summary>
    event Action<uint>? Said;

    /// <summary>Raised when a window opens or changes that a bed can speak through, with a way to read its words.</summary>
    event Action<Func<IReadOnlyList<string>?>>? Speaks;

    /// <summary>Gets what the player has as their target, or null for nothing.</summary>
    GardenThing? Target { get; }

    /// <summary>Gets the items in the planting window, 0 for a free place, or null while it's closed.</summary>
    IReadOnlyList<uint>? Picks { get; }
}

/// <summary>Something in the game that may be a bed.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Mark">A garden bed's number, which tells its plot, patch and place.</param>
/// <param name="Row">A flowerpot's row in the table of placed pieces.</param>
internal readonly record struct GardenThing(ThingKind Kind, uint Mark, int Row);

/// <summary>What something in the game is to a gardener.</summary>
internal enum ThingKind
{
    /// <summary>Nothing.</summary>
    Other,

    /// <summary>A bed of a patch.</summary>
    Bed,

    /// <summary>A piece in rooms that does something, as a flowerpot does.</summary>
    Piece,
}
