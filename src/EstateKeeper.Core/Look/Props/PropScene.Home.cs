using System.Numerics;

namespace EstateKeeper.Core.Look.Props;

/// <content>The things for the player's homes.</content>
public static partial class PropScene
{
    // The glass of the window.
    private const float GlassLeft = 2;
    private const float GlassTop = 10;
    private const float GlassWide = 70;
    private const float GlassTall = 68;

    private static readonly PropSheet Window = new("prop-window", 5);
    private static readonly PropSheet Broom = new("prop-broom", 2);
    private static readonly PropSheet Book = new("prop-book", 2);

    private static IReadOnlyList<PropSheet> HomeSheets => [Window, Broom, Book];

    /// <summary>Gets a value indicating whether a thing hangs on the wall, so it keeps its place under the ceiling when the wall is taller.</summary>
    public static bool OnWall(AlertProp prop) => prop is AlertProp.StormyWindow or AlertProp.Curtains or AlertProp.Bell;

    private static void StormyWindow(PropPainter p, float time, PropAbout about)
    {
        var bolt = (time % 2.6f) is (> 1 and < 1.1f) or (> 1.18f and < 1.34f);
        using (p.Cut(GlassLeft, GlassTop, GlassLeft + GlassWide, GlassTop + GlassTall))
        {
            p.Sky(new(GlassLeft, GlassTop), new(GlassLeft + GlassWide, GlassTop + GlassTall), new Rgb(0x14, 0x1D, 0x33), new Rgb(0x3A, 0x4C, 0x69));

            // The house stands out there in the dark, and the lightning shows it for a moment.
            p.Place(PropPlace.HomeAtNight, about.District, GlassLeft - 168, GlassTop + 3, 240, shown: bolt ? 1 : 0.8f);
            if (bolt)
            {
                p.Fill(new Rgb(0xDF, 0xE9, 0xFF), 0.3f, new(GlassLeft, GlassTop), new(GlassLeft + GlassWide, GlassTop), new(GlassLeft + GlassWide, GlassTop + GlassTall), new(GlassLeft, GlassTop + GlassTall));
                p.Line(new Rgb(0xFF, 0xF8, 0xDC), 2.4f, 1, new(22, 10), new(15, 26), new(22, 26), new(13, 46));
            }

            for (var i = 0; i < 26; i++)
            {
                var x = GlassLeft + (i * 29 % 84) - 2;
                var y = GlassTop + (((i * 37) + (time * 150)) % 90) - 4;
                p.Line(new Rgb(0xBC, 0xD6, 0xEE), 1.1f, 0.6f, new(x, y), new(x - 4, y + 11));
            }
        }

        var flicker = Sin(time * 11) * Sin(time * 3.7f);
        p.Part(Window[0]);
        p.Part(Window[4], x: -22);
        p.Glow(15, 67, 38, new Rgb(0xFF, 0xD9, 0x8A), 0.5f + (0.2f * flicker));
    }

    private static void Sweeping(PropPainter p, float time)
    {
        p.Part(Broom[1], x: -14);
        p.Part(Broom[0], x: 12 + (Sin((time * 3.4f) + 0.5f) * 7), y: 14, turn: Sin(time * 3.4f) * 13, wide: 0.87f, tall: 0.87f, aroundY: -10);
        for (var i = 0; i < 5; i++)
        {
            var puff = ((time * 1.08f) + (i * 0.2f)) % 1;
            p.Dot(62 + (puff * 34) + (i * 2), 114 - (Bump(puff) * (8 + (i * 3))), 2 + (puff * 4), new Rgb(0xE6, 0xD8, 0xBF), 0.45f * (1 - puff));
        }

        p.Spark(0, 64, 7, MathF.Abs(Sin(time * 1.5f)));
        p.Spark(84, 40, 6, MathF.Abs(Sin((time * 1.5f) + 1.2f)));
        p.Spark(74, 78, 5, MathF.Abs(Sin((time * 1.5f) + 2.2f)));
    }

    private static void PopUpBook(PropPainter p, float time, PropAbout about)
    {
        p.Part(Table[0]);
        if (time < 0.85f)
        {
            p.Part(Book[0], tall: 1 - (0.86f * Step(time, 0.35f, 0.5f)), aroundY: 70);
            return;
        }

        p.Part(Book[1]);
        var up = Pop((time - 0.9f) / 0.8f);
        using (p.Group(wide: 0.8f + (0.2f * up), tall: up, aroundY: 57.8f))
        {
            p.Place(PropPlace.Island, about.District, -27, -23, 128, 91.8f);
        }

        p.Spark(-4, 8, 7, Bump((time - 1.7f) / 0.7f));
        p.Spark(80, -2, 8, Bump((time - 2) / 0.7f));
        p.Spark(38, -18, 6, Bump((time - 2.3f) / 0.7f));
    }
}
