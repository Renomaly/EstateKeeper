using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Updates;

namespace EstateKeeper.Windows;

/// <summary>
/// Shows what changed in the updates the player hasn't seen yet, and once where Release 16's pages are now. Opens with the
/// main window after an update.
/// </summary>
internal sealed class WhatsNewWindow : ThemedWindow
{
    private static readonly Vector2 FirstSize = new(560, 520);
    private static readonly Vector2 MovedSize = new(560, 750);

    private readonly Plugin plugin;

    // Whether it was opened from Settings, for only the note on what moved.
    private bool movedOnly;

    public WhatsNewWindow(Plugin plugin)
        : base("What's new in EstateKeeper##whats-new", WindowHeader.Flags | ImGuiWindowFlags.NoSavedSettings)
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(390, 240) };
        BgAlpha = 1f;
        WindowOptions.NoMenu(this);
    }

    /// <summary>Gets a value indicating whether there are updates the player hasn't seen.</summary>
    public bool HasUnseen => !plugin.Configuration.KnowsWhatMoved || Changelog.Unseen(plugin.Configuration.SeenRelease, plugin.Configuration.SeenChanges).Count > 0;

    /// <summary>Opens the window for what the player hasn't seen.</summary>
    public void ShowUnseen()
    {
        movedOnly = false;
        IsOpen = true;
    }

    /// <summary>Opens the note on what moved again, without the updates.</summary>
    public void ShowMoved()
    {
        movedOnly = true;
        IsOpen = true;
        BringToFront();
    }

    public override void OnOpen()
    {
        WindowOptions.Centre(this, movedOnly || !plugin.Configuration.KnowsWhatMoved ? MovedSize : FirstSize);
        if (plugin.MainWindowPlace is { } main && Size is { } size)
        {
            // Beside the pages it's about.
            var scale = ImGuiHelpers.GlobalScale;
            var screen = ImGui.GetMainViewport();
            Position = WindowPlace.Beside(main, size * scale, (screen.WorkPos, screen.WorkSize), 8 * scale);
        }
    }

    public override void OnClose()
    {
        MarkSeen();
        movedOnly = false;
    }

    public override void Draw()
    {
        using var contentStyle = Theme.PushContent();

        // Only what's new since the player last closed this window: lines already seen stay in Settings › Help and about › Changelog.
        IReadOnlyList<ChangelogEntry> updates = movedOnly ? [] : Changelog.Unseen(plugin.Configuration.SeenRelease, plugin.Configuration.SeenChanges);
        var moved = movedOnly || !plugin.Configuration.KnowsWhatMoved;
        var (title, line) = updates.Count > 0 || !moved
            ? ("What's new", "In EstateKeeper since you last looked")
            : ("What moved", "Where the pages you know are now");
        if (WindowHeader.DrawSea("whats-new", title, line, [WindowHeader.Close], greets: true) is not null)
        {
            IsOpen = false;
        }

        var frame = WindowFrame.Of("whats-new");
        frame.Body(() =>
        {
            if (moved)
            {
                DrawMoved(titled: updates.Count > 0);
            }
            else if (updates.Count == 0)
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
            new Lettering.Words(plugin.Fonts.Note, Theme.Muted, updates.Count > 0 || !moved ? "Every update stays in Settings › Help and about" : "This stays in Settings › Help and about"));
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

    /// <summary>Draws where the pages of Release 16 are now, by the place each is in.</summary>
    /// <param name="titled">Whether it needs a title, because the updates stand below it.</param>
    private void DrawMoved(bool titled)
    {
        if (titled)
        {
            using (plugin.Fonts.Stat.Push())
            {
                ImGui.TextColored(Theme.Text, "What moved");
            }
        }

        Widgets.WrappedText(Theme.Text, "Every page is in one of three places now. Click one to go to it.");
        ImGuiHelpers.ScaledDummy(3f);
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero))
        {
            foreach (var place in new[] { MainPlace.HouseHunt, MainPlace.Homes, MainPlace.Shopping })
            {
                DrawMovedTo(place);
            }
        }

        var config = plugin.Configuration;
        if (config.DashboardOrder is { Count: > 0 } || config.HiddenDashboard is { Count: > 0 } || config.DashboardChoices is { Count: > 0 })
        {
            ImGuiHelpers.ScaledDummy(5f);
            Widgets.Rule(ImGui.GetCursorScreenPos(), ImGui.GetContentRegionAvail().X);
            ImGuiHelpers.ScaledDummy(3f);
            using (plugin.Fonts.Note.Push())
            {
                Widgets.WrappedText(Theme.Muted, "This cycle has one order for everyone, so the way you arranged the Overview isn't used any more.");
            }
        }

        ImGuiHelpers.ScaledDummy(titled ? 14f : 0f);
    }

    /// <summary>One of the places: a picture of it with its name in the sky, and beside it the pages that are there now.</summary>
    private void DrawMovedTo(MainPlace place)
    {
        const float gap = 18, room = 7;
        var card = new Vector2(132, 88);
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X / scale;
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        var (x, y) = (0f, 0f);
        if (width >= 440)
        {
            DrawPlace(place, pen.At(0, room), card);
            x = card.X + gap;
        }
        else
        {
            pen.Write(plugin.Fonts.Stat, 0, 5, 21.6f, Theme.Pale, Places.Name(place));
            y = 31;
        }

        foreach (var page in WhatMoved.In(place))
        {
            y = DrawMovedPage(pen, page, x, y, width - x, ruled: y > 0);
        }

        ImGui.SetCursorScreenPos(at);
        ImGui.Dummy(new Vector2(width, Math.Max(y, x > 0 ? card.Y + (2 * room) : 0) + 9) * scale);
    }

    /// <summary>A small picture of a place, as it has over its own pages, with its name in the sky. Clicking it goes there.</summary>
    private void DrawPlace(MainPlace place, Vector2 at, Vector2 size)
    {
        const float corner = 10;
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.SetCursorScreenPos(at);
        var clicked = ImGui.InvisibleButton($"##moved-to-{place}", size * scale);
#if TEST_COMMANDS
        Qa.TestHook.Press($"whats-new.{Places.Name(place)}", ref clicked);
#endif
        var hovered = ImGui.IsItemHovered();
        Widgets.Outline(at, at + (size * scale), corner * scale);
        var draw = ImGui.GetWindowDrawList();
        var land = new Landscape(draw, at, size.X, size.Y) { Corner = corner, Whole = true };
        if (place == MainPlace.HouseHunt)
        {
            land.Sky(Skies.Sea, Skies.Night, 0, land.AboveFoot);
            land.Isles("day", 0, 0.33f, -4, null, [(ResidentialDistrict.Shirogane, size.X * 0.56f)], clouds: false);
        }
        else
        {
            var picture = place == MainPlace.Homes ? Picture.Home(ResidentialDistrict.Mist, night: false) : Picture.Market;
            land.Sky(Skies.For(ResidentialDistrict.Mist), Skies.HomeNight, 0, land.AboveFoot);
            land.Place(picture, null, 0, (size.Y - (place == MainPlace.Homes ? 18 : 24)) / picture.Height, 0, -400, -300, clouds: false, inset: -2);
        }

        new Lettering(draw, at).Write(plugin.Fonts.Stat, 11, 6, 21.6f, Theme.Ink, Places.Name(place));
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            draw.AddRect(at, at + (size * scale), ImGui.GetColorU32(Theme.Text), corner * scale, ImDrawFlags.None, 1.5f * scale);
        }

        if (clicked)
        {
            Go(Places.Pages(place)[0]);
        }
    }

    /// <summary>One page: what it was called, what it's called now, and a few words about it. All of it can be clicked, to go there.</summary>
    /// <param name="pen">Writes from its place's upper left corner.</param>
    /// <param name="page">The page.</param>
    /// <param name="x">Where it starts, beside the picture of its place.</param>
    /// <param name="y">Where its top is.</param>
    /// <param name="width">How wide it is.</param>
    /// <param name="ruled">Whether a line stands over it.</param>
    /// <returns>Where the next one starts.</returns>
    private float DrawMovedPage(Lettering pen, MovedPage page, float x, float y, float width, bool ruled)
    {
        const float line = 21, note = 18.9f, room = 7, names = 174;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var about = pen.Wrap(fonts.Note, page.About, width);
        var tall = (2 * room) + line + (about.Count * note);
        var (min, max) = (pen.At(x, y), pen.At(x + width, y + tall));
        ImGui.SetCursorScreenPos(min);
        var clicked = ImGui.InvisibleButton($"##moved-{page.Opens}", max - min);
#if TEST_COMMANDS
        Qa.TestHook.Press($"whats-new.{page.Opens}", ref clicked);
#endif
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.LightRow(min, max);
        }
        else if (ruled)
        {
            Widgets.Rule(min, width * scale);
        }

        Widgets.Outline(min, max, 9 * scale);
        pen.Write(fonts.Body, x, y + room, line, Theme.Text, page.Was);
        pen.Icon(FontAwesomeIcon.ArrowRight, x + names - 13.5f, y + room + (line / 2) + 1, 11, Theme.Muted);
        pen.Write(fonts.Strong, x + names, y + room, line, Theme.Text, page.Now);
        for (var i = 0; i < about.Count; i++)
        {
            pen.Write(fonts.Note, x, y + room + line + (i * note), note, Theme.Muted, about[i]);
        }

        if (clicked)
        {
            Go(page.Opens);
        }

        return y + tall;
    }

    private void Go(MainTab page)
    {
        // Seen from here on, or the main window would open this one again as it opens.
        MarkSeen();
        IsOpen = false;
        plugin.OpenMain(NavTarget.Open(page));
    }

    private void MarkSeen()
    {
        var config = plugin.Configuration;
        var keys = Changelog.LatestKeys();
        var known = movedOnly || (config.SeenRelease == Changelog.Latest && keys.All(k => (config.SeenChanges ?? []).Contains(k)));
        if (known && config.KnowsWhatMoved)
        {
            return;
        }

        config.KnowsWhatMoved = true;
        if (!known)
        {
            config.SeenRelease = Changelog.Latest;
            config.SeenChanges = [.. keys];
        }

        plugin.SaveConfiguration();
    }
}
