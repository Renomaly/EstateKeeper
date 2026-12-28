using System.Numerics;

namespace EstateKeeper.Core.Look.Caretaker;

/// <summary>
/// Where Caretaker stands on the screen, with the field for questions under its feet and its bubble over it. Beside
/// EstateKeeper's window while there's room, or where the player put it. Every size here is at 100% UI scale.
/// </summary>
/// <param name="Feet">The middle of its feet.</param>
/// <param name="Mirrored">Whether the field and the bubble go to the left of it and not to the right.</param>
/// <param name="PageOnRight">Whether the window is on its right.</param>
/// <param name="BubbleBeside">Whether the bubble stands beside it, because there's no room over it.</param>
/// <param name="Taller">How much taller it is than without an outfit, like with bunny ears.</param>
public readonly record struct CaretakerPlace(Vector2 Feet, bool Mirrored, bool PageOnRight, bool BubbleBeside, float Taller = 0)
{
    /// <summary>How many pixels one of the model's units is.</summary>
    public const float Unit = 23.3f;

    /// <summary>How wide the field is.</summary>
    public const float FieldWide = 406;

    /// <summary>How tall the field is.</summary>
    public const float FieldTall = 42;

    /// <summary>How wide the bubble is.</summary>
    public const float BubbleWide = 366;

    // From the middle of its feet: how far the field starts before it, how far down it goes, how high the bubble's lower edge
    // is, where the bubble starts, and what the figure itself needs around it.
    private const float FieldBefore = 82, BubbleUp = 232, BubbleAfter = -42, LanternSide = 126, HandSide = 104, Tall = 216;

    // How far it reaches over the window's edge when it stands beside it, and how far things stay away from the screen's.
    private const float Overlap = 12, Edge = 8;

    /// <summary>Gets the field's corners on the screen.</summary>
    /// <param name="scale">The UI scale.</param>
    public (Vector2 From, Vector2 To) Field(float scale)
    {
        var left = Mirrored ? LanternSide - FieldWide : -FieldBefore;
        return (Feet + (new Vector2(left, -4) * scale), Feet + (new Vector2(left + FieldWide, FieldTall - 4) * scale));
    }

    /// <summary>Gets where the bubble's corner next to Caretaker is, and which of its corners that is: 0 for left or top, 1 for right or bottom.</summary>
    /// <param name="scale">The UI scale.</param>
    public (Vector2 At, Vector2 Corner) Bubble(float scale) => (BubbleBeside, Mirrored) switch
    {
        (true, false) => (Feet + (new Vector2(LanternSide + 14, -16) * scale), new Vector2(0, 1)),
        (true, true) => (Feet + (new Vector2(-HandSide - 14, -16) * scale), new Vector2(1, 1)),
        (false, false) => (Feet + (new Vector2(BubbleAfter, -BubbleUp - Taller) * scale), new Vector2(0, 1)),
        _ => (Feet + (new Vector2(-BubbleAfter, -BubbleUp - Taller) * scale), new Vector2(1, 1)),
    };

    /// <summary>Gets where the figure takes the mouse: its body, its head and its lantern.</summary>
    /// <param name="scale">The UI scale.</param>
    public (Vector2 From, Vector2 To) Body(float scale) => (Feet + (new Vector2(-72, -Tall) * scale), Feet + (new Vector2(LanternSide - 6, 0) * scale));

    /// <summary>Finds its place.</summary>
    /// <param name="put">Where the player put its feet, or null to stand beside the window.</param>
    /// <param name="window">EstateKeeper's window, or null while it's closed.</param>
    /// <param name="screen">The game's window, or null when EstateKeeper's was taken out of it.</param>
    /// <param name="scale">The UI scale.</param>
    /// <param name="bubble">How tall the bubble is now, in pixels.</param>
    /// <param name="taller">How much taller it is with what it wears.</param>
    public static CaretakerPlace Find(Vector2? put, (Vector2 At, Vector2 Size)? window, (Vector2 At, Vector2 Size)? screen, float scale, float bubble, float taller = 0)
    {
        var tall = Tall + taller;
        var (from, to) = screen is { } s ? (s.At, s.At + s.Size) : (new Vector2(float.MinValue), new Vector2(float.MaxValue));
        var right = (FieldWide - FieldBefore + Edge) * scale;
        var left = (FieldWide - LanternSide + Edge) * scale;
        Vector2 feet;
        bool mirrored;
        if (put is { } at)
        {
            feet = Vector2.Clamp(at, from + (new Vector2(HandSide, tall) * scale), Vector2.Max(from + (new Vector2(HandSide, tall) * scale), to - (new Vector2(LanternSide, FieldTall + Edge - 4) * scale)));
            mirrored = feet.X + right > to.X && feet.X - left >= from.X;
        }
        else if (window is var (corner, size))
        {
            var end = corner + size;
            var beside = end.X + ((FieldBefore - Overlap) * scale);
            var before = corner.X - ((LanternSide - Overlap) * scale);
            var down = Math.Clamp(end.Y - (38 * scale), from.Y + (tall * scale), Math.Max(from.Y + (tall * scale), to.Y - ((FieldTall + Edge - 4) * scale)));
            (feet, mirrored) = beside + right <= to.X ? (new Vector2(beside, down), false)
                : before - left >= from.X ? (new Vector2(before, down), true)
                : (new Vector2(Math.Max(Math.Min(end.X, to.X) - right - (8 * scale), from.X + (HandSide * scale)), down), false);
        }
        else
        {
            // By itself, in the screen's corner.
            (feet, mirrored) = (new Vector2(to.X - right - (24 * scale), to.Y - ((FieldTall + 40) * scale)), false);
        }

        var onRight = window is var (place, whole) && place.X + (whole.X / 2) > feet.X;
        var crowded = feet.Y - ((BubbleUp + taller) * scale) - bubble < from.Y;
        if (crowded)
        {
            mirrored = feet.X + ((LanternSide + 14 + BubbleWide + Edge) * scale) > to.X;
        }

        return new CaretakerPlace(Vector2.Round(feet), mirrored, onRight, crowded, taller);
    }
}
