using System.Numerics;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Reading;

/// <summary>
/// Where the player is, whose home that is, and what stands there, as the game says it. Nothing is worked out here: what it
/// means is up to whoever asks. It only reads.
/// </summary>
internal interface IPlaceGame
{
    /// <summary>Gets a value indicating whether the player is in a home's rooms.</summary>
    bool Inside { get; }

    /// <summary>Gets a value indicating whether the player is in a residential ward, outdoors.</summary>
    bool Outside { get; }

    /// <summary>Gets the game's number for the home whose rooms the player is in.</summary>
    ulong IndoorHouse { get; }

    /// <summary>Gets the ward, counted from 0.</summary>
    int Ward { get; }

    /// <summary>Gets the plot, counted from 0. Negative off a plot and at an apartment building.</summary>
    int Plot { get; }

    /// <summary>Gets the game's number for the zone.</summary>
    uint Territory { get; }

    /// <summary>Gets the world the player is on, or null while the game doesn't say.</summary>
    (uint Id, string Name)? World { get; }

    /// <summary>Gets where the player stands, or null while the game doesn't say.</summary>
    Vector3? Standing { get; }

    /// <summary>Gets a value indicating whether <see cref="Rooms"/> are those of the home the player is in.</summary>
    bool InRooms { get; }

    /// <summary>Gets what stands where the player is, or null when that's no home and no ward.</summary>
    IPieceTable? Here { get; }

    /// <summary>Gets what stands in the rooms the game has, or null when it has none. They can be those of the last home.</summary>
    IPieceTable? Rooms { get; }

    /// <summary>Gets what stands in all yards of the ward, or null outside of one.</summary>
    IPieceTable? Yards { get; }

    /// <summary>Gets the parts that make up the outside of the house on the player's plot, or null while that loads.</summary>
    IReadOnlyList<int>? ExteriorParts { get; }

    /// <summary>Gets the game's number for one of the character's homes: 0, or as large as it gets, for none.</summary>
    /// <param name="kind">The kind of home.</param>
    /// <param name="slot">Which of several, from 0. Only homes that others share come in several.</param>
    ulong Owned(OwnedHome kind, int slot = 0);
}

/// <summary>What the game has lists of for a character.</summary>
internal enum OwnedHome
{
    /// <summary>A house of their own.</summary>
    Personal,

    /// <summary>Their Free Company's house.</summary>
    Company,

    /// <summary>Their private chamber in it.</summary>
    Chamber,

    /// <summary>Their apartment.</summary>
    Apartment,

    /// <summary>A house someone shares with them.</summary>
    Shared,
}

/// <summary>
/// The game's own table of placed pieces, for rooms or for a whole ward, and the pieces it has drawn. Good for as long as the
/// frame it was asked for in.
/// </summary>
internal interface IPieceTable
{
    /// <summary>Gets how many rows the table has. The last one is the piece that's being placed.</summary>
    int Rows { get; }

    /// <summary>Gets how many drawn pieces there can be.</summary>
    int Drawn { get; }

    /// <summary>Gets a row of the table.</summary>
    /// <param name="row">Which, from 0.</param>
    PlacedRow Row(int row);

    /// <summary>Gets a drawn piece, or null when there's none.</summary>
    /// <param name="piece">Which, from 0.</param>
    DrawnPiece? Piece(int piece);

    /// <summary>Gets the key of the design applied to a drawn piece, or null when it can't have one or hasn't loaded.</summary>
    /// <param name="piece">Which, from 0.</param>
    ushort? DesignOn(int piece);

    /// <summary>Gets what the game keeps about the beds of a piece, or null when it keeps nothing.</summary>
    /// <param name="row">The piece's row in the table.</param>
    IReadOnlyList<BedNumbers>? BedsOf(int row);
}

/// <summary>A row of the table of placed pieces.</summary>
/// <param name="Id">The piece, or 0 for a free row.</param>
/// <param name="Stain">Its dye.</param>
/// <param name="Position">Where it stands.</param>
internal readonly record struct PlacedRow(uint Id, byte Stain, Vector3 Position);

/// <summary>A piece that is drawn.</summary>
/// <param name="Id">The game's number for it, with its kind.</param>
/// <param name="Entry">The same without the kind.</param>
/// <param name="Kind">Where such a piece belongs.</param>
/// <param name="Row">Its row in the table of placed pieces.</param>
/// <param name="Position">Where it stands.</param>
internal readonly record struct DrawnPiece(uint Id, uint Entry, DrawnKind Kind, int Row, Vector3 Position);

/// <summary>Where a drawn piece belongs.</summary>
internal enum DrawnKind
{
    /// <summary>Something else.</summary>
    Other,

    /// <summary>In rooms.</summary>
    Room,

    /// <summary>In a yard.</summary>
    Yard,
}
