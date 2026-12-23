using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace EstateKeeper.Windows;

/// <summary>
/// Settings: seven pages in two groups, Preferences and Information &amp; Support (Renomaly approved the mock-ups in
/// estatekeeper/settings-redesign/, 2026-12-16). Each page is a title, one faint line, underlined tabs and one-line
/// rows. Narrow windows fold the sidebar to an icon rail. The search box finds a row and flashes it.
/// </summary>
internal sealed partial class ConfigWindow : Window
{
    /// <summary>The Settings pages, in sidebar order.</summary>
    internal enum Page
    {
        Housing,
        Notifications,
        Decorate,
        Shopping,
        Appearance,
        Integrations,
        DataPrivacy,
        Help,
    }

    private static readonly (string Name, FontAwesomeIcon Icon, string Description, string[] Tabs)[] Pages =
    [
        ("Housing", FontAwesomeIcon.Home, "Your worlds, characters and the lottery schedule.", ["Worlds", "Characters", "Schedule"]),
        ("Notifications", FontAwesomeIcon.Bell, "What EstateKeeper tells you about, and how.", ["Lottery", "Homes", "Delivery"]),
        ("Decorate", FontAwesomeIcon.Couch, "How projects count what you own. Buying and travel settings are under Shopping.", []),
        ("Shopping", FontAwesomeIcon.ShoppingCart, "Defaults for every shopping run. The Plan view can change some of them for one run.", ["Purchasing", "Travel", "Retainers", "Pricing"]),
        ("Appearance", FontAwesomeIcon.WindowRestore, "For the main EstateKeeper window and the shopping run window.", []),
        ("Integrations", FontAwesomeIcon.Plug, "Services EstateKeeper reads from, and plugins it works with.", ["Data services", "Companion plugins"]),
        ("Data & Privacy", FontAwesomeIcon.ShieldAlt, "What EstateKeeper keeps, where, and how to check it.", ["Privacy", "Storage", "Diagnostics"]),
        ("Help & About", FontAwesomeIcon.QuestionCircle, "About EstateKeeper, how it works, and where to get help.", ["About", "Getting started", "Predictions", "Changelog", "Support"]),
    ];

    private readonly Plugin plugin;
    private readonly int[] tabs = new int[Pages.Length];
    private IDisposable? style;
    private Page page;
    private bool resetScroll;

