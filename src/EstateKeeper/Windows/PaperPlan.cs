using System.Numerics;
using Dalamud.Bindings.ImGui;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// A floor plan drawn in ink, on the card of a project that has no home yet (Renomaly approved the Daylight mock-ups,
/// 2026-12-23). It's a drawing, not the project's own layout: its furniture is coloured in as the player gets the pieces.
/// </summary>
internal static class PaperPlan
{
    /// <summary>Its size when it's drawn at 1.</summary>
    public const float Width = 150;

    /// <summary>Its height when it's drawn at 1.</summary>
    public const float Height = 112;

    // In the order they're coloured in. A round one has its middle and its radius.
    private static readonly Furniture[] SmallHouse =
    [
        new(17, 15, 30, 40), new(100, 80, 33, 17, 5), Round(74, 40, 13), new(17, 62, 14, 28), new(112, 15, 21, 12),
        new(121, 32, 12, 38), Round(74, 20, 4.5f), Round(94, 40, 4.5f), Round(74, 60, 4.5f), Round(54, 40, 4.5f),
    ];

    private static readonly Furniture[] LargerHouse =
    [
        new(17, 15, 30, 40), Round(42, 84, 7), Round(68, 38, 12), new(98, 78, 35, 18, 5), new(17, 64, 13, 26),
        new(99, 14, 34, 13), new(122, 32, 11, 30), Round(68, 20, 4), Round(50, 38, 4), Round(68, 56, 4),
    ];

    private readonly record struct Furniture(float X, float Y, float Wide, float Tall, float Corner = 2, float Radius = 0);

    /// <summary>Draws the plan.</summary>
    /// <param name="draw">What to draw on.</param>
    /// <param name="at">Its upper left corner on the screen.</param>
    /// <param name="size">How large it is, 1 being 150 px wide on the screen.</param>
    /// <param name="home">Which kind of home it's for, or null when that isn't known.</param>
    /// <param name="share">How much of the project the player has, 0 to 1.</param>
    public static void Draw(ImDrawListPtr draw, Vector2 at, float size, LayoutHome? home, double share)
    {
        var ink = ImGui.GetColorU32(Theme.Of(Palette.Project.Panel));
        var fill = ImGui.GetColorU32(Theme.Of(Palette.Project.Middle, 0.75f));
        var larger = home is LayoutHome.Medium or LayoutHome.Large;
        var pieces = larger ? LargerHouse : SmallHouse;
        var owned = share <= 0 ? 0 : share >= 1 ? pieces.Length : Math.Clamp((int)Math.Round(share * pieces.Length), 1, pieces.Length - 1);
        Vector2 At(float x, float y) => at + (new Vector2(x, y) * size);
        for (var i = 0; i < pieces.Length; i++)
        {
            var piece = pieces[i];
            var (from, to) = (At(piece.X, piece.Y), At(piece.X + piece.Wide, piece.Y + piece.Tall));
            if (piece.Radius > 0)
            {
                if (i < owned)
                {
                    draw.AddCircleFilled(from, piece.Radius * size, fill);
                }

                draw.AddCircle(from, piece.Radius * size, ink, 0, 1.3f * size);
                continue;
            }

            if (i < owned)
            {
                draw.AddRectFilled(from, to, fill, piece.Corner * size);
            }

            draw.AddRect(from, to, ink, piece.Corner * size, ImDrawFlags.None, 1.3f * size);
        }

        // The pillow on the bed, then what only one of the houses has: a rug, or the stairs and the wall beside them.
        draw.AddRect(At(20, 18), At(44, 27), ink, 2 * size, ImDrawFlags.None, 1.3f * size);
        if (larger)
        {
            for (var step = 0; step < 5; step++)
            {
                draw.AddLine(At(98 + (step * 4.5f), 46), At(98 + (step * 4.5f), 62), ink, size);
            }

            draw.AddLine(At(92, 8), At(92, 46), ink, 3 * size);
            Wall(At(92, 62), At(92, 70), At(140, 70));
        }
        else
        {
            Dashes(At(98, 50), At(114, 50));
            Dashes(At(114, 50), At(114, 72));
            Dashes(At(114, 72), At(98, 72));
            Dashes(At(98, 72), At(98, 50));
        }

        // The outside walls on both sides of the open door.
        Wall(At(64, 104), At(10, 104), At(10, 8), At(140, 8), At(140, 104), At(88, 104));
        const int Arc = 9;
        for (var i = 0; i < Arc; i += 2)
        {
            draw.AddLine(Door(i), Door(i + 1), ink, size);
        }

        Dashes(At(64, 80), At(64, 104));

        Vector2 Door(int part)
        {
            var (sin, cos) = MathF.SinCos(MathF.PI / 2 * part / Arc);
            return At(64 + (24 * cos), 104 - (24 * sin));
        }

        void Wall(params ReadOnlySpan<Vector2> corners)
        {
            foreach (var corner in corners)
            {
                draw.PathLineTo(corner);
            }

            draw.PathStroke(ink, ImDrawFlags.None, 3 * size);
        }

        void Dashes(Vector2 from, Vector2 to)
        {
            var way = to - from;
            var length = way.Length();
            var step = way / length;
            for (var along = 0f; along < length; along += 6 * size)
            {
                draw.AddLine(from + (step * along), from + (step * Math.Min(length, along + (3 * size))), ink, size);
            }
        }
    }

    private static Furniture Round(float x, float y, float radius) => new(x, y, 0, 0, 0, radius);
}
