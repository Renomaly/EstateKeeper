// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace EstateKeeper.Qa;

/// <summary>
/// Wraps the drawing of this plugin's windows, so background mode can show them at another interface scale, move a test
/// pointer over them and read what they say. Everything it changes in ImGui is put back as soon as the windows are
/// drawn: the game, other plugins and the real mouse never see it.
/// </summary>
internal static unsafe class QaStage
{
    /// <summary>Smallest and largest interface scale a test may ask for.</summary>
    public const float MinScale = 0.5f;

    /// <summary>See <see cref="MinScale"/>.</summary>
    public const float MaxScale = 3;

    // Reading is only done while someone asks, and for a moment after.
    private const long ReadForMs = 2_000;
    private static readonly List<nint> Mine = [];
    private static bool open;
    private static int countBefore;
    private static float? realScale;
    private static ImGuiStyle realStyle;
    private static long readUntil = long.MinValue;
    private static long frame;

    /// <summary>Gets or sets fonts the windows use besides the usual one, for reading their text.</summary>
    public static Func<IEnumerable<ImFontPtr>> Fonts { get; set; } = () => [];

    /// <summary>Gets the interface scale tests asked for, or null for the player's own.</summary>
    public static float? Scale { get; private set; }

    /// <summary>Gets the scale the plugin's windows are drawn at.</summary>
    public static float DrawnScale => Scale ?? ImGui.GetIO().FontGlobalScale;

    /// <summary>Gets what the windows showed when they were last read.</summary>
    public static QaPage? Page { get; private set; }

    /// <summary>Gets the test pointer.</summary>
    public static QaPointer Pointer { get; } = new();

    /// <summary>Sets the scale, or null for the player's own. Returns why not.</summary>
    public static string? SetScale(float? scale)
    {
        if (scale is { } s && (s < MinScale || s > MaxScale || float.IsNaN(s)))
        {
            return FormattableString.Invariant($"the scale goes from {MinScale} to {MaxScale}");
        }

        Scale = scale;
        return null;
    }

    /// <summary>Asks for the windows to be read, from the next frame on for a moment.</summary>
    /// <returns>The number of the last frame drawn; a page with a higher number was read after this.</returns>
    public static long Ask()
    {
        readUntil = Environment.TickCount64 + ReadForMs;
        return frame;
    }

    /// <summary>Called before the plugin's windows draw.</summary>
    /// <param name="commands">Where pointer commands wait.</param>
    public static void Begin(QaCommands commands)
    {
        if (open)
        {
            // Drawing broke off last frame.
            Leave();
        }

        frame++;
        if (!commands.Background)
        {
            Scale = null;
            Pointer.Forget();
        }

        open = true;
        var context = ImGui.GetCurrentContext();
        countBefore = context.WindowsActiveCount;
        if (Scale is { } scale && Math.Abs(scale - ImGui.GetIO().FontGlobalScale) > 0.001f)
        {
            var io = ImGui.GetIO();
            realScale = io.FontGlobalScale;
            realStyle = *ImGui.GetStyle().Handle;
            ImGui.GetStyle().ScaleAllSizes(scale / io.FontGlobalScale);
            io.FontGlobalScale = scale;
            ImGui.PushFont(ImGui.GetFont());
        }

        if (commands.WantsText)
        {
            Ask();
        }

        Pointer.Begin(commands, Mine, Page is { } page && page.Frame == frame - 1 ? page : null);
    }

    /// <summary>Called after the plugin's windows have drawn.</summary>
    /// <param name="commands">Where pointer commands wait.</param>
    public static void End(QaCommands commands)
    {
        if (!open)
        {
            return;
        }

        var context = ImGui.GetCurrentContext();
        Mine.Clear();
        for (var i = 0; i < context.Windows.Size; i++)
        {
            var window = context.Windows.Data[i].Handle;
            if (window->Active != 0 && window->BeginOrderWithinContext >= countBefore)
            {
                Mine.Add((nint)window);
            }
        }

        Mine.Sort((a, b) => ((ImGuiWindow*)a)->BeginOrderWithinContext.CompareTo(((ImGuiWindow*)b)->BeginOrderWithinContext));
        if (Environment.TickCount64 < readUntil)
        {
            Page = QaPageReader.Read(Mine, frame, Fonts());
        }

        Pointer.End(commands, Mine);
        Leave();
    }

    private static void Leave()
    {
        open = false;
        Pointer.PutBack();
        if (realScale is { } real)
        {
            ImGui.GetIO().FontGlobalScale = real;
            *ImGui.GetStyle().Handle = realStyle;
            ImGui.PopFont();
            realScale = null;
        }
    }
}
#endif
