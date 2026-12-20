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

    /// <summary>Gets a value indicating whether a change line hasn't been shown to the player yet.</summary>
    internal static bool IsNew(Configuration config, ChangelogEntry update, string change) =>
        update.Release > (config.SeenRelease ?? 0)
        || (update.Release == Changelog.Latest && !(config.SeenChanges ?? []).Contains(Changelog.Key(change)));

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
        ImGui.TextColored(Theme.Faint, "Every update is listed in Settings › Help & About › Changelog.");
    }

    /// <summary>Draws one update: its title, date and changes as a bulleted list.</summary>
    internal static void DrawEntry(ChangelogEntry update, Func<string, bool>? isNew = null)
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
        DrawChanges(update, isNew);
    }

    /// <summary>Draws a release's changes, unseen ones first with an Unread pill (Settings › Help &amp; About › Changelog).</summary>
    internal static void DrawChanges(ChangelogEntry update, Func<string, bool>? isNew = null)
    {
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - (18 * ImGuiHelpers.GlobalScale));
        // Lines not seen yet come first.
        foreach (var change in update.Changes.OrderBy(c => isNew?.Invoke(c) == true ? 0 : 1))
        {
            ImGui.TextColored(Theme.Accent, "•");
            ImGui.SameLine();
            if (isNew?.Invoke(change) == true)
            {
                Widgets.Pill("Unread", Theme.Accent);
                ImGui.SameLine();
            }

            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Muted);
            ImGui.TextWrapped(change);
            ImGui.PopStyleColor();
        }

        ImGui.PopTextWrapPos();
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
