using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// The beds of a garden (Renomaly approved the mock-ups, 2026-12-24): how they lie in the yard, a deluxe patch with its
/// eight beds around the middle, which one is open, and the edge of its tile.
/// </summary>
internal sealed partial class MainWindow
{
    // The beds of a patch in the order they're drawn, row by row. They're counted clockwise from the upper left corner,
    // and a 0 is the middle of a deluxe patch.
    private static readonly int[] RoundBeds = [1, 2, 4, 3];
    private static readonly int[] OblongBeds = [1, 2, 3, 6, 5, 4];
    private static readonly int[] DeluxeBeds = [1, 2, 3, 8, 0, 4, 7, 6, 5];

    /// <summary>Which bed is open: its home, and its patch or flowerpot there.</summary>
    private readonly record struct BedPlace(Guid Home, bool Pot, int Planter, int Bed);

    private BedPlace? openBed;

    // Whether the bed was just clicked where its window has to open for it.
    private bool bedAsked;

    private static BedPlace PlaceOf(Estate home, BedSpot spot) => new(home.Id, spot.Pot, spot.Planter.Number, spot.Bed.Number);

    /// <summary>Gets the bed the player opened, while it's in this garden.</summary>
    private BedSpot? OpenBed(Estate home, GardenPage page) => openBed is { } place ? page.Spots.FirstOrDefault(s => PlaceOf(home, s) == place) : null;

    private uint IconOf(BedSpot spot) => spot.Bed.Growing is { } crop ? plugin.Crops.Icon(crop) : 0;

    // The sign before what a bed says. Colour is never all there is.
    private static FontAwesomeIcon? SignOf(BedReading bed) => bed.State switch
    {
        BedState.Wilting => FontAwesomeIcon.ExclamationTriangle,
        BedState.WaterSoon => FontAwesomeIcon.Tint,
        BedState.Ready => FontAwesomeIcon.Check,
        BedState.Dead => FontAwesomeIcon.Times,
        BedState.Stays => FontAwesomeIcon.Link,
        BedState.Growing => bed.WaterBy is null ? FontAwesomeIcon.Clock : FontAwesomeIcon.Tint,
        _ => null,
    };

    /// <summary>Draws a dashed line around a tile with round corners.</summary>
    private static void DashedRect(ImDrawListPtr draw, Vector2 min, Vector2 max, float round, uint colour, float scale)
    {
        var way = EdgeOf(min, max, round);

        // Dashes and gaps of one length, as many as go around evenly.
        way.Add(way[0]);
        var length = way.Zip(way.Skip(1), Vector2.Distance).Sum();
        var step = length / (2 * MathF.Max(1, MathF.Round(length / (8 * scale))));
        var (walked, on) = (0f, true);
        for (var i = 1; i < way.Count; i++)
        {
            var (from, to) = (way[i - 1], way[i]);
            var left = Vector2.Distance(from, to);
            var direction = left > 0 ? (to - from) / left : Vector2.Zero;
            while (left > 0)
            {
                var part = Math.Min(left, step - walked);
                if (on)
                {
                    draw.AddLine(from, from + (direction * part), colour, 1.5f * scale);
                }

                (from, left, walked) = (from + (direction * part), left - part, walked + part);
                if (walked >= step - 0.01f)
                {
                    (walked, on) = (0, !on);
                }
            }
        }
    }

    /// <summary>Gets the points around a tile with round corners, clockwise from the right end of its top.</summary>
    private static List<Vector2> EdgeOf(Vector2 min, Vector2 max, float round)
    {
        const int Corner = 6;
        List<Vector2> way = [];
        (Vector2 Middle, float From)[] corners =
        [
            (new(max.X - round, min.Y + round), -MathF.PI / 2),
            (new(max.X - round, max.Y - round), 0),
            (new(min.X + round, max.Y - round), MathF.PI / 2),
            (new(min.X + round, min.Y + round), MathF.PI),
        ];
        foreach (var (middle, from) in corners)
        {
            for (var i = 0; i <= Corner; i++)
            {
                var (sin, cos) = MathF.SinCos(from + (i * MathF.PI / 2 / Corner));
                way.Add(middle + (new Vector2(cos, sin) * round));
            }
        }

        return way;
    }
}
