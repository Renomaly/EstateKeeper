using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>Settings › Housing: Worlds, Characters and Schedule (settings-housing-concept.png, 2026-12-16).</summary>
internal sealed partial class ConfigWindow
{
    private static readonly (string Key, string Label)[] WorldRegions =
        [("Europe", "Europe"), ("Oceania", "Oceania"), ("North-America", "North America"), ("Japan", "Japan")];

    private string worldFilter = string.Empty;
    private int worldRegion = -1;
    private ulong? forgetCharacter;

    private void DrawHousing()
    {
        switch (Tab)
        {
            case 0: DrawWorlds(); break;
            case 1: DrawCharacters(); break;
            default: DrawSchedule(); break;
        }
    }

    private void DrawWorlds()
    {
        var worlds = plugin.Worlds;

        var flash = FlashBegin("Watching");
        Widgets.Eyebrow("Watching");
        FlashEnd(flash);
        if (Config.WatchedWorlds.Count == 0)
        {
            ImGui.TextColored(Theme.Faint, "No worlds yet. Pick one below.");
        }

        string? remove = null;
        foreach (var world in Config.WatchedWorlds)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Text, world);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, worlds.DataCenterOf(world));
            Widgets.SameLineRight(ImGui.GetFrameHeight() + (18 * ImGuiHelpers.GlobalScale));
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
            if (Widgets.IconButton($"##remove-{world}", FontAwesomeIcon.Times))
            {
                remove = world;
            }

            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip($"Stop watching {world}");
            }

            RowRule();
        }

        if (remove is not null)
        {
            Config.WatchedWorlds.Remove(remove);
            plugin.SaveConfiguration();
        }

        // Interaction prompts, moved here from Notifications (Renomaly, 2026-12-16): they ask, they don't alert.
        ImGuiHelpers.ScaledDummy(2f);
        Widgets.Eyebrow("Watchlist behaviour");
        var changed = CompactSetting("Offer to watch plots from placards", "When you open a For Sale placard, offer to add the plot to your watchlist.", Config.AskToWatchPlacards, v => Config.AskToWatchPlacards = v, note: "when you open a For Sale placard");
        changed |= CompactSetting("Offer to attach screenshots", "When you take a screenshot with the game's screenshot key within 15 minutes of opening a watched plot's placard, an EstateKeeper card shows the picture and offers to attach it to that plot.", Config.OfferPlotPhotos, v => Config.OfferPlotPhotos = v, note: "within 15 minutes of a watched placard");
        if (changed)
        {
            plugin.SaveConfiguration();
        }

        ImGuiHelpers.ScaledDummy(2f);
        flash = FlashBegin("Add a world");
        Widgets.Eyebrow("Add a world");
        FlashEnd(flash);
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - (18 * ImGuiHelpers.GlobalScale));
        ImGui.InputTextWithHint("##world-filter", "Search worlds or data centres", ref worldFilter, 32);

        // Region tabs like the official server status page (Renomaly, 2026-12-12); a search looks across every region.
        var directory = plugin.Worlds;
        if (worldRegion < 0)
        {
            var home = Plugin.PlayerState.HomeWorld is { IsValid: true } hw ? hw.Value.Name.ToString() : Config.WatchedWorlds.FirstOrDefault() ?? string.Empty;
            var homeRegion = directory.RegionOf(home);
            worldRegion = Math.Max(0, Array.FindIndex(WorldRegions, r => r.Key == homeRegion));
            if (homeRegion is null)
            {
                worldRegion = 2;
            }
        }

        var labels = WorldRegions.Select(r => r.Label).ToList();
        var counts = WorldRegions.Select(r =>
        {
            var watched = Config.WatchedWorlds.Count(w => directory.RegionOf(w) == r.Key);
            return watched > 0 ? watched.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
        }).ToList();
        var searching = worldFilter.Trim().Length > 0;
        using (ImRaii.PushStyle(ImGuiStyleVar.Alpha, searching ? 0.45f : 1f))
        {
            Widgets.UnderlineTabs("world-region", labels, ref worldRegion, counts);
        }

        ImGuiHelpers.ScaledDummy(4f);
        DrawWorldList();
    }

    private void DrawWorldList()
    {
        var directory = plugin.Worlds;
        var scale = ImGuiHelpers.GlobalScale;
        var filter = worldFilter.Trim();
        var region = WorldRegions[Math.Clamp(worldRegion, 0, WorldRegions.Length - 1)].Key;
        var centres = directory.Worlds
            .Where(w => filter.Length > 0
                ? w.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) || w.DataCenter.Contains(filter, StringComparison.OrdinalIgnoreCase)
                : Core.Money.UniversalisPrices.RegionName(w.DataCenter, w.Region) == region)
            .GroupBy(w => w.DataCenter)
            .ToList();
        if (centres.Count == 0)
        {
            ImGui.TextColored(Theme.Faint, filter.Length > 0 ? "No world or data centre matches." : "No worlds in this region.");
            return;
        }

        // One card per data centre. The cards share the row's width (1 to 4 across), so a wide window has no empty
        // strip on the right and a narrow one drops to fewer columns (Renomaly, 2026-12-16).
        var gap = 8 * scale;
        var avail = ImGui.GetContentRegionAvail().X - (18 * scale);
        var columns = Math.Clamp((int)((avail + gap) / ((150 * scale) + gap)), 1, Math.Min(4, centres.Count));
        var cardWidth = (avail - (gap * (columns - 1))) / columns;
        var line = ImGui.GetTextLineHeight();
        var header = line + (10 * scale);
        var rowHeight = line + (8 * scale);
        var draw = ImGui.GetWindowDrawList();
        string? add = null;
        var origin = ImGui.GetCursorScreenPos();
        var rowTop = origin.Y;
        var rowTallest = 0f;
        for (var i = 0; i < centres.Count; i++)
        {
            var column = i % columns;
            if (column == 0 && i > 0)
            {
                rowTop += rowTallest + gap;
                rowTallest = 0;
            }

            var centre = centres[i];
            var worlds = centre.ToList();
            var at = new Vector2(origin.X + (column * (cardWidth + gap)), rowTop);
            var height = header + (worlds.Count * rowHeight) + (4 * scale);
            rowTallest = Math.Max(rowTallest, height);
            var rounding = 8 * scale;
            draw.AddRectFilled(at, at + new Vector2(cardWidth, height), ImGui.GetColorU32(Theme.Surface), rounding);
            draw.AddRect(at, at + new Vector2(cardWidth, height), ImGui.GetColorU32(Theme.Border), rounding);
            draw.AddRectFilled(at, at + new Vector2(cardWidth, header), ImGui.GetColorU32(Theme.Surface3), rounding, ImDrawFlags.RoundCornersTop);
            var title = centre.Key;
            var titleWidth = ImGui.CalcTextSize(title).X;
            draw.AddText(new Vector2(at.X + ((cardWidth - titleWidth) / 2), at.Y + ((header - line) / 2)), ImGui.GetColorU32(Theme.Text), title);

            for (var r = 0; r < worlds.Count; r++)
            {
                var world = worlds[r];
                var top = new Vector2(at.X, at.Y + header + (r * rowHeight));
                if (r > 0)
                {
                    draw.AddLine(top + new Vector2(8 * scale, 0), top + new Vector2(cardWidth - (8 * scale), 0), ImGui.GetColorU32(Theme.Border), 1f);
                }

                var watching = Config.WatchedWorlds.Contains(world.Name, StringComparer.OrdinalIgnoreCase);
                ImGui.SetCursorScreenPos(top + new Vector2(1, 1));
                var clicked = ImGui.InvisibleButton($"##add-{world.Name}", new Vector2(cardWidth - 2, rowHeight - 2));
                var hovered = ImGui.IsItemHovered();
                if (hovered && !watching)
                {
                    draw.AddRectFilled(top + new Vector2(1, 1), top + new Vector2(cardWidth - 1, rowHeight - 1), ImGui.GetColorU32(Theme.Surface2));
                    ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                    Widgets.Tooltip($"Watch {world.Name}");
                }
                else if (hovered)
                {
                    Widgets.Tooltip("Already watching. Remove it from the list above.");
                }

                var textY = top.Y + ((rowHeight - line) / 2);
                draw.AddText(new Vector2(top.X + (12 * scale), textY), ImGui.GetColorU32(Theme.Text), world.Name);
                var mark = watching ? "✓" : "+";
                var markWidth = ImGui.CalcTextSize(mark).X;
                draw.AddText(new Vector2(top.X + cardWidth - markWidth - (12 * scale), textY), ImGui.GetColorU32(watching ? Theme.Good : Theme.Accent), mark);
                if (clicked && !watching)
                {
                    add = world.Name;
                }
            }
        }

        ImGui.SetCursorScreenPos(new Vector2(origin.X, rowTop + rowTallest));
        ImGuiHelpers.ScaledDummy(4f);
        if (add is not null)
        {
            Config.WatchedWorlds.Add(add);
            plugin.SaveConfiguration();
        }
    }

    private void DrawCharacters()
    {
        var registry = plugin.Store.Characters;
        var flash = FlashBegin("Characters");
        Note("Give characters on the same service account the same label, such as \"Main\", so EstateKeeper can spot housing eligibility conflicts.", Theme.Muted);
        FlashEnd(flash);
        LinkText("Why a label?", "The game doesn't share which characters are on one account. EstateKeeper uses the label to warn when one account would try for more than one private house on the same world. Free Company houses are counted separately, and moving a house you already own is planned as a relocation in Planner › Relocation.");
        ImGuiHelpers.ScaledDummy(4f);

        var characters = registry.All;
        if (characters.Count == 0)
        {
            ImGui.TextColored(Theme.Faint, "No characters yet. Log in with each one once.");
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var labelWidth = 130 * scale;
        foreach (var character in characters)
        {
            var id = character.ContentId;

            Widgets.Avatar(character.Name, Theme.Accent);
            ImGui.SameLine();
            ImGui.BeginGroup();
            ImGui.TextColored(Theme.Text, character.Name);
            ImGui.TextColored(Theme.Faint, character.HomeWorldName);
            ImGui.EndGroup();

            Widgets.SameLineRight(labelWidth + ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X + (18 * scale));
            var tag = character.AccountTag ?? string.Empty;
            ImGui.SetNextItemWidth(labelWidth);
            if (ImGui.InputTextWithHint($"##tag-{id}", "Account label", ref tag, 32))
            {
                registry.SetAccountTag(id, tag);
            }

            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                plugin.Store.Save();
            }

            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
            if (Widgets.IconButton($"##forget-{id}", FontAwesomeIcon.TrashAlt))
            {
                // Forgetting asks first now (Renomaly approved, 2026-12-16); it used to happen on one click.
                forgetCharacter = id;
                ImGui.OpenPopup("Forget this character?##forget-character");
            }

            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Forget this character");
            }

            RowRule();
        }

        DrawForgetCharacter();
    }

    private void DrawForgetCharacter()
    {
        var open = true;
        ImGui.SetNextWindowSize(new Vector2(380, 0) * ImGuiHelpers.GlobalScale, ImGuiCond.Appearing);
        using var popup = ImRaii.PopupModal("Forget this character?##forget-character", ref open, ImGuiWindowFlags.NoResize);
        if (!popup)
        {
            return;
        }

        var registry = plugin.Store.Characters;
        var character = registry.All.FirstOrDefault(c => c.ContentId == forgetCharacter);
        if (character is null)
        {
            ImGui.CloseCurrentPopup();
            return;
        }

        ImGui.PushTextWrapPos(0);
        ImGui.TextColored(Theme.Text, $"Forget {character.Name}?");
        ImGui.TextColored(Theme.Muted, "It leaves this list, with its account label. Its lottery entries and houses stay saved. Log in with it again to add it back; the label then needs setting again.");
        ImGui.PopTextWrapPos();
        ImGuiHelpers.ScaledDummy(6f);
        ImGui.PushStyleColor(ImGuiCol.Button, Theme.WithAlpha(Theme.Danger, 0.35f));
        if (ImGui.Button("Forget"))
        {
            registry.Remove(character.ContentId);
            plugin.Store.Save();
            forgetCharacter = null;
            ImGui.CloseCurrentPopup();
        }

        ImGui.PopStyleColor();
        ImGui.SameLine();
        if (ImGui.Button("Cancel"))
        {
            forgetCharacter = null;
            ImGui.CloseCurrentPopup();
        }
    }

    private void DrawSchedule()
    {
        var clock = plugin.Store.Clock;
        var scale = ImGuiHelpers.GlobalScale;

        // Use the next real boundary, not the anchor: the anchor's date may fall in a different
        // daylight-saving period for the player and would show a time an hour off.
        var next = clock.StateAt(DateTimeOffset.UtcNow).PhaseEndsAt;
        var local = TimeZoneInfo.ConvertTime(next, TimeZoneInfo.Local);

        Widgets.Eyebrow("Lottery cycle");
        ImGui.TextColored(Theme.Text, "5 days of entries, then 4 days of results");
        var flash = FlashBegin("Phases switch at");
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Text, "Phases switch at");
        ImGui.SameLine(0, 10 * scale);
        ImGui.TextColored(Theme.Faint, "your time");
        var time = local.ToString("h:mm tt", System.Globalization.CultureInfo.CurrentCulture);
        Widgets.SameLineRight(ImGui.CalcTextSize(time).X + (18 * scale));
        ImGui.TextColored(Theme.Text, time);
        RowRule();
        FlashEnd(flash);
        Note("The switch time can move by an hour when your clocks change for daylight saving.");

        ImGuiHelpers.ScaledDummy(4f);
        Widgets.Eyebrow("Schedule window");
        flash = FlashBegin("Cycles shown");
        var cycles = Config.ScheduleCycles;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Text, "Cycles shown");
        ImGui.SameLine(0, 10 * scale);
        ImGui.TextColored(Theme.Faint, "in the schedule window");
        Widgets.SameLineRight((160 + 18) * scale);
        ImGui.SetNextItemWidth(160 * scale);
        if (ImGui.SliderInt("##schedule-cycles", ref cycles, 2, 8))
        {
            Config.ScheduleCycles = cycles;
            plugin.SaveConfiguration();
        }

        RowRule();
        FlashEnd(flash);
    }

    /// <summary>The lottery reference date, under Data &amp; Privacy › Diagnostics (moved from Schedule, 2026-12-16).</summary>
    private void DrawScheduleReference()
    {
        var clock = plugin.Store.Clock;
        Note($"Counted from the entry period that opened {TimeZoneInfo.ConvertTime(clock.Anchor, TimeZoneInfo.Local):d MMM yyyy, h:mm tt}.", Theme.Muted);
        if (clock.Anchor != LotteryClock.DefaultAnchor)
        {
            Widgets.Pill("Corrected from live data", Theme.Results);
        }
    }
}
