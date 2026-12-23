using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// The look's own settings, drawn the same behind the header's picture button and in Settings › Appearance: how much
/// picture to show, as three small windows, and the light on the homes.
/// </summary>
internal static class LookOptions
{
    private static readonly (DisplayOption Option, string Name, string About)[] Options =
    [
        (DisplayOption.Immersive, "Immersive", "The full landscape"),
        (DisplayOption.Compact, "Compact", "Shallow, with more rows"),
        (DisplayOption.Minimal, "Minimal", "Details only, most rows"),
    ];

    /// <summary>Draws the three display options side by side. Returns true when the player picks another.</summary>
    /// <param name="config">The player's settings.</param>
    /// <param name="card">The size of each small window, at 100% UI scale.</param>
    /// <param name="gap">The room between them.</param>
    /// <param name="about">Whether to say what each one is.</param>
    public static bool Displays(Configuration config, Vector2 card, float gap, bool about)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = Theme.Fonts;
        var start = ImGui.GetCursorScreenPos();
        var lines = about ? 2 : 1;
        var tall = card.Y + 8 + (lines * 20);
        var changed = false;
        for (var i = 0; i < Options.Length; i++)
        {
            var (option, name, note) = Options[i];
            var at = start + (new Vector2((card.X + gap) * i, 0) * scale);
            ImGui.SetCursorScreenPos(at);
            if (ImGui.InvisibleButton($"##display-{option}", new Vector2(card.X, tall) * scale) && config.Display != option)
            {
                config.Display = option;
                changed = true;
            }

#if QA_BUILD
            Qa.QaProbe.MarkItem($"display.{option}", config.Display == option ? "selected" : null);
#endif
            var hovered = ImGui.IsItemHovered();
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }

            var on = config.Display == option;
            Preview(option, at, card);
            var edge = on ? 2.5f : 1;
            var out1 = new Vector2(edge / 2) * scale;
            ImGui.GetWindowDrawList().AddRect(at - out1, at + (card * scale) + out1, ImGui.GetColorU32(on ? Theme.Accent : hovered ? Theme.Text : Theme.Middle), 9 * scale, ImDrawFlags.None, edge * scale);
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
        return changed;
    }

    /// <summary>Gets the names of the lights a home's picture can have.</summary>
    public static IReadOnlyList<string> Lights { get; } = ["Day", "Night", "Eorzea time"];

    /// <summary>Gets which of <see cref="Lights"/> the player has chosen.</summary>
    public static int LightOf(Configuration config) => config.HomeLight switch { PictureLight.Day => 0, PictureLight.Night => 1, _ => 2 };

    /// <summary>Chooses one of <see cref="Lights"/>.</summary>
    public static void SetLight(Configuration config, int light) =>
        config.HomeLight = light switch { 0 => PictureLight.Day, 1 => PictureLight.Night, _ => PictureLight.EorzeaTime };

    /// <summary>Draws the choice of light on the homes' pictures. Returns true when the player picks another.</summary>
    public static bool Light(Configuration config)
    {
        var chosen = LightOf(config);
        if (!Widgets.Segmented("home-light", Lights, ref chosen))
        {
            return false;
        }

        SetLight(config, chosen);
        return true;
    }

    // How long the lines that stand for rows are, each as a part of the room for them.
    private static readonly float[] Lengths = [0.62f, 0.48f, 0.56f, 0.40f, 0.66f, 0.52f, 0.44f, 0.58f];

    // A window in small: its header with a name and a line under it, and rows with their pictures.
    private static void Preview(DisplayOption option, Vector2 at, Vector2 card)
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
