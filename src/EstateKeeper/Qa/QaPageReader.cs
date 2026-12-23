// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace EstateKeeper.Qa;

/// <summary>
/// One window as it was drawn. <paramref name="Name"/> is its ImGui ID, after any "###". <paramref name="Over"/> is how
/// far its content reaches past its right edge, so a button that is outside altogether shows up too.
/// </summary>
internal sealed record QaPageWindow(string Name, string Kind, float X, float Y, float W, float H, float ScrollY, float ScrollMaxY, float Over);

/// <summary>One line of text as it was drawn.</summary>
/// <param name="T">The text. An icon reads as its name in brackets, such as "[Cog]".</param>
/// <param name="X">Left edge of what shows (screen pixels).</param>
/// <param name="Y">Top edge.</param>
/// <param name="W">Width.</param>
/// <param name="H">Height.</param>
/// <param name="Win">Index of its window in the page's windows.</param>
/// <param name="Color">RRGGBBAA, to tell greyed out text apart.</param>
/// <param name="Cut">
/// "left", "right" or "left right" when the text doesn't fit sideways; null when it does. "right?" when it ends right at
/// the edge of what shows: ImGui leaves out letters that are wholly outside, so more may follow, or it fits exactly.
/// </param>
/// <param name="Partly">Whether it is partly scrolled out at the top or bottom.</param>
internal sealed record QaPageText(string T, float X, float Y, float W, float H, int Win, string Color, string? Cut, bool Partly);

/// <summary>What the plugin's windows showed in one frame.</summary>
internal sealed record QaPage(long Frame, float Scale, IReadOnlyList<QaPageWindow> Windows, IReadOnlyList<QaPageText> Text);

/// <summary>
/// Reads the text the plugin's windows drew, from their draw lists: every character is a small textured rectangle, and
/// the fonts say which character is at which place in the texture. So a test can check what a page really shows, and
/// what is cut off, without every line having a marker.
/// </summary>
internal static unsafe class QaPageReader
{
    private readonly record struct Spot(ulong Texture, int U, int V);

    private readonly record struct Letter(ushort Code, float U0, float V0, float U1, float V1, float X0, float Y0, float X1, float Y1, float Advance, float Space);

    private static readonly Dictionary<Spot, Letter> Letters = [];
    private static readonly Dictionary<ulong, List<Letter>> ByTexture = [];
    private static long lettersFor;

    /// <summary>Reads these windows, in the order given.</summary>
    /// <param name="windows">The windows, as ImGuiWindow pointers.</param>
    /// <param name="frame">The frame's number, for the reader of the page.</param>
    /// <param name="fonts">Fonts the windows use besides the current one, whose textures to know.</param>
    public static QaPage Read(IReadOnlyList<nint> windows, long frame, IEnumerable<ImFontPtr> fonts)
    {
        LearnLetters(fonts);
        var seen = new List<QaPageWindow>();
        var text = new List<QaPageText>();
        foreach (var at in windows)
        {
            var window = (ImGuiWindow*)at;
            if (window->Hidden != 0 || window->SkipItems != 0 && window->Collapsed != 0)
            {
                continue;
            }

            var flags = window->Flags;
            var kind = (flags & ImGuiWindowFlags.Tooltip) != 0 ? "tooltip"
                : (flags & ImGuiWindowFlags.Popup) != 0 ? "popup"
                : (flags & ImGuiWindowFlags.ChildWindow) != 0 ? "child"
                : "window";
            ReadList(window->DrawList, seen.Count, text);
            seen.Add(new QaPageWindow(NameOf(window), kind, window->Pos.X, window->Pos.Y, window->Size.X, window->Size.Y, window->Scroll.Y, window->ScrollMax.Y, Over(window)));
        }

        return new QaPage(frame, ImGui.GetIO().FontGlobalScale, seen, text);
    }

    // Zero for a window that scrolls sideways, where the rest can be reached.
    private static float Over(ImGuiWindow* window) =>
        (window->Flags & (ImGuiWindowFlags.HorizontalScrollbar | ImGuiWindowFlags.AlwaysAutoResize)) != 0
            ? 0
            : Math.Max(0, window->DC.CursorMaxPos.X - (window->Pos.X + window->Size.X - window->ScrollbarSizes.X));

    /// <summary>A window's ImGui ID: what follows "###", or its whole name.</summary>
    public static string NameOf(ImGuiWindow* window)
    {
        var name = Marshal.PtrToStringUTF8((nint)window->Name) ?? string.Empty;
        var id = name.IndexOf("###", StringComparison.Ordinal);
        return id < 0 ? name : name[(id + 3)..];
    }

