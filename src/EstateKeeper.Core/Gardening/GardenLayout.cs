namespace EstateKeeper.Core.Gardening;

/// <summary>Where the gardens stand beside and under each other, and how wide a bed is then.</summary>
/// <param name="Bed">How wide a bed's tile is.</param>
/// <param name="At">Where each garden stands, in their order.</param>
/// <param name="Width">How wide it all is.</param>
/// <param name="Height">How tall it all is.</param>
public sealed record GardenColumns(float Bed, IReadOnlyList<(float X, float Y, float Width)> At, float Width, float Height);

/// <summary>
/// Lays the gardens out in columns, as the beds lie in the yards. Each stands beside the last one while there's room, else
/// under the first one that's as wide; or the columns are filled one after the other, when that's shorter. Beds are as wide
/// as they can be without making the page any longer.
/// </summary>
public static class GardenLayout
{
    /// <summary>The room between two beds.</summary>
    public const float Gap = 7;

    /// <summary>The room under a garden.</summary>
    public const float Under = 20;

    // More gardens than this are only put one after the other.
    private const int MostBroken = 8;

    /// <summary>Gets how wide a garden is.</summary>
    /// <param name="across">How many beds stand beside each other.</param>
    /// <param name="bed">How wide one is.</param>
    public static float Wide(int across, float bed) => (across * bed) + ((across - 1) * Gap);

    /// <summary>Lays them out.</summary>
    /// <param name="gardens">How many beds each has beside each other, and how tall it is.</param>
    /// <param name="room">How much room there is.</param>
    /// <param name="between">The room between two columns.</param>
    /// <param name="least">The least a bed can be.</param>
    /// <param name="most">The most it can be.</param>
    public static GardenColumns Of(IReadOnlyList<(int Across, float Height)> gardens, float room, float between, float least, float most)
    {
        ArgumentNullException.ThrowIfNull(gardens);
        GardenColumns? best = null;
        for (var bed = MathF.Floor(most); bed >= least; bed--)
        {
            Take(Try(gardens, room, between, bed));

            // Every way to break the row of gardens into columns. There are few enough of them.
            for (var breaks = 1; gardens.Count <= MostBroken && breaks < 1 << (gardens.Count - 1); breaks++)
            {
                Take(Broken(gardens, room, between, bed, breaks));
            }
        }

        // In a very narrow place they stand under each other, as wide as it is.
        return best ?? Stacked(gardens, room);

        void Take(GardenColumns? found)
        {
            if (found is not null && (best is null || found.Height < best.Height - 0.5f))
            {
                best = found;
            }
        }
    }

    // The columns one after the other: a new one starts after each garden whose bit is set.
    private static GardenColumns? Broken(IReadOnlyList<(int Across, float Height)> gardens, float room, float between, float bed, int breaks)
    {
        List<(float X, float Y, float Width)> at = [];
        var (x, y, wide, tall) = (0f, 0f, 0f, 0f);
        for (var i = 0; i < gardens.Count; i++)
        {
            if (i > 0 && (breaks & (1 << (i - 1))) != 0)
            {
                (x, y, wide) = (x + wide + between, 0, 0);
            }

            var own = Wide(gardens[i].Across, bed);
            at.Add((x, y, own));
            (wide, tall) = (Math.Max(wide, own), Math.Max(tall, y + gardens[i].Height));
            y += gardens[i].Height + Under;
        }

        return x + wide <= room ? new(bed, at, x + wide, tall) : null;
    }

    private static GardenColumns? Try(IReadOnlyList<(int Across, float Height)> gardens, float room, float between, float bed)
    {
        List<(float X, float Width, float Foot)> columns = [];
        List<(float X, float Y, float Width)> at = [];
        foreach (var (across, height) in gardens)
        {
            var wide = Wide(across, bed);
            var next = columns.Count == 0 ? 0 : columns[^1].X + columns[^1].Width + between;
            if (next + wide <= room)
            {
                columns.Add((next, wide, height));
                at.Add((next, 0, wide));
                continue;
            }

            var lowest = -1;
            for (var i = 0; i < columns.Count; i++)
            {
                if (columns[i].Width >= wide && (lowest < 0 || columns[i].Foot < columns[lowest].Foot))
                {
                    lowest = i;
                }
            }

            if (lowest < 0)
            {
                return null;
            }

            var column = columns[lowest];
            var top = column.Foot + Under;
            at.Add((column.X, top, wide));
            columns[lowest] = column with { Foot = top + height };
        }

        return new(bed, at, columns.Count == 0 ? 0 : columns[^1].X + columns[^1].Width, columns.Count == 0 ? 0 : columns.Max(c => c.Foot));
    }

    private static GardenColumns Stacked(IReadOnlyList<(int Across, float Height)> gardens, float room)
    {
        List<(float X, float Y, float Width)> at = [];
        var foot = 0f;
        foreach (var (_, height) in gardens)
        {
            at.Add((0, foot, room));
            foot += height + Under;
        }

        return new(gardens.Count == 0 ? room : (room - ((gardens.Max(g => g.Across) - 1) * Gap)) / gardens.Max(g => g.Across), at, room, Math.Max(0, foot - Under));
    }
}
