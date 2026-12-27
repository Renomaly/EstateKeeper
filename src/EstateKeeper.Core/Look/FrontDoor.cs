using System.Numerics;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Look;

/// <summary>Where a visitor stands or walks in the doorway.</summary>
/// <param name="Who">Which of the visitors it is, counted from 0 in the order they were given.</param>
/// <param name="X">The middle of their feet, from the doorway's left side.</param>
/// <param name="Up">How far up the path they are, from the doorstep.</param>
/// <param name="Size">How large they are; 1 is as tall as the doorway.</param>
public readonly record struct DoorSpot(int Who, float X, float Up, float Size);

/// <summary>
/// The front door on the card about visitors (Renomaly approved front-door-4.png, 2026-12-26): it opens on who is there and
/// drifts shut again, and the light it lets in is the card's time left. Every size here is at 100% UI scale, and the
/// doorway's are counted from its top left corner.
/// </summary>
public static class FrontDoor
{
    /// <summary>How long the card shows, in seconds.</summary>
    public const float Seconds = 8;

    /// <summary>How wide the doorway is.</summary>
    public const float Wide = 74;

    /// <summary>How tall the doorway is.</summary>
    public const float Tall = 118;

    /// <summary>The most visitors that fit in the doorway.</summary>
    public const int Most = 3;

    // How far a door swings into the room, in degrees, and how close the player is to it.
    private const float Swing = 112;
    private const float Near = 620;

    // How far a sliding door goes; the rest of it stays in sight.
    private const float Slide = 66;

    private const float Opens = 0.35f;
    private const float Opened = 1.1f;
    private const float StartsToClose = 1.7f;
    private const float Closed = 7.4f;

    // How high the doorway is at every second pixel, from the left side to the middle.
    private static readonly float[] Mist = [14, 12.9f, 12, 11, 10.1f, 9.3f, 8.6f, 7.9f, 7.2f, 6.6f, 6.1f, 5.6f, 5.2f, 4.9f, 4.6f, 4.4f, 4.2f, 4.1f, 4];
    private static readonly float[] LavenderBeds = [37, 25, 20.3f, 16.8f, 14, 11.7f, 9.7f, 8, 6.5f, 5.3f, 4.1f, 3.2f, 2.4f, 1.7f, 1.1f, 0.7f, 0.3f, 0.1f, 0];
    private static readonly float[] Goblet = [39.4f, 33.3f, 30, 27.5f, 25.5f, 23.6f, 21.9f, 20.3f, 18.8f, 17.2f, 15.7f, 14.2f, 12.7f, 11.1f, 9.5f, 7.7f, 5.8f, 3.7f, 1.3f];
    private static readonly float[] Shirogane = [6];
    private static readonly float[] Empyreum = [43.8f, 34.3f, 29.4f, 25.6f, 22.4f, 19.7f, 17.2f, 15, 12.9f, 11, 9.1f, 7.4f, 5.7f, 4.1f, 2.6f, 1.1f, -0.4f, -1.9f, -3.3f];

    /// <summary>Gets a value indicating whether a district's door slides beside the doorway, as the paper screens of Shirogane do.</summary>
    public static bool Slides(ResidentialDistrict district) => district == ResidentialDistrict.Shirogane;

    /// <summary>Gets how high the doorway's upper edge is at a place across it.</summary>
    public static float Top(ResidentialDistrict district, float x)
    {
        var edge = district switch
        {
            ResidentialDistrict.LavenderBeds => LavenderBeds,
            ResidentialDistrict.Goblet => Goblet,
            ResidentialDistrict.Shirogane => Shirogane,
            ResidentialDistrict.Empyreum => Empyreum,
            _ => Mist,
        };
        var at = Math.Clamp(Math.Min(x, Wide - x) / 2, 0, edge.Length - 1);
        var before = (int)at;
        var after = Math.Min(before + 1, edge.Length - 1);
        return edge[before] + ((edge[after] - edge[before]) * (at - before));
    }

    /// <summary>Gets how far the door is open: 0 is shut and 1 wide open. It swings a little past that as it opens.</summary>
    /// <param name="time">How long the card has shown, in seconds.</param>
    public static float Open(float time)
    {
        if (time <= Opens)
        {
            return 0;
        }

        if (time < Opened)
        {
            var left = ((time - Opens) / (Opened - Opens)) - 1;
            return 1 + (2.2f * left * left * left) + (1.2f * left * left);
        }

        return 1 - MathF.Pow(Gentle((time - StartsToClose) / (Closed - StartsToClose)), 1.6f);
    }

    /// <summary>Gets how much of the card shows as it comes and goes, 0 to 1.</summary>
    /// <param name="time">How long it has shown, in seconds.</param>
    public static float Shown(float time) => Gentle(time / 0.25f) * (1 - Gentle((time - (Seconds - 0.4f)) / 0.4f));

    /// <summary>Gets how much of the doorway the door leaves free, 0 to 1. That much light comes in, at its right side.</summary>
    /// <param name="open">How far the door is open.</param>
    /// <param name="slides">Whether it slides.</param>
    public static float Light(float open, bool slides) =>
        Math.Clamp(slides ? open : 1 - MathF.Cos(Swing * open * MathF.PI / 180), 0, 1);

