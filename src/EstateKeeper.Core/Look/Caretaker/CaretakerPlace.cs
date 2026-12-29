using System.Numerics;

namespace EstateKeeper.Core.Look.Caretaker;

/// <summary>
/// Where Caretaker stands on the screen, with its bubble over it. Beside EstateKeeper's window while there's room, or where
/// the player put it. Every size here is at 100% UI scale, for Caretaker as large as it comes.
/// </summary>
/// <param name="Feet">The middle of its feet.</param>
/// <param name="Mirrored">Whether the bubble goes to the left of it and not to the right.</param>
/// <param name="PageOnRight">Whether the window is on its right.</param>
/// <param name="BubbleBeside">Whether the bubble stands beside it, because there's no room over it.</param>
/// <param name="Taller">How much taller it is than without an outfit, like with bunny ears.</param>
/// <param name="Size">How large the player made it, 1 for as it comes. Its bubble stays as it is, so the words can be read.</param>
public readonly record struct CaretakerPlace(Vector2 Feet, bool Mirrored, bool PageOnRight, bool BubbleBeside, float Taller = 0, float Size = 1)
{
    /// <summary>How many pixels one of the model's units is.</summary>
    public const float Unit = 23.3f;

    /// <summary>How wide the bubble is.</summary>
    public const float BubbleWide = 366;

    /// <summary>How small and how large the player can make it, in percent, and how much one turn of the wheel is.</summary>
    public const int Smallest = 60, Largest = 160, Notch = 10;

    /// <summary>Gets how far down the bubble's lower edge has to be, so that its top is still on the screen.</summary>
    public float Least { get; init; } = float.MinValue;

    // From the middle of its feet: how high the bubble's lower edge is, where the bubble starts, and what the figure itself
    // needs around it, with its shadow under it.
    private const float BubbleUp = 232, BubbleAfter = -42, LanternSide = 126, HandSide = 104, Tall = 216, Shadow = 8;

    // How far it reaches over the window's edge when it stands beside it, how far things stay away from the screen's, and how near
    // to its own place it counts as put back there.
    private const float Overlap = 12, Edge = 8, Near = 70;

    // How far its feet are from the window it stands beside: its left hand reaches over that a little.
    private const float Beside = 82;

    /// <summary>Gets where the bubble's lower corner is while nobody stands under it, and which of its corners that is.</summary>
    /// <param name="scale">The UI scale.</param>
    public (Vector2 At, Vector2 Corner) Alone(float scale) =>
        (Low(Feet + (new Vector2(Mirrored ? LanternSide : -Beside, Shadow) * scale * Size)), new Vector2(Mirrored ? 1 : 0, 1));

    /// <summary>Gets where the bubble's corner next to Caretaker is, and which of its corners that is: 0 for left or top, 1 for right or bottom.</summary>
    /// <param name="scale">The UI scale.</param>
    public (Vector2 At, Vector2 Corner) Bubble(float scale) => (BubbleBeside, Mirrored) switch
    {
        (true, false) => (Low(Feet + (new Vector2(LanternSide + 14, -16) * scale * Size)), new Vector2(0, 1)),
        (true, true) => (Low(Feet + (new Vector2(-HandSide - 14, -16) * scale * Size)), new Vector2(1, 1)),
        (false, false) => (Feet + (new Vector2(BubbleAfter, -BubbleUp - Taller) * scale * Size), new Vector2(0, 1)),
        _ => (Feet + (new Vector2(-BubbleAfter, -BubbleUp - Taller) * scale * Size), new Vector2(1, 1)),
    };

    /// <summary>Gets how high the end of the bubble's tail is while the bubble stands beside it: the same when the bubble had to go lower.</summary>
    /// <param name="scale">The UI scale.</param>
    public float TailEnd(float scale) => Feet.Y - (16 * scale * Size) - (36 * scale);

    /// <summary>Gets where the figure takes the mouse: its body, its head and its lantern.</summary>
    /// <param name="scale">The UI scale.</param>
    public (Vector2 From, Vector2 To) Body(float scale) => (Feet + (new Vector2(-72, -Tall) * scale * Size), Feet + (new Vector2(LanternSide - 6, 0) * scale * Size));

    /// <summary>Whether it's about where it stands by itself, beside the window.</summary>
    /// <param name="feet">Where its feet are.</param>
    /// <param name="window">EstateKeeper's window, or null while it's closed.</param>
    /// <param name="screen">The game's window, or null when EstateKeeper's was taken out of it.</param>
    /// <param name="scale">The UI scale.</param>
    /// <param name="size">How large the player made it.</param>
    public static bool IsHome(Vector2 feet, (Vector2 At, Vector2 Size)? window, (Vector2 At, Vector2 Size)? screen, float scale, float size = 1) =>
        window is not null && Vector2.Distance(feet, Find(null, window, screen, scale, 0, 0, size).Feet) <= Near * scale;

    /// <summary>Finds its place.</summary>
    /// <param name="put">Where the player put its feet, or null to stand beside the window.</param>
    /// <param name="window">EstateKeeper's window, or null while it's closed.</param>
    /// <param name="screen">The game's window, or null when EstateKeeper's was taken out of it.</param>
    /// <param name="scale">The UI scale.</param>
    /// <param name="bubble">How tall the bubble is now, in pixels.</param>
    /// <param name="taller">How much taller it is with what it wears.</param>
    /// <param name="size">How large the player made it.</param>
    public static CaretakerPlace Find(Vector2? put, (Vector2 At, Vector2 Size)? window, (Vector2 At, Vector2 Size)? screen, float scale, float bubble, float taller = 0, float size = 1)
    {
        // Of the figure, which has its own size, and of the bubble.
        var own = scale * size;
        var tall = (Tall + taller) * own;
        var (from, to) = screen is { } s ? (s.At, s.At + s.Size) : (new Vector2(float.MinValue), new Vector2(float.MaxValue));
        var reach = ((BubbleWide + Edge) * scale) + (BubbleAfter * own);
        var under = (Shadow * own) + (Edge * scale);
        Vector2 feet;
        bool mirrored;
        if (put is { } at)
        {
            var least = from + new Vector2(HandSide * own, tall);
            feet = Vector2.Clamp(at, least, Vector2.Max(least, to - new Vector2(LanternSide * own, under)));
            mirrored = feet.X + reach > to.X && feet.X - reach >= from.X;
        }
        else if (window is var (corner, wide))
        {
            var end = corner + wide;
            var beside = end.X + (Beside * own) - (Overlap * scale);
            var before = corner.X - (LanternSide * own) + (Overlap * scale);
            var down = Math.Clamp(end.Y - (Shadow * own), from.Y + tall, Math.Max(from.Y + tall, to.Y - under));
            (feet, mirrored) = beside + reach <= to.X ? (new Vector2(beside, down), false)
                : before - reach >= from.X ? (new Vector2(before, down), true)
                : (new Vector2(Math.Max(Math.Min(end.X, to.X) - reach - (8 * scale), from.X + (HandSide * own)), down), false);
        }
        else
        {
            // By itself, in the screen's corner.
            (feet, mirrored) = (new Vector2(to.X - reach - (24 * scale), to.Y - (40 * scale)), false);
        }

        var onRight = window is var (place, whole) && place.X + (whole.X / 2) > feet.X;
        var crowded = feet.Y - ((BubbleUp + taller) * own) - bubble < from.Y;
        if (crowded)
        {
            mirrored = feet.X + ((LanternSide + 14) * own) + ((BubbleWide + Edge) * scale) > to.X;
        }

        return new CaretakerPlace(Vector2.Round(feet), mirrored, onRight, crowded, taller, size) { Least = from.Y + (Edge * scale) + bubble };
    }

    private Vector2 Low(Vector2 corner) => corner with { Y = MathF.Max(corner.Y, Least) };
}
