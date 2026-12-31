using System.Buffers.Binary;
using System.Numerics;

namespace EstateKeeper.Core.Shopping;

/// <summary>
/// Reads who stands where from one of the game's layout files (.lgb), and nothing else in it. Lumina makes an object of every
/// lamp, tree and sound in the file.
/// </summary>
public static class MapLayout
{
    private const int LayerCount = 32;
    private const int LayerList = 36;
    private const int EventNpc = 8;

    /// <summary>Finds the wanted merchants. Festival layers are skipped, so a seasonal copy of a merchant isn't used.</summary>
    /// <param name="file">The whole file.</param>
    /// <param name="wanted">The merchants to look for.</param>
    /// <param name="found">Called for each place one of them stands, in the file's order.</param>
    /// <exception cref="InvalidDataException">It isn't such a file, or it ends too early.</exception>
    public static void Find(ReadOnlySpan<byte> file, IReadOnlySet<uint> wanted, Action<uint, Vector3> found)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        ArgumentNullException.ThrowIfNull(found);
        if (file.Length < LayerList || !file.StartsWith("LGB1"u8))
        {
            throw new InvalidDataException("Not a layout file.");
        }

        try
        {
            for (var i = 0; i < Number(file, LayerCount); i++)
            {
                var layer = LayerList + Number(file, LayerList + (4 * i));
                if (BinaryPrimitives.ReadUInt16LittleEndian(file[(layer + 24)..]) != 0)
                {
                    continue;
                }

                var list = layer + Number(file, layer + 8);
                for (var j = 0; j < Number(file, layer + 12); j++)
                {
                    var thing = list + Number(file, list + (4 * j));
                    if (Number(file, thing) == EventNpc && (uint)Number(file, thing + 48) is var npc && wanted.Contains(npc))
                    {
                        found(npc, new Vector3(Length(file, thing + 12), Length(file, thing + 16), Length(file, thing + 20)));
                    }
                }
            }
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new InvalidDataException("The layout file ends too early.", ex);
        }
    }

    private static int Number(ReadOnlySpan<byte> file, int at) => BinaryPrimitives.ReadInt32LittleEndian(file.Slice(at, 4));

    private static float Length(ReadOnlySpan<byte> file, int at) => BinaryPrimitives.ReadSingleLittleEndian(file.Slice(at, 4));
}
