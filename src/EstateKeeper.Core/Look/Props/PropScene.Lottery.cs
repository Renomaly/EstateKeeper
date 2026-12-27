using System.Globalization;
using System.Numerics;

namespace EstateKeeper.Core.Look.Props;

/// <content>The lottery's things.</content>
public static partial class PropScene
{
    private static readonly Rgb Sand = new(0xE8, 0xB6, 0x5A);
    private static readonly PropSheet Glass = new("prop-hourglass", 1);
    private static readonly PropSheet Drum = new("prop-drum", 2);
    private static readonly PropSheet Ticket = new("prop-ticket", 2);
    private static readonly PropSheet Box = new("prop-box", 2);
    private static readonly PropSheet Post = new("prop-letter", 6);
    private static readonly PropSheet Key = new("prop-key", 3);
    private static readonly PropSheet Sign = new("prop-sign", 5);
    private static readonly PropSheet Jar = new("prop-jar", 3);

    private static IReadOnlyList<PropSheet> LotterySheets => [Glass, Drum, Ticket, Box, Post, Key, Sign, Jar];

    private static void Hourglass(PropPainter p, float time, float left)
    {
        p.Part(Table[0]);
        using var turned = p.Group(turn: 180 * (1 - Step(time, 0.35f, 0.75f)), aroundY: 36);

        // The sand above gets lower and the heap below grows, as the card's time runs out.
        var (above, heap) = (17 * left, MathF.Sqrt(1 - left));
        var wide = 14 * (0.3f + (0.7f * left));
        p.Fill(Sand, 1, new(37 - wide, 33 - above), new(37 + wide, 33 - above), new(38.4f, 35), new(37, 36.5f), new(35.6f, 35));
        if (left > 0 && time > 1.1f)
        {
            p.Line(Gold, 1.3f, 1, new(37, 35), new(37, 61));
        }

        p.Fill(Sand, 1, new(37 - (15 * heap), 61.5f), new(37 - (7 * heap), 61.5f - (11 * heap * heap)), new(37, 61.5f - (15 * heap * heap)), new(37 + (7 * heap), 61.5f - (11 * heap * heap)), new(37 + (15 * heap), 61.5f));
        p.Part(Glass[0]);
    }

    private static void RaffleDrum(PropPainter p, float time)
    {
        p.Part(Table[0]);
        p.Part(Drum[0]);

        // It turns fast at first, and slower once the ticket is out.
        var slow = Math.Max(0, time - 2.4f);
        p.Part(Drum[1], turn: (150 * Math.Min(time, 2.4f)) + (40 * slow) + (110 * (1 - MathF.Exp(-slow))), aroundY: 36);
        var shown = Step(time, 1.5f, 0.7f);
        if (shown <= 0)
        {
            return;
        }

        var sway = Sin(time * 2.4f) * 4;
        var size = 0.35f + (0.45f * shown);
        p.Part(Ticket[0], x: 4 + (14 * shown), y: -14 - (50 * shown) + sway, turn: -24 + (18 * shown), wide: size, tall: size, aroundY: 53, shown: Math.Min(1, shown * 3));
        p.Spark(84, -14 + sway, 7, shown * MathF.Abs(Sin(time * 3)));
        p.Spark(22, -22 + sway, 5, shown * MathF.Abs(Sin((time * 3) + 1)));
    }

    private static void BallotBox(PropPainter p, float time, PropAbout about)
    {
        var fall = -60 + (34 * Step(time, 0.4f, 0.6f)) + (46 * Step(time, 1.5f, 0.9f));
        p.Part(Table[0]);
        p.Part(Box[0]);

        // The ticket goes into the slot, so nothing of it shows below that.
        using (p.Cut(-30, -80, 104, 34))
        {
            p.Part(Ticket[0], y: fall, turn: 4 * Sin(time * 3) * (1 - Step(time, 1.2f, 0.3f)), wide: 0.82f, tall: 0.82f, aroundY: 53);
            if (about.Number is { } number)
            {
                p.Words(number.ToString(CultureInfo.InvariantCulture), 31, 53 + fall, 13, Red);
            }
        }

        p.Part(Box[1], tall: 1 + (0.05f * Bump((time - 2.4f) / 0.4f)), aroundY: 70);
        p.Spark(8, 18, 7, Bump((time - 2.4f) / 0.6f));
        p.Spark(68, 16, 8, Bump((time - 2.6f) / 0.6f));
        p.Spark(38, 8, 6, Bump((time - 2.8f) / 0.6f));
    }

