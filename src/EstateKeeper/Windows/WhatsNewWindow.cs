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
    public bool HasUnseen => Changelog.Latest > (plugin.Configuration.SeenRelease ?? 0);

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
        var updates = Changelog.Since(plugin.Configuration.SeenRelease ?? 0);
        if (updates.Count == 0)
        {
            updates = [Changelog.Entries[0]];
        }

        var footer = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y;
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

        ImGui.SameLine();
        ImGui.TextColored(Theme.Faint, "Every update is listed in Settings > Changelog.");
    }

    /// <summary>Draws one update: its title, date and changes as a bulleted list.</summary>
    internal static void DrawEntry(ChangelogEntry update)
    {
        ImGui.TextColored(Theme.Text, update.Title);
        ImGui.SameLine();
        ImGui.TextColored(Theme.Faint, update.Date.ToString("d MMMM yyyy", System.Globalization.CultureInfo.CurrentCulture));
        ImGuiHelpers.ScaledDummy(2f);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - (18 * ImGuiHelpers.GlobalScale));
        foreach (var change in update.Changes)
        {
            ImGui.TextColored(Theme.Accent, "•");
            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Muted);
            ImGui.TextWrapped(change);
            ImGui.PopStyleColor();
        }

        ImGui.PopTextWrapPos();
    }

    private void MarkSeen()
    {
        if (plugin.Configuration.SeenRelease != Changelog.Latest)
        {
            plugin.Configuration.SeenRelease = Changelog.Latest;
            plugin.SaveConfiguration();
        }
    }
}
