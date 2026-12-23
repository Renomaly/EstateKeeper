using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Updates;

namespace EstateKeeper.Windows;

/// <summary>Shows what changed in the updates the player hasn't seen yet. Opens with the main window after an update.</summary>
internal sealed class WhatsNewWindow : Window
{
    private readonly Plugin plugin;
    private IDisposable? style;

    public WhatsNewWindow(Plugin plugin)
        : base("What's new in EstateKeeper##whats-new", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings)
    {
        this.plugin = plugin;
        Size = new Vector2(520, 460);
        SizeCondition = ImGuiCond.Appearing;
        BgAlpha = 1f;
    }

    /// <summary>Gets a value indicating whether there are updates the player hasn't seen.</summary>
    public bool HasUnseen => Changelog.Unseen(plugin.Configuration.SeenRelease, plugin.Configuration.SeenChanges).Count > 0;

    public override void PreDraw() => style = Theme.Push();

    public override void PostDraw()
    {
        style?.Dispose();
        style = null;
    }

    public override void OnOpen()
    {
        // Centre it over the game window.
        var viewport = ImGui.GetMainViewport();
        Position = viewport.Pos + (viewport.Size / 2) - (new Vector2(520, 460) * ImGuiHelpers.GlobalScale / 2);
        PositionCondition = ImGuiCond.Appearing;
    }

    public override void OnClose() => MarkSeen();

    public override void Draw()
    {
        using var contentStyle = Theme.PushContent();
        // Only what's new since the player last closed this window: lines already seen stay in Settings › Help & About › Changelog.
        var updates = Changelog.Unseen(plugin.Configuration.SeenRelease, plugin.Configuration.SeenChanges);
        if (updates.Count == 0)
        {
            ImGui.TextColored(Theme.Muted, "You're up to date.");
        }

        // The footer's line goes under the button, wrapped, when it doesn't fit beside it.
        const string where = "Every update is listed in Settings › Help & About › Changelog.";
        var width = ImGui.GetContentRegionAvail().X;
        var button = ImGui.CalcTextSize("Got it").X + (ImGui.GetStyle().FramePadding.X * 2);
        var beside = button + ImGui.GetStyle().ItemSpacing.X + ImGui.CalcTextSize(where).X <= width;
        var footer = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y
            + (beside ? 0f : ImGui.CalcTextSize(where, false, width).Y + ImGui.GetStyle().ItemSpacing.Y);
        using (var body = Dalamud.Interface.Utility.Raii.ImRaii.Child("##whats-new-body", new Vector2(0, -footer)))
        {
            if (body)
            {
                foreach (var update in updates)
                {
                    DrawEntry(update);
                    ImGuiHelpers.ScaledDummy(8f);
                }
            }
        }

        if (Widgets.PrimaryButton("Got it"))
        {
            IsOpen = false;
        }

        if (beside)
        {
            ImGui.SameLine();
        }

        ImGui.PushTextWrapPos();
        ImGui.TextColored(Theme.Faint, where);
        ImGui.PopTextWrapPos();
    }

    /// <summary>Draws one update: its title, date and changes, each labelled New or Fixed.</summary>
    internal static void DrawEntry(ChangelogEntry update)
    {
        // A long title pushes the date past the window's edge, so the date drops to its own line when both don't fit.
        var date = update.Date.ToString("d MMMM yyyy", System.Globalization.CultureInfo.CurrentCulture);
        var both = ImGui.CalcTextSize(update.Title).X + ImGui.GetStyle().ItemSpacing.X + ImGui.CalcTextSize(date).X;
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X);
        ImGui.TextColored(Theme.Text, update.Title);
        ImGui.PopTextWrapPos();
        if (both <= ImGui.GetContentRegionAvail().X)
            ImGui.SameLine();
        ImGui.TextColored(Theme.Faint, date);
        ImGuiHelpers.ScaledDummy(2f);
        DrawChanges(update);
    }

    /// <summary>Draws a release's changes: features with a New label, then bug fixes with a Fixed label.</summary>
    internal static void DrawChanges(ChangelogEntry update)
    {
        var scale = ImGuiHelpers.GlobalScale;
        // Both labels take the wider one's width, so every line's text starts in the same place.
        var column = Math.Max(Widgets.PillWidth("New"), Widgets.PillWidth("Fixed")) + (8 * scale);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - (18 * scale));
        foreach (var change in update.Features)
        {
            Line("New", Theme.Accent, change);
        }

        foreach (var change in update.Fixes)
        {
            Line("Fixed", Theme.Good, change);
        }

        ImGui.PopTextWrapPos();

        void Line(string label, Vector4 color, string change)
        {
            var start = ImGui.GetCursorPos();
            Widgets.Pill(label, color);
            ImGui.SameLine();
            // The label's text sits a little below its top edge; start the change on the same line.
            ImGui.SetCursorPos(start + new Vector2(column, 3 * scale));
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Muted);
            ImGui.TextWrapped(change);
            ImGui.PopStyleColor();
        }
    }

    private void MarkSeen()
    {
        var keys = Changelog.LatestKeys();
        if (plugin.Configuration.SeenRelease != Changelog.Latest || !keys.All(k => (plugin.Configuration.SeenChanges ?? []).Contains(k)))
        {
            plugin.Configuration.SeenRelease = Changelog.Latest;
            plugin.Configuration.SeenChanges = [.. keys];
            plugin.SaveConfiguration();
        }
    }
}