    public ConfigWindow(Plugin plugin)
        : base("EstateKeeper Settings###EstateKeeperConfig")
    {
        this.plugin = plugin;
        BgAlpha = 0.98f;
        Size = new Vector2(640, 460);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(480, 360),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    private Configuration Config => plugin.Configuration;

    private ref int Tab => ref tabs[(int)page];

    // Renomaly, 2026-12-17: Settings opened behind other windows. BringToFront alone isn't reliable for a window that
    // is only just opening, so focus it as it draws, as the shopping beta warning does.
    private bool focus;

    /// <summary>Opens Settings in front of every other window.</summary>
    internal void Raise()
    {
        IsOpen = true;
        BringToFront();
        focus = true;
    }

    public override void PreDraw()
    {
        style = Theme.Push();
        if (focus)
        {
            focus = false;
            ImGui.SetNextWindowFocus();
        }
    }

    public override void PostDraw()
    {
        style?.Dispose();
        style = null;
    }

    /// <summary>Gets the last frame Settings had focus, to tell whether it sits above the main window.</summary>
    internal int LastFocusedFrame { get; private set; } = -1;

    /// <summary>Opens Settings on a page and tab, optionally opening a fold and flashing one row.</summary>
    internal void Open(Page target, int tab = -1, string? flash = null, string? fold = null)
    {
        if (page != target)
        {
            resetScroll = true;
        }

        page = target;
        if (tab >= 0)
        {
            tabs[(int)target] = tab;
        }

        if (fold is not null)
        {
            openFolds.Add(fold);
        }

        flashLabel = flash;
        flashAt = ImGui.GetTime();
        flashScroll = flash is not null;
        Raise();
    }

    /// <summary>Opens Settings where worlds are added, from the Overview's "Add a world".</summary>
    internal void OpenWorlds() => Open(Page.Housing, 0, "Add a world");

    /// <summary>Opens Settings on the Shopping page, from "Turn it on in Settings".</summary>
    internal void OpenShopping() => Open(Page.Shopping);

    /// <summary>Opens Help &amp; About › Predictions at "Reading the numbers", from the ? beside a plot's projections.</summary>
    internal void OpenPredictionsHelp() => Open(Page.Help, 2, "Reading the numbers", "help-reading");

    public override void Draw()
    {
        if (ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
        {
            LastFocusedFrame = ImGui.GetFrameCount();
        }

        using var contentStyle = Theme.PushContent();
        var scale = ImGuiHelpers.GlobalScale;

        // Under about 560 px the sidebar folds to icons, so the page keeps its width (settings-nav-concept.png).
        var rail = ImGui.GetWindowWidth() < 560 * scale;
        using (var nav = ImRaii.Child("##nav", new Vector2((rail ? 40 : 170) * scale, -1), false))
        {
            if (nav)
            {
                DrawNav(rail);
            }
        }

        var navLine = ImGui.GetItemRectMax();
        ImGui.GetWindowDrawList().AddLine(new Vector2(navLine.X + (6 * scale), ImGui.GetItemRectMin().Y), new Vector2(navLine.X + (6 * scale), navLine.Y), ImGui.GetColorU32(Theme.Border));
        ImGui.SameLine(0, 14 * scale);

        using var content = ImRaii.Child("##content", new Vector2(-1, -1), false);
        if (!content)
        {
            return;
        }

        if (resetScroll)
        {
            ImGui.SetScrollY(0);
            resetScroll = false;
        }

        var (name, _, description, labels) = Pages[(int)page];

        // The main window's heading face (Axis), not the condensed Trumpgothic (Renomaly, 2026-12-16).
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(Theme.Text, name);
        }

        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - (18 * scale));
        ImGui.TextColored(Theme.Faint, description);
        ImGui.PopTextWrapPos();
        ImGuiHelpers.ScaledDummy(2f);

        // Shopping puts its automatic shopping switch above its tabs, so it draws them itself.
        if (labels.Length > 0 && page != Page.Shopping)
        {
            Widgets.UnderlineTabs($"tabs-{page}", labels, ref Tab);
            ImGuiHelpers.ScaledDummy(2f);
        }

        switch (page)
        {
            case Page.Housing: DrawHousing(); break;
            case Page.Notifications: DrawAlerts(); break;
            case Page.Decorate: DrawDecorate(); break;
            case Page.Shopping: DrawDecorate(); break;
            case Page.Appearance: DrawAppearance(); break;
            case Page.Integrations: DrawIntegrations(); break;
            case Page.DataPrivacy: DrawDataPrivacy(); break;
            default: DrawHelp(); break;
        }
    }

