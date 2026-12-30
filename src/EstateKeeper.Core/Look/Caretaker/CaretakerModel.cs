using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;

namespace EstateKeeper.Core.Look.Caretaker;

/// <summary>When a piece of the model is drawn, seen from its front.</summary>
public enum CaretakerLayer : byte
{
    /// <summary>First: the piece the others sit on.</summary>
    Base,

    /// <summary>Around the base, like the belt.</summary>
    Around,

    /// <summary>On the front only, like the face. From behind, the base hides it.</summary>
    Front,

    /// <summary>From the back to the front, triangle by triangle, like the lantern's frame.</summary>
    Sorted,

    /// <summary>The roof's slope on its left.</summary>
    LeftSlope,

    /// <summary>The roof's slope on its right.</summary>
    RightSlope,

    /// <summary>The roof's ridge.</summary>
    Ridge,

    /// <summary>The roof's trim in front, with the golden ball.</summary>
    FrontTrim,

    /// <summary>The roof's trim behind.</summary>
    BackTrim,

    /// <summary>At a distance around the body, like a swim ring: its far half before the body, its near half after it.</summary>
    Hoop,

    /// <summary>Last, like a hat on the roof.</summary>
    Top,
}

/// <summary>What an outfit can take off the model. The numbers are in the model's file.</summary>
public enum CaretakerPiece : byte
{
    /// <summary>What always stays.</summary>
    Other,

    /// <summary>The scarf around the neck.</summary>
    Scarf,

    /// <summary>The scarf's end.</summary>
    ScarfEnd,

    /// <summary>The belt.</summary>
    Belt,

    /// <summary>The belt's buckle.</summary>
    Buckle,

    /// <summary>The golden ball on the roof.</summary>
    Ball,

    /// <summary>The lantern's flame.</summary>
    Flame,

    /// <summary>The whole lantern.</summary>
    Lantern,

    /// <summary>The tiles along the roof's ridge.</summary>
    Ridge,
}

/// <summary>One stiff part of Caretaker: its corners and the triangles between them.</summary>
/// <param name="Points">Where each corner is.</param>
/// <param name="Normals">Which way the surface faces there.</param>
/// <param name="Skin">Where each corner is on the surface's picture, 0 to 1.</param>
/// <param name="Triangles">Three corners for each triangle, counter-clockwise from outside.</param>
/// <param name="Layers">Where each layer's triangles begin and how many there are, by the layer's number.</param>
/// <param name="Beside">For each side of each triangle, the triangle on its other side, or -1.</param>
/// <param name="Pieces">What each triangle belongs to. Empty for an outfit's part.</param>
/// <param name="Colours">The colour at each corner, with how much it glows by itself as the fourth, all 0 to 1. Empty for the model's own parts, whose colours are on the surface's picture.</param>
public sealed record CaretakerPart(
    Vector3[] Points,
    Vector3[] Normals,
    Vector2[] Skin,
    ushort[] Triangles,
    (int First, int Count)[] Layers,
    int[] Beside,
    CaretakerPiece[] Pieces,
    Vector4[] Colours);

/// <summary>Caretaker's 3D model, made from its profile picture's (Renomaly chose 3D with brushstrokes, 2026-12-27).</summary>
/// <param name="Body">The body with its belt and scarf.</param>
/// <param name="Head">The head with its face and roof, around the neck.</param>
/// <param name="Lantern">The lantern, below the ring it hangs from.</param>
public sealed record CaretakerModel(CaretakerPart Body, CaretakerPart Head, CaretakerPart Lantern)
{
    /// <summary>Reads images/caretaker.bin.</summary>
    /// <exception cref="InvalidDataException">The file isn't the model.</exception>
    public static CaretakerModel Read(ReadOnlySpan<byte> file)
    {
        if (!file.StartsWith("CTK2"u8))
        {
            throw new InvalidDataException("This isn't Caretaker's model.");
        }

        var rest = file[4..];
        try
        {
            return new CaretakerModel(Part(ref rest, false), Part(ref rest, false), Part(ref rest, false));
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            throw new InvalidDataException("Caretaker's model is cut short.", ex);
        }
    }

