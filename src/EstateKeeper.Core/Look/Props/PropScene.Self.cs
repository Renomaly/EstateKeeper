namespace EstateKeeper.Core.Look.Props;

/// <content>The things for EstateKeeper's own news.</content>
public static partial class PropScene
{
    private static readonly PropSheet Bell = new("prop-bell", 2);
    private static readonly PropSheet Chest = new("prop-chest", 3);
    private static readonly PropSheet Cat = new("prop-cat", 3);

    private static IReadOnlyList<PropSheet> SelfSheets => [Bell, Chest, Cat];

    private static void Curtains(PropPainter p, float time, PropAbout about)
    {
        using (p.Cut(GlassLeft, GlassTop, GlassLeft + GlassWide, GlassTop + GlassTall))
        {
            p.Sky(new(GlassLeft, GlassTop), new(GlassLeft + GlassWide, GlassTop + GlassTall), new Rgb(0x7F, 0xB4, 0xD6), new Rgb(0xF0, 0xD9, 0xB6));

            // The sun rises behind the house.
            var sun = GlassTop + 59 - (34 * Step(time, 1, 2.6f));
            p.Glow(29, sun, 34, new Rgb(0xFF, 0xDF, 0x8A), 0.8f);
            p.Dot(29, sun, 13, new Rgb(0xFF, 0xE9, 0xA0));
            p.Place(PropPlace.Home, about.District, GlassLeft - 168, GlassTop + 3, 240);
        }

        var narrow = 1 - (0.74f * Step(time, 0.5f, 1.5f));
        p.Part(Window[0]);
        p.Part(Window[1], wide: narrow, aroundX: -10);
        p.Part(Window[2], wide: narrow, aroundX: 84);
        p.Part(Window[3]);
    }

    private static void CatWakes(PropPainter p, float time)
    {
        p.Part(Table[0]);
        p.Part(Cat[0]);
        if (time <= 1.9f)
        {
            p.Part(Cat[1], tall: 1 + (0.03f * Sin(time * 3)), aroundY: 60);
            for (var i = 0; i < 3; i++)
            {
                var up = ((time * 0.6f) + (i * 0.33f)) % 1;
                p.Words("z", 9 + (up * 12) + (Sin(up * 6) * 3), 25 - (up * 34), 9 + (up * 8), new Rgb(0xDF, 0xE8, 0xF2), shown: Bump(up) * (1 - Step(time, 1.4f, 0.4f)));
            }

            return;
        }

        // It gets up with a stretch, and then blinks now and then.
        var awake = Pop((time - 1.9f) / 0.45f);
        using var cat = p.Group(wide: 1.12f - (0.12f * awake), tall: 0.72f + (0.28f * awake), turn: Sin(time * 1.7f) * 1.2f, aroundY: 62);
        p.Part(Cat[2]);
        if (time % 2.9f < 0.12f)
        {
            p.Dot(31, 14, 4.3f, new Rgb(0xE3, 0x9A, 0x54));
            p.Dot(45, 14, 4.3f, new Rgb(0xE3, 0x9A, 0x54));
        }
    }

    private static void BellRings(PropPainter p, float time)
    {
        var since = time % 3;
        using var bell = p.Group(y: 9);
        p.Part(Bell[0]);
        p.Part(Bell[1], turn: 20 * Sin(time * 7) * MathF.Exp(-since * 0.9f), aroundX: 44, aroundY: -2);
        for (var i = 0; i < 2; i++)
        {
            var k = Math.Clamp(since - (i * 0.25f), 0, 1);
            if (k is > 0 and < 1)
            {
                p.Bow(Gold, 2.4f, 1 - k, new(74 + (k * 16), 14), new(82 + (k * 18), 28), new(74 + (k * 16), 42));
                p.Bow(Gold, 2.4f, 1 - k, new(14 - (k * 16), 14), new(6 - (k * 18), 28), new(14 - (k * 16), 42));
            }
        }
    }

    private static void FullChest(PropPainter p, float time)
    {
        // It tries to close, and the papers in it push the lid up again.
        var since = time % 1.8f;
        var tries = since < 0.9f;
        var push = tries ? MathF.Abs(Sin(since * 9)) * (1 - (since / 0.9f)) : 0;
        p.Part(Chest[2], y: 4 - (3 * push));
        p.Part(Chest[0]);
        p.Part(Chest[1], y: -3, turn: -13 - (9 * push), aroundX: -5, aroundY: 84);
        if (tries)
        {
            var red = new Rgb(0xF5, 0x9A, 0x86);
            p.Bow(red, 2.4f, 1 - (since / 0.9f), new(-10, 52), new(-16, 46), new(-14, 38));
            p.Bow(red, 2.4f, 1 - (since / 0.9f), new(86, 46), new(92, 40), new(90, 32));
        }
    }
}
