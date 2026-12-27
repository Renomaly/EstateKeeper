using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Look.Props;

namespace EstateKeeper.Windows;

/// <summary>Draws the thing that moves on a card, as <see cref="PropScene"/> takes it down.</summary>
/// <param name="draw">What to draw on.</param>
/// <param name="origin">Where the thing's places are counted from, on the screen.</param>
internal sealed class PropStage(ImDrawListPtr draw, Vector2 origin)
{
    private readonly float scale = ImGuiHelpers.GlobalScale;

    /// <summary>Draws the steps in turn.</summary>
    public void Draw(IReadOnlyList<PropStep> steps)
    {
        foreach (var step in steps)
        {
            switch (step)
            {
                case PartStep part: Draw(part); break;
                case WordsStep words: Draw(words); break;
                case PlaceStep place: Draw(place); break;
                case FillStep fill:
                    var corners = Points(fill.Corners);
                    draw.AddConvexPolyFilled(ref corners[0], corners.Length, Colour(fill.Colour, fill.Alpha));
                    break;
                case LineStep line:
                    var along = Points(line.Along);
                    draw.AddPolyline(ref along[0], along.Length, Colour(line.Colour, line.Alpha), line.Closed ? ImDrawFlags.Closed : ImDrawFlags.None, line.Wide * scale);
                    break;
                case DotStep dot:
                    draw.AddCircleFilled(At(dot.At), dot.Round * scale, Colour(dot.Colour, dot.Alpha));
                    break;
                case GlowStep glow when Landscape.Paintings.Get(Picture.Glow, 2 * glow.Round * scale) is { } light:
                    draw.AddImage(light.Handle, At(glow.At - new Vector2(glow.Round)), At(glow.At + new Vector2(glow.Round)), Vector2.Zero, Vector2.One, Colour(glow.Colour, glow.Alpha));
                    break;
                case SkyStep sky:
                    var (top, foot) = (Colour(sky.Top, sky.Alpha), Colour(sky.Foot, sky.Alpha));
                    draw.AddRectFilledMultiColor(At(sky.From), At(sky.To), top, top, foot, foot);
                    break;
                case CutStep cut:
                    draw.PushClipRect(At(cut.From), At(cut.To), true);
                    break;
                case CutEndStep:
                    draw.PopClipRect();
                    break;
            }
        }
    }

    private static uint Colour(Rgb colour, float alpha) => ImGui.GetColorU32(Theme.Of(colour, alpha));

    private void Draw(PartStep part)
    {
        var sheet = part.Part.Sheet;
        var picture = Picture.Prop(sheet);
        if (Landscape.Paintings.Get(picture, picture.Width * scale) is not { } wrap)
        {
            return;
        }

        // Half a pixel inside its cell, so nothing of the next one shows at the edge.
        var inside = new Vector2(0.5f) / wrap.Size;
        var from = new Vector2((float)part.Part.Cell / sheet.Cells, 0) + inside;
        var to = new Vector2((part.Part.Cell + 1f) / sheet.Cells, 1) - inside;
        const float left = -PropSheet.CellX, top = -PropSheet.CellY, right = left + PropSheet.CellWide, foot = top + PropSheet.CellTall;
        Vector2 There(float x, float y) => At(Vector2.Transform(new Vector2(x, y), part.Place));
        draw.AddImageQuad(wrap.Handle, There(left, top), There(right, top), There(right, foot), There(left, foot), from, new Vector2(to.X, from.Y), to, new Vector2(from.X, to.Y), Colour(new Rgb(255, 255, 255), part.Alpha));
    }

    private void Draw(PlaceStep step)
    {
        var picture = step.Place switch
        {
            PropPlace.Island => Picture.Island(step.District, night: false),
            PropPlace.Home => Picture.Home(step.District, night: false),
            PropPlace.HomeAtNight => Picture.Home(step.District, night: true),
            PropPlace.Plot => Picture.Plot,
            _ => Picture.Disc(step.District),
        };
        if (step.Size.X <= 0 || Landscape.Paintings.Get(picture, step.Size.X * scale) is not { } wrap)
        {
            return;
        }

        var size = step.Size.Y > 0 ? step.Size : new Vector2(step.Size.X, step.Size.X * wrap.Height / wrap.Width);
        var (from, to) = Widgets.WithoutEdge(wrap, Vector2.Zero, Vector2.One);
        var white = Colour(new Rgb(255, 255, 255), step.Alpha);
        if (step.Place == PropPlace.Disc)
        {
            draw.AddImageRounded(wrap.Handle, At(step.From), At(step.From + size), from, to, white, size.X / 2 * scale);
        }
        else
        {
            draw.AddImage(wrap.Handle, At(step.From), At(step.From + size), from, to, white);
        }
    }

    // Letters are written upright first, and then each of their points is moved to where the words stand.
    private unsafe void Draw(WordsStep words)
    {
        using var font = Theme.Fonts.Heading.Push();
        var first = draw.VtxBuffer.Size;
        var size = ImGui.CalcTextSize(words.Text);
        draw.PushClipRectFullScreen();
        draw.AddText(Vector2.Zero, Colour(words.Ink, words.Alpha), words.Text);
        draw.PopClipRect();
        var smaller = words.Size / (ImGui.GetFontSize() / scale);
        var points = draw.VtxBuffer;
        for (var i = first; i < points.Size; i++)
        {
            ref var point = ref points.Data[i];
            point.Pos = At(Vector2.Transform((point.Pos - (size / 2)) / scale * smaller, words.Place));
        }
    }

    private Vector2 At(Vector2 place) => origin + (place * scale);

    private Vector2[] Points(IReadOnlyList<Vector2> places) => [.. places.Select(At)];
}
