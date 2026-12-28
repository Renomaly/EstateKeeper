using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// The painted header the smaller windows have in place of a title bar, such as Settings and the shopping run: the
/// window's name beside the five districts or the market, and its buttons at the right. Dragging it moves the window, as
/// the main window's does. Also the small bar that a <see cref="FoldingWindow"/> leaves. Every size here is at 100% UI scale.
/// </summary>
internal static class WindowHeader
{
    /// <summary>A button at the right of a header.</summary>
    /// <param name="Id">Its id, and what drawing the header returns when it's clicked.</param>
    /// <param name="Icon">Its icon.</param>
    /// <param name="Tip">What it does.</param>
    /// <param name="Size">The icon's height.</param>
    /// <param name="On">Whether what it opens is open.</param>
    internal readonly record struct Button(string Id, FontAwesomeIcon Icon, string Tip, float Size = 15, bool On = false)
    {
        /// <summary>
        /// Gets whether Caretaker's face is on it (true), or the empty place it left when it hopped out (false). Null for every
        /// other button.
        /// </summary>
        public bool? Face { get; init; }
    }

    /// <summary>A button that was clicked: its id, and where its middle is on the screen.</summary>
    internal readonly record struct Click(string Id, Vector2 Middle);

    /// <summary>The size of a header's buttons: each one's width, their height, and the room at both ends.</summary>
    internal readonly record struct ButtonShape(float Cell, float Tall, float Pad)
    {
        public float WidthOf(int buttons) => (Cell * buttons) + (2 * Pad);
    }

    /// <summary>The flags of a window with a painted header.</summary>
    public const ImGuiWindowFlags Flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;

    /// <summary>The buttons of a small main window, and of a minimised one.</summary>
    public static readonly ButtonShape SmallShape = new(23, 26, 3);

    // What a minimised window has: the logo, its name from here on, and two buttons as far from the edge as in a small window.
    private const float BarHeight = 44;
    private const float BarLogo = 30;
    private const float BarName = 48;
    private const float BarMargin = 10;

    private static readonly ButtonShape Shape = new(27, 28, 5);

    private static readonly ResidentialDistrict[] Districts =
        [ResidentialDistrict.Shirogane, ResidentialDistrict.Goblet, ResidentialDistrict.Mist, ResidentialDistrict.LavenderBeds, ResidentialDistrict.Empyreum];

    /// <summary>Gets the button that closes a window.</summary>
    public static Button Close => new("close", FontAwesomeIcon.Times, "Close");

    /// <summary>Draws the window's name on the sea with the five districts, and leaves the cursor below it.</summary>
    /// <param name="window">What DalamudQA calls the window.</param>
    /// <param name="title">The window's name.</param>
    /// <param name="line">A few words under it, while the header is tall enough.</param>
    /// <param name="buttons">The window's buttons.</param>
    /// <param name="greets">Whether the window opens by itself, now and then: it shows more of the picture for its size.</param>
    /// <returns>The button that was clicked, or null.</returns>
    public static Click? DrawSea(string window, string title, string line, ReadOnlySpan<Button> buttons, bool greets = false)
    {
        var (width, height) = Size();
        var flat = Theme.Display == DisplayOption.Minimal;
        var tall = Theme.Display == DisplayOption.Immersive && (greets ? height > 380 : height > 600 && width >= 700) ? 112f : flat || width < 560 ? 44 : 60;
        var (pen, land) = Begin(width, tall);
        var fonts = Theme.Fonts;
        var (font, high, top) = tall > 90 ? (fonts.Title, 42f, 22f) : tall > 50 ? (fonts.Hero, 31.4f, 14f) : (fonts.Heading, 26.4f, 9f);
        var (x, edge) = width < 700 ? (18f, 12f) : (26f, 18f);
        var start = width - edge - Shape.WidthOf(buttons.Length);
        var name = pen.Fit(font, title, start - x - 12);
        var end = x + Math.Max(pen.Width(font, name), tall > 90 ? pen.Width(fonts.Strong, line) : 0);
        if (flat)
        {
            land.Band();
        }
        else
        {
            // As many islands as there's room for between the words and the buttons.
            var left = end + (tall > 90 ? 15 : 8);
            var count = Math.Clamp((int)((start - left) / (greets && tall > 90 ? 100 : 58)), 0, Districts.Length);
            var step = count == 0 ? 0 : (start - left) / count;
            var size = Math.Min(step / 432, (tall > 90 ? tall - 24 : tall + 2) / 300);
            land.Sky(Skies.Sea, Skies.Night, 0);
            land.Isles("day", 0, size, tall > 90 ? -6 : -3, count == 0 ? tall - 16 : null, [.. Districts.Take(count).Select((d, i) => (d, left + (step * (i + 0.5f))))], clouds: tall > 90);
        }

        var ink = flat ? Theme.Text : Theme.Ink;
        pen.Write(font, x, top, high, ink, name);
        if (tall > 90)
        {
            pen.Write(fonts.Strong, x, top + high + 2, 21, ink, line);
        }

        var clicked = Buttons(pen, window, start, top, Shape, ink, 0, flat, buttons);
        End(tall);
        return clicked;
    }

