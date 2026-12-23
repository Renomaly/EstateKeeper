using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Updates;

namespace EstateKeeper.Windows;

/// <summary>Shows what changed in the updates the player hasn't seen yet. Opens with the main window after an update.</summary>
internal sealed class WhatsNewWindow : Window
{
    private static readonly Vector2 FirstSize = new(560, 520);

    private readonly Plugin plugin;
    private IDisposable? style;

    public WhatsNewWindow(Plugin plugin)
        : base("What's new in EstateKeeper##whats-new", WindowHeader.Flags | ImGuiWindowFlags.NoSavedSettings)
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(360, 240) };
        BgAlpha = 1f;
        WindowOptions.NoMenu(this);
    }

    /// <summary>Gets a value indicating whether there are updates the player hasn't seen.</summary>
    public bool HasUnseen => Changelog.Unseen(plugin.Configuration.SeenRelease, plugin.Configuration.SeenChanges).Count > 0;

    public override void PreDraw() => style = Theme.Push(ownHeader: true);

    public override void PostDraw()
    {
        style?.Dispose();
        style = null;
    }

    public override void OnOpen() => WindowOptions.Centre(this, FirstSize);

    public override void OnClose() => MarkSeen();

    public override void Draw()
    {
        using var contentStyle = Theme.PushContent();
        if (WindowHeader.DrawSea("whats-new", "What's new", "In EstateKeeper since you last looked", [WindowHeader.Close], greets: true) is not null)
        {
            IsOpen = false;
        }

        // Only what's new since the player last closed this window: lines already seen stay in Settings › Help and about › Changelog.
        var updates = Changelog.Unseen(plugin.Configuration.SeenRelease, plugin.Configuration.SeenChanges);
        var frame = WindowFrame.Of("whats-new");
        frame.Body(() =>
        {
            if (updates.Count == 0)
            {
                ImGui.TextColored(Theme.Muted, "You're up to date.");
            }

            foreach (var update in updates)
            {
                DrawEntry(update);
                ImGuiHelpers.ScaledDummy(8f);
            }
        });
        frame.Foot(
            [],
            [new WindowFrame.Button("done", "Got it", () => IsOpen = false, Main: true)],
            new Lettering.Words(plugin.Fonts.Note, Theme.Muted, "Every update stays in Settings › Help and about"));
    }

    /// <summary>Draws one update: its title, date and changes, each labelled New or Fixed.</summary>
    internal static void DrawEntry(ChangelogEntry update)
    {
        using (Theme.Fonts.Stat.Push())
        {
            Widgets.WrappedText(Theme.Text, update.Title);
        }

        Widgets.Note(update.Date.ToString("d MMMM yyyy", System.Globalization.CultureInfo.CurrentCulture));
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
