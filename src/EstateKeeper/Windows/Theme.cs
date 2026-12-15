using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>
/// EstateKeeper's own look: a dark slate palette, rounded surfaces and generous spacing,
/// pushed around each of our windows only, so other plugins keep their style.
/// </summary>
internal static class Theme
{
    public static readonly Vector4 Background = Rgb(0x11, 0x13, 0x18, 0.98f);
    public static readonly Vector4 Surface = Rgb(0x19, 0x1C, 0x23);
    public static readonly Vector4 Surface2 = Rgb(0x22, 0x26, 0x32);
    public static readonly Vector4 Surface3 = Rgb(0x2B, 0x30, 0x40);
    public static readonly Vector4 Border = Rgb(0x2A, 0x2E, 0x3A);
    public static readonly Vector4 Text = Rgb(0xE9, 0xEB, 0xF1);
    public static readonly Vector4 Muted = Rgb(0x9A, 0xA1, 0xB2);
    public static readonly Vector4 Faint = Rgb(0x6B, 0x72, 0x84);
    public static readonly Vector4 Accent = Rgb(0x8B, 0x9C, 0xFF);
    public static readonly Vector4 AccentHover = Rgb(0xA3, 0xB1, 0xFF);
    public static readonly Vector4 OnAccent = Rgb(0x10, 0x12, 0x1A);
    public static readonly Vector4 Entry = Rgb(0x3D, 0xDC, 0x97);
    public static readonly Vector4 Results = Rgb(0xFF, 0xB4, 0x54);
    public static readonly Vector4 Danger = Rgb(0xFF, 0x6B, 0x7A);

    /// <summary>Shops: where a furnishing can be bought for gil, scrips or tokens.</summary>
    public static readonly Vector4 Shop = Rgb(0xE3, 0xA6, 0xF0);

    // What colours mean, everywhere in EstateKeeper (demolition urgency keeps its own scale):
    // green = favourable, eligible, affordable; amber = uncertainty, stale data, low confidence;
    // red = ineligible, unaffordable, critical; purple = predictions, projections and things to click;
    // grey = neutral or unavailable.

    /// <summary>Favourable conditions, eligible, affordable.</summary>
    public static readonly Vector4 Good = Entry;

    /// <summary>Uncertainty, stale data, low confidence.</summary>
    public static readonly Vector4 Caution = Results;

    /// <summary>Ineligible, unaffordable, critical problems.</summary>
    public static readonly Vector4 Bad = Danger;

    /// <summary>Predictions, projections and interactive elements.</summary>
    public static readonly Vector4 Prediction = Accent;

    /// <summary>Neutral or unavailable information.</summary>
    public static readonly Vector4 Neutral = Muted;

    private static readonly (ImGuiCol Col, Vector4 Value)[] Colors =
    [
        (ImGuiCol.WindowBg, Background),
        (ImGuiCol.ChildBg, new Vector4(0, 0, 0, 0)),
        (ImGuiCol.PopupBg, Surface),
        (ImGuiCol.Border, Border),
        (ImGuiCol.Text, Text),
        (ImGuiCol.TextDisabled, Faint),
        (ImGuiCol.TitleBg, Background),
        (ImGuiCol.TitleBgActive, Background),
        (ImGuiCol.TitleBgCollapsed, Background),
        (ImGuiCol.FrameBg, Surface2),
        (ImGuiCol.FrameBgHovered, Surface3),
        (ImGuiCol.FrameBgActive, Surface3),
        (ImGuiCol.Button, Surface2),
        (ImGuiCol.ButtonHovered, Surface3),
        (ImGuiCol.ButtonActive, Surface3),
        (ImGuiCol.Header, Surface2),
        (ImGuiCol.HeaderHovered, Surface3),
        (ImGuiCol.HeaderActive, Surface3),
        (ImGuiCol.Separator, Border),
        (ImGuiCol.CheckMark, Accent),
        (ImGuiCol.ScrollbarBg, new Vector4(0, 0, 0, 0)),
        (ImGuiCol.ScrollbarGrab, Surface3),
        (ImGuiCol.ScrollbarGrabHovered, Faint),
        (ImGuiCol.ScrollbarGrabActive, Muted),
        (ImGuiCol.ResizeGrip, new Vector4(0, 0, 0, 0)),
        (ImGuiCol.ResizeGripHovered, Surface3),
        (ImGuiCol.ResizeGripActive, Accent),
        (ImGuiCol.TableRowBg, new Vector4(0, 0, 0, 0)),
        (ImGuiCol.TableRowBgAlt, new Vector4(0, 0, 0, 0)),
        (ImGuiCol.TableBorderLight, Border),
        (ImGuiCol.TableHeaderBg, new Vector4(0, 0, 0, 0)),

        // Tabs in the plugin's own colours, not Dalamud's red (Renomaly's screenshots of Settings › Decorate, 2026-12-15).
        (ImGuiCol.Tab, Surface2),
        (ImGuiCol.TabHovered, Surface3),
        (ImGuiCol.TabActive, new Vector4(0.17f, 0.20f, 0.34f, 1f)),
        (ImGuiCol.TabUnfocused, Surface2),
        (ImGuiCol.TabUnfocusedActive, new Vector4(0.17f, 0.20f, 0.34f, 1f)),
    ];