    /// <summary>Draws a plot's address beside its district, and leaves the cursor below it.</summary>
    /// <param name="window">What DalamudQA calls the window.</param>
    /// <param name="place">The plot.</param>
    /// <param name="line">What it is: its size, its price and who can buy it.</param>
    /// <param name="night">Whether it's night on House Hunt's pages.</param>
    /// <param name="buttons">The window's buttons.</param>
    /// <param name="low">Whether it stays low in a tall window, one with a picture of its own.</param>
    /// <returns>The button that was clicked, or null.</returns>
    public static Click? DrawPlot(string window, (ResidentialDistrict District, int Ward, int Plot) place, string line, bool night, ReadOnlySpan<Button> buttons, bool low = false)
    {
        const float x = 20;
        var (width, height) = Size();
        var (district, ward, plot) = place;
        var flat = Theme.Display == DisplayOption.Minimal;
        var tall = Theme.Display == DisplayOption.Immersive && height >= 460 && !low ? 124f : flat || width < 560 ? 44 : 60;
        var dark = night ? 1 : 0;
        var (pen, land) = Begin(width, tall);
        var fonts = Theme.Fonts;
        var start = width - (width < 700 ? 12 : 18) - Shape.WidthOf(buttons.Length);
        var ink = flat ? Theme.Text : Theme.Of(Palette.Mist.Ink.Mix(new Rgb(255, 255, 255), dark));
        var address = HousingInfo.Address(district, ward, plot);
        if (flat)
        {
            land.Band();
        }
        else
        {
            land.Sky(Skies.Sea, Skies.Night, dark);
        }

        if (tall > 90)
        {
            // The address on one line, or the district above the ward and the plot.
            var size = (tall + 10) / 300;
            var half = 230 * size;
            string[] lines = pen.Width(fonts.Hero, address) + x + 12 <= start - 10 - (2 * half) ? [address] : address.Split(", ", 2);
            lines = lines.Length == 2 ? [lines[0] + ",", lines[1]] : lines;
            var end = x + Math.Max(lines.Max(l => pen.Width(fonts.Hero, l)), pen.Width(fonts.Strong, line));
            var middle = start - 10 - half;
            if (middle - half < end + 12)
            {
                // Too narrow for it to stand beside the buttons, so it's a smaller one under them.
                size = (tall - 40) / 300;
                middle = width - 12 - (230 * size);
            }

            land.Isles("day", dark, size, 6, null, [(district, middle)]);
            var block = (lines.Length * 31.4f) + 2 + 21;
            var top = (tall - block) / 2;
            foreach (var part in lines)
            {
                pen.Write(fonts.Hero, x, top, 31.4f, ink, part);
                top += 31.4f;
            }

            pen.Write(fonts.Strong, x, top + 2, 21, ink, pen.Fit(fonts.Strong, line, width - (2 * x)));
        }
        else
        {
            var font = tall > 50 ? fonts.Hero : fonts.Heading;
            var (high, top) = tall > 50 ? (31.4f, 14f) : (26.4f, 9f);
            var room = start - 12 - x;
            var words = pen.FitAddress(font, district, ward, plot, room);
            var end = x + pen.Width(font, words);
            var beside = pen.Width(fonts.NoteStrong, line);
            var fits = end + 12 + beside <= start - 12;
            end = fits ? end + 12 + beside : end;
            var size = (tall + 2) / 300;
            if (!flat)
            {
                var half = 230 * size;
                var shows = start - end - 20 >= 2 * half;
                land.Isles("day", dark, size, -3, shows ? null : tall - 16, shows ? [(district, start - 10 - half)] : [], clouds: false);
            }

            var after = pen.Write(font, x, top, high, ink, words);
            if (fits)
            {
                pen.Stand(fonts.NoteStrong, after + 12, top + pen.Foot(font, high), ink, line);
            }
        }

        var clicked = Buttons(pen, window, start, tall > 90 ? 16 : tall > 50 ? 16 : 8, Shape, ink, dark, flat, buttons);
        land.KeepClear(pen);
        End(tall);
        return clicked;
    }

