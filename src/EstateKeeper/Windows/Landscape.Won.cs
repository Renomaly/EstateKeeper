using System.Numerics;
using Dalamud.Bindings.ImGui;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>The picture behind a win, over the whole window (Renomaly approved the Daylight mock-ups, 2026-12-23).</summary>
internal sealed partial class Landscape
{
    // How thin a line can get, in pixels on the screen: a thinner one is drawn fainter instead.
    private const float Thinnest = 1;

    /// <summary>Draws the night sky with fireworks, their light on the sea, and the new home's island.</summary>
    /// <param name="district">The new home's district.</param>
    /// <param name="sea">Where the sea starts.</param>
    /// <param name="size">How large the island is; 1 is 460 px wide.</param>
    /// <param name="words">Where the words over it end.</param>
    /// <param name="seconds">How long the fireworks have been going, or null for a still picture.</param>
    public void Won(ResidentialDistrict district, float sea, float size, float words, double? seconds)
    {
        Sky(Skies.Win, Skies.Win, 1, sea);
        Stars(80, sea - 60, 1);
        var spots = WinPicture.Spots(width, height, words);
        Span<FireworkMoment> moments = stackalloc FireworkMoment[spots.Count];
        for (var i = 0; i < spots.Count; i++)
        {
            moments[i] = seconds is { } since ? FireworkMoment.At(spots[i], since) : FireworkMoment.Still;
            if (!moments[i].Dark)
            {
                Firework(spots[i], moments[i], sea);
            }
        }

        Draw(Picture.Sea("night"), -0.1f * width, sea - 1, 1.4f * width, height - sea + 2, 1);
        draw.PushClipRect(origin + new Vector2(0, sea * scale), End, true);
        for (var i = 0; i < spots.Count; i++)
        {
            if (moments[i].Light > 0)
            {
                var spot = spots[i];
                var middle = new Vector2(spot.X * width, sea - 6 + (spot.Radius * 0.75f));
                Light(origin + (middle * scale), new Vector2(0.5f, 0.75f) * spot.Radius * scale, Theme.Of(spot.Colour), 0.4f * moments[i].Light, [(1, 0)]);
            }
        }

        draw.PopClipRect();
        var island = Picture.Win(district);
        Draw(island, (width / 2) - ((230 + island.Right) * size), sea - (196 * size), island.Width * size, island.Height * size, 1);
    }

    /// <summary>One firework: the spark that climbs from the sea, then its trails with the glow around them.</summary>
    private void Firework(in FireworkSpot spot, in FireworkMoment moment, float sea)
    {
        var middle = new Vector2(spot.X * width, spot.Y * height);
        if (moment.Open <= 0)
        {
            Spark(spot, middle, moment.Climb, sea);
            return;
        }

        var at = origin + (middle * scale);
        var reach = spot.Radius * scale;
        Light(at, new Vector2(reach * 1.5f), Theme.Of(spot.Colour), 0.42f * moment.Light, [(0.5f, 1 / 3f), (1, 0)]);
        if (moment.Open < 1)
        {
            // The flash as it bursts.
            Light(at, new Vector2(reach * (0.35f + (0.3f * moment.Open))), Theme.Of(Tips), 0.75f * (1 - moment.Open), [(0.5f, 1 / 3f), (1, 0)]);
        }

        Trails(at, spot, moment);
    }

    // The colour of a trail's bright end.
    private static readonly Rgb Tips = Rgb.Parse("#FFF6DF");

