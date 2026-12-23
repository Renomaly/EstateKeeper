using System.Numerics;
using Dalamud.Bindings.ImGui;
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
internal sealed class Landscape(ImDrawListPtr draw, Vector2 origin, float width, float height)
{
    // The clouds drift to and fro by this much in this many seconds.
    private const float Drift = 14;
    private const float DriftSeconds = 90;

    private readonly float scale = ImGuiHelpers.GlobalScale;

    /// <summary>Gets how round the two upper corners are: as round as the window's.</summary>
    public float Corner { get; init; } = 12;

    /// <summary>Gets or sets the paintings, made by the plugin once.</summary>
    public static Paintings Paintings { get; set; } = null!;

    private Vector2 End => origin + (new Vector2(width, height) * scale);

    /// <summary>Fills the header with a sky.</summary>
    /// <param name="day">The sky by day.</param>
    /// <param name="night">The sky by night.</param>
    /// <param name="dark">How far night has come, 0 to 1.</param>
    public void Sky(IReadOnlyList<SkyStop> day, IReadOnlyList<SkyStop> night, float dark)
    {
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

        uint At(float y) => ImGui.GetColorU32(Theme.Of(Skies.At(day, y / height).Mix(Skies.At(night, y / height), dark)));

        // The top strip has the window's round corners. A gradient can't have them, so its colours are put in afterwards.
        var strip = origin + new Vector2(0, MathF.Round(Corner * scale));
        var first = draw.VtxBuffer.Size;
        draw.AddRectFilled(origin, new Vector2(End.X, strip.Y), 0xFFFFFFFF, Corner * scale, ImDrawFlags.RoundCornersTop);
        Recolour(first, p => At(Math.Clamp((p.Y - origin.Y) / scale, 0, Corner)));

        var top = strip.Y;
        foreach (var share in breaks)
        {
            var bottom = Math.Min(MathF.Round(origin.Y + (share * height * scale)), End.Y);
            if (bottom <= top)
            {
                continue;
            }

            var (above, below) = (At((top - origin.Y) / scale), At((bottom - origin.Y) / scale));
            draw.AddRectFilledMultiColor(new Vector2(origin.X, top), new Vector2(End.X, bottom), above, above, below, below);
            top = bottom;
        }
    }

    /// <summary>Draws islands in the open sea, with stars by night.</summary>
    /// <param name="light">"day" or "dawn", until night comes.</param>
    /// <param name="dark">How far night has come, 0 to 1.</param>
    /// <param name="size">How large the islands are; 1 is 460 px wide.</param>
    /// <param name="low">How far they reach below the header's edge, or above it when negative.</param>
    /// <param name="horizon">Where the sea starts, or null for where it meets the islands.</param>
    /// <param name="islands">The islands, each with its middle.</param>
    /// <param name="clouds">Whether there are clouds; a very low header has no room for them.</param>
    public void Isles(string light, float dark, float size, float low, float? horizon, IReadOnlyList<(ResidentialDistrict District, float Middle)> islands, bool clouds = true)
    {
        var top = height + low - (300 * size);
        var sea = horizon ?? (top + (196 * size));
        if (clouds)
        {
            Clouds(light, 0.9f * (1 - dark));
            Clouds("night", 0.5f * dark);
        }

        Stars(sea, dark);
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
        var start = (from, Math.Max(fadeTo, from + (inset > 0 ? 60 : Math.Clamp(width * 0.13f, 60, 110))));
        (float From, float To)? end = inset > 0 ? (width - inset - 40, width - inset - 8) : null;
        Draw(picture, left, height - tall + lower, wide, tall, 1, start, end);
        if (night is { } after)
        {
            Draw(after, left, height - tall + lower, wide, tall, dark, start, end);
        }
    }

    /// <summary>Draws Minimal's plain band in place of a picture.</summary>
    public void Band()
    {
        draw.AddRectFilled(origin, End, ImGui.GetColorU32(Theme.Surface), Corner * scale, ImDrawFlags.RoundCornersTop);
        draw.AddRectFilled(new Vector2(origin.X, End.Y - Math.Max(1, scale)), End, ImGui.GetColorU32(Theme.Border));
    }

