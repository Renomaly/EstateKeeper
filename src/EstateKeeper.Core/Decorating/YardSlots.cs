using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Decorating;

/// <summary>
/// Finds a plot's own part of the game's table of the pieces in a ward. The table holds the half of the ward the player is
/// in. Each plot has a block in it, in plot order and one after the other, as long as the most pieces its yard can hold.
/// </summary>
public static class YardSlots
{
    /// <summary>How many plots the main ward and the subdivision have each.</summary>
    public const int PlotsPerHalf = HousingInfo.PlotsPerWard / 2;

    /// <summary>Gets how many slots a plot's block has.</summary>
    /// <param name="size">The plot's size.</param>
    /// <returns>The length of its block.</returns>
    public static int LengthOf(PlotSize size) => size switch
    {
        PlotSize.Small => 40,
        PlotSize.Medium => 60,
        _ => 80,
    };

    /// <summary>Gets a plot's block, or null when it can't be told.</summary>
    /// <param name="sizes">The size of each plot in the ward, from plot 1 on.</param>
    /// <param name="plot">The plot, from 1.</param>
    /// <returns>The first slot and how many there are.</returns>
    public static (int Start, int Length)? BlockOf(IReadOnlyList<PlotSize> sizes, int plot)
    {
        ArgumentNullException.ThrowIfNull(sizes);
        if (plot < 1 || plot > sizes.Count)
        {
            return null;
        }

        var first = (plot - 1) / PlotsPerHalf * PlotsPerHalf;
        return (sizes.Skip(first).Take(plot - 1 - first).Sum(LengthOf), LengthOf(sizes[plot - 1]));
    }
}
