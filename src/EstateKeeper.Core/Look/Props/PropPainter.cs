using System.Numerics;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Look.Props;

/// <summary>Takes down what a thing on a card is made of at a moment, in the order it's drawn.</summary>
internal sealed class PropPainter
{
    private static readonly Rgb SparkColour = new(0xFF, 0xE9, 0xA6);

    private readonly List<PropStep> steps = [];
    private readonly Stack<(Matrix3x2 Place, float Alpha)> outer = new();
    private Matrix3x2 place = Matrix3x2.Identity;
    private float alpha = 1;

    /// <summary>Gets what has been taken down.</summary>
    public IReadOnlyList<PropStep> Steps => steps;

    /// <summary>Moves, turns and sizes everything until the result is disposed, first the size, then the turn.</summary>
    /// <param name="x">How far to the right.</param>
    /// <param name="y">How far down.</param>
    /// <param name="turn">How far clockwise, in degrees.</param>
    /// <param name="wide">How many times as wide.</param>
    /// <param name="tall">How many times as tall.</param>
    /// <param name="aroundX">What stays in place when it turns or gets another size.</param>
    /// <param name="aroundY">What stays in place when it turns or gets another size.</param>
    /// <param name="shown">How much of it shows, 0 to 1.</param>
    public IDisposable Group(float x = 0, float y = 0, float turn = 0, float wide = 1, float tall = 1, float aroundX = 37, float aroundY = 118, float shown = 1)
    {
        outer.Push((place, alpha));
        place = Standing(x, y, turn, wide, tall, aroundX, aroundY);
        alpha = Shown(shown);
        return new End(this);
    }

    /// <summary>Draws a part of a painting. The rest is as for <see cref="Group"/>.</summary>
    public void Part(PropPart part, float x = 0, float y = 0, float turn = 0, float wide = 1, float tall = 1, float aroundX = 37, float aroundY = 118, float shown = 1)
    {
        if (Shown(shown) > 0)
        {
            steps.Add(new PartStep(part, Standing(x, y, turn, wide, tall, aroundX, aroundY), Shown(shown)));
        }
    }

    /// <summary>Writes words with their middle at a place.</summary>
    public void Words(string text, float x, float y, float size, Rgb ink, float turn = 0, float tall = 1, float shown = 1)
    {
        var standing = Matrix3x2.CreateScale(1, tall) * Matrix3x2.CreateRotation(Radians(turn)) * Matrix3x2.CreateTranslation(x, y) * place;
        steps.Add(new WordsStep(text, size, standing, ink, Shown(shown)));
    }

    /// <summary>Fills a shape without dents.</summary>
    public void Fill(Rgb colour, float shown, params ReadOnlySpan<Vector2> corners) => steps.Add(new FillStep(There(corners), colour, Shown(shown)));

    /// <summary>Draws a line.</summary>
    public void Line(Rgb colour, float wide, float shown, params ReadOnlySpan<Vector2> along)
    {
        if (Shown(shown) > 0)
        {
            steps.Add(new LineStep(There(along), wide, colour, Shown(shown)));
        }
    }

    /// <summary>Draws the outline of a box, turned around its middle and squeezed as the words of <see cref="Words"/> are.</summary>
    public void Outline(Rgb colour, float wide, float x, float y, float halfWide, float halfTall, float turn, float tall)
    {
        var standing = Matrix3x2.CreateScale(1, tall) * Matrix3x2.CreateRotation(Radians(turn)) * Matrix3x2.CreateTranslation(x, y);
        ReadOnlySpan<Vector2> corners = [new(-halfWide, -halfTall), new(halfWide, -halfTall), new(halfWide, halfTall), new(-halfWide, halfTall)];
        var there = new Vector2[4];
        for (var i = 0; i < there.Length; i++)
        {
            there[i] = Vector2.Transform(corners[i], standing);
        }

        steps.Add(new LineStep(There(there), wide, colour, alpha, Closed: true));
    }

