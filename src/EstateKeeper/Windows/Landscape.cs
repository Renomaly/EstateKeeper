using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// Draws the painted picture behind a header: sky, clouds, sea and islands, or a home or place at the right that fades out
/// under the words. Every size here is at 100% UI scale, counted from the header's top left corner.
/// </summary>
/// <param name="draw">What to draw on.</param>
/// <param name="origin">The header's top left corner on the screen.</param>
/// <param name="width">The header's width.</param>
/// <param name="height">The header's height.</param>
internal sealed partial class Landscape(ImDrawListPtr draw, Vector2 origin, float width, float height)
{
    // The clouds drift to and fro by this much in this many seconds.
    private const float Drift = 14;
    private const float DriftSeconds = 90;

    private readonly float scale = ImGuiHelpers.GlobalScale;

    // Every star's middle, and its corners in the draw list.
    private readonly List<(Vector2 At, int First, int End)> stars = [];

    /// <summary>Gets how round the two upper corners are: as round as the window's.</summary>
    public float Corner { get; init; } = 12;

    /// <summary>Gets a value indicating whether the picture fills the window, so the two lower corners are round too.</summary>
    public bool Whole { get; init; }

    /// <summary>Gets how far down the sky goes when the sea covers its foot, or it would show around the sea's round corners.</summary>
    public float AboveFoot => Whole ? height - Corner : height;

    /// <summary>Gets or sets the paintings, made by the plugin once.</summary>
    public static Paintings Paintings { get; set; } = null!;

    private Vector2 End => origin + (new Vector2(width, height) * scale);

    /// <summary>Fills the header with a sky.</summary>
    /// <param name="day">The sky by day.</param>
    /// <param name="night">The sky by night.</param>
    /// <param name="dark">How far night has come, 0 to 1.</param>
    /// <param name="down">How far down the sky goes, or null for all of the header.</param>
    public void Sky(IReadOnlyList<SkyStop> day, IReadOnlyList<SkyStop> night, float dark, float? down = null)
    {
        var tall = down ?? height;
        var end = End with { Y = origin.Y + (tall * scale) };
        Span<float> breaks = stackalloc float[day.Count + night.Count + 1];
        var count = 0;
        foreach (var stop in day)
        {
            breaks[count++] = stop.At;
        }

        foreach (var stop in night)
        {
            breaks[count++] = stop.At;
        }

        breaks[count] = 1;
        breaks.Sort();

        uint At(float y) => ImGui.GetColorU32(Theme.Of(Skies.At(day, y / tall).Mix(Skies.At(night, y / tall), dark)));

        // The top strip has the window's round corners. A gradient can't have them, so its colours are put in afterwards.
        var strip = origin + new Vector2(0, MathF.Round(Corner * scale));
        var first = draw.VtxBuffer.Size;
        draw.AddRectFilled(origin, new Vector2(end.X, strip.Y), 0xFFFFFFFF, Corner * scale, ImDrawFlags.RoundCornersTop);
        Recolour(first, p => At(Math.Clamp((p.Y - origin.Y) / scale, 0, Corner)));

        // A pixel up into the strip: on a card that starts between two pixels, a dark line would show where they meet.
        var top = strip.Y - 1;
        foreach (var share in breaks)
        {
            var bottom = Math.Min(MathF.Round(origin.Y + (share * tall * scale)), end.Y);
            if (bottom <= top)
            {
                continue;
            }

            var (above, below) = (At((top - origin.Y) / scale), At((bottom - origin.Y) / scale));
            draw.AddRectFilledMultiColor(new Vector2(origin.X, top), new Vector2(end.X, bottom), above, above, below, below);
            top = bottom;
        }
    }

    /// <summary>The sun's path over the islands.</summary>
    /// <param name="Share">How much of the period has gone, 0 to 1.</param>
    /// <param name="Marks">Where the days are, as shares of the period.</param>
    /// <param name="Top">Where the path is highest.</param>
    /// <param name="Foot">Where it starts and ends.</param>
    public readonly record struct SunArc(float Share, IReadOnlyList<float> Marks, float Top, float Foot);

