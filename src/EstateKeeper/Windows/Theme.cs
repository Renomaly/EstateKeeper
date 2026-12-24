using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>
/// EstateKeeper's look, Daylight (Renomaly approved the mock-ups, 2026-12-23): dark, quiet surfaces in the district's own
/// colour under a painted header. Pushed around each of our windows only, so other plugins keep their style. What a
/// colour means is the same in every district, see <see cref="Meanings"/>.
/// </summary>
internal static class Theme
{
    private static readonly Vector4 Clear = Vector4.Zero;

    private static Palette palette = Palette.Mist;
    private static DisplayOption? display;
    private static (ImGuiCol Col, Vector4 Value)[] colors = Colors();

    /// <summary>Gets or sets the typefaces, made by the plugin once.</summary>
    public static Fonts Fonts { get; set; } = null!;

    /// <summary>Gets or sets the player's settings, whose look is used everywhere.</summary>
    public static Configuration Settings { get; set; } = null!;

    /// <summary>Gets how much picture the player wants in the window being drawn, which also sets how tall rows are.</summary>
    public static DisplayOption Display => display ?? Settings.Display;

    /// <summary>Gets a value indicating whether pictures move.</summary>
    public static bool Moving => Settings.MovingPictures;

    /// <summary>Gets the colours of the window being drawn.</summary>
    public static Palette Palette => palette;

    /// <summary>Gets the colour behind everything.</summary>
    public static Vector4 Background => Of(palette.Page);

    /// <summary>Gets the colour of side lists, cards and quiet buttons.</summary>
    public static Vector4 Surface => Of(palette.Panel);

    /// <summary>Gets the colour of the chosen row, and of controls that stand on a panel.</summary>
    public static Vector4 Surface2 => Of(palette.Raised);

    /// <summary>Gets the colour of a raised control under the mouse.</summary>
    public static Vector4 Surface3 => Of(palette.Pressed);

    /// <summary>Gets the colour of the thin lines between rows.</summary>
    public static Vector4 Border => Of(palette.Line);

    /// <summary>Gets the district's middle colour, for outlines and marks that carry no meaning.</summary>
    public static Vector4 Middle => Of(palette.Middle);

    /// <summary>Gets the district's light colour, for the names of sections.</summary>
    public static Vector4 Pale => Of(palette.Pale);

    /// <summary>Gets the colour of words on the picture by day.</summary>
    public static Vector4 Ink => Of(palette.Ink);

    public static Vector4 Text => Vector4.One;

    /// <summary>Gets the colour of notes, labels and column headings.</summary>
    public static Vector4 Muted => Of(palette.Quiet);

    /// <summary>Gets the colour of the least important details.</summary>
    public static Vector4 Faint => Of(palette.Faint);

    /// <summary>Gets the yellow of the next thing to do: the page's main button, links and what is chosen.</summary>
    public static Vector4 Accent => Of(Meanings.Next);

    /// <summary>Gets the yellow under the mouse.</summary>
    public static Vector4 AccentHover => Of(Meanings.Next.Mix(new Rgb(255, 255, 255), 0.35));

    /// <summary>Gets the colour of words on the yellow and white controls.</summary>
    public static Vector4 OnAccent => Of(palette.OnBright);

    /// <summary>Gets the off-white of a chosen part of a switch and of plain amounts.</summary>
    public static Vector4 Plain => Of(Meanings.Plain);

    /// <summary>Gets the deep red behind white words: the last day in the navigation, and buttons that delete.</summary>
    public static Vector4 StopFill => Of(Meanings.StopFill);

    /// <summary>Gets the colour of critical problems.</summary>
    public static Vector4 Danger => Bad;

    /// <summary>Gets the colour of what is somewhere else, such as a shop or another world, or comes later.</summary>
    public static Vector4 Shop => Of(Meanings.Away);

    // What colours mean, everywhere in EstateKeeper (Renomaly, 2026-12-24: "Use consistent colours and terminology across all
    // pages"): green = open to the player now, or done; light blue = later, or somewhere else for now; lilac = an estimate,
    // not seen yet; orange = needs a look, or may be out of date; red = lost, or not possible; yellow = the next step, or the
    // player's own choice, with one yellow button on a page; no colour = nothing to do but wait. Always with a word or a mark.

    /// <summary>Gets the colour of what is open to the player now, and of what is done.</summary>
    public static Vector4 Good => Of(Meanings.Done);

    /// <summary>Gets the colour of what needs a look from the player, or may be out of date.</summary>
    public static Vector4 Caution => Of(Meanings.Ask);

    /// <summary>Gets the colour of what is lost or about to be, or isn't possible.</summary>
    public static Vector4 Bad => Of(Meanings.Stop);

    /// <summary>Gets the colour of estimates: what EstateKeeper expects and nobody has seen.</summary>
    public static Vector4 Prediction => Of(Meanings.Guess);

    /// <summary>Gets the colour of neutral or unavailable information.</summary>
    public static Vector4 Neutral => Muted;

