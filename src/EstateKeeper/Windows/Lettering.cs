using System.Buffers;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// Puts words and icons on a header's picture or a row. Every size here is at 100% UI scale, counted from its top left
/// corner. A <see cref="Coin"/> among the words is drawn as a gil coin, and a mark of <see cref="Buyers"/> as its icons.
/// </summary>
/// <param name="draw">What to draw on.</param>
/// <param name="origin">The top left corner on the screen.</param>
internal sealed class Lettering(ImDrawListPtr draw, Vector2 origin)
{
    /// <summary>The mark that stands for a gil coin after an amount.</summary>
    public const char Coin = Gil.Coin;

    // The marks that are drawn as icons, what stands for no mark, and the room before the buyers' icons.
    private static readonly SearchValues<char> Marks = SearchValues.Create([Coin, Buyers.Personal, Buyers.Company, Buyers.Both]);
    private const char None = '\0';
    private const float BeforeBuyers = 11;

    private readonly float scale = ImGuiHelpers.GlobalScale;

    /// <summary>Gets a list that takes down where words are written, on the screen, or null.</summary>
    public List<(Vector2 From, Vector2 To)>? Written { get; init; }

    /// <summary>Gets a place on the header as one on the screen.</summary>
    public Vector2 At(float x, float y) => origin + (new Vector2(x, y) * scale);

    /// <summary>Gets how wide words are.</summary>
    public float Width(IFontHandle font, string text)
    {
        using (font.Push())
        {
            var (size, gap) = CoinOf(font);
            var wide = 0f;
            foreach (var part in new Parts(text))
            {
                wide += part.Words.Length > 0 ? ImGui.CalcTextSize(part.Words).X / scale : 0;
                wide += part.Mark switch { None => 0, Coin => gap + size, var buyers => BeforeBuyers + Buyers.Width(buyers) };
            }

            return wide;
        }
    }

    /// <summary>Gets how wide words in several typefaces are.</summary>
    public float Width(params ReadOnlySpan<Words> words)
    {
        var wide = 0f;
        foreach (var part in words)
        {
            wide += Width(part.Font, part.Text);
        }

        return wide;
    }

    /// <summary>Gets where letters stand on a line of a height, counted from the line's top.</summary>
    public float Foot(IFontHandle font, float line)
    {
        using (font.Push())
        {
            return ((line - (ImGui.GetTextLineHeight() / scale)) / 2) + Ascent;
        }
    }

    /// <summary>Gets how tall a font is.</summary>
    /// <param name="font">The font.</param>
    public float Tall(IFontHandle font)
    {
        using var with = font.Push();
        return ImGui.GetFontSize() / scale;
    }

    /// <summary>Draws words whose letters stand on a height, and returns where they end.</summary>
    public float Stand(IFontHandle font, float x, float foot, Vector4 ink, string text)
    {
        using (font.Push())
        {
            var (size, gap) = CoinOf(font);
            var top = foot - Ascent;
            var start = At(x, top);
            foreach (var part in new Parts(text))
            {
                if (part.Words.Length > 0)
                {
                    var at = At(x, top);
                    draw.AddText(new Vector2(MathF.Round(at.X), MathF.Round(at.Y)), ImGui.GetColorU32(ink), part.Words);
                    x += ImGui.CalcTextSize(part.Words).X / scale;
                }

                // In the middle of the digits, which are about 0.71 of the letters' size.
                var middle = foot - (LettersOf(font) * 0.355f);
                if (part.Mark == Coin)
                {
                    Widgets.Coin(draw, At(x + gap, middle - (size / 2)), size * scale);
                    x += gap + size;
                }
                else if (part.Mark != None)
                {
                    x = Buyers.Draw(this, x + BeforeBuyers, middle, part.Mark, ink);
                }
            }

            Written?.Add((start, new Vector2(At(x, top).X, start.Y + ImGui.GetTextLineHeight())));
            return x;
        }
    }

    /// <summary>Draws words in several typefaces and colours that stand on one height, and returns where they end.</summary>
    public float Stand(float x, float foot, params ReadOnlySpan<Words> words)
    {
        foreach (var part in words)
        {
            x = Stand(part.Font, x, foot, part.Ink, part.Text);
        }

        return x;
    }

    /// <summary>Draws words on a line of a height, and returns where they end.</summary>
    public float Write(IFontHandle font, float x, float top, float line, Vector4 ink, string text) =>
        Stand(font, x, top + Foot(font, line), ink, text);

    /// <summary>Draws a link's words with the thin line under them, and returns where they end.</summary>
    /// <param name="font">Their typeface.</param>
    /// <param name="x">Where they start.</param>
    /// <param name="top">The line's top.</param>
    /// <param name="line">The line's height.</param>
    /// <param name="text">The words.</param>
    /// <param name="hovered">Whether the link is pointed at.</param>
    /// <param name="quiet">Whether it looks like a note until then, for something that is hardly ever needed.</param>
    public float Link(IFontHandle font, float x, float top, float line, string text, bool hovered, bool quiet = false)
    {
        var foot = top + Foot(font, line);
        var ink = hovered ? Theme.Text : quiet ? Theme.Muted : Theme.Link;
        var end = Stand(font, x, foot, ink, text);
        if (hovered || !quiet)
        {
            draw.AddLine(At(x, foot + 3), At(end, foot + 3), ImGui.GetColorU32(Theme.WithAlpha(ink, hovered ? 1 : 0.4f)), scale);
        }

        return end;
    }

    /// <summary>Draws words that end at a place, on a line of a height, and returns where they start.</summary>
    public float Right(IFontHandle font, float end, float top, float line, Vector4 ink, string text)
    {
        var start = end - Width(font, text);
        Write(font, start, top, line, ink, text);
        return start;
    }

