using System.Globalization;
using System.Numerics;

namespace EstateKeeper.Core.Look.Props;

/// <content>The things for plots and prices.</content>
public static partial class PropScene
{
    private static readonly PropSheet Scope = new("prop-scope", 2);
    private static readonly PropSheet Camera = new("prop-camera", 2);
    private static readonly PropSheet Stall = new("prop-stall", 4);

    // Where the notes are pinned on the sign, and how they're turned.
    private static readonly (float X, float Y, float Turn)[] Notes = [(-12, -6, -6), (3, -8, 5), (17, -5, -4), (-9, 10, 4), (6, 11, -7), (19, 10, 8), (-3, 2, 12), (12, 3, -12)];

    private static IReadOnlyList<PropSheet> PlotSheets => [Scope, Camera, Stall];

    // The post, and the board that hangs on it with whatever is on that.
    private static void OnSign(PropPainter p, float time, Action onBoard)
    {
        var up = Pop(time / 0.6f);
        p.Part(Sign[0], tall: up);
        using var board = p.Group(turn: Sin(time * 2.1f) * 2.5f, aroundX: 45, aroundY: 1, shown: Math.Min(1, up));
        p.Part(Sign[1]);
        onBoard();
    }

    private static void NotesBlownAway(PropPainter p, float time) => OnSign(p, time, () =>
    {
        // Each note is an entry. Two stay, and the wind takes the others.
        for (var i = 0; i < 6; i++)
        {
            var (x, y, turn) = Notes[i];
            var gone = i > 1 ? Step(time, 1 + (i * 0.35f), 1.5f) : 0;
            p.Part(Sign[3], x: 5 + x + (gone * (90 + (i * 8))), y: y + 1 - (gone * (46 + (i * 6))) + (Sin(gone * 9) * 6), turn: turn + (gone * 260), aroundY: 35, shown: 1 - Step(gone, 0.65f, 0.35f));
        }
    });

    private static void NotesPinnedOn(PropPainter p, float time) => OnSign(p, time, () =>
    {
        for (var i = 0; i < Notes.Length; i++)
        {
            var (x, y, turn) = Notes[i];
            var on = i > 1 ? Step(time, 0.7f + (i * 0.4f), 0.35f) : 1;
            var size = 2.2f - (1.2f * on);
            p.Part(Sign[3], x: 5 + x, y: y + 1, turn: turn, wide: size, tall: size, aroundY: 35, shown: on);
        }
    });

    private static void StarOnSign(PropPainter p, float time, PropAbout about) => OnSign(p, time, () =>
    {
        p.Words("FOR SALE", 45, 25, 8, new Rgb(0x8A, 0x4A, 0x30));
        if (about.Price is { } price)
        {
            p.Words(price, 45, 45, 11, new Rgb(0x4A, 0x2C, 0x1C));
        }

        if (time > 1)
        {
            var down = Bounce((time - 1) / 0.7f);
            p.Part(Sign[4], x: 28, y: -22 - (50 * (1 - down)), turn: (180 * (1 - down)) + (Sin(time * 3) * 8), wide: 0.8f, tall: 0.8f, aroundY: 35);
        }
    });

    private static void Telescope(PropPainter p, float time, PropAbout about)
    {
        // It looks for it, and then holds still.
        var turn = -34 + (22 * (1 - Step(time, 0.3f, 1))) + (Sin(time * 1.1f) * 2 * (1 - Step(time, 2.4f, 0.4f)));
        p.Part(Scope[1], turn: turn, aroundY: 48);
        p.Part(Scope[0]);
        var found = Pop((time - 1.7f) / 0.6f);
        if (found <= 0)
        {
            return;
        }

        using (p.Group(wide: found, tall: found, aroundX: 20, aroundY: 26))
        {
            Disc(p, 2, 18, 26.5f, new Rgb(0x7D, 0x51, 0x19));
            Disc(p, 2, 18, 25, new Rgb(0xDC, 0xA4, 0x43));
            p.Place(PropPlace.Disc, about.District, -20, -4, 44, 44);
        }

        p.Spark(33, -4, 7, Math.Min(1, found) * MathF.Abs(Sin(time * 2.2f)));
        p.Spark(-24, 42, 6, Math.Min(1, found) * MathF.Abs(Sin((time * 2.2f) + 1)));
    }

    // A round shape that gets smaller with the group it's in, which a dot doesn't.
    private static void Disc(PropPainter p, float x, float y, float round, Rgb colour)
    {
        var corners = new Vector2[40];
        for (var i = 0; i < corners.Length; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / corners.Length);
            corners[i] = new Vector2(x + (round * cos), y + (round * sin));
        }