    private static void ReadList(ImDrawList* list, int window, List<QaPageText> into)
    {
        if (list == null)
        {
            return;
        }

        var line = new Line(window, into);
        for (var c = 0; c < list->CmdBuffer.Size; c++)
        {
            var command = list->CmdBuffer.Data[c];
            if (command.UserCallback != null)
            {
                continue;
            }

            var texture = (ulong)command.TextureId.Handle;
            if (!ByTexture.ContainsKey(texture))
            {
                continue;
            }

            var index = list->IdxBuffer.Data + command.IdxOffset;
            var points = list->VtxBuffer.Data + command.VtxOffset;
            for (var i = 0u; i + 6 <= command.ElemCount;)
            {
                var a = index[i];
                if (index[i + 1] != a + 1 || index[i + 2] != a + 2 || index[i + 3] != a || index[i + 4] != a + 2 || index[i + 5] != a + 3)
                {
                    i += 3;
                    continue;
                }

                i += 6;
                var from = points[a];
                var to = points[a + 2];
                if (to.Uv.X <= from.Uv.X || to.Uv.Y <= from.Uv.Y || Find(texture, from.Uv, to.Uv) is not { } letter)
                {
                    continue;
                }

                line.Add(letter, from, to, command.ClipRect);
            }
        }

        line.Finish();
    }

    private static Letter? Find(ulong texture, Vector2 from, Vector2 to)
    {
        if (Letters.TryGetValue(At(texture, from.X, from.Y), out var letter) && to.X <= letter.U1 + 1e-5f && to.Y <= letter.V1 + 1e-5f)
        {
            return letter;
        }

        // Text clipped to its own box keeps only part of a letter, from anywhere inside it.
        var middle = (from + to) / 2;
        foreach (var part in ByTexture[texture])
        {
            if (middle.X > part.U0 && middle.X < part.U1 && middle.Y > part.V0 && middle.Y < part.V1
                && from.X >= part.U0 - 1e-5f && to.X <= part.U1 + 1e-5f && from.Y >= part.V0 - 1e-5f && to.Y <= part.V1 + 1e-5f)
            {
                return part;
            }
        }

        return null;
    }

    private static Spot At(ulong texture, float u, float v) => new(texture, BitConverter.SingleToInt32Bits(u), BitConverter.SingleToInt32Bits(v));

    private static void LearnLetters(IEnumerable<ImFontPtr> fonts)
    {
        var atlases = fonts.Append(ImGui.GetFont())
            .Where(f => !f.IsNull && !f.ContainerAtlas.IsNull)
            .Select(f => (nint)f.ContainerAtlas.Handle)
            .Distinct()
            .ToList();
        long sign = 17;
        foreach (var at in atlases)
        {
            var atlas = (ImFontAtlas*)at;
            sign = HashCode.Combine(sign, at, atlas->Fonts.Size, atlas->Textures.Size);
            for (var t = 0; t < atlas->Textures.Size; t++)
            {
                sign = HashCode.Combine(sign, (ulong)atlas->Textures.Data[t].TexID.Handle);
            }

            for (var f = 0; f < atlas->Fonts.Size; f++)
            {
                sign = HashCode.Combine(sign, atlas->Fonts.Data[f].Handle->Glyphs.Size);
            }
        }

        if (sign == lettersFor)
        {
            return;
        }

        lettersFor = sign;
        Letters.Clear();
        ByTexture.Clear();
        foreach (var at in atlases)
        {
            var atlas = (ImFontAtlas*)at;
            for (var f = 0; f < atlas->Fonts.Size; f++)
            {
                var font = atlas->Fonts.Data[f];
                var space = font.FindGlyph(' ');
                var spaceAdvance = space == null ? 0 : space->AdvanceX;
                for (var g = 0; g < font.Handle->Glyphs.Size; g++)
                {
                    var glyph = font.Handle->Glyphs.Data[g];
                    if (glyph.U1 <= glyph.U0 || glyph.V1 <= glyph.V0 || glyph.TextureIndex >= atlas->Textures.Size)
                    {
                        continue;
                    }

                    var texture = (ulong)atlas->Textures.Data[(int)glyph.TextureIndex].TexID.Handle;
                    var letter = new Letter((ushort)glyph.Codepoint, glyph.U0, glyph.V0, glyph.U1, glyph.V1, glyph.X0, glyph.Y0, glyph.X1, glyph.Y1, glyph.AdvanceX, spaceAdvance);
                    if (!ByTexture.TryGetValue(texture, out var all))
                    {
                        ByTexture[texture] = all = [];
                    }

                    if (Letters.TryAdd(At(texture, glyph.U0, glyph.V0), letter))
                    {
                        all.Add(letter);
                    }
                }
            }
        }
    }

