using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Housing;
using EstateKeeper.Windows;

namespace EstateKeeper;

/// <summary>Looks up which part of the game's table of a ward's pieces belongs to a plot.</summary>
internal static class YardBlocks
{
    private static readonly Dictionary<(ResidentialDistrict District, int Plot), Task<(int Start, int Length)?>> Blocks = [];

    /// <summary>
    /// Gets where a yard's own pieces are in the ward's table, or null until that's worked out. The game's tables are read for
    /// it, which happens beside the game. Call it from the game's own thread.
    /// </summary>
    public static (int Start, int Length)? Of(ResidentialDistrict district, int plot)
    {
        if (!Blocks.TryGetValue((district, plot), out var block))
        {
            Blocks[(district, plot)] = block = Task.Run(() => Find(district, plot));
        }

        return block.IsCompletedSuccessfully ? block.Result : null;
    }

    private static (int Start, int Length)? Find(ResidentialDistrict district, int number)
    {
        try
        {
            var sizes = Enumerable.Range(1, HousingInfo.PlotsPerWard).Select(plot => MainWindow.SizeOfPlot(district, plot)).ToList();
            if (!sizes.Contains(null) && YardSlots.BlockOf([.. sizes.Select(s => s!.Value)], number) is { } block)
            {
                return block;
            }

            Plugin.Log.Warning("Yard: the game doesn't say how large the plots are, so this yard isn't read.");
        }
        catch (Exception ex)
        {
            Plugin.Log.Error($"Yard: couldn't look up how large the plots are, so this yard isn't read. {ex.GetType().Name}\n{ex.StackTrace}");
        }

        return null;
    }
}
