using System.Buffers.Binary;
using System.IO.Compression;

namespace EstateKeeper.Core.Look;

/// <summary>
/// A painting's pixels: red, green, blue and see-through, one byte each. Read from the 256-colour PNG files that ship with
/// the plugin, and halved for smaller sizes, because a picture drawn at less than half its size flickers as it moves.
/// </summary>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
/// <param name="Pixels">The pixels, row by row from the top left.</param>
public sealed record Painting(int Width, int Height, byte[] Pixels)
{
    private static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    /// <summary>Reads a 256-colour PNG without interlacing, the only kind the plugin ships.</summary>
    /// <exception cref="InvalidDataException">The file isn't such a PNG.</exception>
    public static Painting Read(ReadOnlySpan<byte> file)
    {
        if (!file.StartsWith(Signature))
        {
            throw new InvalidDataException("This isn't a PNG file.");
        }

        int width = 0, height = 0;
        byte[] colours = [];
        byte[] alphas = [];
        using var packed = new MemoryStream();
        for (var at = Signature.Length; at + 12 <= file.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(file[at..]);
            var kind = file.Slice(at + 4, 4);
            var data = file.Slice(at + 8, length);
            if (kind.SequenceEqual("IHDR"u8))
            {
                width = BinaryPrimitives.ReadInt32BigEndian(data);
                height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                if (data[8] != 8 || data[9] != 3 || data[12] != 0)
                {
                    throw new InvalidDataException("Only 256-colour PNGs without interlacing can be read.");
                }
            }
            else if (kind.SequenceEqual("PLTE"u8))
            {
                colours = data.ToArray();
            }
            else if (kind.SequenceEqual("tRNS"u8))
            {
                alphas = data.ToArray();
            }
            else if (kind.SequenceEqual("IDAT"u8))
            {
                packed.Write(data);
            }

            at += length + 12;
        }

        packed.Position = 0;
        using var unpacked = new ZLibStream(packed, CompressionMode.Decompress);
        var pixels = new byte[width * height * 4];
        var row = new byte[width];
        var above = new byte[width];
        for (var y = 0; y < height; y++)
        {
            var filter = unpacked.ReadByte();
            unpacked.ReadExactly(row);
            Unfilter(filter, row, above);
            for (var x = 0; x < width; x++)
            {
                var colour = row[x];
                var to = ((y * width) + x) * 4;
                colours.AsSpan(colour * 3, 3).CopyTo(pixels.AsSpan(to));
                pixels[to + 3] = colour < alphas.Length ? alphas[colour] : (byte)255;
            }

            (row, above) = (above, row);
        }

        return new Painting(width, height, pixels);
    }

    /// <summary>
    /// Gets the painting at half its size, each pixel the average of four. The see-through ones count for as much as
    /// they show, so the edges keep their colour.
    /// </summary>
    public Painting Half()
    {
        var width = Math.Max(1, Width / 2);
        var height = Math.Max(1, Height / 2);
        var pixels = new byte[width * height * 4];
        Span<int> from = stackalloc int[4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var left = Math.Min(x * 2, Width - 1);
                var top = Math.Min(y * 2, Height - 1);
                var right = Math.Min(left + 1, Width - 1);
                var bottom = Math.Min(top + 1, Height - 1);
                from[0] = ((top * Width) + left) * 4;
                from[1] = ((top * Width) + right) * 4;
                from[2] = ((bottom * Width) + left) * 4;
                from[3] = ((bottom * Width) + right) * 4;
                int red = 0, green = 0, blue = 0, alpha = 0;
                foreach (var i in from)
                {
                    var a = Pixels[i + 3];
                    red += Pixels[i] * a;
                    green += Pixels[i + 1] * a;
                    blue += Pixels[i + 2] * a;
                    alpha += a;
                }

                var to = ((y * width) + x) * 4;
                if (alpha > 0)
                {
                    pixels[to] = (byte)((red + (alpha / 2)) / alpha);
                    pixels[to + 1] = (byte)((green + (alpha / 2)) / alpha);
                    pixels[to + 2] = (byte)((blue + (alpha / 2)) / alpha);
                    pixels[to + 3] = (byte)((alpha + 2) / 4);
                }
            }
        }

        return new Painting(width, height, pixels);
    }

    /// <summary>Gets how often to halve a painting so that it's still no smaller than it's drawn.</summary>
    /// <param name="width">The painting's own width.</param>
    /// <param name="drawn">How wide it's drawn.</param>
    public static int HalvingsFor(int width, float drawn)
    {
        var halvings = 0;
        while (width / 2 >= drawn && width > 64)
        {
            width /= 2;
            halvings++;
        }

        return halvings;
    }

    private static void Unfilter(int filter, byte[] row, byte[] above)
    {
        for (var x = 0; x < row.Length; x++)
        {
            int left = x > 0 ? row[x - 1] : 0;
            int up = above[x];
            int corner = x > 0 ? above[x - 1] : 0;
            row[x] += filter switch
            {
                0 => 0,
                1 => (byte)left,
                2 => (byte)up,
                3 => (byte)((left + up) / 2),
                4 => (byte)Nearest(left, up, corner),
                _ => throw new InvalidDataException("The PNG's rows can't be read."),
            };
        }
    }

    private static int Nearest(int left, int up, int corner)
    {
        var guess = left + up - corner;
        var toLeft = Math.Abs(guess - left);
        var toUp = Math.Abs(guess - up);
        var toCorner = Math.Abs(guess - corner);
        return toLeft <= toUp && toLeft <= toCorner ? left : toUp <= toCorner ? up : corner;
    }
}