    /// <summary>Draws the lottery's period as a line, with the sun where the time now is and a mark for every day.</summary>
    /// <param name="y">Where the line is.</param>
    /// <param name="share">How much of the period has gone, 0 to 1.</param>
    /// <param name="marks">Where the days are, as shares of the period.</param>
    /// <param name="ink">The line's colour.</param>
    /// <param name="dark">How far night has come, 0 to 1: the sun turns into the moon.</param>
    public void SunLine(float y, float share, IReadOnlyList<float> marks, Vector4 ink, float dark)
    {
        const float inset = 32;
        var from = origin + (new Vector2(inset, y) * scale);
        var full = (width - (2 * inset)) * scale;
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

    private void Clouds(string light, float alpha)
    {
        // Wider than the header by what they drift, so there's never a gap beside them.
        var wide = Math.Max(width, 900) + (2 * Drift);
        var drift = Theme.Moving ? MathF.Sin((float)(ImGui.GetTime() % DriftSeconds / DriftSeconds * Math.Tau)) * Drift : 0;
        Draw(Picture.Clouds(light), drift - Drift, 0, wide, wide * 0.3f, alpha);
    }

    private void Stars(float sea, float dark)
    {
        if (dark <= 0)
        {
            return;
        }

        ReadOnlySpan<float> sizes = [0.7f, 1.1f, 0.8f, 1.4f];
        ReadOnlySpan<float> lights = [0.9f, 0.55f, 0.75f, 0.65f];
        var colour = Theme.Of(Rgb.Parse("#EAF2FA"));
        for (var i = 0; i < 46; i++)
        {
            var at = new Vector2(((i * 197.3f) + 31) % width, ((i * i * 13.7f) + 17) % Math.Max(40, sea - 24));
            draw.AddCircleFilled(origin + (at * scale), sizes[i % 4] * scale, ImGui.GetColorU32(Theme.WithAlpha(colour, lights[i % 4] * dark)));
        }
    }

    private void Draw(Picture picture, float x, float y, float wide, float tall, float alpha, (float From, float To)? start = null, (float From, float To)? end = null)
    {
        if (alpha <= 0 || Paintings.Get(picture, wide * scale) is not { } wrap)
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

        var tint = ImGui.GetColorU32(new Vector4(1, 1, 1, alpha));
        // The soft side at the left, the middle, and the soft side at the right.
        var (left, right) = (from.X, to.X);
        if (start is { } first)
        {
            var (none, all) = (Math.Max(from.X, origin.X + (first.From * scale)), origin.X + (first.To * scale));
            left = Math.Min(to.X, all);
            Soft(none, left, none, all);
        }

        if (end is { } last)
        {
            var (all, none) = (origin.X + (last.From * scale), origin.X + (last.To * scale));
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
            draw.AddImage(wrap.Handle, new Vector2(a, from.Y), new Vector2(b, to.Y), (new Vector2(a, from.Y) - min) / size, (new Vector2(b, to.Y) - min) / size, tint);
            Recolour(before, p => ImGui.GetColorU32(new Vector4(1, 1, 1, alpha * Math.Clamp((p.X - none) / (all - none), 0, 1))));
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

        var (uvFrom, uvTo) = ((from - min) / size, (to - min) / size);
        if (corners == ImDrawFlags.None)
        {
            draw.AddImage(wrap.Handle, from, to, uvFrom, uvTo, tint);
        }
        else
        {
            draw.AddImageRounded(wrap.Handle, from, to, uvFrom, uvTo, tint, Corner * scale, corners);
        }
    }

    // Gives the points added since "first" a colour of their own. The see-through ones, which make a round edge smooth,
    // stay see-through.
    private unsafe void Recolour(int first, Func<Vector2, uint> colour)
    {
        var points = draw.VtxBuffer;
        for (var i = first; i < points.Size; i++)
        {
            ref var point = ref points.Data[i];
            point.Col = point.Col >> 24 == 0 ? colour(point.Pos) & 0x00FFFFFF : colour(point.Pos);
        }
    }
}