    /// <summary>Gets the colour of a part of the lottery cycle. In the results period there's nothing to do but wait.</summary>
    public static Vector4 PhaseColor(LotteryPhase phase) => phase == LotteryPhase.Entry ? Good : Neutral;

    public static Vector4 WithAlpha(Vector4 color, float alpha) => new(color.X, color.Y, color.Z, alpha);

    /// <summary>Gets a colour as ImGui takes it.</summary>
    public static Vector4 Of(Rgb colour, float alpha = 1) => new(colour.R / 255f, colour.G / 255f, colour.B / 255f, alpha);

    public static string LocalDate(DateTimeOffset instant) =>
        TimeZoneInfo.ConvertTime(instant, TimeZoneInfo.Local).ToString("ddd d MMM, h:mm tt");

    /// <summary>Takes another palette for what's drawn from here on.</summary>
    public static void Use(Palette next)
    {
        if (ReferenceEquals(next, palette))
        {
            return;
        }

        palette = next;
        colors = Colors();
    }

    /// <summary>
    /// Pushes the palette, the shapes and the text's typeface. Call in a window's PreDraw and dispose in PostDraw.
    /// </summary>
    /// <param name="look">The window's colours, or null for the ones of the open sea.</param>
    /// <param name="ownHeader">
    /// Whether the window has a painted header in place of the title bar. ImGui cuts off what a window draws within half
    /// its padding of the edge, so such a window has none: its header and scrollbar reach the edge.
    /// </param>
    /// <param name="option">How much picture the player wants on this page, when it isn't what Settings say.</param>
    public static IDisposable Push(Palette? look = null, bool ownHeader = false, DisplayOption? option = null)
    {
        Use(look ?? Palette.Mist);
        var outer = display;
        display = option ?? display;
        var s = ImGuiHelpers.GlobalScale;
        foreach (var (col, value) in colors)
        {
            ImGui.PushStyleColor(col, value);
        }

        var floats = new (ImGuiStyleVar Var, float Value)[]
        {
            (ImGuiStyleVar.WindowRounding, 12 * s),
            (ImGuiStyleVar.ChildRounding, 14 * s),
            (ImGuiStyleVar.FrameRounding, 18 * s),
            (ImGuiStyleVar.PopupRounding, 12 * s),
            (ImGuiStyleVar.ScrollbarRounding, 5 * s),
            (ImGuiStyleVar.GrabRounding, 9 * s),
            (ImGuiStyleVar.GrabMinSize, 18 * s),
            (ImGuiStyleVar.WindowBorderSize, 0),
            (ImGuiStyleVar.ChildBorderSize, 0),
            (ImGuiStyleVar.PopupBorderSize, 1 * s),
            (ImGuiStyleVar.FrameBorderSize, 0),
            (ImGuiStyleVar.ScrollbarSize, 10 * s),
        };
        foreach (var (v, value) in floats)
        {
            ImGui.PushStyleVar(v, value);
        }

        var vectors = new (ImGuiStyleVar Var, Vector2 Value)[]
        {
            (ImGuiStyleVar.WindowPadding, ownHeader ? Vector2.Zero : Padding * s),
            (ImGuiStyleVar.ItemSpacing, Spacing * s),
            (ImGuiStyleVar.WindowTitleAlign, new Vector2(0.5f, 0.5f)),
        };
        foreach (var (v, value) in vectors)
        {
            ImGui.PushStyleVar(v, value);
        }

        return new Pop(colors.Length, floats.Length + vectors.Length, Fonts.Body.Push(), () => display = outer);
    }

