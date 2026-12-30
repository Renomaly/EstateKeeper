using System.Buffers.Binary;
using System.Numerics;

namespace EstateKeeper.Core.Look.Caretaker;

/// <summary>What Caretaker wears while one of the game's yearly events runs (Renomaly chose all eight, 2026-12-27).</summary>
public enum CaretakerSeason
{
    /// <summary>Its green scarf, as in its profile picture.</summary>
    None,

    /// <summary>The Starlight Celebration: snow, fairy lights, a star and a striped scarf.</summary>
    Starlight,

    /// <summary>Heavensturn: a straw rope with an orange, and a paper lantern.</summary>
    Heavensturn,

    /// <summary>Valentione's Day: hearts and pink cheeks.</summary>
    Valentiones,

    /// <summary>Little Ladies' Day: a branch in blossom.</summary>
    LittleLadies,

    /// <summary>Hatching-tide: bunny ears and painted eggs.</summary>
    Hatching,

    /// <summary>The Moonfire Faire: sunglasses, a garland and a swim ring.</summary>
    Moonfire,

    /// <summary>The Rising: pennants, a star and a sparkler.</summary>
    Rising,

    /// <summary>All Saints' Wake: a witch's hat, a bat and a pumpkin.</summary>
    AllSaints,
}

/// <summary>One outfit: what it adds to the model, and what it takes off.</summary>
/// <param name="Body">What's on the body.</param>
/// <param name="Head">What's on the head and the roof.</param>
/// <param name="Lantern">What's on the lantern, or hangs from the hand in place of it.</param>
/// <param name="Hand">What the free hand holds, seen from that hand.</param>
/// <param name="Ground">What stands on the ground beside it.</param>
/// <param name="Off">What it takes off, a bit for each <see cref="CaretakerPiece"/>.</param>
public sealed record CaretakerOutfit(CaretakerPart Body, CaretakerPart Head, CaretakerPart Lantern, CaretakerPart Hand, CaretakerPart Ground, int Off)
{
    // How high the roof's golden ball reaches over the neck. What's higher needs more room under the bubble.
    private const float Ball = 5.4f;

    // How far down its own lantern hangs, in the lantern's units.
    private const float LanternDown = 7.3f;

    /// <summary>Gets how much taller it is with it, in the model's units.</summary>
    public float Taller { get; } = Head.Points.Length == 0 ? 0 : Math.Max(0, Head.Points.Max(p => p.Z) - Ball);

    /// <summary>Gets how much higher the hand holds what hangs from it, so that stays over the ground.</summary>
    public float Lift { get; } = Lantern.Points.Length == 0 ? 0 : Math.Max(0, -Lantern.Points.Min(p => p.Z) - LanternDown) * CaretakerFigure.LanternSize;

    /// <summary>Gets the middle of what stands beside it, on the ground.</summary>
    public Vector3 Beside { get; } = Ground.Points.Length == 0 ? default : new Vector3(Ground.Points.Average(p => p.X), Ground.Points.Average(p => p.Y), 0);

    /// <summary>Gets a value indicating whether there's something around its waist that its arms rest on.</summary>
    public bool Wide => TakesOff(CaretakerPiece.Belt);

    /// <summary>Gets the name of a season's file, or null when it wears its own scarf.</summary>
    public static string? File(CaretakerSeason season) => season switch
    {
        CaretakerSeason.Starlight => "starlight.bin",
        CaretakerSeason.Heavensturn => "heavensturn.bin",
        CaretakerSeason.Valentiones => "valentione.bin",
        CaretakerSeason.LittleLadies => "ladies.bin",
        CaretakerSeason.Hatching => "hatching.bin",
        CaretakerSeason.Moonfire => "moonfire.bin",
        CaretakerSeason.Rising => "rising.bin",
        CaretakerSeason.AllSaints => "allsaints.bin",
        _ => null,
    };

    /// <summary>Whether it takes a piece off.</summary>
    public bool TakesOff(CaretakerPiece piece) => (Off & (1 << (int)piece)) != 0;

    /// <summary>Reads an outfit's file.</summary>
    /// <exception cref="InvalidDataException">The file isn't an outfit.</exception>
    public static CaretakerOutfit Read(ReadOnlySpan<byte> file)
    {
        if (!file.StartsWith("CTO1"u8))
        {
            throw new InvalidDataException("This isn't one of Caretaker's outfits.");
        }

        try
        {
            var off = BinaryPrimitives.ReadUInt16LittleEndian(file[4..]);
            var rest = file[6..];
            return new CaretakerOutfit(CaretakerModel.Part(ref rest, true), CaretakerModel.Part(ref rest, true), CaretakerModel.Part(ref rest, true), CaretakerModel.Part(ref rest, true), CaretakerModel.Part(ref rest, true), off);
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            throw new InvalidDataException("Caretaker's outfit is cut short.", ex);
        }
    }
}