    /// <summary>Draws islands in the open sea, with stars by night.</summary>
    /// <param name="light">"day" or "dawn", until night comes.</param>
    /// <param name="dark">How far night has come, 0 to 1.</param>
    /// <param name="size">How large the islands are; 1 is 460 px wide.</param>
    /// <param name="low">How far they reach below the header's edge, or above it when negative.</param>
    /// <param name="horizon">Where the sea starts, or null for where it meets the islands.</param>
    /// <param name="islands">The islands, each with its middle.</param>
    /// <param name="clouds">Whether there are clouds; a very low header has no room for them.</param>
    /// <param name="arc">The sun's path, when it goes over the islands and not along a line under them.</param>
    /// <param name="near">Whether it's one plot's own district, under the thin clouds that also go over a home.</param>
    public void Isles(string light, float dark, float size, float low, float? horizon, IReadOnlyList<(ResidentialDistrict District, float Middle)> islands, bool clouds = true, SunArc? arc = null, bool near = false)
    {
        var top = height + low - (300 * size);
        var sea = horizon ?? (top + (196 * size));
        if (clouds)
        {
            Clouds(near ? "soft" : light, 0.9f * (1 - dark));
            Clouds("night", 0.5f * dark);
        }

        Stars(Math.Min(46, (int)width / 12), sea - 24, dark, sea);
        if (arc is { } path)
        {
            Arc(path, dark);
        }

        if (sea < height)
        {
            var wide = Math.Max(width, 1500 * size);
            var deep = Math.Max(104 * wide / 1500, height - sea) + 2;
            Draw(Picture.Sea(light), (width - wide) / 2, sea - 1, wide, deep, 1);
            Draw(Picture.Sea("night"), (width - wide) / 2, sea - 1, wide, deep, dark);
        }

        foreach (var (district, middle) in islands)
        {
            Draw(Picture.Island(district, night: false), middle - (230 * size), top, 460 * size, 330 * size, 1);
            Draw(Picture.Island(district, night: true), middle - (230 * size), top, 460 * size, 330 * size, dark);
        }
    }

    // Where the roof of each island's house is in its painting, which is 460 px wide.
    private static Vector2 RoofIn(ResidentialDistrict district) => district switch
    {
        ResidentialDistrict.LavenderBeds => new(268, 170),
        ResidentialDistrict.Goblet => new(278, 154),
        ResidentialDistrict.Shirogane => new(240, 168),
        ResidentialDistrict.Empyreum => new(187, 172),
        _ => new(180, 164),
    };

    /// <summary>Draws a name on a thin stem over an island's house.</summary>
    /// <param name="island">The island and its middle, as given to <see cref="Isles"/>.</param>
    /// <param name="size">How large the islands are.</param>
    /// <param name="low">How far they reach below the header's edge.</param>
    /// <param name="name">The name.</param>
    /// <param name="fill">The colour behind it.</param>
    /// <param name="ink">The colour of its letters.</param>
    /// <param name="done">Whether it has a tick in front.</param>
    public void Tag((ResidentialDistrict District, float Middle) island, float size, float low, string name, Vector4 fill, Vector4 ink, bool done)
    {
        const float tall = 26.5f;
        const float stem = 14;
        var roof = RoofIn(island.District);
        var pen = new Lettering(draw, origin);
        var font = Theme.Fonts.NoteStrong;
        var mark = done ? 17 : 0;
        var wide = pen.Width(font, name) + mark + 20;
        var at = new Vector2(island.Middle + ((roof.X - 230) * size), height + low - (300 * size) + (roof.Y * size));
        var left = at.X - (wide / 2);
        var top = at.Y - stem - tall;
        draw.AddRectFilled(pen.At(at.X - 0.75f, top + tall - 1), pen.At(at.X + 0.75f, at.Y), ImGui.GetColorU32(fill));
        draw.AddRectFilled(pen.At(left, top), pen.At(left + wide, top + tall), ImGui.GetColorU32(fill), 13 * scale);
        if (done)
        {
            Widgets.DrawIcon(FontAwesomeIcon.Check, pen.At(left + 15.5f, top + (tall / 2)), 10 * scale, ImGui.GetColorU32(ink));
        }

        pen.Write(font, left + 10 + mark, top, tall - 1, ink, name);
    }