    public static Vector4 PhaseColor(LotteryPhase phase) => phase == LotteryPhase.Entry ? Entry : Results;

    public static Vector4 WithAlpha(Vector4 color, float alpha) => new(color.X, color.Y, color.Z, alpha);

    public static string LocalDate(DateTimeOffset instant) =>
        TimeZoneInfo.ConvertTime(instant, TimeZoneInfo.Local).ToString("ddd d MMM, h:mm tt");

    /// <summary>Pushes the palette and shape. Call in a window's PreDraw and dispose in PostDraw.</summary>
    public static IDisposable Push()
    {
        var s = ImGuiHelpers.GlobalScale;
        foreach (var (col, value) in Colors)
        {
            ImGui.PushStyleColor(col, value);
        }

        var floats = new (ImGuiStyleVar Var, float Value)[]
        {
            (ImGuiStyleVar.WindowRounding, 12 * s),
            (ImGuiStyleVar.ChildRounding, 10 * s),
            (ImGuiStyleVar.FrameRounding, 8 * s),
            (ImGuiStyleVar.PopupRounding, 8 * s),
            (ImGuiStyleVar.ScrollbarRounding, 8 * s),
            (ImGuiStyleVar.GrabRounding, 8 * s),
            (ImGuiStyleVar.WindowBorderSize, 1 * s),
            (ImGuiStyleVar.ChildBorderSize, 0),
            (ImGuiStyleVar.FrameBorderSize, 0),
            (ImGuiStyleVar.ScrollbarSize, 10 * s),
        };
        foreach (var (v, value) in floats)
        {
            ImGui.PushStyleVar(v, value);
        }

        var vectors = new (ImGuiStyleVar Var, Vector2 Value)[]
        {
            (ImGuiStyleVar.WindowPadding, new Vector2(18, 16) * s),
            (ImGuiStyleVar.ItemSpacing, new Vector2(10, 8) * s),
            (ImGuiStyleVar.WindowTitleAlign, new Vector2(0.5f, 0.5f)),
        };
        foreach (var (v, value) in vectors)
        {
            ImGui.PushStyleVar(v, value);
        }

        return new Pop(Colors.Length, floats.Length + vectors.Length);
    }

    /// <summary>
    /// Pushes the roomier button padding for a window's contents. Call at the top of Draw, not in PreDraw:
    /// Dalamud places its title bar buttons (window options and collapse) assuming the normal padding,
    /// and a larger one makes them overlap.
    /// </summary>
    public static IDisposable PushContent()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(10, 6) * ImGuiHelpers.GlobalScale);
        return new Pop(0, 1);
    }

    private static Vector4 Rgb(int r, int g, int b, float a = 1f) => new(r / 255f, g / 255f, b / 255f, a);

    private sealed class Pop(int colors, int vars) : IDisposable
    {
        private bool done;

        public void Dispose()
        {
            if (done)
            {
                return;
            }

            done = true;
            ImGui.PopStyleVar(vars);
            ImGui.PopStyleColor(colors);
        }
    }
}