    /// <summary>Draws a bow that bends through a place between its ends.</summary>
    public void Bow(Rgb colour, float wide, float shown, Vector2 from, Vector2 bend, Vector2 to)
    {
        const int parts = 8;
        var along = new Vector2[parts + 1];
        for (var i = 0; i <= parts; i++)
        {
            var t = (float)i / parts;
            along[i] = Vector2.Lerp(Vector2.Lerp(from, bend, t), Vector2.Lerp(bend, to, t), t);
        }

        Line(colour, wide, shown, along);
    }

    /// <summary>Draws a dot.</summary>
    public void Dot(float x, float y, float round, Rgb colour, float shown = 1)
    {
        if (Shown(shown) > 0)
        {
            steps.Add(new DotStep(Vector2.Transform(new Vector2(x, y), place), round, colour, Shown(shown)));
        }
    }

    /// <summary>Draws light that gets weaker outwards.</summary>
    public void Glow(float x, float y, float round, Rgb colour, float shown) =>
        steps.Add(new GlowStep(Vector2.Transform(new Vector2(x, y), place), round, colour, Shown(shown)));

    /// <summary>Draws a spark with four points.</summary>
    public void Spark(float x, float y, float size, float shown, Rgb? colour = null)
    {
        if (Shown(shown) <= 0.01f)
        {
            return;
        }

        var waist = size * 0.17f;
        Fill(colour ?? SparkColour, shown, new(x, y - size), new(x + waist, y), new(x, y + size), new(x - waist, y));
        Fill(colour ?? SparkColour, shown, new(x - size, y), new(x, y - waist), new(x + size, y), new(x, y + waist));
    }

    /// <summary>Draws a sky.</summary>
    public void Sky(Vector2 from, Vector2 to, Rgb top, Rgb foot, float shown = 1) =>
        steps.Add(new SkyStep(Vector2.Transform(from, place), Vector2.Transform(to, place), top, foot, Shown(shown)));

    /// <summary>Draws a painting of a place, upright. Its size only follows how the group around it is sized.</summary>
    public void Place(PropPlace which, ResidentialDistrict district, float x, float y, float wide, float tall = 0, float shown = 1)
    {
        var (from, to) = (Vector2.Transform(new Vector2(x, y), place), Vector2.Transform(new Vector2(x + wide, y + tall), place));
        steps.Add(new PlaceStep(which, district, from, to - from, Shown(shown)));
    }

    /// <summary>Leaves out what is drawn outside a box until the result is disposed.</summary>
    public IDisposable Cut(float x, float y, float toX, float toY)
    {
        steps.Add(new CutStep(Vector2.Transform(new Vector2(x, y), place), Vector2.Transform(new Vector2(toX, toY), place)));
        return new CutEnd(this);
    }

    private float Shown(float share) => Math.Clamp(alpha * share, 0, 1);

    private static float Radians(float degrees) => degrees * MathF.PI / 180;

    private Matrix3x2 Standing(float x, float y, float turn, float wide, float tall, float aroundX, float aroundY) =>
        Matrix3x2.CreateTranslation(-aroundX, -aroundY) * Matrix3x2.CreateScale(wide, tall) * Matrix3x2.CreateRotation(Radians(turn))
        * Matrix3x2.CreateTranslation(aroundX + x, aroundY + y) * place;

    private Vector2[] There(ReadOnlySpan<Vector2> places)
    {
        var there = new Vector2[places.Length];
        for (var i = 0; i < there.Length; i++)
        {
            there[i] = Vector2.Transform(places[i], place);
        }

        return there;
    }

    private sealed class End(PropPainter painter) : IDisposable
    {
        public void Dispose() => (painter.place, painter.alpha) = painter.outer.Pop();
    }

    private sealed class CutEnd(PropPainter painter) : IDisposable
    {
        public void Dispose() => painter.steps.Add(new CutEndStep());
    }
}