        p.Fill(colour, 1, corners);
    }

    private static void Photo(PropPainter p, float time)
    {
        var click = 1 - (0.03f * Bump((time - 0.7f) / 0.3f));
        p.Part(Camera[0], wide: click, tall: click, aroundY: 70);
        var slides = Step(time, 1.2f, 0.9f);
        if (slides > 0)
        {
            var size = 0.45f + (0.5f * slides);
            p.Part(Camera[1], x: -22 * slides, y: (56 * slides) - 8, turn: -10 * slides, wide: size, tall: size, aroundY: 35, shown: Math.Min(1, slides * 3));

            // The picture comes up in the print once it lies still.
            var develops = Step(time, 2.2f, 1.8f);
            if (develops > 0)
            {
                using var print = p.Group(x: -22, y: 48, turn: -10, wide: 0.95f, tall: 0.95f, aroundY: 35);
                Print(p, develops);
            }
        }

        if (time is > 0.8f and < 1.25f)
        {
            var flash = 1 - ((time - 0.8f) / 0.45f);
            p.Glow(37, 21, 20 + (90 * flash), new Rgb(255, 255, 255), flash);
            p.Dot(37, 21, 16 * flash, new Rgb(255, 255, 255), flash);
        }
    }

    // A small plot: the sky, two hills, a tree and the ground, inside the print's window.
    private static void Print(PropPainter p, float shown)
    {
        p.Fill(new Rgb(0x9C, 0xCD, 0xE4), shown, new(16, 14), new(58, 14), new(58, 48), new(16, 48));
        p.Fill(new Rgb(0xF4, 0xE3, 0xB4), shown, new(16, 28), new(58, 28), new(58, 48), new(16, 48));
        p.Fill(new Rgb(0x7F, 0xB4, 0xB4), shown, new(16, 34), new(24, 28), new(33, 27), new(42, 32), new(46, 40), new(16, 40));
        p.Fill(new Rgb(0x6A, 0xA0, 0xA2), shown, new(34, 40), new(41, 32), new(50, 29), new(58, 31), new(58, 40));
        p.Fill(new Rgb(0x7D, 0xA8, 0x55), shown, new(16, 39), new(37, 37), new(58, 39), new(58, 48), new(16, 48));
        p.Fill(new Rgb(0x7A, 0x4B, 0x2C), shown, new(24.5f, 30), new(26.5f, 30), new(27, 42), new(24, 42));
        p.Fill(new Rgb(0x4F, 0x82, 0x3E), shown, new(20, 29), new(20, 24), new(23, 20), new(28, 20), new(31, 24), new(31, 29), new(28, 32), new(23, 32));
        p.Fill(new Rgb(0xB5, 0x48, 0x3C), shown, new(40, 38), new(53, 38), new(53, 41), new(40, 41));
        p.Fill(new Rgb(0xEC, 0xD9, 0xB0), shown, new(41, 34), new(52, 34), new(52, 38), new(41, 38));
    }

    private static void PriceTag(PropPainter p, float time, PropAbout about)
    {
        using (p.Group(wide: 0.9f, tall: 0.9f, aroundX: 30))
        {
            p.Part(Stall[0], tall: Pop(time / 0.55f));
            p.Part(Stall[1], shown: Step(time, 0.4f, 0.3f));
        }

        // The tag turns around: the old price in front, and how much less it is at the back.
        var turned = MathF.Cos(MathF.PI * Gentle((time - 1.6f) / 0.7f));
        var behind = turned < 0;
        using (p.Group(y: 22 - (60 * (1 - Step(time, 0.6f, 0.5f))), turn: Sin(time * 2.6f) * 5, wide: 0.86f * MathF.Max(MathF.Abs(turned), 0.02f), tall: 0.86f, aroundY: 30, shown: Step(time, 0.6f, 0.3f)))
        {
            p.Part(Stall[behind ? 3 : 2]);
            if (behind)
            {
                p.Words(about.Off is { } off ? string.Create(CultureInfo.InvariantCulture, $"-{off}%") : "cheaper", 37, 36, about.Off is null ? 9 : 14, new Rgb(0x2F, 0x6A, 0x35));
            }
            else if (about.Price is { } was)
            {
                // A long price gets smaller letters, so it stays on the tag.
                p.Words(was, 37, 36, Math.Min(13, 74f / was.Length), new Rgb(0x6B, 0x4A, 0x2C));
            }
        }

        var green = new Rgb(0xC9, 0xF0, 0xB4);
        p.Spark(6, 34, 6, Bump((time - 2.3f) / 0.6f), green);
        p.Spark(70, 30, 7, Bump((time - 2.5f) / 0.6f), green);
    }
}
