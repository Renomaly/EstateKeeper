using Dalamud;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.GameFonts;
using Dalamud.Interface.ManagedFontAtlas;

namespace EstateKeeper.Windows;

/// <summary>
/// EstateKeeper's two typefaces, the same in every window (Renomaly approved the Daylight mock-ups, 2026-12-23): Jost for
/// titles and numbers, Noto Sans for everything that's read. Their files are inside the plugin's DLL and hold Latin
/// letters only. Japanese and the game's symbols come from Dalamud's own files, so names in them still show.
/// </summary>
internal sealed class Fonts : IDisposable
{
    private const string Regular = "noto-sans-400.ttf";
    private const string HalfBold = "noto-sans-500.ttf";
    private const string Bold = "noto-sans-600.ttf";
    private const string Jost = "jost-600.ttf";

    // ImGui measures a font by the height of its line. That's this many times the size of its letters.
    private const float NotoLine = 1.362f;
    private const float JostLine = 1.445f;
    private const float JapaneseLine = 1.448f;

    // Dalamud draws text at 1.7, made for the game's thin letters. Noto Sans needs less to read as in the mock-ups.
    internal const float Gamma = 1.25f;

    // The largest face shows times, characters' names, which in this game have no other letters, and "It’s yours".
    private const float Largest = 88;
    private static readonly ushort[] PlainLetters = [0x20, 0x7E, 0x2019, 0x2019, 0];

    // The face for the numbers of a project's steps has nothing but numbers.
    private const float Steps = 34;
    private static readonly ushort[] Digits = [0x20, 0x20, 0x2C, 0x39, 0];

    /// <summary>Every face, in the order they are made: the file and the size of the letters. The first is the text itself.</summary>
    internal static readonly (string File, float Size)[] Faces =
    [
        (Regular, 15), (HalfBold, 15), (Bold, 15),
        (Regular, 13.5f), (HalfBold, 13.5f), (Bold, 13.5f),
        (Jost, 56), (Jost, 40), (Jost, 28), (Jost, 22), (Jost, 18), (Jost, 17),
        (Jost, Largest), (Jost, Steps),
        (Regular, 18), (Bold, 18),
    ];

    private readonly IFontHandle[] handles = new IFontHandle[Faces.Length];

    public Fonts()
    {
        var atlas = Plugin.PluginInterface.UiBuilder.FontAtlas;
        using (atlas.SuppressAutoRebuild())
        {
            for (var i = 0; i < Faces.Length; i++)
            {
                var (file, size) = Faces[i];
                var text = i == 0 ? null : handles[0];
                handles[i] = atlas.NewDelegateFontHandle(toolkit => Build(toolkit, file, size, text));
            }
        }

        Bubble = new CaretakerSizedFonts(atlas, handles[0]);
    }

    /// <summary>Gets the text: 15 px. Every window has it on already.</summary>
    public IFontHandle Body => handles[0];

    /// <summary>Gets the text a little heavier, for links and the names in side lists.</summary>
    public IFontHandle Medium => handles[1];

    /// <summary>Gets the text in bold, for buttons and the names of rows.</summary>
    public IFontHandle Strong => handles[2];

    /// <summary>Gets notes and column headings: 13.5 px.</summary>
    public IFontHandle Note => handles[3];

    /// <summary>Gets notes a little heavier, for the navigation's.</summary>
    public IFontHandle NoteMedium => handles[4];

    /// <summary>Gets notes in bold, for small buttons and the names of sections.</summary>
    public IFontHandle NoteStrong => handles[5];

    /// <summary>Gets the time left in This cycle's picture: 56 px.</summary>
    public IFontHandle Display => handles[6];

    /// <summary>Gets a page's title in a wide window: 40 px.</summary>
    public IFontHandle Title => handles[7];

    /// <summary>Gets a page's title in a narrow window, and the one number that matters most on a card: 28 px.</summary>
    public IFontHandle Hero => handles[8];

    /// <summary>Gets the places in a wide window, and the headings on a page: 22 px.</summary>
    public IFontHandle Heading => handles[9];