    /// <summary>Draws a home or a place at the right edge, fading out towards the words.</summary>
    /// <param name="picture">The painting by day.</param>
    /// <param name="night">The painting by night, if there is one.</param>
    /// <param name="dark">How far night has come, 0 to 1.</param>
    /// <param name="size">How large it is; 1 is 1,200 px wide.</param>
    /// <param name="lower">How far its foot reaches below the header.</param>
    /// <param name="fadeFrom">Where it starts to show.</param>
    /// <param name="fadeTo">Where it shows in full.</param>
    /// <param name="clouds">Whether there are clouds; a very low header has no room for them.</param>
    /// <param name="inset">How far it stays from the right edge, fading out on that side too.</param>
    public void Place(Picture picture, Picture? night, float dark, float size, float lower, float fadeFrom, float fadeTo, bool clouds = true, float inset = 0)
    {
        if (clouds)
        {
            Clouds("soft", 0.85f * (1 - dark));
            Clouds("night", 0.35f * dark);
        }

        var (wide, tall) = (picture.Width * size, picture.Height * size);
        var left = width - wide - inset;
        var from = Math.Max(fadeFrom, left);

        // A painting that covers everything, with no words on it, has no soft side at all.
        (float From, float To)? start = left <= 0 && fadeTo <= left ? null : (from, Math.Max(fadeTo, from + (inset > 0 ? 60 : Math.Clamp(width * 0.13f, 60, 110))));
        (float From, float To)? end = inset > 0 ? (width - inset - 40, width - inset - 8) : null;
        Draw(picture, left, height - tall + lower, wide, tall, 1, start, end);
        if (night is { } after)
        {
            Draw(after, left, height - tall + lower, wide, tall, dark, start, end);
        }
    }

    /// <summary>
    /// Draws the player's own picture at the right edge, fading into the home's colour under the words. The places' names and
    /// the window's buttons stand on it, so it's darker at the top.
    /// </summary>
    /// <param name="file">The picture's file.</param>
    /// <param name="end">Where the words end, with the room they need after them.</param>
    /// <param name="colours">The home's colours.</param>
    public void Photo(string file, float end, Palette colours)
    {
        draw.AddRectFilled(origin, End, ImGui.GetColorU32(Theme.Of(colours.Panel)), Corner * scale, ImDrawFlags.RoundCornersTop);
        var spot = OwnPicture.Beside(width, height, Paintings.ShapeOf(file) ?? OwnPicture.Usual, end);
        Draw(Paintings.Photo(file, spot.Width * scale), spot.X, spot.Y, spot.Width, spot.Height, 1, (spot.FadeFrom, spot.FadeTo));
        Shade(colours.OnBright, 0.85f, 60);
    }

    /// <summary>Fills a small picture, such as a card's, with the player's own.</summary>
    /// <param name="file">The picture's file.</param>
    /// <param name="behind">The colour until it has been read.</param>
    public void Photo(string file, Vector4 behind)
    {
        draw.AddRectFilled(origin, End, ImGui.GetColorU32(behind), Corner * scale, Whole ? ImDrawFlags.RoundCornersAll : ImDrawFlags.RoundCornersTop);
        var spot = OwnPicture.Filling(width, height, Paintings.ShapeOf(file) ?? OwnPicture.Usual);
        Draw(Paintings.Photo(file, spot.Width * scale), spot.X, spot.Y, spot.Width, spot.Height, 1);
    }

    // Darkens the picture from its upper edge down, less and less.
    private void Shade(Rgb colour, float strength, float tall)
    {
        uint At(float y) => ImGui.GetColorU32(Theme.Of(colour, strength * Math.Clamp(1 - (y / tall), 0, 1)));
        var strip = origin.Y + MathF.Round(Corner * scale);
        var first = draw.VtxBuffer.Size;
        draw.AddRectFilled(origin, new Vector2(End.X, strip), 0xFFFFFFFF, Corner * scale, ImDrawFlags.RoundCornersTop);
        Recolour(first, p => At((p.Y - origin.Y) / scale));
        var (above, below) = (At((strip - origin.Y) / scale), At(tall));
        draw.AddRectFilledMultiColor(new Vector2(origin.X, strip), new Vector2(End.X, origin.Y + (Math.Min(tall, height) * scale)), above, above, below, below);
    }

