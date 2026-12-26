namespace EstateKeeper.Core.Look.Props;

/// <summary>A painting with the parts of one thing side by side, each on a cell of 110 by 150 at 100% UI scale.</summary>
/// <param name="Name">The file's name without its ending.</param>
/// <param name="Cells">How many parts it has.</param>
public sealed record PropSheet(string Name, int Cells)
{
    /// <summary>How wide a cell is.</summary>
    public const float CellWide = 110;

    /// <summary>How tall a cell is.</summary>
    public const float CellTall = 150;

    /// <summary>How far right of a cell's left side the things in it start to count.</summary>
    public const float CellX = 18;

    /// <summary>How far below a cell's top the things in it start to count.</summary>
    public const float CellY = 26;

    /// <summary>Gets one of its parts.</summary>
    /// <param name="cell">Which, counted from 0.</param>
    public PropPart this[int cell] => new(this, cell);
}

/// <summary>A part of a thing on a card.</summary>
/// <param name="Sheet">The painting it's on.</param>
/// <param name="Cell">Which of the painting's cells it is.</param>
public readonly record struct PropPart(PropSheet Sheet, int Cell);