    /// <summary>
    /// Pushes the roomier button padding for a window's contents, and the padding of the menus and lists it opens. Call at
    /// the top of Draw, not in PreDraw, where the padding would become the window's own.
    /// </summary>
    public static IDisposable PushContent()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(13, FramePad) * ImGuiHelpers.GlobalScale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Padding * ImGuiHelpers.GlobalScale);
        return new Pop(0, 2, null);
    }

    /// <summary>
    /// Gives buttons and boxes the page's colour, for what stands on a card, in a menu or in a pop-up. On the page itself
    /// they have the card's colour, so in both places they stand out from what's behind them.
    /// </summary>
    public static ImRaii.ColorDisposable OnPanel(bool when = true) =>
        ImRaii.PushColor(ImGuiCol.Button, Background, when)
            .Push(ImGuiCol.ButtonHovered, Surface2, when).Push(ImGuiCol.ButtonActive, Surface2, when)
            .Push(ImGuiCol.FrameBg, Background, when).Push(ImGuiCol.FrameBgHovered, Surface2, when).Push(ImGuiCol.FrameBgActive, Background, when);

    /// <summary>Colours the page's main button: yellow, with dark words.</summary>
    public static ImRaii.ColorDisposable MainButton(bool when = true) => Filled(Accent, AccentHover, OnAccent, when);

    /// <summary>Colours a button that stands on a picture: as dark as the words around it, or as light by night.</summary>
    /// <param name="fill">The button's colour.</param>
    /// <param name="words">The colour of its words.</param>
    public static ImRaii.ColorDisposable PictureButton(Vector4 fill, Vector4 words) => Filled(fill, Vector4.Lerp(fill, words, 0.18f), words, when: true);

    /// <summary>Colours a button that's on, such as Map while the map shows the plot: off-white, like a chip that's on.</summary>
    public static ImRaii.ColorDisposable OnButton(bool when = true) => Filled(Plain, Text, OnAccent, when);

    /// <summary>Colours a button that stops or deletes something: the deep red that says so.</summary>
    public static ImRaii.ColorDisposable StopButton(bool when = true) => Filled(StopFill, Vector4.Lerp(StopFill, Text, 0.15f), Text, when);

    private static ImRaii.ColorDisposable Filled(Vector4 fill, Vector4 over, Vector4 words, bool when) =>
        ImRaii.PushColor(ImGuiCol.Button, fill, when)
            .Push(ImGuiCol.ButtonHovered, over, when).Push(ImGuiCol.ButtonActive, over, when)
            .Push(ImGuiCol.Text, words, when);

    private static Vector2 Padding => new(18, 14);

    // Rows get closer together with less picture: 42, 36 and 28 px in the mock-ups.
    internal static Vector2 Spacing => Display switch
    {
        DisplayOption.Immersive => new Vector2(10, 7),
        DisplayOption.Compact => new Vector2(10, 5),
        _ => new Vector2(8, 3),
    };

    private static float FramePad => Display switch
    {
        DisplayOption.Immersive => 5.75f,
        DisplayOption.Compact => 4.75f,
        _ => 3.75f,
    };

    private static (ImGuiCol Col, Vector4 Value)[] Colors() =>
    [
        (ImGuiCol.WindowBg, Background),
        (ImGuiCol.ChildBg, Clear),
        (ImGuiCol.PopupBg, Surface),
        (ImGuiCol.Border, Border),
        (ImGuiCol.Text, Text),
        (ImGuiCol.TextDisabled, Faint),
        (ImGuiCol.TextSelectedBg, WithAlpha(Accent, 0.35f)),
        (ImGuiCol.TitleBg, Background),
        (ImGuiCol.TitleBgActive, Background),
        (ImGuiCol.TitleBgCollapsed, Background),
        (ImGuiCol.FrameBg, Surface),
        (ImGuiCol.FrameBgHovered, Surface2),
        (ImGuiCol.FrameBgActive, Surface2),
        (ImGuiCol.Button, Surface),
        (ImGuiCol.ButtonHovered, Surface2),
        (ImGuiCol.ButtonActive, Surface2),
        (ImGuiCol.Header, Surface2),
        (ImGuiCol.HeaderHovered, Surface3),
        (ImGuiCol.HeaderActive, Surface3),
        (ImGuiCol.Separator, Border),
        (ImGuiCol.CheckMark, Accent),
        (ImGuiCol.SliderGrab, Plain),
        (ImGuiCol.SliderGrabActive, Text),
        (ImGuiCol.ScrollbarBg, Clear),
        (ImGuiCol.ScrollbarGrab, Surface3),
        (ImGuiCol.ScrollbarGrabHovered, Middle),
        (ImGuiCol.ScrollbarGrabActive, Middle),
        (ImGuiCol.ResizeGrip, Clear),
        (ImGuiCol.ResizeGripHovered, Middle),
        (ImGuiCol.ResizeGripActive, Accent),
        (ImGuiCol.TableRowBg, Clear),
        (ImGuiCol.TableRowBgAlt, Clear),
        (ImGuiCol.TableBorderLight, Border),
        (ImGuiCol.TableBorderStrong, Border),
        (ImGuiCol.TableHeaderBg, Clear),
        (ImGuiCol.NavHighlight, Accent),
        (ImGuiCol.DragDropTarget, Accent),

        // What a question lays over the window that asks it. ImGui itself never sees this colour: see Question.
        (ImGuiCol.ModalWindowDimBg, new Vector4(0, 0, 0, 0.35f)),

        // Tabs in the plugin's own colours, not Dalamud's red (Renomaly's screenshots of Settings › Decorate, 2026-12-15).
        (ImGuiCol.Tab, Surface),
        (ImGuiCol.TabHovered, Surface3),
        (ImGuiCol.TabActive, Surface2),
        (ImGuiCol.TabUnfocused, Surface),
        (ImGuiCol.TabUnfocusedActive, Surface2),
    ];

    private sealed class Pop(int colors, int vars, IDisposable? font, Action? after = null) : IDisposable
    {
        private bool done;

        public void Dispose()
        {
            if (done)
            {
                return;
            }

            done = true;
            font?.Dispose();
            ImGui.PopStyleVar(vars);
            ImGui.PopStyleColor(colors);
            after?.Invoke();
        }
    }
}