    /// <summary>Gets a place on the door as it stands open, from the doorway's top left corner.</summary>
    /// <param name="open">How far it's open.</param>
    /// <param name="slides">Whether it slides.</param>
    /// <param name="x">The place on the door when it's shut.</param>
    /// <param name="y">The place on the door when it's shut.</param>
    public static Vector2 OnDoor(float open, bool slides, float x, float y)
    {
        if (slides)
        {
            return new Vector2(x - (Slide * open), y);
        }

        // It hangs at the left side and comes towards the player, so its free side looks larger.
        var (sin, cos) = MathF.SinCos(Swing * open * MathF.PI / 180);
        var larger = Near / (Near - (x * sin));
        return new Vector2(x * cos * larger, (Tall / 2) + ((y - (Tall / 2)) * larger));
    }

    /// <summary>Gets where people who arrive stand, the ones at the back first. The shortest stands in front.</summary>
    /// <param name="heights">How tall each is; 1 is as tall as a Hyur. No more than <see cref="Most"/> are shown.</param>
    /// <param name="time">How long the card has shown, in seconds.</param>
    public static IReadOnlyList<DoorSpot> Arriving(IReadOnlyList<float> heights, float time)
    {
        ArgumentNullException.ThrowIfNull(heights);
        (float X, float Up, float Size)[] places = Math.Min(heights.Count, Most) switch
        {
            0 => [],
            1 => [(37, 0, 0.84f)],
            2 => [(21, 3, 0.78f), (53, 0, 0.8f)],
            _ => [(17, 4, 0.75f), (58, 3, 0.75f), (38, 0, 0.78f)],
        };
        return [.. Line(heights).Select((who, i) =>
        {
            var (x, up, size) = places[i];
            var here = Gentle((time - Opens - 0.15f - (i * 0.18f)) / 0.9f);
            return new DoorSpot(who, x, up + (8 * (1 - here)), size * heights[who] * (0.78f + (0.22f * here)));
        })];
    }

    /// <summary>Gets where people who leave are on the path, the ones furthest away first.</summary>
    /// <param name="heights">How tall each is; 1 is as tall as a Hyur. No more than <see cref="Most"/> are shown.</param>
    /// <param name="time">How long the card has shown, in seconds.</param>
    public static IReadOnlyList<DoorSpot> Leaving(IReadOnlyList<float> heights, float time)
    {
        ArgumentNullException.ThrowIfNull(heights);
        var gone = Math.Clamp((time - 0.8f) / 5.4f, 0, 1);
        (float Aside, float Way)[] places = Math.Min(heights.Count, Most) switch
        {
            0 => [],
            1 => [(0, gone)],
            2 => [(-18, 0.1f + (gone * 0.9f)), (18, gone * 0.85f)],
            _ => [(-14, 0.12f + (gone * 0.88f)), (-24, gone * 0.82f), (24, gone * 0.7f)],
        };
        return [.. Line(heights).Select((who, i) =>
        {
            var (aside, way) = places[i];
            var x = (Wide / 2) + (aside * (1 - (0.6f * way))) + (12 * MathF.Sin(way * 2.6f));
            return new DoorSpot(who, x, 1 + (27 * way), (0.84f - (0.55f * way)) * heights[who]);
        })];
    }

    /// <summary>
    /// Cuts off what lies outside a shape without dents. Each corner brings its place on a picture along, so the picture
    /// stays where it was.
    /// </summary>
    /// <param name="corners">The corners of what is cut, in turn, each with its place on the picture.</param>
    /// <param name="shape">The corners of the shape, clockwise on the screen.</param>
    /// <returns>The corners that are left, or none.</returns>
    public static IReadOnlyList<(Vector2 At, Vector2 On)> Cut(IReadOnlyList<(Vector2 At, Vector2 On)> corners, IReadOnlyList<Vector2> shape)
    {
        ArgumentNullException.ThrowIfNull(corners);
        ArgumentNullException.ThrowIfNull(shape);
        var left = corners.ToList();
        for (var side = 0; side < shape.Count && left.Count > 0; side++)
        {
            var from = shape[side];
            var along = shape[(side + 1) % shape.Count] - from;
            float Inside(Vector2 p) => (along.X * (p.Y - from.Y)) - (along.Y * (p.X - from.X));

            List<(Vector2 At, Vector2 On)> next = [];
            for (var i = 0; i < left.Count; i++)
            {
                var (here, there) = (left[i], left[(i + 1) % left.Count]);
                var (a, b) = (Inside(here.At), Inside(there.At));
                if (a >= 0)
                {
                    next.Add(here);
                }

                if (a >= 0 != b >= 0)
                {
                    var share = a / (a - b);
                    next.Add((Vector2.Lerp(here.At, there.At, share), Vector2.Lerp(here.On, there.On, share)));
                }
            }

            left = next;
        }

        return left;
    }

    // The first few visitors, the tallest first.
    private static IEnumerable<int> Line(IReadOnlyList<float> heights) =>
        Enumerable.Range(0, Math.Min(heights.Count, Most)).OrderByDescending(i => heights[i]);

    private static float Gentle(float share)
    {
        var s = Math.Clamp(share, 0, 1);
        return s * s * (3 - (2 * s));
    }
}