    /// <summary>Draws where a shopping run is, over the market, and leaves the cursor below it.</summary>
    /// <param name="window">What DalamudQA calls the window.</param>
    /// <param name="name">The window's name, and what it's about in quieter words.</param>
    /// <param name="title">Where the run is, or how it went.</param>
    /// <param name="line">A few words under the title.</param>
    /// <param name="few">Fewer words, beside the title while the header is low.</param>
    /// <param name="buttons">The window's buttons.</param>
    /// <returns>The button that was clicked, or null.</returns>
    public static Click? DrawMarket(string window, (string Name, string Tag, string About) name, string title, string line, string few, float night, ReadOnlySpan<Button> buttons)
    {
        const float x = 18;
        const float sky = 34;
        var (width, height) = Size();
        var flat = Theme.Display == DisplayOption.Minimal;
        var tall = Theme.Display == DisplayOption.Immersive && height >= 400 ? 138f : 48;
        var (pen, land) = Begin(width, tall);
        var fonts = Theme.Fonts;
        var shape = new ButtonShape(25, 26, 4);
        var start = width - 12 - shape.WidthOf(buttons.Length);
        var ink = flat ? Theme.Text : Vector4.Lerp(Theme.Ink, Vector4.One, night);
        var market = Picture.Market;
        if (tall > 90)
        {
            var words = pen.Fit(fonts.Title, title, width - (2 * x));
            var end = x + pen.Width(fonts.Title, words);
            land.Sky(Skies.Place, Skies.HomeNight, night);
            var from = Math.Max(width * 0.42f, end);
            land.Place(market, market.AtNight, night, (tall - sky) / (market.Height - sky), 0, from, from + 110);
            var after = pen.Write(fonts.Strong, x, 11, 26, ink, name.Name) + 8;
            var tag = pen.Width(fonts.NoteStrong, name.Tag) + 14;
            ImGui.GetWindowDrawList().AddRectFilled(pen.At(after, 14.5f), pen.At(after + tag, 33.5f), ImGui.GetColorU32(Theme.WithAlpha(ink, 0.16f)), 9.5f * ImGuiHelpers.GlobalScale);
            pen.Write(fonts.NoteStrong, after + 7, 14.5f, 18, ink, name.Tag);
            after += tag + 8;
            if (name.About.Length > 0 && start - 12 - after > 40)
            {
                pen.Write(fonts.Note, after, 11, 26, ink, pen.Fit(fonts.Note, name.About, start - 12 - after));
            }

            pen.Write(fonts.Title, x, 48, 42, ink, words);
            pen.Write(fonts.NoteStrong, x, 93, 18.9f, ink, pen.Fit(fonts.NoteStrong, line, width - (2 * x)));
        }
        else
        {
            var beside = pen.Width(fonts.NoteStrong, few);
            var room = start - 12 - x;
            var words = pen.Fit(fonts.Heading, title, room);
            var end = x + pen.Width(fonts.Heading, words);
            var fits = few.Length > 0 && end + 10 + beside <= x + room;
            end = fits ? end + 10 + beside : end;
            if (flat)
            {
                land.Band();
            }
            else
            {
                land.Sky(Skies.Place, Skies.HomeNight, night);
                land.Place(market, market.AtNight, night, tall / market.Height, 0, end + 4, end + 64, clouds: false, inset: width - start - 8);
            }

            var after = pen.Write(fonts.Heading, x, 11, 26.4f, ink, words);
            if (fits)
            {
                pen.Stand(fonts.NoteStrong, after + 10, 11 + pen.Foot(fonts.Heading, 26.4f), ink, few);
            }
        }

        var clicked = Buttons(pen, window, start, 11, shape, ink, night, flat, buttons);
        End(tall);
        return clicked;
    }

