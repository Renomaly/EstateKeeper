using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// The room that EstateKeeper's cards are: a wall of boards, and a floor that runs towards the player (Renomaly approved
/// front-door-4.png, 2026-12-26). What stands in it may reach out above it. Every size here is at 100% UI scale, counted
/// from the card's top left corner.
/// </summary>
/// <param name="draw">What to draw on.</param>
/// <param name="origin">The card's top left corner on the screen.</param>
/// <param name="wide">How wide the card is.</param>
/// <param name="floor">Where the floor starts.</param>
/// <param name="foot">Where the card ends.</param>
internal sealed class Room(ImDrawListPtr draw, Vector2 origin, float wide, float floor, float foot)
{
    /// <summary>Where the room starts, under what reaches out above it.</summary>
    public const float Top = 34;

    /// <summary>How round its corners are.</summary>
    public const float Corner = 14;

    /// <summary>Where the middle of what stands in it is.</summary>
    public const float Middle = 83;

    /// <summary>How far down the floor is when the wall is as low as it gets.</summary>
    public const float LowFloor = 132;

    private readonly float scale = ImGuiHelpers.GlobalScale;

    /// <summary>Draws it.</summary>
    /// <param name="palette">Its colours.</param>
    /// <param name="glow">The light on the wall: its middle, how far it reaches, and its colour.</param>
    public void Draw(Palette palette, (Vector2 At, float Round, Vector4 Colour) glow)
    {
        var (wall, middle) = (palette.Panel, palette.Middle);
        var ground = wall.Mix(new Rgb(0x1A, 0x0F, 0x0A), 0.45);
        draw.AddRectFilled(At(0, Top), At(wide, foot), Colour(ground), Corner * scale);
        draw.AddRectFilled(At(0, Top), At(wide, floor), Colour(wall), Corner * scale, ImDrawFlags.RoundCornersTop);

        // The boards of the wall, away from its round corners.
        for (var x = 24f; x < wide - 10; x += 24)
        {
            draw.AddRectFilled(At(x, Top), At(x + 1, floor - 7), ImGui.GetColorU32(new Vector4(1, 1, 1, 0.045f)));
        }

        // The light on the wall, as far as the wall goes.
        if (glow.Colour.W > 0 && Landscape.Paintings.Get(Picture.Glow, 2 * glow.Round * scale) is { } light)
        {
            var whole = glow.At - new Vector2(glow.Round);
            var from = Vector2.Max(whole, new Vector2(0, Top));
            var to = Vector2.Min(glow.At + new Vector2(glow.Round), new Vector2(wide, floor));
            draw.AddImageRounded(light.Handle, At(from), At(to), (from - whole) / (2 * glow.Round), (to - whole) / (2 * glow.Round), ImGui.GetColorU32(glow.Colour), Corner * scale, ImDrawFlags.RoundCornersTopLeft);
        }

        draw.AddRectFilled(At(0, floor - 7), At(wide, floor), Colour(wall.Mix(middle, 0.38)));
        draw.AddRectFilled(At(0, floor - 7), At(wide, floor - 6), ImGui.GetColorU32(new Vector4(1, 1, 1, 0.13f)));

        // The floor is darkest at the wall.
        const float shade = 22;
        var (dark, none) = (ImGui.GetColorU32(new Vector4(0, 0, 0, 0.3f)), ImGui.GetColorU32(Vector4.Zero));
        draw.AddRectFilledMultiColor(At(0, floor), At(wide, floor + shade), dark, dark, none, none);

        // Its boards run towards the player.
        var line = ImGui.GetColorU32(new Vector4(0, 0, 0, 0.28f));
        var spread = 1 + (0.65f * (foot - floor) / 36);
        Vector2[] corners = [new(0, floor), new(wide, floor), new(wide, foot - Corner), new(wide - Corner, foot), new(Corner, foot), new(0, foot - Corner)];
        for (var across = -15f; across < wide + 60; across += 29.5f)
        {
            var front = Middle + ((across - Middle) * spread);
            var board = FrontDoor.Cut([(new Vector2(across, floor), default), (new Vector2(front, foot), default)], corners);
            if (board.Count > 1)
            {
                draw.AddLine(At(board.MinBy(p => p.At.Y).At), At(board.MaxBy(p => p.At.Y).At), line, scale);
            }
        }

        draw.AddRect(At(0, Top), At(wide, foot), Colour(palette.Line), Corner * scale, ImDrawFlags.RoundCornersAll, scale);
    }

    /// <summary>Draws the lamplight on the floor around what stands there, with its shadow. It shrinks as the time runs out.</summary>
    /// <param name="left">How much of the time is left, 1 to 0.</param>
    /// <param name="colour">The light's colour.</param>
    /// <param name="shadow">Whether something stands there. What hangs on the wall has no shadow on the floor.</param>
    public void DrawLamplight(float left, Vector4 colour, bool shadow = true)
    {
        if (Landscape.Paintings.Get(Picture.Glow, 300 * scale) is not { } glow)
        {
            return;
        }

        draw.PushClipRect(At(1, floor), At(wide - 1, foot - 1), true);
        var reach = 34 + (136 * left);
        var middle = new Vector2(Middle + (reach * 0.1f), floor + 9);
        var half = new Vector2(reach, reach * 0.19f);

        // Twice, so it's bright for most of the way and then ends softly.
        for (var i = 0; i < 2; i++)
        {
            draw.AddImage(glow.Handle, At(middle - half), At(middle + half), Vector2.Zero, Vector2.One, ImGui.GetColorU32(Theme.WithAlpha(colour, 0.75f)));
        }

        if (shadow)
        {
            var (under, round) = (new Vector2(88, floor + 3), new Vector2(52, 7));
            draw.AddImage(glow.Handle, At(under - round), At(under + round), Vector2.Zero, Vector2.One, ImGui.GetColorU32(new Vector4(0, 0, 0, 0.85f)));
        }

        draw.PopClipRect();
    }

    private static uint Colour(Rgb colour) => ImGui.GetColorU32(Theme.Of(colour));

    private Vector2 At(float x, float y) => origin + (new Vector2(x, y) * scale);

    private Vector2 At(Vector2 place) => origin + (place * scale);
}