    /// <summary>Draws Minimal's plain band in place of a picture.</summary>
    public void Band()
    {
        if (Whole)
        {
            draw.AddRectFilled(origin, End, ImGui.GetColorU32(Theme.Surface), Corner * scale);
            return;
        }

        draw.AddRectFilled(origin, End, ImGui.GetColorU32(Theme.Surface), Corner * scale, ImDrawFlags.RoundCornersTop);
        draw.AddRectFilled(new Vector2(origin.X, End.Y - Math.Max(1, scale)), End, ImGui.GetColorU32(Theme.Border));
    }

    /// <summary>Draws the lottery's period as a line, with the sun where the time now is and a mark for every day.</summary>
    /// <param name="y">Where the line is.</param>
    /// <param name="share">How much of the period has gone, 0 to 1.</param>
    /// <param name="marks">Where the days are, as shares of the period.</param>
    /// <param name="ink">The line's colour.</param>
    /// <param name="dark">How far night has come, 0 to 1: the sun turns into the moon.</param>
    /// <param name="left">Where it starts.</param>
    /// <param name="right">Where it ends.</param>
    public void SunLine(float y, float share, IReadOnlyList<float> marks, Vector4 ink, float dark, float left, float right)
    {
        var from = origin + (new Vector2(left, y) * scale);
        var full = (right - left) * scale;
        var now = from + new Vector2(full * Math.Clamp(share, 0, 1), 0);
        var line = ImGui.GetColorU32(ink);
        var faint = ImGui.GetColorU32(Theme.WithAlpha(ink, ink.W * 0.55f));
        var half = Math.Max(1, scale);
        draw.AddRectFilled(from - new Vector2(0, half), now + new Vector2(0, half), line);
        var thin = 0.8f * scale;
        for (var x = now.X; x < from.X + full; x += 7 * scale)
        {
            draw.AddRectFilled(new Vector2(x, from.Y - thin), new Vector2(Math.Min(x + (2 * scale), from.X + full), from.Y + thin), faint);
        }

        foreach (var mark in marks)
        {
            draw.AddCircleFilled(from + new Vector2(full * mark, 0), 2.6f * scale, mark < share ? line : faint);
        }

        var sun = Rgb.Parse("#FFE9A6").Mix(Rgb.Parse("#FBF6DC"), dark);
        draw.AddCircleFilled(now, 7 * scale, ImGui.GetColorU32(Theme.Of(sun)));
        draw.AddCircle(now, 7 * scale, ImGui.GetColorU32(Theme.Of(Rgb.Parse("#0B2436"))), 0, 1.6f * scale);
    }

    // The sun's path from its rise to its setting: a line up to where it is, dots from there on, and a mark for every day.
    private void Arc(SunArc path, float dark)
    {
        const float inset = 54;
        const int steps = 48;
        var share = Math.Clamp(path.Share, 0, 1);
        Vector2 At(float t) => origin + (SunPath.Point(t, width, path.Top, path.Foot, inset) * scale);
        var white = ImGui.GetColorU32(new Vector4(1, 1, 1, 0.95f));
        var soft = ImGui.GetColorU32(new Vector4(1, 1, 1, 0.78f));
        for (var i = 0; i <= steps; i++)
        {
            draw.PathLineTo(At(share * i / steps));
        }

        draw.PathStroke(white, ImDrawFlags.None, 1.6f * scale);
        for (float along = share, left = 8; along < 1; along += 0.002f)
        {
            // A dot every 8 px along the path.
            left -= Vector2.Distance(At(along), At(along + 0.002f)) / scale;
            if (left <= 0)
            {
                draw.AddCircleFilled(At(Math.Min(1, along + 0.002f)), 0.95f * scale, soft);
                left += 8;
            }
        }

        foreach (var mark in path.Marks)
        {
            if (Math.Abs(mark - share) >= 0.03f)
            {
                draw.AddCircleFilled(At(mark), 2.6f * scale, mark < share ? white : soft);
            }
        }

        var middle = At(share);
        var disc = 26 - (2 * dark);
        var glow = Rgb.Parse("#FFF6D2").Mix(Rgb.Parse("#BFD8EE"), dark);
        Glow(middle, disc * 4.4f * scale, Theme.Of(glow), 0.95f);
        draw.AddCircleFilled(middle, disc * scale, ImGui.GetColorU32(Theme.Of(Rgb.Parse("#FFFBEA").Mix(Rgb.Parse("#FBF6DC"), dark))));

        // The moon's seas.
        var sea = ImGui.GetColorU32(Theme.Of(Rgb.Parse("#D9D3B4"), 0.6f * dark));
        if (dark > 0)
        {
            draw.AddCircleFilled(middle + (new Vector2(-7, -6) * scale), 5 * scale, sea);
            draw.AddCircleFilled(middle + (new Vector2(9, 5) * scale), 6.5f * scale, sea);
            draw.AddCircleFilled(middle + (new Vector2(-3, 11) * scale), 3.5f * scale, sea);
        }
    }