    /// <summary>Gets how large a minimised window is, which goes by its name.</summary>
    /// <param name="name">The window's name.</param>
    public static Vector2 BarSize(string name)
    {
        using var font = Theme.Fonts.Heading.Push();
        return new Vector2(BarName + MathF.Ceiling(ImGui.CalcTextSize(name).X / ImGuiHelpers.GlobalScale) + 14 + SmallShape.WidthOf(2) + BarMargin, BarHeight);
    }

    /// <summary>Reads the bar's logo while the window is still open, so it's there as soon as the bar is.</summary>
    public static void PrepareBar() => Widgets.Logo(null, BarLogo * ImGuiHelpers.GlobalScale);

    /// <summary>Gets where the middle of one of the bar's buttons is, from its upper left corner.</summary>
    /// <param name="bar">The bar's size.</param>
    /// <param name="fromEnd">Which one, counted from the right. The second opens a minimised window.</param>
    public static Vector2 BarButton(Vector2 bar, int fromEnd = 2) => new(bar.X - BarMargin - SmallShape.Pad - ((fromEnd - 0.5f) * SmallShape.Cell), bar.Y / 2);

    /// <summary>
    /// Draws all there is of a minimised window: the logo and its name on the sea, and its buttons. Renomaly, 2026-12-24: "It
    /// would look better if when minimised it only showed EstateKeeper name and logo". The mini window has it for a header.
    /// </summary>
    /// <param name="window">What DalamudQA calls the window.</param>
    /// <param name="name">The window's name.</param>
    /// <param name="night">Whether it's night on House Hunt's pages.</param>
    /// <param name="buttons">The buttons.</param>
    /// <param name="tall">How tall it is over the rest of a window, or null when there's nothing under it.</param>
    /// <returns>The button that was clicked, or null.</returns>
    public static Click? DrawBar(string window, string name, bool night, ReadOnlySpan<Button> buttons, float? tall = null)
    {
        var whole = tall is null;
        var (width, height) = Size();
        var high = tall ?? height;
        var dark = night ? 1 : 0;
        var flat = Theme.Display == DisplayOption.Minimal;
        var (pen, land) = Begin(width, high, whole);
        if (flat)
        {
            land.Band();
        }
        else
        {
            land.Sky(Skies.Sea, Skies.Night, dark, land.AboveFoot);
            land.Isles("day", dark, 0, 0, high - 16, [], clouds: false);
        }

        Widgets.Logo(pen.At(8, (high - BarLogo) / 2), BarLogo * ImGuiHelpers.GlobalScale);
        var ink = flat ? Theme.Text : Theme.Of(Palette.Mist.Ink.Mix(new Rgb(255, 255, 255), dark));
        pen.Write(Theme.Fonts.Heading, BarName, (high - 26.4f) / 2, 26.4f, ink, name);
        var clicked = Buttons(pen, window, width - BarMargin - SmallShape.WidthOf(buttons.Length), (high - SmallShape.Tall) / 2, SmallShape, ink, dark, flat, buttons);
        land.KeepClear(pen);
        End(high);
        return clicked;
    }