    /// <summary>Reads one part of the model, or of an outfit.</summary>
    internal static CaretakerPart Part(ref ReadOnlySpan<byte> rest, bool worn)
    {
        int corners = BinaryPrimitives.ReadUInt16LittleEndian(rest), count = BinaryPrimitives.ReadUInt16LittleEndian(rest[2..]);
        rest = rest[4..];
        var points = new Vector3[corners];
        var normals = new Vector3[corners];
        var skin = new Vector2[corners];
        var welded = new ushort[corners];
        for (var i = 0; i < corners; i++)
        {
            points[i] = new Vector3(BinaryPrimitives.ReadSingleLittleEndian(rest[(i * 12)..]), BinaryPrimitives.ReadSingleLittleEndian(rest[((i * 12) + 4)..]), BinaryPrimitives.ReadSingleLittleEndian(rest[((i * 12) + 8)..]));
        }

        rest = rest[(corners * 12)..];
        for (var i = 0; i < corners; i++)
        {
            normals[i] = Vector3.Normalize(new Vector3((sbyte)rest[i * 3], (sbyte)rest[(i * 3) + 1], (sbyte)rest[(i * 3) + 2]));
        }

        rest = rest[(corners * 3)..];
        for (var i = 0; i < corners; i++)
        {
            skin[i] = new Vector2(BinaryPrimitives.ReadUInt16LittleEndian(rest[(i * 4)..]), BinaryPrimitives.ReadUInt16LittleEndian(rest[((i * 4) + 2)..])) / ushort.MaxValue;
        }

        rest = rest[(corners * 4)..];
        for (var i = 0; i < corners; i++)
        {
            welded[i] = BinaryPrimitives.ReadUInt16LittleEndian(rest[(i * 2)..]);
        }

        rest = rest[(corners * 2)..];
        var triangles = new ushort[count * 3];
        for (var i = 0; i < triangles.Length; i++)
        {
            triangles[i] = BinaryPrimitives.ReadUInt16LittleEndian(rest[(i * 2)..]);
            if (triangles[i] >= corners)
            {
                throw new InvalidDataException("Caretaker's model names a corner it doesn't have.");
            }
        }

        rest = rest[(triangles.Length * 2)..];
        var layers = new (int First, int Count)[Enum.GetValues<CaretakerLayer>().Length];
        for (var i = 0; i < count; i++)
        {
            if (rest[i] >= layers.Length || (i > 0 && rest[i] < rest[i - 1]))
            {
                throw new InvalidDataException("Caretaker's model has its layers mixed up.");
            }

            ref var layer = ref layers[rest[i]];
            layer = (layer.Count == 0 ? i : layer.First, layer.Count + 1);
        }

        rest = rest[count..];
        var pieces = worn ? [] : MemoryMarshal.Cast<byte, CaretakerPiece>(rest[..count]).ToArray();
        var colours = new Vector4[worn ? corners : 0];
        for (var i = 0; i < colours.Length; i++)
        {
            colours[i] = new Vector4(rest[i * 4], rest[(i * 4) + 1], rest[(i * 4) + 2], rest[(i * 4) + 3]) / byte.MaxValue;
        }

        rest = rest[(worn ? corners * 4 : count)..];
        return new CaretakerPart(points, normals, skin, triangles, layers, Neighbours(triangles, welded), pieces, colours);
    }

    /// <summary>Finds the triangle on the other side of every side, so the outline can be drawn softly.</summary>
    private static int[] Neighbours(ushort[] triangles, ushort[] welded)
    {
        var beside = new int[triangles.Length];
        Array.Fill(beside, -1);
        var open = new Dictionary<(ushort From, ushort To), int>();
        for (var i = 0; i < triangles.Length; i++)
        {
            var next = i % 3 == 2 ? i - 2 : i + 1;
            var (from, to) = (welded[triangles[i]], welded[triangles[next]]);
            if (open.Remove((to, from), out var other))
            {
                beside[i] = other / 3;
                beside[other] = i / 3;
            }
            else
            {
                open[(from, to)] = i;
            }
        }

        return beside;
    }
}
