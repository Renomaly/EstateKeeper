namespace EstateKeeper.Core.Look.Props;

/// <content>The things for the garden.</content>
public static partial class PropScene
{
    // The pot, the plant in flower, the plant that droops, and the watering can.
    private static readonly PropSheet Garden = new("prop-garden", 4);

    private static IReadOnlyList<PropSheet> GardenSheets => [Garden];

    private static void FlowerOpens(PropPainter p, float time)
    {
        var open = Pop((time - 0.4f) / 1.1f);
        p.Part(Garden[1], turn: Sin(time * 1.9f) * 3, wide: open, tall: open, aroundY: 88);
        p.Part(Garden[0]);
        ReadOnlySpan<(float X, float Y)> sparks = [(4, 8), (72, 0), (12, 46), (66, 40)];
        for (var i = 0; i < sparks.Length; i++)
        {
            p.Spark(sparks[i].X, sparks[i].Y, 7, open * MathF.Abs(Sin((time * 1.8f) + (i * 0.9f))));
        }
    }

    private static void Watering(PropPainter p, float time)
    {
        var comes = Step(time, 0.7f, 0.7f);
        var pours = Step(time, 1.4f, 0.5f);
        var grows = Step(time, 2.3f, 1.9f);
        var stands = Step(grows, 0.35f, 0.3f);
        p.Part(Garden[2], turn: -6 * grows, aroundY: 86, shown: 1 - stands);
        p.Part(Garden[1], turn: Sin(time * 2) * 2, wide: 0.6f + (0.3f * grows), tall: 0.6f + (0.3f * grows), aroundY: 88, shown: stands);
        p.Part(Garden[0]);
        if (pours > 0.6f && time < 4.7f)
        {
            for (var i = 0; i < 9; i++)
            {
                var falls = ((time * 1.7f) + (i / 9f)) % 1;
                p.Dot(34 + (i % 3 * 4) - (falls * 2), 16 + (falls * 66), 1.9f, new Rgb(0xA9, 0xDC, 0xF0), 0.9f - (falls * 0.3f));
            }
        }

        p.Part(Garden[3], x: (40 * (1 - comes)) + 30, y: -38, turn: -20 * pours, aroundX: 50, aroundY: 45, shown: comes * (1 - Step(time, 4.9f, 0.6f)));
    }
}