    private void DrawNav(bool rail)
    {
        // The open page: bright text with an accent bar on its left, no filled box (underline-tabs-concept.png). Two
        // small grey headings split the groups; the rail swaps them for a hairline.
        var width = ImGui.GetContentRegionAvail().X;
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var height = ImGui.GetFrameHeight() * 1.15f;
        var pad = (rail ? 0 : 10) * scale;

        if (DrawSearchBox(rail, width))
        {
            return;
        }

        for (var i = 0; i < Pages.Length; i++)
        {
            if (i == 0 || i == (int)Page.DataPrivacy)
            {
                if (rail)
                {
                    if (i == (int)Page.DataPrivacy)
                    {
                        ImGuiHelpers.ScaledDummy(3f);
                        var at = ImGui.GetCursorScreenPos();
                        draw.AddLine(at + new Vector2(4 * scale, 0), at + new Vector2(width - (4 * scale), 0), ImGui.GetColorU32(Theme.Border));
                        ImGuiHelpers.ScaledDummy(4f);
                    }
                }
                else
                {
                    ImGuiHelpers.ScaledDummy(i == 0 ? 2f : 6f);
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + pad);
                    ImGui.SetWindowFontScale(0.85f);
                    ImGui.TextColored(Theme.Faint, i == 0 ? "PREFERENCES" : "INFORMATION & SUPPORT");
                    ImGui.SetWindowFontScale(1f);
                }
            }

            var (name, icon, _, _) = Pages[i];
            var top = ImGui.GetCursorScreenPos();
            if (ImGui.InvisibleButton($"##nav-{i}", new Vector2(width, height)) && page != (Page)i)
            {
                page = (Page)i;
                resetScroll = true;
            }

            var hovered = ImGui.IsItemHovered();
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (rail)
                {
                    Widgets.Tooltip(name);
                }
            }