    /// <summary>Draws light that is strongest in the middle and gone at the edge.</summary>
    /// <param name="middle">Its middle on the screen.</param>
    /// <param name="radius">How far it reaches, in pixels on the screen.</param>
    /// <param name="colour">Its colour.</param>
    /// <param name="strength">How strong it is in the middle, 0 to 1.</param>
    public void Glow(Vector2 middle, float radius, Vector4 colour, float strength) =>

        // Half as strong at a fifth of the way, as in the approved pictures.
        Light(middle, new Vector2(radius), colour, strength, [(0.22f, 0.53f), (0.45f, 0.29f), (0.7f, 0.12f), (1, 0)]);

    /// <summary>Draws light in a round or a long shape.</summary>
    /// <param name="middle">Its middle on the screen.</param>
    /// <param name="reach">How far it reaches to the side and up and down, in pixels on the screen.</param>
    /// <param name="colour">Its colour.</param>
    /// <param name="strength">How strong it is in the middle, 0 to 1.</param>
    /// <param name="rings">How much of that is left on the way out, each as a share of the way and of the strength.</param>
    private void Light(Vector2 middle, Vector2 reach, Vector4 colour, float strength, ReadOnlySpan<(float At, float Share)> rings)
    {
        const int spokes = 40;
        var uv = ImGui.GetFontTexUvWhitePixel();
        draw.PrimReserve(spokes * 3 + (spokes * 6 * (rings.Length - 1)), 1 + (spokes * rings.Length));
        var first = draw.VtxCurrentIdx;
        draw.PrimWriteVtx(middle, uv, ImGui.GetColorU32(Theme.WithAlpha(colour, strength)));
        foreach (var (at, share) in rings)
        {
            var ink = ImGui.GetColorU32(Theme.WithAlpha(colour, strength * share));
            for (var i = 0; i < spokes; i++)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.Tau / spokes);
                draw.PrimWriteVtx(middle + (new Vector2(cos, sin) * reach * at), uv, ink);
            }
        }

        for (var i = 0; i < spokes; i++)
        {
            var next = (i + 1) % spokes;
            Triangle(0, 1 + i, 1 + next);
            for (var ring = 1; ring < rings.Length; ring++)
            {
                var (inner, outer) = (1 + ((ring - 1) * spokes), 1 + (ring * spokes));
                Triangle(inner + i, outer + i, outer + next);
                Triangle(inner + i, outer + next, inner + next);
            }
        }

        void Triangle(int a, int b, int c)
        {
            draw.PrimWriteIdx((ushort)(first + a));
            draw.PrimWriteIdx((ushort)(first + b));
            draw.PrimWriteIdx((ushort)(first + c));
        }
    }

    private void Clouds(string light, float alpha)
    {
        // Wider than the header by what they drift, so there's never a gap beside them.
        var wide = Math.Max(width, 900) + (2 * Drift);
        var drift = Theme.Moving ? MathF.Sin((float)(ImGui.GetTime() % DriftSeconds / DriftSeconds * Math.Tau)) * Drift : 0;
        Draw(Picture.Clouds(light), drift - Drift, 0, wide, wide * 0.3f, alpha);
    }

    private void Stars(int count, float low, float dark, float sea = float.MaxValue)
    {
        if (dark <= 0)
        {
            return;
        }

        ReadOnlySpan<float> sizes = [0.7f, 1.1f, 0.8f, 1.4f];
        ReadOnlySpan<float> lights = [0.9f, 0.55f, 0.75f, 0.65f];
        var colour = Theme.Of(Rgb.Parse("#EAF2FA"));
        for (var i = 0; i < count; i++)
        {
            var at = new Vector2(((i * 197.3f) + 31) % width, ((i * i * 13.7f) + 17) % Math.Max(40, low));
            if (at.Y + sizes[i % 4] > sea)
            {
                continue;
            }

            var middle = origin + (at * scale);
            var first = draw.VtxBuffer.Size;
            draw.AddCircleFilled(middle, sizes[i % 4] * scale, ImGui.GetColorU32(Theme.WithAlpha(colour, lights[i % 4] * dark)));
            stars.Add((middle, first, draw.VtxBuffer.Size));
        }
    }

    /// <summary>Puts out the stars behind the words, once those are written: one beside a letter looks like a full stop.</summary>
    /// <param name="pen">What wrote them, with a list of where they stand.</param>
    public void KeepClear(Lettering pen)
    {
        if (pen.Written is not { Count: > 0 } words)
        {
            return;
        }

        var room = new Vector2(8, 3) * scale;
        foreach (var (at, first, end) in stars)
        {
            if (words.Any(w => at.X > w.From.X - room.X && at.Y > w.From.Y - room.Y && at.X < w.To.X + room.X && at.Y < w.To.Y + room.Y))
            {
                Recolour(first, _ => 0, end);
            }
        }
    }

    // The light that falls on what's drawn, and which of the lower corners are round although the picture doesn't fill the
    // window. Only the view at a page's foot has these.
    private Vector4 shade = Vector4.One;
    private ImDrawFlags round;

    /// <summary>Draws a quiet view for a page's foot: a painting at the right, or the islands of the districts on the sea.</summary>
    /// <param name="painting">The painting, or null for the islands.</param>
    /// <param name="strength">How much of it shows, from 0 to 1.</param>
    /// <param name="light">The light on it.</param>
    /// <param name="corners">Which of its lower corners are the window's.</param>
    public void FootView(Picture? painting, float strength, Vector4 light, ImDrawFlags corners)
    {
        (shade, round) = (light, corners);
        if (painting is { } home)
        {
            // Its left side gives way to the page.
            var size = height / (home.Height - 2);
            var (wide, tall) = (home.Width * size, home.Height * size);
            var left = width - wide;
            Draw(home, left, height - tall, wide, tall, strength, (Math.Max(0, left), Math.Max(0, left) + (width * 0.35f)));
        }
        else
        {
            const float Sea = 46;
            Draw(Picture.Sea("night"), 0, height - Sea, Math.Max(width, 900), Sea, strength);

            // As many islands as there's room for without crowding them.
            var size = Math.Min(0.52f, (height - 20) / 200);
            ReadOnlySpan<ResidentialDistrict> row = (width / (405 * size)) switch
            {
                >= 4.6f => [ResidentialDistrict.Mist, ResidentialDistrict.LavenderBeds, ResidentialDistrict.Goblet, ResidentialDistrict.Shirogane, ResidentialDistrict.Empyreum],
                >= 3.7f => [ResidentialDistrict.Mist, ResidentialDistrict.LavenderBeds, ResidentialDistrict.Goblet, ResidentialDistrict.Empyreum],
                >= 2.7f => [ResidentialDistrict.Mist, ResidentialDistrict.Goblet, ResidentialDistrict.Empyreum],
                _ => [ResidentialDistrict.Mist, ResidentialDistrict.Goblet],
            };
            for (var i = 0; i < row.Length; i++)
            {
                var isle = Picture.Island(row[i], night: true);
                var middle = width * (0.04f + (0.92f * (i + 0.5f) / row.Length));
                Draw(isle, middle - (isle.Width * size / 2), height - 14 - (isle.Height * size * 0.86f), isle.Width * size, isle.Height * size, strength);
            }
        }

        (shade, round) = (Vector4.One, ImDrawFlags.None);
    }

    private void Draw(Picture picture, float x, float y, float wide, float tall, float alpha, (float From, float To)? start = null, (float From, float To)? end = null)
    {
        if (alpha > 0)
        {
            Draw(Paintings.Get(picture, wide * scale), x, y, wide, tall, alpha, start, end);
        }
    }

    private void Draw(IDalamudTextureWrap? wrap, float x, float y, float wide, float tall, float alpha, (float From, float To)? start = null, (float From, float To)? end = null)
    {
        if (wrap is null)
        {
            return;
        }

        var min = origin + (new Vector2(x, y) * scale);
        var size = new Vector2(wide, tall) * scale;
        var from = Vector2.Max(min, origin);
        var to = Vector2.Min(min + size, End);
        if (from.X >= to.X || from.Y >= to.Y)
        {
            return;
        }

        var tint = ImGui.GetColorU32(shade with { W = alpha });
        // The soft side at the left, the middle, and the soft side at the right. They meet between two pixels, or a
        // thin line would show there.
        var (left, right) = (from.X, to.X);
        if (start is { } first)
        {
            var (none, all) = (Math.Max(from.X, origin.X + (first.From * scale)), MathF.Round(origin.X + (first.To * scale)));
            left = Math.Clamp(all, from.X, to.X);
            Soft(none, left, none, all);
        }

        if (end is { } last)
        {
            var (all, none) = (MathF.Round(origin.X + (last.From * scale)), origin.X + (last.To * scale));
            right = Math.Clamp(all, left, to.X);
            Soft(right, Math.Min(to.X, none), none, all);
        }

        if (left < right)
        {
            Piece(wrap, min, size, new Vector2(left, from.Y), new Vector2(right, to.Y), tint);
        }

        // A strip of the picture that shows nothing at "none" and everything at "all".
        void Soft(float a, float b, float none, float all)
        {
            if (a >= b)
            {
                return;
            }

            var before = draw.VtxBuffer.Size;
            var (uvFrom, uvTo) = Widgets.WithoutEdge(wrap, (new Vector2(a, from.Y) - min) / size, (new Vector2(b, to.Y) - min) / size);
            draw.AddImage(wrap.Handle, new Vector2(a, from.Y), new Vector2(b, to.Y), uvFrom, uvTo, tint);
            Recolour(before, p => ImGui.GetColorU32(shade with { W = alpha * Math.Clamp((p.X - none) / (all - none), 0, 1) }));
        }
    }

    // A part of a picture, with the window's round corners where it reaches them.
    private void Piece(IDalamudTextureWrap wrap, Vector2 min, Vector2 size, Vector2 from, Vector2 to, uint tint)
    {
        var corners = ImDrawFlags.None;
        if (from.Y <= origin.Y)
        {
            corners |= from.X <= origin.X ? ImDrawFlags.RoundCornersTopLeft : ImDrawFlags.None;
            corners |= to.X >= End.X ? ImDrawFlags.RoundCornersTopRight : ImDrawFlags.None;
        }

        if (to.Y >= End.Y)
        {
            var lower = Whole ? ImDrawFlags.RoundCornersBottom : round;
            corners |= from.X <= origin.X ? lower & ImDrawFlags.RoundCornersBottomLeft : ImDrawFlags.None;
            corners |= to.X >= End.X ? lower & ImDrawFlags.RoundCornersBottomRight : ImDrawFlags.None;
        }

        var (uvFrom, uvTo) = Widgets.WithoutEdge(wrap, (from - min) / size, (to - min) / size);
        if (corners == ImDrawFlags.None)
        {
            draw.AddImage(wrap.Handle, from, to, uvFrom, uvTo, tint);
        }
        else
        {
            draw.AddImageRounded(wrap.Handle, from, to, uvFrom, uvTo, tint, Corner * scale, corners);
        }
    }

    // Gives the points added since "first", up to "end" or all of them, a colour of their own. The see-through ones, which
    // make a round edge smooth, stay see-through.
    private unsafe void Recolour(int first, Func<Vector2, uint> colour, int? end = null)
    {
        var points = draw.VtxBuffer;
        for (var i = first; i < (end ?? points.Size); i++)
        {
            ref var point = ref points.Data[i];
            point.Col = point.Col >> 24 == 0 ? colour(point.Pos) & 0x00FFFFFF : colour(point.Pos);
        }
    }
}