    /// <summary>Gets how wide the badge around a number is.</summary>
    public float BadgeWidth(string number) => Widgets.BadgeWidth(number) / scale;

    /// <summary>Draws a number in a badge that lets a little less of the picture through.</summary>
    /// <param name="x">Where it starts.</param>
    /// <param name="middle">The height of its middle.</param>
    /// <param name="number">The number.</param>
    /// <param name="ink">The number's colour.</param>
    public void Badge(float x, float middle, string number, Vector4 ink)
    {
        var (from, to) = Widgets.Badge(draw, At(x, middle), number, Theme.WithAlpha(ink, Skies.Badge), ink);
        Written?.Add((from, to));
    }

    /// <summary>Shortens words that don't fit, with three dots.</summary>
    public string Fit(IFontHandle font, string text, float width)
    {
        if (Width(font, text) <= width)
        {
            return text;
        }

        using (font.Push())
        {
            var kept = text.Length;
            while (kept > 1 && ImGui.CalcTextSize(text[..kept].TrimEnd() + "…").X / scale > width)
            {
                kept--;
            }

            return text[..kept].TrimEnd() + "…";
        }
    }

    /// <summary>Gets the first of several ways to say something that fits, or the last one shortened. Nothing to say stays empty.</summary>
    public string Fit(IFontHandle font, IReadOnlyList<string> ways, float width) =>
        ways.Count == 0 ? string.Empty : ways.FirstOrDefault(w => Width(font, w) <= width) ?? Fit(font, ways[^1], width);

    /// <summary>Leaves out what comes after the last comma, and the one before it, until words fit.</summary>
    public string FitParts(IFontHandle font, string text, float width)
    {
        while (Width(font, text) > width && text.LastIndexOf(", ", StringComparison.Ordinal) is > 0 and var comma)
        {
            text = text[..comma];
        }

        return Fit(font, text, width);
    }

    /// <summary>
    /// Gets a plot's address as long as there's room for it: "Lavender Beds, Ward 9, Plot 16", "Lavender Beds, W9 P16" or
    /// "Lavender, W9 P16".
    /// </summary>
    /// <param name="shortForm">Whether it's never written in full.</param>
    public string FitAddress(IFontHandle font, ResidentialDistrict district, int ward, int plot, float width, bool shortForm = false)
    {
        var full = HousingInfo.Address(district, ward, plot);
        if (!shortForm && Width(font, full) <= width)
        {
            return full;
        }

        var words = HousingInfo.ShortAddress(district, ward, plot);
        return Width(font, words) <= width ? words : Fit(font, HousingInfo.BriefAddress(district, ward, plot), width);
    }

    /// <summary>Gets words on as many lines as they need. A word too long for a line stays whole.</summary>
    public IReadOnlyList<string> Wrap(IFontHandle font, string text, float width)
    {
        if (Width(font, text) <= width)
        {
            return [text];
        }

        List<string> lines = [];
        var line = string.Empty;
        foreach (var word in text.Split(' '))
        {
            var longer = line.Length == 0 ? word : $"{line} {word}";
            if (line.Length > 0 && Width(font, longer) > width)
            {
                lines.Add(line);
                longer = word;
            }

            line = longer;
        }

        lines.Add(line);
        return lines;
    }

    /// <summary>Draws a small icon in the middle of a spot.</summary>
    /// <param name="icon">The icon.</param>
    /// <param name="x">The middle of the spot.</param>
    /// <param name="y">The middle of the spot.</param>
    /// <param name="size">The icon's height.</param>
    /// <param name="ink">Its colour.</param>
    public void Icon(FontAwesomeIcon icon, float x, float y, float size, Vector4 ink)
    {
        var font = UiBuilder.IconFont;
        var glyph = icon.ToIconString();
        using var pushed = Dalamud.Interface.Utility.Raii.ImRaii.PushFont(font);
        var full = ImGui.GetFontSize();
        var drawn = ImGui.CalcTextSize(glyph) * (size * scale / full);
        draw.AddText(font, size * scale, At(x, y) - (drawn / 2), ImGui.GetColorU32(ink), glyph);
    }

    /// <summary>Draws the small arrow before the name of a row that opens, beside letters that stand on a height.</summary>
    public void Arrow(bool open, float foot, Vector4 ink) =>
        Icon(open ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight, 7, foot - 4, 11, ink);

    private float Ascent => ImGui.GetFont().Ascent * (ImGui.GetFontSize() / ImGui.GetFont().FontSize) / scale;

    private static float LettersOf(IFontHandle font) => Theme.Fonts.SizeOf(font);

    // The coin beside letters of a size: 13 px beside the text's 15, 19 beside the figures' 28.
    private static (float Size, float Gap) CoinOf(IFontHandle font)
    {
        var letters = LettersOf(font);
        return (MathF.Round(((letters * 0.46f) + 6.1f) * 2) / 2, 3 + (letters * 0.12f));
    }

    /// <summary>Some of a line's words, in one typeface and colour.</summary>
    internal readonly record struct Words(IFontHandle Font, Vector4 Ink, string Text);

    // Words with the marks between them.
    private ref struct Parts(string text)
    {
        private int next;

        public (string Words, char Mark) Current { get; private set; }

        public readonly Parts GetEnumerator() => this;

        public bool MoveNext()
        {
            if (next >= text.Length)
            {
                return false;
            }

            var mark = text.AsSpan(next).IndexOfAny(Marks);
            Current = mark < 0 ? (next == 0 ? text : text[next..], None) : (text.Substring(next, mark), text[next + mark]);
            next = mark < 0 ? text.Length : next + mark + 1;
            return true;
        }
    }
}