    // The spark on its way up, slower and slower, with a tail that fades out behind it.
    private void Spark(in FireworkSpot spot, Vector2 middle, float climb, float sea)
    {
        const int points = 12;
        const float tail = 0.3f;
        Span<Vector2> path = stackalloc Vector2[points];
        Span<uint> inks = stackalloc uint[points];
        var lean = (spot.Seed % 2 == 0 ? 1 : -1) * spot.Radius * 0.12f;
        for (var i = 0; i < points; i++)
        {
            var share = i / (points - 1f);
            var behind = Math.Max(0, climb - (tail * (1 - share)));
            var up = 1 - ((1 - behind) * (1 - behind));
            path[i] = origin + (new Vector2(middle.X + (lean * (1 - up)), float.Lerp(sea, middle.Y, up)) * scale);
            inks[i] = ImGui.GetColorU32(Theme.Of(spot.Colour.Mix(Tips, share), 0.85f * share * share * Math.Min(1, 4 * (1 - climb))));
        }

        Light(path[^1], new Vector2(9 * scale), Theme.Of(spot.Colour), 0.5f * Math.Min(1, 4 * (1 - climb)), [(0.5f, 1 / 3f), (1, 0)]);
        var mesh = new Mesh(draw, points * Mesh.PointVertices + Mesh.DotVertices, points * Mesh.PointIndices + Mesh.DotIndices);
        mesh.Line(path, inks, 1.4f * scale);
        mesh.Dot(path[^1], 1.4f * scale, inks[^1]);
        mesh.End();
    }

    // Thin trails that brighten towards their tips and hang down, each with a spark at its end.
    private void Trails(Vector2 middle, in FireworkSpot spot, in FireworkMoment moment)
    {
        const int points = 8;
        const int shades = 64;
        Span<uint> ramp = stackalloc uint[shades + 1];
        for (var i = 0; i <= shades; i++)
        {
            // Hardly there at the middle, in the firework's colour further out, and nearly white at the tips.
            var share = i / (float)shades;
            var (colour, alpha) = share switch
            {
                < 0.3f => (spot.Colour, 0.4f * share),
                < 0.72f => (spot.Colour, 0.12f + (0.66f * (share - 0.3f) / 0.42f)),
                _ => (spot.Colour.Mix(Tips, (share - 0.72f) / 0.28f), 0.78f + (0.22f * (share - 0.72f) / 0.28f)),
            };
            ramp[i] = ImGui.GetColorU32(Theme.Of(colour, alpha));
        }

        var tip = ImGui.GetColorU32(Theme.Of(Rgb.Parse("#FFF8E6")));
        var ember = ImGui.GetColorU32(Theme.Of(spot.Colour, 0.8f));
        Span<Vector2> path = stackalloc Vector2[points];
        Span<uint> inks = stackalloc uint[points];
        var far = spot.Radius * 1.12f * moment.Open;
        var mesh = new Mesh(draw, spot.Trails * ((points * Mesh.PointVertices) + (2 * Mesh.DotVertices)), spot.Trails * ((points * Mesh.PointIndices) + (2 * Mesh.DotIndices)));
        for (var i = 0; i < spot.Trails; i++)
        {
            var trail = FireworkTrail.Of(spot, moment.Round, i);

            // It goes out from its inner end, some trails sooner than others.
            var gone = Math.Clamp(moment.Fade / trail.Lasting, 0, 1);
            var lit = 1 - (gone * gone * (3 - (2 * gone)));
            if (lit <= 0)
            {
                continue;
            }

            for (var p = 0; p < points; p++)
            {
                var at = trail.At(float.Lerp(gone * 0.8f, 1, p / (points - 1f)), moment);
                path[p] = middle + (at * scale);
                inks[p] = Mesh.Dim(ramp[(int)(Math.Min(1, at.Length() / far) * shades)], lit * (p == 0 && gone > 0 ? 0 : 1));
            }

            mesh.Line(path, inks, trail.Width * scale);
            mesh.Dot(path[^1], trail.Tip * scale, Mesh.Dim(tip, lit));
            if (trail.Ember is { } falls)
            {
                mesh.Dot(path[^1] + (falls * moment.Open * scale), 0.8f * scale, Mesh.Dim(ember, lit * moment.Open));
            }
        }

        mesh.End();
    }