    private static void Letter(PropPainter p, float time)
    {
        const float fold = 27;
        p.Part(Table[0]);
        var open = Step(time, 1.4f, 0.45f);
        using (p.Group(y: -60 * (1 - Bounce(time / 0.9f))))
        {
            p.Part(Post[0]);
            if (open >= 0.5f)
            {
                p.Part(Post[2], tall: (open - 0.5f) * 2, aroundY: fold);

                // The letter comes up from behind the envelope's front.
                using (p.Cut(-20, -80, 94, 60))
                {
                    p.Part(Post[5], y: 4 - (30 * Pop((time - 1.8f) / 0.8f)));
                }
            }

            p.Part(Post[1]);
            if (open < 0.5f)
            {
                p.Part(Post[3], tall: 1 - (open * 2), aroundY: fold);
                p.Part(Post[4], wide: 1 - (open * 0.8f), tall: 1 - (open * 0.8f), aroundY: 49, shown: 1 - open);
            }
        }

        p.Spark(6, 0, 7, Bump((time - 2.3f) / 0.7f));
        p.Spark(72, -10, 8, Bump((time - 2.6f) / 0.7f));
    }

    private static void Fireworks(PropPainter p, float time, PropAbout about)
    {
        Rocket(p, time - 0.5f, 2, 4, 24, new Rgb(0xFF, 0xD3, 0x6A));
        Rocket(p, time - 1.1f, 74, -8, 26, new Rgb(0xF5, 0x9A, 0x86));
        Rocket(p, time - 1.8f, 36, -16, 22, new Rgb(0x9A, 0xD7, 0xE6));
        var up = Pop(time / 0.9f);
        using var island = p.Group(y: Sin(time * 1.6f) * 2, wide: up, tall: up, aroundY: 118);
        p.Place(PropPlace.Island, about.District, -38, 26, 150);
    }