            var after = ImGui.GetCursorScreenPos();
            var active = i == (int)page;
            var colour = active ? Theme.Text : hovered ? Theme.WithAlpha(Theme.Text, 0.85f) : Theme.Muted;
            var textY = top.Y + ((height - ImGui.GetTextLineHeight()) / 2);
            float iconWidth;
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                var glyph = icon.ToIconString();
                iconWidth = ImGui.CalcTextSize(glyph).X;
                // Icons sit centred in a fixed 20 px column, so every label starts at the same place (Renomaly, 2026-12-16).
                var iconX = rail ? top.X + ((width - iconWidth) / 2) : top.X + pad + (((20 * scale) - iconWidth) / 2);
                ImGui.SetCursorScreenPos(new Vector2(iconX, top.Y + ((height - ImGui.GetTextLineHeight()) / 2)));
                ImGui.TextColored(active ? Theme.Accent : Theme.Faint, glyph);
            }

            if (!rail)
            {
                var text = new Vector2(top.X + pad + (20 * scale) + (10 * scale), textY);
                draw.AddText(text, ImGui.GetColorU32(colour), name);
                if (active)
                {
                    draw.AddText(text + new Vector2(Math.Max(0.6f, 0.6f * scale), 0), ImGui.GetColorU32(colour), name);
                }
            }

            if (active)
            {
                draw.AddRectFilled(top + new Vector2(0, 3 * scale), top + new Vector2(2 * scale, height - (3 * scale)), ImGui.GetColorU32(Theme.Accent), scale);
            }

            ImGui.SetCursorScreenPos(after);
        }
    }

    // ── Shared rows ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// One option row (underline-tabs-concept.png, 2026-12-15): the label and an optional short grey note on the left,
    /// the chips right-aligned, filled when on and plain grey when off. Chips drop under the label when they don't fit.
    /// </summary>
    private bool ChipLine(string? label, (string Text, string Tip, bool Value, Action<bool> Set)[] chips, string? note = null)
    {
        var flash = label is null ? null : FlashBegin(label);
        var scale = ImGuiHelpers.GlobalScale;
        var gap = 6 * scale;
        var right = 18 * scale;
        var width = chips.Sum(c => ChipWidth(c.Text)) + (gap * (chips.Length - 1));
        var startX = ImGui.GetCursorPosX();
        var avail = ImGui.GetContentRegionAvail().X - right;
        var labelWidth = 0f;
        if (label is not null)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Text, label);
            labelWidth = ImGui.CalcTextSize(label).X;
            if (note is not null && labelWidth + ImGui.CalcTextSize(note).X + (10 * scale) + width + (16 * scale) <= avail)
            {
                ImGui.SameLine(0, 10 * scale);
                ImGui.TextColored(Theme.Faint, note);
                labelWidth += ImGui.CalcTextSize(note).X + (10 * scale);
            }
        }

        var oneLine = labelWidth + width + (16 * scale) <= avail;
        if (label is not null && oneLine)
        {
            ImGui.SameLine();
        }

        var changed = false;
        var x = startX + Math.Max(0, avail - width);
        for (var i = 0; i < chips.Length; i++)
        {
            var (text, tip, value, set) = chips[i];
            var chipWidth = ChipWidth(text);
            if (i > 0)
            {
                ImGui.SameLine(0, gap);
                if (ImGui.GetCursorPosX() + chipWidth > startX + avail + 0.5f)
                {
                    ImGui.NewLine();
                    ImGui.SetCursorPosX(startX);
                }
            }
            else
            {
                ImGui.SetCursorPosX(width <= avail ? x : startX);
            }

            if (Chip($"{text}##chip-{label}-{i}", text, tip, value, chipWidth))
            {
                set(!value);
                changed = true;
            }
        }

        RowRule();
        FlashEnd(flash);
        return changed;
    }

    private static float ChipWidth(string text) => ImGui.CalcTextSize(text).X + (20 * ImGuiHelpers.GlobalScale);

    /// <summary>A rounded option chip: filled with the accent when on, plain grey when off. Returns true when clicked.</summary>
    private static bool Chip(string id, string text, string tip, bool on, float width)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var height = ImGui.GetFrameHeight();
        var at = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, new Vector2(width, height));
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        var fill = on ? (hovered ? Theme.AccentHover : Theme.Accent) : hovered ? Theme.Surface3 : Theme.Surface2;
        draw.AddRectFilled(at, at + new Vector2(width, height), ImGui.GetColorU32(fill), 6 * scale);
        var textY = at.Y + ((height - ImGui.GetTextLineHeight()) / 2);
        draw.AddText(new Vector2(at.X + (10 * scale), textY), ImGui.GetColorU32(on ? Theme.OnAccent : Theme.Muted), text);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip(tip + (on ? "\n\nOn. Click to turn off." : "\n\nOff. Click to turn on."));
        }

        return clicked;
    }

    /// <summary>A one-line setting: label with its explanation on hover, switch on the right.</summary>
    private bool CompactSetting(string label, string help, bool value, Action<bool> set, Action? extra = null, string? note = null)
    {
        // Kept clear of the scrollbar, so every switch on the page lines up in one column. A short grey note can sit
        // beside the name, and a hairline ends the row (underline-tabs-concept.png, 2026-12-15). The note is left out
        // when the row is too narrow for it.
        var flash = FlashBegin(label);
        var scale = ImGuiHelpers.GlobalScale;
        var toggleWidth = (ImGui.GetFrameHeight() * 0.8f * 1.8f) + (18 * scale);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Text, label);
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(help);
        }

        if (note is not null && extra is null)
        {
            ImGui.SameLine(0, 10 * scale);
            if (ImGui.GetContentRegionAvail().X - toggleWidth - (10 * scale) >= ImGui.CalcTextSize(note).X)
            {
                ImGui.TextColored(Theme.Faint, note);
                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip(help);
                }
            }
            else
            {
                ImGui.Dummy(Vector2.Zero);
            }
        }

        if (extra is not null)
        {
            ImGui.SameLine(0, 10 * scale);
            extra();
        }

        Widgets.SameLineRight(toggleWidth);
        var current = value;
        var changed = Widgets.Toggle($"##{label}", ref current);
        if (changed)
        {
            set(current);
        }

        RowRule();
        FlashEnd(flash);
        return changed;
    }

    /// <summary>
    /// A row with one choice out of a few, in a dropdown like the ones on Decorate and Shopping. Goes under its label when
    /// the row is too narrow. Returns true when the player picks another.
    /// </summary>
    private bool PickSetting(string label, string help, string[] choices, int value, Action<int> set, string? note = null)
    {
        var flash = FlashBegin(label);
        var scale = ImGuiHelpers.GlobalScale;
        var width = 190 * scale;
        var right = 18 * scale;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Text, label);
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(help);
        }

        if (note is not null && Widgets.FreeAfterLastItem() - width - right - (20 * scale) >= ImGui.CalcTextSize(note).X)
        {
            ImGui.SameLine(0, 10 * scale);
            ImGui.TextColored(Theme.Faint, note);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(help);
            }
        }

        if (Widgets.FreeAfterLastItem() >= width + right + (8 * scale))
        {
            Widgets.SameLineRight(width + right);
        }
        else
        {
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - width - right));
        }

        ImGui.SetNextItemWidth(width);
        var picked = Math.Clamp(value, 0, choices.Length - 1);
        var changed = false;
        using (var combo = ImRaii.Combo($"##{label}", choices[picked]))
        {
            if (combo)
            {
                for (var i = 0; i < choices.Length; i++)
                {
                    if (ImGui.Selectable(choices[i], i == picked) && i != picked)
                    {
                        set(i);
                        changed = true;
                    }
                }
            }
        }

        RowRule();
        FlashEnd(flash);
        return changed;
    }

    /// <summary>The hairline under a settings row.</summary>
    private static void RowRule()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetCursorScreenPos() + new Vector2(0, 2 * scale);
        ImGui.GetWindowDrawList().AddLine(at, at + new Vector2(ImGui.GetContentRegionAvail().X - (18 * scale), 0), ImGui.GetColorU32(Theme.WithAlpha(Theme.Border, 0.6f)));
        ImGuiHelpers.ScaledDummy(5f);
    }

    /// <summary>A label on the left and a read-only value on the right, with a hairline.</summary>
    private static void ValueRow(string label, string value, string? tip = null, Vector4? colour = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var right = 18 * scale;
        ImGui.TextColored(Theme.Muted, label);
        if (tip is not null && ImGui.IsItemHovered())
        {
            Widgets.Tooltip(tip);
        }

        var width = ImGui.CalcTextSize(value).X;
        var wrap = -1f;
        if (ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(label).X - right - (10 * scale) >= width)
        {
            // It fits, so it never wraps: the space left is exactly its width, and at some scales
            // rounding made that a hair too narrow and broke the value in the middle.
            Widgets.SameLineRight(width + right);
        }
        else
        {
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (12 * scale));
            wrap = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - right;
        }

        ImGui.PushTextWrapPos(wrap);
        ImGui.TextColored(colour ?? Theme.Text, value);
        ImGui.PopTextWrapPos();
        if (tip is not null && ImGui.IsItemHovered())
        {
            Widgets.Tooltip(tip);
        }

        var at = ImGui.GetCursorScreenPos() + new Vector2(0, 1 * scale);
        ImGui.GetWindowDrawList().AddLine(at, at + new Vector2(ImGui.GetContentRegionAvail().X - right, 0), ImGui.GetColorU32(Theme.WithAlpha(Theme.Border, 0.45f)));
        ImGuiHelpers.ScaledDummy(3f);
    }

    private static void Bullet(string text)
    {
        ImGui.TextColored(Theme.Faint, "•");
        ImGui.SameLine();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - (18 * ImGuiHelpers.GlobalScale));
        ImGui.TextColored(Theme.Muted, text);
        ImGui.PopTextWrapPos();
    }

    /// <summary>A faint line that wraps short of the scrollbar.</summary>
    private static void Note(string text, Vector4? colour = null)
    {
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - (18 * ImGuiHelpers.GlobalScale));
        ImGui.TextColored(colour ?? Theme.Faint, text);
        ImGui.PopTextWrapPos();
    }

    /// <summary>A link-coloured line that does something when clicked.</summary>
    private static bool LinkText(string text, string? tip = null)
    {
        ImGui.TextColored(Theme.Accent, text);
        var hovered = ImGui.IsItemHovered();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (tip is not null)
            {
                Widgets.Tooltip(tip);
            }
        }

        return hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left);
    }

    // ── Folds ──────────────────────────────────────────────────────────────────────────────────────────────────

    // Folds start closed unless listed here. Open states live for the session only, not in the settings file.
    private readonly HashSet<string> openFolds = new(StringComparer.Ordinal) { "help-uses", "privacy-game" };

    /// <summary>
    /// A fold header: chevron, title and a faint summary on the right (settings-data-privacy-concept.png). Returns
    /// true when open; the caller then draws the body and calls <see cref="EndFold"/>.
    /// </summary>
    private bool Fold(string id, string title, string? summary = null)
    {
        var flash = FlashBegin(title);
        var scale = ImGuiHelpers.GlobalScale;
        var right = 18 * scale;
        var open = openFolds.Contains(id);
        var width = Math.Max(1, ImGui.GetContentRegionAvail().X - right);
        var height = ImGui.GetFrameHeight();
        var top = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton($"##fold-{id}", new Vector2(width, height)))
        {
            open = !open;
            if (open)
            {
                openFolds.Add(id);
            }
            else
            {
                openFolds.Remove(id);
            }
        }

        var hovered = ImGui.IsItemHovered();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        var after = ImGui.GetCursorScreenPos();
        var textY = top.Y + ((height - ImGui.GetTextLineHeight()) / 2);
        float chevron;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var glyph = (open ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight).ToIconString();
            ImGui.SetWindowFontScale(0.75f);
            chevron = 14 * scale;
            var size = ImGui.CalcTextSize(glyph);
            ImGui.SetCursorScreenPos(new Vector2(top.X + ((chevron - size.X) / 2), top.Y + ((height - size.Y) / 2)));
            ImGui.TextColored(Theme.Accent, glyph);
            ImGui.SetWindowFontScale(1f);
        }

        var draw = ImGui.GetWindowDrawList();
        var titleAt = new Vector2(top.X + chevron + (6 * scale), textY);
        var shown = title;
        if (summary is not null)
        {
            // A long title (a release name in Help & About › Changelog) is shortened with "…" so the summary keeps
            // its place; the summary only drops when the title would have almost no room left.
            var summaryWidth = ImGui.CalcTextSize(summary).X;
            var titleRoom = width - chevron - (6 * scale) - (16 * scale) - summaryWidth;
            if (titleRoom >= Math.Min(80 * scale, ImGui.CalcTextSize(title).X))
            {
                shown = FitFoldTitle(title, titleRoom);
                draw.AddText(new Vector2(top.X + width - summaryWidth, textY), ImGui.GetColorU32(Theme.Faint), summary);
            }
        }

        draw.AddText(titleAt, ImGui.GetColorU32(hovered ? Theme.AccentHover : Theme.Text), shown);
        if (hovered && !ReferenceEquals(shown, title))
        {
            ImGui.SetTooltip(title);
        }

        ImGui.SetCursorScreenPos(after);
        if (!open)
        {
            RowRule();
            FlashEnd(flash);
            return false;
        }

        FlashEnd(flash);
        ImGui.Indent(20 * scale);
        return true;
    }

    /// <summary>Shortens a fold title with "…" to fit <paramref name="width"/>; returns the same string when it fits.</summary>
    private static string FitFoldTitle(string title, float width)
    {
        if (ImGui.CalcTextSize(title).X <= width)
        {
            return title;
        }

        for (var length = title.Length - 1; length > 1; length--)
        {
            var cut = title[..length].TrimEnd() + "…";
            if (ImGui.CalcTextSize(cut).X <= width)
            {
                return cut;
            }
        }

        return "…";
    }

    private static void EndFold()
    {
        ImGui.Unindent(20 * ImGuiHelpers.GlobalScale);
        ImGuiHelpers.ScaledDummy(2f);
        RowRule();
    }
}
