using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// The look's own settings, for Settings › Appearance and the menu behind the header's picture button: how much picture to
/// show, and the light on the homes.
/// </summary>
internal static class LookOptions
{
    /// <summary>How round the small windows are.</summary>
    public const float Corner = 9;

    private static readonly (DisplayOption Option, string Name, string About)[] Options =
    [
        (DisplayOption.Immersive, "Immersive", "The full landscape"),
        (DisplayOption.Compact, "Compact", "Shallow, with more rows"),
        (DisplayOption.Minimal, "Minimal", "Details only, most rows"),
    ];

    /// <summary>Gets the names of the lights a home's picture can have.</summary>
    public static IReadOnlyList<string> Lights { get; } = ["Day", "Night", "Eorzea time"];

    /// <summary>Draws the three display options side by side for Settings, as small windows. Returns the one the player picks, or null.</summary>
    /// <param name="chosen">The option in use.</param>
    /// <param name="card">The size of each small window, at 100% UI scale.</param>
    /// <param name="gap">The room between them.</param>
    /// <param name="about">Whether to say what each one is.</param>
    public static DisplayOption? Displays(DisplayOption chosen, Vector2 card, float gap, bool about)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = Theme.Fonts;
        var start = ImGui.GetCursorScreenPos();
        var lines = about ? 2 : 1;
        var tall = card.Y + 8 + (lines * 20);
        DisplayOption? picked = null;
        for (var i = 0; i < Options.Length; i++)
        {
            var (option, name, note) = Options[i];
            var at = start + (new Vector2((card.X + gap) * i, 0) * scale);
            var on = option == chosen;
            if (Picks(option, on, at, new Vector2(card.X, tall), out var hovered))
            {
                picked = option;
            }

            DrawWindow(option, at, card);
            Edge(at, card, on, hovered, Corner);
            var pen = new Lettering(ImGui.GetWindowDrawList(), at);
            var end = pen.Write(on ? fonts.Strong : fonts.Medium, 1, card.Y + 7, 21, Theme.Text, name);
            if (on)
            {
                pen.Icon(FontAwesomeIcon.Check, end + 12, card.Y + 18, 11, Theme.Accent);
            }

            if (about)
            {
                pen.Write(fonts.Note, 1, card.Y + 27, 19, Theme.Muted, pen.Fit(fonts.Note, note, card.X + gap - 6));
            }
        }

        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(((card.X + gap) * Options.Length) - gap, tall) * scale);
        return picked;
    }

    /// <summary>Draws the three display options for the menu behind the picture button, each with the page's own picture on top.</summary>
    /// <param name="pen">What to draw with, from the menu's upper left corner.</param>
    /// <param name="chosen">The option in use.</param>
    /// <param name="room">The width there is, at 100% UI scale.</param>
    /// <param name="picture">Draws the page's picture, at this corner on the screen and in this size.</param>
    /// <returns>The option the player picks, or null, and where the names end.</returns>
    public static (DisplayOption? Picked, float End) Headers(Lettering pen, DisplayOption chosen, float room, Action<Vector2, Vector2> picture)
    {
        const float Gap = 10;
        const float Tall = 66;
        const float Name = 18.9f;
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var card = new Vector2(MathF.Floor((room - (Gap * 2)) / 3), Tall);
        DisplayOption? picked = null;
        for (var i = 0; i < Options.Length; i++)
        {
            var (option, name, _) = Options[i];
            var x = (card.X + Gap) * i;
            var at = pen.At(x, 0);
            var on = option == chosen;
            if (Picks(option, on, at, card with { Y = Tall + 6 + Name }, out var hovered))
            {
                picked = option;
            }

            var (head, step) = option switch
            {
                DisplayOption.Immersive => (36f, 9f),
                DisplayOption.Compact => (21f, 8f),
                _ => (9f, 6.5f),
            };
            draw.AddRectFilled(at, at + (card * scale), ImGui.GetColorU32(Theme.Background), Corner * scale);
            if (option == DisplayOption.Minimal)
            {
                draw.AddRectFilled(at, at + (new Vector2(card.X, head) * scale), ImGui.GetColorU32(Theme.Middle), Corner * scale, ImDrawFlags.RoundCornersTop);
            }
            else
            {
                picture(at, card with { Y = head });
            }

            for (var (line, y) = (0, head + 6); line < 7 && y <= Tall - 4; line++, y += step)
            {
                draw.AddRectFilled(pen.At(x + 8, y), pen.At(x + card.X - 10 - (line * 13 % 22), y + 2.5f), ImGui.GetColorU32(Theme.WithAlpha(Theme.Muted, 0.6f)), 1.25f * scale);
            }

            Edge(at, card, on, hovered, Corner);
            var font = on ? Theme.Fonts.NoteStrong : Theme.Fonts.Note;
            pen.Write(font, x + ((card.X - pen.Width(font, name)) / 2), Tall + 6, Name, Theme.Text, name);
        }

        return (picked, Tall + 6 + Name);
    }

    /// <summary>Draws the edge of a small picture that can be chosen: yellow and thicker around the one in use.</summary>
    /// <param name="at">Its upper left corner on the screen.</param>
    /// <param name="size">Its size, at 100% UI scale.</param>
    /// <param name="on">Whether it's the one in use.</param>
    /// <param name="hovered">Whether the mouse is on it.</param>
    /// <param name="corner">How round its corners are.</param>
    public static void Edge(Vector2 at, Vector2 size, bool on, bool hovered, float corner)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var edge = on ? 2.5f : 1;
        var around = new Vector2(edge / 2) * scale;
        ImGui.GetWindowDrawList().AddRect(at - around, at + (size * scale) + around, ImGui.GetColorU32(on ? Theme.Accent : hovered ? Theme.Text : Theme.Middle), corner * scale, ImDrawFlags.None, edge * scale);
    }

    /// <summary>Gets which of <see cref="Lights"/> a light is.</summary>
    public static int IndexOf(PictureLight light) => light switch { PictureLight.Day => 0, PictureLight.Night => 1, _ => 2 };

    /// <summary>Gets the light one of <see cref="Lights"/> stands for.</summary>
    public static PictureLight LightAt(int index) => index switch { 0 => PictureLight.Day, 1 => PictureLight.Night, _ => PictureLight.EorzeaTime };

    /// <summary>Draws the choice of light on the homes' pictures. Returns true when the player picks another.</summary>
    public static bool Light(Configuration config)
    {
        var chosen = IndexOf(config.HomeLight);
        if (!Widgets.Segmented("home-light", Lights, ref chosen))
        {
            return false;
        }

        config.HomeLight = LightAt(chosen);
        return true;
    }

    // What one of the options does under the mouse and the keyboard. Returns whether the player picks it.
    private static bool Picks(DisplayOption option, bool on, Vector2 at, Vector2 size, out bool hovered)
    {
        var end = at + (size * ImGuiHelpers.GlobalScale);
        ImGui.SetCursorScreenPos(at);
        var clicked = ImGui.InvisibleButton($"##display-{option}", end - at);
#if TEST_COMMANDS
        Qa.TestHook.Press($"display.{option}", ref clicked, on);
#endif
        hovered = ImGui.IsItemHovered();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        Widgets.Outline(at, end, Corner * ImGuiHelpers.GlobalScale);
        return clicked && !on;
    }

    // How long the lines that stand for rows are, each as a part of the room for them.
    private static readonly float[] Lengths = [0.62f, 0.48f, 0.56f, 0.40f, 0.66f, 0.52f, 0.44f, 0.58f];

    // A window in small: its header with a name and a line under it, and rows with their pictures.
    private static void DrawWindow(DisplayOption option, Vector2 at, Vector2 card)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var goblet = Palette.Goblet;
        void Bar(float x, float y, float width, float height, Rgb colour, float strength) =>
            draw.AddRectFilled(at + (new Vector2(x, y) * scale), at + (new Vector2(x + width, y + height) * scale), ImGui.GetColorU32(Theme.Of(colour, strength)), height / 2 * scale);

        draw.AddRectFilled(at, at + (card * scale), ImGui.GetColorU32(Theme.Of(Palette.Mist.Page)), 8 * scale);
        var head = MathF.Round(card.Y * option switch { DisplayOption.Immersive => 0.5f, DisplayOption.Compact => 0.28f, _ => 0.19f });
        if (option == DisplayOption.Minimal)
        {
            draw.AddRectFilled(at, at + (new Vector2(card.X, head) * scale), ImGui.GetColorU32(Theme.Of(goblet.Panel)), 8 * scale, ImDrawFlags.RoundCornersTop);
            var disc = Math.Min(12, head - 4);
            Widgets.Disc(ResidentialDistrict.Goblet, at + (new Vector2(8, (head - disc) / 2) * scale), disc * scale);
            Bar(disc + 14, (head - 4.5f) / 2, card.X * 0.3f, 4.5f, goblet.Pale, 1);
        }
        else
        {
            var land = new Landscape(draw, at, card.X, head) { Corner = 8 };
            land.Sky(Skies.For(ResidentialDistrict.Goblet), Skies.HomeNight, 0);
            land.Place(Picture.Home(ResidentialDistrict.Goblet, night: false), null, 0, card.X * 1.05f / 1200, option == DisplayOption.Compact ? head * 0.25f : 0, 0, 1);
            var name = card.Y * (option == DisplayOption.Immersive ? 0.16f : 0.07f);
            Bar(9, name, card.X * 0.3f, 5, goblet.Ink, 1);
            Bar(9, name + 9, card.X * 0.2f, 3, goblet.Ink, 0.7f);
        }

        var (first, step, side) = option switch
        {
            DisplayOption.Immersive => (8f, 13f, 9f),
            DisplayOption.Compact => (7f, 9.6f, 7f),
            _ => (6f, 7f, 5f),
        };
        var row = 0;
        for (var y = head + first; y + side < card.Y - 2; y += step, row++)
        {
            var corner = at + (new Vector2(9, y) * scale);
            draw.AddRectFilled(corner, corner + (new Vector2(side) * scale), ImGui.GetColorU32(Theme.Of(Palette.Mist.Middle, 0.8f)), 2 * scale);
            Bar(side + 15, y + ((side - 2.5f) / 2), (card.X - side - 24) * Lengths[row % Lengths.Length], 2.5f, Palette.Mist.Quiet, 0.5f);
        }
    }
}