    private static void Rocket(PropPainter p, float time, float x, float y, float reach, Rgb colour)
    {
        const int rays = 14;
        var since = time % 2.6f;
        if (time < 0 || since > 1.5f)
        {
            return;
        }

        var far = reach * (1 - MathF.Pow(1 - Math.Clamp(since / 1.1f, 0, 1), 3));
        var shown = 1 - Step(since, 0.7f, 0.8f);
        var middle = new Vector2(x, y + (since * since * 4));
        for (var i = 0; i < rays; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / rays);
            var way = new Vector2(sin, -cos) * far;
            p.Line(colour, 1.7f, shown, middle + (way * 0.45f), middle + way);
            p.Dot(middle.X + way.X, middle.Y + way.Y, 1.6f, new Rgb(0xFF, 0xF6, 0xD8), shown);
        }
    }

    private static void FallingTicket(PropPainter p, float time)
    {
        // Like a leaf: from side to side, less and less, until it lies on the table.
        var down = Gentle(time / 3.6f);
        var lies = Step(time, 3.3f, 0.5f);
        var aside = 26 * Sin(down * MathF.PI * 3) * (1 - (down * 0.6f));
        p.Part(Table[0]);
        p.Part(
            Ticket[0],
            x: aside * (1 - lies),
            y: -108 + (118 * down) + (lies * 2),
            turn: (22 * MathF.Cos(down * MathF.PI * 3) * (1 - lies)) - (6 * lies),
            wide: 0.86f,
            tall: 0.86f * (1 - (0.45f * lies)),
            aroundY: 53);
    }

    private static void KeyAndCandle(PropPainter p, float time)
    {
        p.Part(Table[0]);
        p.Part(Key[0], x: -16);
        p.Part(Key[1], x: -16, turn: 16 * Sin(time * 3.2f) * MathF.Max(0.25f, MathF.Exp(-time * 0.16f)), aroundY: 12);
        p.Part(Key[2], x: 26);
        Flame(p, 63, 26, time);
    }

    private static void Flame(PropPainter p, float x, float y, float time)
    {
        var lean = (Sin(time * 9) * 1.2f) + (Sin(time * 23) * 0.7f);
        var tall = 13 + (Sin(time * 13) * 1.3f);
        p.Glow(x, y - 6, 40, new Rgb(0xFF, 0xDC, 0x92), 0.55f + (0.06f * Sin(time * 17)));
        Drop(p, x, y, 4.2f, tall, lean, new Rgb(0xFF, 0xB3, 0x47));
        Drop(p, x, y - 0.5f, 2.2f, tall * 0.6f, lean / 2, new Rgb(0xFF, 0xF3, 0xC2));
    }

    // A drop that stands on its round side.
    private static void Drop(PropPainter p, float x, float y, float half, float tall, float lean, Rgb colour) =>
        p.Fill(
            colour,
            1,
            new(x + lean, y - tall),
            new(x + (half * 0.65f) + (lean / 2), y - (tall * 0.6f)),
            new(x + half, y - (tall * 0.3f)),
            new(x + (half * 0.6f), y - (tall * 0.06f)),
            new(x, y),
            new(x - (half * 0.6f), y - (tall * 0.06f)),
            new(x - half, y - (tall * 0.3f)),
            new(x - (half * 0.65f) + (lean / 2), y - (tall * 0.6f)));

    private static void YoursSign(PropPainter p, float time)
    {
        var up = Pop(time / 0.6f);
        p.Part(Sign[0], tall: up);
        p.Part(Sign[1], turn: (4 * Bump((time - 0.95f) / 0.5f)) + (Sin(time * 2) * 1.5f), aroundX: 45, aroundY: 1, shown: up);
        var on = Step(time, 1.5f, 0.18f);
        if (on > 0)
        {
            var size = 2.2f - (1.2f * on);
            using var board = p.Group(turn: -9, wide: size, tall: size, aroundX: 45, aroundY: 36, shown: on);
            p.Part(Sign[2], x: 8);
            p.Words("YOURS", 45, 37, 12, new Rgb(0xFF, 0xF0, 0xD8));
        }

        for (var i = 0; i < 6; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / 6);
            p.Spark(45 + (46 * sin), 36 - (34 * cos), 7, Bump((time - 1.65f - (i * 0.06f)) / 0.6f));
        }
    }

    // Where each coin lies in the jar.
    private static (float X, float Y) Lying(int coin) => (-16 + (coin % 3 * 16) + (coin / 3 % 2 * 3), 24 - (coin / 3 * 7));

    private static void SavingsJar(PropPainter p, float time)
    {
        p.Part(Table[0]);
        p.Part(Jar[0]);
        for (var i = 0; i < 9; i++)
        {
            var falls = Math.Clamp((time - 0.4f - (i * 0.28f)) / 0.55f, 0, 1);
            if (falls <= 0)
            {
                continue;
            }

            var (x, y) = Lying(i);
            var lies = falls >= 1;
            var hop = lies ? 4 * Bump((time - 0.95f - (i * 0.28f)) / 0.3f) : 0;
            p.Part(Jar[2], x: x, y: y - (100 * (1 - (falls * falls))) - hop, turn: lies ? 0 : falls * 200, tall: lies ? 0.62f : 1, aroundY: 36);
        }

        p.Part(Jar[1]);
        p.Spark(8, 14, 7, Bump((time - 3.4f) / 0.6f));
        p.Spark(70, 8, 8, Bump((time - 3.7f) / 0.6f));
    }

    private static void RattlingJar(PropPainter p, float time)
    {
        var since = time % 3;
        var strong = since < 0.8f ? 1 - (since / 0.8f) : 0;
        p.Part(Table[0]);
        using (p.Group(turn: Sin(since * 42) * 3.4f * strong, aroundY: 70))
        {
            p.Part(Jar[0]);
            for (var i = 0; i < 9; i++)
            {
                var (x, y) = Lying(i);
                p.Part(Jar[2], x: x, y: y - (MathF.Abs(Sin(since * 11)) * 4.5f * strong * ((i / 3) + 1)), tall: 0.62f, aroundY: 36);
            }

            p.Part(Jar[1]);
        }

        Shaking(p, Amber, strong, 14);
    }

    private static void Stamp(PropPainter p, float time)
    {
        var aside = Step(time, 1.4f, 0.7f);
        p.Part(Table[0]);
        p.Part(Ticket[0], x: -1, y: 3, wide: 1.25f, tall: 0.62f * 1.25f, aroundY: 66);
        if (time > 1.05f)
        {
            p.Outline(Red, 1.8f, 33, 58, 24, 9, -10, 0.6f);
            p.Words("ENTERED", 33, 58, 9.5f, Red, turn: -7, tall: 0.7f);
        }

        // It goes up and aside again, and stays clear of the words beside it (DalamudQA on PR 151).
        var down = Step(time, 0.7f, 0.35f) - Step(time, 1.25f, 0.5f);
        p.Part(Ticket[1], x: 21 * aside, y: -30 + (46 * down) + (4 * Step(time, 1.6f, 0.5f)), turn: 8 * aside);
    }
}