    /// <summary>Puts letters back together into lines, in the order they were drawn.</summary>
    private sealed class Line(int window, List<QaPageText> into)
    {
        private readonly StringBuilder text = new();
        private readonly int first = into.Count;
        private float pen, top, size, room;
        private uint color;
        private Vector2 min, max;
        private bool left, right, partly;

        public void Add(Letter letter, ImDrawVert from, ImDrawVert to, Vector4 clip)
        {
            // How big it was drawn, from the part of the letter that shows.
            var scale = (to.Pos.Y - from.Pos.Y) / ((letter.Y1 - letter.Y0) * ((to.Uv.Y - from.Uv.Y) / (letter.V1 - letter.V0)));
            var cutLeft = (from.Uv.X - letter.U0) / (letter.U1 - letter.U0) * (letter.X1 - letter.X0) * scale;
            var cutTop = (from.Uv.Y - letter.V0) / (letter.V1 - letter.V0) * (letter.Y1 - letter.Y0) * scale;
            var x = from.Pos.X - cutLeft - (letter.X0 * scale);
            var y = from.Pos.Y - cutTop - (letter.Y0 * scale);
            var shownMin = Vector2.Max(from.Pos, new Vector2(clip.X, clip.Y));
            var shownMax = Vector2.Min(to.Pos, new Vector2(clip.Z, clip.W));
            if (shownMax.X <= shownMin.X || shownMax.Y <= shownMin.Y)
            {
                // Wholly outside: the line it belongs to is cut there.
                if (text.Length > 0 && from.Col == color && Math.Abs(y - top) < 1 && Math.Abs(x - pen) < size)
                {
                    right |= from.Pos.X >= clip.Z;
                    left |= to.Pos.X <= clip.X;
                }

                return;
            }

            var space = letter.Space * scale;
            var gap = x - pen;
            var spaces = Math.Abs(gap) < Math.Max(1.6f, space * 0.45f) ? 0
                : space > 0 && Math.Abs(gap - space) < space * 0.4f ? 1
                : space > 0 && Math.Abs(gap - (2 * space)) < space * 0.12f ? 2
                : -1;
            if (text.Length == 0 || spaces < 0 || from.Col != color || Math.Abs(y - top) > 1)
            {
                Finish();
                (top, color, size) = (y, from.Col, letter.Advance * scale);
                (min, max) = (shownMin, shownMax);
            }
            else
            {
                text.Append(' ', spaces);
            }

            var icon = letter.Code is >= 0xE000 and < 0xF900;
            if (icon)
            {
                text.Append('[').Append(Enum.IsDefined((FontAwesomeIcon)letter.Code) ? ((FontAwesomeIcon)letter.Code).ToString() : letter.Code.ToString("X4", System.Globalization.CultureInfo.InvariantCulture)).Append(']');
            }
            else
            {
                text.Append((char)letter.Code);
            }

            pen = x + (letter.Advance * scale);
            size = Math.Max(size, letter.Advance * scale);
            room = clip.Z - pen - space;
            min = Vector2.Min(min, shownMin);
            max = Vector2.Max(max, shownMax);
            // A letter's rectangle has a blank rim that grows with the text, so a sliver missing cuts nothing off.
            var width = (letter.X1 - letter.X0) * scale;
            var sliver = Math.Max(Math.Max(1.5f, 1.5f * scale), width * 0.25f);
            left |= shownMin.X - from.Pos.X + cutLeft > sliver;
            right |= to.Pos.X - shownMax.X + ((letter.U1 - to.Uv.X) / (letter.U1 - letter.U0) * width) > sliver;
            partly |= shownMin.Y - from.Pos.Y > 1 || to.Pos.Y - shownMax.Y > 1;
        }

        public void Finish()
        {
            if (text.Length > 0)
            {
                var said = text.ToString();

                // Faux bold and shadows draw the same words again, a pixel or so over.
                var again = into.Skip(first).Any(t => t.T == said && Math.Abs(t.X - min.X) < 2.5f && Math.Abs(t.Y - min.Y) < 2.5f);
                if (!again)
                {
                    var cut = (left, right) switch { (true, true) => "left right", (true, _) => "left", (_, true) => "right", _ => room < 0 ? "right?" : null };
                    into.Add(new QaPageText(said, min.X, min.Y, max.X - min.X, max.Y - min.Y, window, Hex(color), cut, partly));
                }
            }

            text.Clear();
            left = right = partly = false;
        }

        private static string Hex(uint abgr) => $"{abgr & 0xFF:X2}{(abgr >> 8) & 0xFF:X2}{(abgr >> 16) & 0xFF:X2}{abgr >> 24:X2}";
    }
}
#endif
