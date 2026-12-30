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

    /// <summary>
    /// Gets how far down the bubble's lower edge has to be, so that its top is still on the screen. One that's taller than the
    /// screen keeps its lower end there, with its buttons and the field.
    /// </summary>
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

        return new CaretakerPlace(Vector2.Round(feet), mirrored, onRight, crowded, taller, size) { Least = MathF.Min(from.Y + bubble, to.Y - (2 * Edge * scale)) + (Edge * scale) };
    }

    /// <summary>
    /// Finds its place while EstateKeeper's window reaches out of the game's. Dalamud then gives that one a window of the
    /// system, which lies over everything in the game's, so Caretaker was hidden behind it (DalamudQA, 2026-12-30). Where it
    /// would be, it stands within that window instead.
    /// </summary>
    /// <param name="put">Where the player put its feet, or null to stand beside the window.</param>
    /// <param name="window">EstateKeeper's window.</param>
    /// <param name="over">The window of the system, which can hold others too.</param>
    /// <param name="stage">Where it can stand beside that: the game's window, or the screen it was put on.</param>
    /// <param name="screen">The screen.</param>
    /// <param name="scale">The UI scale.</param>
    /// <param name="bubble">How tall the bubble is now, in pixels, 0 for none.</param>
    /// <param name="taller">How much taller it is with what it wears.</param>
    /// <param name="size">How large the player made it.</param>
    /// <param name="unseen">Whether only the bubble shows.</param>
    /// <param name="dragged">Whether the player is moving the window right now. Where they put it, it then waits for that to pass.</param>
    /// <returns>Its place, and the part of the window it stands within, or null when it's clear of that.</returns>
    public static (CaretakerPlace Place, (Vector2 At, Vector2 Size)? Within) FindClear(
        Vector2? put, (Vector2 At, Vector2 Size) window, (Vector2 At, Vector2 Size) over, (Vector2 At, Vector2 Size) stage, (Vector2 At, Vector2 Size) screen, float scale, float bubble, float taller = 0, float size = 1, bool unseen = false, bool dragged = false)
    {
        var place = Find(put, window, stage, scale, bubble, taller, size);
        var covered = !unseen && Meets(place.Body(scale), over, scale);
        if (!covered && (bubble <= 0 || !Meets(place.Paper(scale, bubble, unseen), over, scale)))
        {
            return (place, null);
        }

        if (dragged && put is not null)
        {
            // Stepping aside from a window on its way over it, it went along with that until it had passed (Renomaly, 2026-12-30).
            // It shows in front once the window is behind all of it.
            var seen = (At: Vector2.Max(over.At, screen.At), To: Vector2.Min(over.At + over.Size, screen.At + screen.Size));
            return (place, (unseen || Inside(place.Body(scale))) && (bubble <= 0 || Inside(place.Paper(scale, bubble, unseen))) ? (seen.At, seen.To - seen.At) : null);

            bool Inside((Vector2 From, Vector2 To) it) => it.From.X >= seen.At.X && it.From.Y >= seen.At.Y && it.To.X <= seen.To.X && it.To.Y <= seen.To.Y;
        }

        // Only the bubble would be behind it: it goes to the other side.
        var turned = place with { Mirrored = !place.Mirrored };
        var (left, right) = turned.Paper(scale, bubble, unseen);
        if (!covered && !unseen && left.X >= stage.At.X && right.X <= stage.At.X + stage.Size.X && !Meets((left, right), over, scale))
        {
            return (turned, null);
        }

        // What of the window can be seen. The bar of a minimised one is too small to stand in, and so is what's left of one that
        // was dragged down over the screen's lower edge (DalamudQA, 2026-12-30): it steps aside then.
        var from = Vector2.Max(over.At, screen.At);
        var room = Vector2.Min(over.At + over.Size, screen.At + screen.Size) - from;
        var needs = new Vector2(HandSide + LanternSide, Tall + taller + (2 * Shadow)) * scale * size;
        var fits = room.X >= needs.X && room.Y >= needs.Y;
        if (!fits || room.Y < bubble + (2 * Edge * scale))
        {
            var (aside, hidden) = Aside(place);
            if (!fits || hidden <= 0)
            {
                return (aside, null);
            }
        }

        // That window can be narrow: it goes to the side with more room for the bubble, and makes way for it.
        place = Find(put, window, (from, room), scale, bubble, taller, size);
        turned = place with { Mirrored = !place.Mirrored };
        var (one, other) = (MakesWay(place, (from, room)), MakesWay(turned, (from, room)));
        return (MathF.Abs(other.Feet.X - place.Feet.X) < MathF.Abs(one.Feet.X - place.Feet.X) ? other : one, (from, room));

        // The nearest place around the window where that covers neither it nor its bubble, or as little of them as it can.
        (CaretakerPlace Place, float Hidden) Aside(CaretakerPlace now)
        {
            var own = scale * size;
            var (feet, end) = (now.Feet, over.At + over.Size);
            var best = (Place: now, Hidden: Hides(now));
            foreach (var at in new[]
            {
                feet with { Y = over.At.Y - (Shadow * own) },
                feet with { X = over.At.X - (LanternSide * own) },
                feet with { X = end.X + (HandSide * own) },
                feet with { Y = end.Y + ((Tall + taller) * own) },
            })
            {
                var found = Find(at, window, stage, scale, bubble, taller, size);
                foreach (var way in new[] { MakesWay(found, stage), MakesWay(found with { Mirrored = !found.Mirrored }, stage) })
                {
                    var hidden = Hides(way);
                    if (hidden < best.Hidden || (hidden <= best.Hidden && Vector2.Distance(way.Feet, feet) < Vector2.Distance(best.Place.Feet, feet)))
                    {
                        best = (way, hidden);
                    }
                }
            }

            return best;
        }

        // How much of it and its bubble the window covers, and how much of the bubble is off the stage.
        float Hides(CaretakerPlace it)
        {
            var paper = it.Paper(scale, bubble, unseen);
            var (left, right) = (stage.At.X, stage.At.X + stage.Size.X);
            return (unseen ? 0 : Covered(it.Body(scale))) + (bubble <= 0 ? 0 : Covered(paper) + ((MathF.Max(0, left - paper.From.X) + MathF.Max(0, paper.To.X - right)) * bubble));
        }

        float Covered((Vector2 From, Vector2 To) it)
        {
            var shared = Vector2.Min(it.To, over.At + over.Size) - Vector2.Max(it.From, over.At);
            return Meets(it, over, scale) ? shared.X * shared.Y : 0;
        }

        // It steps aside for its bubble where that would leave the room.
        CaretakerPlace MakesWay(CaretakerPlace it, (Vector2 At, Vector2 Size) inside)
        {
            if (bubble <= 0 || unseen)
            {
                return it;
            }

            var (start, end) = it.Paper(scale, bubble, unseen);
            var (first, last) = (inside.At.X, inside.At.X + inside.Size.X);
            var way = MathF.Max(0, first + (Edge * scale) - start.X) - MathF.Max(0, end.X - (last - (Edge * scale)));
            var least = first + (HandSide * scale * size);
            return it with { Feet = it.Feet with { X = Math.Clamp(MathF.Round(it.Feet.X + way), least, MathF.Max(least, last - (LanternSide * scale * size))) } };
        }
    }

    // It may reach over the window's edge a little, as it does when it stands beside it.
    private static bool Meets((Vector2 From, Vector2 To) one, (Vector2 At, Vector2 Size) over, float scale) =>
        one.From.X + (Overlap * scale) < over.At.X + over.Size.X && one.To.X - (Overlap * scale) > over.At.X && one.From.Y < over.At.Y + over.Size.Y && one.To.Y > over.At.Y;

    private (Vector2 From, Vector2 To) Paper(float scale, float bubble, bool unseen)
    {
        var (at, corner) = unseen ? Alone(scale) : Bubble(scale);
        var size = new Vector2(BubbleWide * scale, bubble);
        return (at - (size * corner), at - (size * corner) + size);
    }

    private Vector2 Low(Vector2 corner) => corner with { Y = MathF.Max(corner.Y, Least) };
}