    /// <summary>Soft lines and dots added to the drawing in one go, which is far quicker than a call for each.</summary>
    private unsafe ref struct Mesh
    {
        public const int PointVertices = 3;
        public const int PointIndices = 12;
        public const int DotVertices = 1 + (2 * Rim);
        public const int DotIndices = 9 * Rim;
        private const int Rim = 7;

        private ImDrawListPtr draw;
        private readonly ImDrawVert* vertices;
        private readonly ushort* indices;
        private readonly int mostVertices;
        private readonly int mostIndices;
        private readonly uint first;
        private readonly Vector2 uv;
        private int vertexCount;
        private int indexCount;

        /// <summary>Initializes a new instance of the <see cref="Mesh"/> struct.</summary>
        /// <param name="draw">What to draw on.</param>
        /// <param name="mostVertices">The most points there will be.</param>
        /// <param name="mostIndices">The most triangle corners there will be.</param>
        public Mesh(ImDrawListPtr draw, int mostVertices, int mostIndices)
        {
            this.draw = draw;
            this.mostVertices = mostVertices;
            this.mostIndices = mostIndices;
            draw.PrimReserve(mostIndices, mostVertices);
            vertices = draw.VtxBuffer.Data + (draw.VtxBuffer.Size - mostVertices);
            indices = draw.IdxBuffer.Data + (draw.IdxBuffer.Size - mostIndices);
            first = draw.VtxCurrentIdx;
            uv = ImGui.GetFontTexUvWhitePixel();
        }

        /// <summary>Gets a colour with only a share of its strength.</summary>
        public static uint Dim(uint colour, float share) => (colour & 0x00FFFFFF) | ((uint)((colour >> 24) * Math.Clamp(share, 0, 1)) << 24);

        /// <summary>Adds a line that is strongest along its middle, with a colour of its own at every point.</summary>
        public void Line(scoped ReadOnlySpan<Vector2> path, scoped ReadOnlySpan<uint> inks, float thickness)
        {
            var half = Math.Max(Thinnest, thickness);
            for (var i = 0; i < path.Length; i++)
            {
                var along = path[Math.Min(i + 1, path.Length - 1)] - path[Math.Max(i - 1, 0)];
                var length = along.Length();
                var across = length <= 0.001f ? Vector2.Zero : new Vector2(-along.Y, along.X) * half / length;
                var ink = thickness < half ? Dim(inks[i], thickness / half) : inks[i];
                var at = Add(path[i] - across, ink & 0x00FFFFFF);
                Add(path[i], ink);
                Add(path[i] + across, ink & 0x00FFFFFF);
                if (i == 0)
                {
                    continue;
                }

                Triangle(at - 3, at - 2, at + 1);
                Triangle(at - 3, at + 1, at);
                Triangle(at - 2, at - 1, at + 2);
                Triangle(at - 2, at + 2, at + 1);
            }
        }

        /// <summary>Adds a dot with a soft edge.</summary>
        public void Dot(Vector2 middle, float radius, uint ink)
        {
            // Half of the edge's pixel is inside the dot and half of it outside.
            var (inner, outer) = (Math.Max(0, radius - 0.5f), Math.Max(1, radius + 0.5f));
            var core = Add(middle, ink);
            for (var i = 0; i < Rim; i++)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.Tau / Rim);
                var way = new Vector2(cos, sin);
                Add(middle + (way * inner), ink);
                Add(middle + (way * outer), ink & 0x00FFFFFF);
                var (here, next) = (core + 1 + (2 * i), core + 1 + (2 * ((i + 1) % Rim)));
                Triangle(core, here, next);
                Triangle(here, here + 1, next + 1);
                Triangle(here, next + 1, next);
            }
        }

        /// <summary>Gives back the room that wasn't needed. Nothing else can be drawn before this.</summary>
        public void End()
        {
            draw.VtxCurrentIdx += (uint)vertexCount;
            draw.PrimUnreserve(mostIndices - indexCount, mostVertices - vertexCount);

            // ImGui checks at the end of the frame that these stand where the drawing ends, and warns otherwise.
            draw.VtxWritePtr = draw.VtxBuffer.Data + draw.VtxBuffer.Size;
            draw.IdxWritePtr = draw.IdxBuffer.Data + draw.IdxBuffer.Size;
        }

        private int Add(Vector2 at, uint ink)
        {
            vertices[vertexCount] = new ImDrawVert { Pos = at, Uv = uv, Col = ink };
            return vertexCount++;
        }

        private void Triangle(int a, int b, int c)
        {
            indices[indexCount++] = (ushort)(first + a);
            indices[indexCount++] = (ushort)(first + b);
            indices[indexCount++] = (ushort)(first + c);
        }
    }
}