    /// <summary>Gets the names and numbers on cards and rows: 18 px.</summary>
    public IFontHandle Stat => handles[10];

    /// <summary>Gets the places in the smallest window: 17 px.</summary>
    public IFontHandle Lead => handles[11];

    /// <summary>Gets the time left over the islands, and the words when somebody won: 88 px.</summary>
    public IFontHandle Banner => handles[12];

    /// <summary>Gets the numbers of a project's steps in a wide window: 34 px.</summary>
    public IFontHandle Number => handles[13];

    /// <summary>Gets what Caretaker says: 18 px.</summary>
    public IFontHandle Speech => handles[14];

    /// <summary>Gets the names in what Caretaker says.</summary>
    public IFontHandle SpeechStrong => handles[15];

    /// <summary>Gets the faces of Caretaker's bubble while it's larger or smaller than it comes.</summary>
    public CaretakerSizedFonts Bubble { get; }

    public void Dispose()
    {
        Bubble.Dispose();
        foreach (var handle in handles)
        {
            handle.Dispose();
        }
    }

    /// <summary>Gets how large a face's letters are, in pixels at 100% UI scale.</summary>
    public float SizeOf(IFontHandle face) => Faces[Math.Max(0, Array.IndexOf(handles, face))].Size;

    /// <summary>Gets the size ImGui wants for a face at a UI scale, on a whole or half pixel so the letters stay sharp.</summary>
    internal static float LineOf(string file, float size, float scale) =>
        MathF.Round(size * (file == Jost ? JostLine : NotoLine) * scale * 2) / 2 / scale;

    /// <summary>Opens one of the font files inside the DLL.</summary>
    internal static Stream Open(string file) =>
        typeof(Fonts).Assembly.GetManifestResourceStream(file) ?? throw new FileNotFoundException("The font isn't inside the plugin", file);

    private static void Build(IFontAtlasBuildToolkit toolkit, string file, float size, IFontHandle? text)
    {
        toolkit.OnPreBuild(tk =>
        {
            var config = new SafeFontConfig
            {
                SizePx = LineOf(file, size, tk.Scale),
                OversampleH = size < Largest ? 2 : 1,
                PixelSnapH = false,
                RasterizerGamma = Gamma,
                GlyphRanges = size switch { Largest => PlainLetters, Steps => Digits, _ => null },
            };
            tk.Font = tk.AddFontFromStream(Open(file), config, leaveOpen: false, file);
            if (text is null)
            {
                AddOtherLetters(tk, tk.Font, size);
            }
        });

        // The other faces borrow those letters from the text, at their own size. They are the bulk of the font, and few
        // titles need them.
        toolkit.OnPostBuild(tk =>
        {
            if (text is not null)
            {
                tk.CopyGlyphsAcrossFonts(tk.GetFont(text), tk.Font, missingOnly: true);
            }
        });
    }

    private static void AddOtherLetters(IFontAtlasBuildToolkitPreBuild tk, ImFontPtr font, float size)
    {
        try
        {
            tk.AddDalamudAssetFont(DalamudAsset.NotoSansCjkRegular, new SafeFontConfig
            {
                SizePx = size * JapaneseLine,
                MergeFont = font,
                GlyphRanges = GameLetters(),
                RasterizerGamma = Gamma,
            });
            tk.AddGameSymbol(new SafeFontConfig { SizePx = size * 1.2f, MergeFont = font });
            tk.AttachExtraGlyphsForDalamudLanguage(new SafeFontConfig { SizePx = size * JapaneseLine, MergeFont = font });
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Names in other alphabets won't show: their letters couldn't be loaded");
        }
    }

    // Every letter the game's own text font can draw, which is what its item, company and estate names use.
    private static ushort[] GameLetters() =>
        Plugin.DataManager.GetFile("common/font/AXIS_12.fdt") is { } file
            ? new FdtReader(file.Data).Glyphs.Select(g => g.Char).ToGlyphRange(addFallbackCodepoints: false, addEllipsisCodepoints: false)
            : [0x3000, 0x30FF, 0x4E00, 0x9FFF, 0xFF00, 0xFFEF, 0];
}
