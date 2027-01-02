using FFXIVClientStructs.FFXIV.Client.Game;

namespace EstateKeeper.Reading;

/// <summary>What the character and their retainers have, as the game has it loaded. It only reads.</summary>
internal interface IBelongingsGame
{
    /// <summary>Gets a value indicating whether the game keeps belongings at all yet.</summary>
    bool Ready { get; }

    /// <summary>Gets the character's gil.</summary>
    long Gil { get; }

    /// <summary>Gets the gil of each retainer that is there, or null before the game has listed them.</summary>
    IReadOnlyList<long>? RetainersGil { get; }

    /// <summary>Gets the retainer that is called, or null when none is.</summary>
    (ulong Id, string Name)? Retainer { get; }

    /// <summary>Gets a value indicating whether the game has loaded a container.</summary>
    /// <param name="container">The container.</param>
    bool Loaded(InventoryType container);

    /// <summary>Adds what lies in a container, without its free slots. Adds nothing when it isn't loaded.</summary>
    /// <param name="container">The container.</param>
    /// <param name="into">What to add it to.</param>
    /// <returns>Whether the game has loaded it.</returns>
    bool Read(InventoryType container, List<HeldPiece> into);
}

/// <summary>What lies in one slot.</summary>
/// <param name="Item">The item, the same for both qualities.</param>
/// <param name="Count">How many.</param>
/// <param name="Stain">The first dye, or 0.</param>
/// <param name="Hq">Whether it's high quality.</param>
internal readonly record struct HeldPiece(uint Item, int Count, byte Stain, bool Hq);