    /// <summary>Draws a header's buttons together on a light pill, a dark one by night.</summary>
    /// <param name="pen">What draws on the header.</param>
    /// <param name="window">What DalamudQA calls the window.</param>
    /// <param name="start">The pill's left edge.</param>
    /// <param name="top">The pill's upper edge.</param>
    /// <param name="shape">The buttons' size.</param>
    /// <param name="ink">The icons' colour.</param>
    /// <param name="night">How far night has come, 0 to 1.</param>
    /// <param name="flat">Whether there's no picture, and so no need for a pill.</param>
    /// <param name="buttons">The buttons.</param>
    /// <returns>The button that was clicked, or null.</returns>
    public static Click? Buttons(Lettering pen, string window, float start, float top, ButtonShape shape, Vector4 ink, float night, bool flat, ReadOnlySpan<Button> buttons)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var (cell, tall, pad) = shape;
        var end = start + shape.WidthOf(buttons.Length);
        if (!flat)
        {
            var light = Theme.Of(new Rgb(255, 255, 255), 0.52f * (1 - night));
            var deep = Theme.Of(Rgb.Parse("#081826"), 0.5f * night);
            draw.AddRectFilled(pen.At(start, top), pen.At(end, top + tall), ImGui.GetColorU32(light), tall / 2 * scale);
            draw.AddRectFilled(pen.At(start, top), pen.At(end, top + tall), ImGui.GetColorU32(deep), tall / 2 * scale);
        }

        Click? clicked = null;
        for (var i = 0; i < buttons.Length; i++)
        {
            var (id, icon, tip, size, on) = buttons[i];
            var face = buttons[i].Face;
            var x = start + pad + (i * cell);
            ImGui.SetCursorScreenPos(pen.At(x, top));
            var pressed = ImGui.InvisibleButton($"##{id}", new Vector2(cell, tall) * scale);
#if TEST_COMMANDS
            Qa.TestHook.Press($"{window}.{id}", ref pressed, on);
#endif
            var hovered = ImGui.IsItemHovered();
            var middle = pen.At(x + (cell / 2), top + (tall / 2));
            if (pressed)
            {
                clicked = new Click(id, middle);
            }

            if (hovered || on)
            {
                draw.AddCircleFilled(middle, 12.5f * scale, ImGui.GetColorU32(on ? ink : Theme.WithAlpha(ink, 0.14f)));
            }

            // White on a dark circle and dark on a white one.
            var paper = ink.X + ink.Y + ink.Z > 1.5f ? Theme.OnAccent : Theme.Text;
            if (face is { } there)
            {
                DrawFace(draw, middle, cell > 25 ? 31 : 25, there);
            }
            else
            {
                pen.Icon(icon, x + (cell / 2), top + (tall / 2), size, on ? paper : ink);
            }

            Widgets.Outline(middle - new Vector2(12.5f * scale), middle + new Vector2(12.5f * scale), 12.5f * scale);
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.HeaderTooltip(tip, pen.At(x, 0).X, pen.At(0, top + tall).Y);
            }
        }

        return clicked;
    }

    // A little larger than the other icons, so the brushstrokes show. While it's out, its place is dark and empty.
    private static void DrawFace(ImDrawListPtr draw, Vector2 middle, float size, bool there)
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (!there)
        {
            draw.AddCircleFilled(middle, 12.5f * scale, ImGui.GetColorU32(new Vector4(0.137f, 0.169f, 0.149f, 0.92f)));
            draw.AddCircle(middle, 12f * scale, ImGui.GetColorU32(new Vector4(0, 0, 0, 0.35f)), 32, 1.5f * scale);
            return;
        }

        var from = middle - (new Vector2(size / 2, (size / 2) + (size > 28 ? 2 : 1)) * scale);
        if (Landscape.Paintings.Get(Picture.CaretakerFace, size * scale) is { } face)
        {
            draw.AddImage(face.Handle, from, from + new Vector2(size * scale));
        }
    }

    private static (float Width, float Height) Size() => (ImGui.GetWindowWidth() / ImGuiHelpers.GlobalScale, ImGui.GetWindowHeight() / ImGuiHelpers.GlobalScale);

    private static (Lettering Pen, Landscape Land) Begin(float width, float tall, bool whole = false)
    {
        var at = ImGui.GetWindowPos();
        var draw = ImGui.GetWindowDrawList();
        ImGui.PushClipRect(at, at + (new Vector2(width, tall) * ImGuiHelpers.GlobalScale), false);
        return (new Lettering(draw, at) { Written = [] }, new Landscape(draw, at, width, tall) { Whole = whole });
    }

    private static void End(float tall)
    {
        ImGui.PopClipRect();
        ImGui.SetCursorPos(new Vector2(0, tall * ImGuiHelpers.GlobalScale));
    }
}
