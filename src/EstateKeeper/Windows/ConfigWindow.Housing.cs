using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>Settings › Housing: the worlds and the characters EstateKeeper follows, the lottery's schedule, and automatic gardening.</summary>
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
            case GardenTab when TendsGardens: DrawAutomaticGardening(); break;
            default: DrawSchedule(); break;
        }
    }

    private const int GardenTab = 3;

    private bool TendsGardens => plugin.Gardener.Possible && HasGardens;

    /// <summary>What EstateKeeper may do in the garden, and when (Renomaly approved the mock-up, 2026-12-24).</summary>
    private void DrawAutomaticGardening()
    {
        var on = Config.AutomaticGardening;
        var changed = SwitchRow("Automatic gardening", "Tend the garden walks to your beds and does the work. Square Enix doesn't allow automation and can suspend an account for it.", on, v => Config.AutomaticGardening = v, note: on ? "does the work when you're in the yard" : "off: EstateKeeper only keeps track and reminds you");
        if (on)
        {
            changed |= SwitchRow("Water", "Waters the whole patch when a crop in it needs water. Crops with more than 24 hours left are skipped.", Config.GardeningWaters, v => Config.GardeningWaters = v, note: "the whole patch, except crops with over 24 hours left");
            changed |= SwitchRow("Harvest", "Harvests every crop that's ready, while your bags have room.", Config.GardeningHarvests, v => Config.GardeningHarvests = v, note: "every crop that's ready");
            changed |= SwitchRow("Plant", "Plants beds that are free, with seeds and soil from your bags. Choose the crop on a home's Garden page. It never removes a crop.", Config.GardeningPlants, v => Config.GardeningPlants = v, note: "free beds, with the crop you chose");
            var meal = plugin.Crops.Name(Core.Gardening.TendPlan.Fertilizer);
            changed |= SwitchRow("Fertilise", $"Uses up {meal}: each one takes about 1% off the time that's left, once an hour.", Config.GardeningFertilizes, v => Config.GardeningFertilizes = v, note: $"with {meal} from your bags, once an hour");
            changed |= PickRow("Start", "It never starts at anyone else's home. Move your character to take over at any time.", ["When I press Tend the garden", "As soon as I'm in the yard"], (int)Config.GardeningStarts, v => Config.GardeningStarts = (Core.Gardening.TendStart)v, note: Config.GardeningStarts == Core.Gardening.TendStart.InYard && !plugin.Gardener.Agreed ? "once you've pressed Tend the garden a first time" : null);
        }

        if (changed)
        {
            plugin.SaveConfiguration();
        }
    }

    private void DrawWorlds()
    {
        var worlds = plugin.Worlds;
        Section("Watching", first: true);
        if (Config.WatchedWorlds.Count == 0)
        {
            Note("No worlds yet. Pick one below.");
        }

        string? remove = null;
        foreach (var world in Config.WatchedWorlds)
        {
            BeginRow(world, null, worlds.DataCenterOf(world), new Vector2(ImGui.GetFrameHeight()));
            using (ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero).Push(ImGuiCol.Text, Theme.Muted))
            {
                if (Widgets.IconButton($"##remove-{world}", FontAwesomeIcon.Times))
                {
                    remove = world;
                }
            }

            Tip($"Stop watching {world}");
            EndRow();
        }

        if (remove is not null)
        {
            Config.WatchedWorlds.Remove(remove);
            plugin.SaveConfiguration();
        }

        // These ask, they don't alert, so they aren't under Notifications (Renomaly, 2026-12-16).
        Section("Plots you watch");
        var changed = SwitchRow("Offer to watch plots from placards", "When you open a For Sale placard, offer to add the plot to your watchlist.", Config.AskToWatchPlacards, v => Config.AskToWatchPlacards = v, note: "when you open a For Sale placard");
        changed |= SwitchRow("Offer to attach screenshots", "When you take a screenshot with the game's screenshot key within 15 minutes of opening a watched plot's placard, an EstateKeeper card shows the picture and offers to attach it to that plot.", Config.OfferPlotPhotos, v => Config.OfferPlotPhotos = v, note: "within 15 minutes of a watched placard");
        if (changed)
        {
            plugin.SaveConfiguration();
        }

        Section("Add a world");
        ImGuiHelpers.ScaledDummy(1f);
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X);
        Widgets.SearchField("##world-filter", "Search worlds or data centres", ref worldFilter, 32);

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
            Widgets.UnderlineTabs("world-region", labels, ref worldRegion, counts, between: room == Room.Wide ? 21 : 16);
        }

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
            Note(filter.Length > 0 ? "No world or data centre matches." : "No worlds in this region.");
            return;
        }

        // A column for each data centre. They share the width, as many side by side as fit (Renomaly, 2026-12-16).
        var fonts = plugin.Fonts;
        var gap = 28 * scale;
        var avail = ImGui.GetContentRegionAvail().X;
        var columns = Math.Clamp((int)((avail + gap) / ((132 * scale) + gap)), 1, Math.Min(4, centres.Count));
        var width = (avail - (gap * (columns - 1))) / columns;
        var tall = ImGui.GetFrameHeight() - (2 * scale);
        var draw = ImGui.GetWindowDrawList();
        string? add = null;
        var origin = ImGui.GetCursorScreenPos();
        var top = origin.Y;
        var tallest = 0f;
        for (var i = 0; i < centres.Count; i++)
        {
            var column = i % columns;
            if (column == 0 && i > 0)
            {
                top += tallest + (12 * scale);
                tallest = 0;
            }

            var at = new Vector2(origin.X + (column * (width + gap)), top);
            new Lettering(draw, at).Write(fonts.NoteStrong, 0, 0, 24, Theme.Pale, centres[i].Key);
            at.Y += 24 * scale;
            foreach (var world in centres[i])
            {
                Widgets.Rule(at, width);
                var watching = Config.WatchedWorlds.Contains(world.Name, StringComparer.OrdinalIgnoreCase);
                ImGui.SetCursorScreenPos(at);
                if (ImGui.InvisibleButton($"##add-{world.Name}", new Vector2(width, tall)) && !watching)
                {
                    add = world.Name;
                }

                var hovered = ImGui.IsItemHovered();
                if (hovered && !watching)
                {
                    draw.AddRectFilled(at - new Vector2(6 * scale, 0), at + new Vector2(width + (6 * scale), tall), ImGui.GetColorU32(Theme.Surface), 6 * scale);
                    ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                }

                Tip(watching ? "You're watching this world. Remove it from the list above." : $"Watch {world.Name}");
                var pen = new Lettering(draw, at);
                pen.Write(fonts.Body, 0, 0, tall / scale, watching ? Theme.Muted : Theme.Text, pen.Fit(fonts.Body, world.Name, (width / scale) - 24));
                pen.Icon(watching ? FontAwesomeIcon.Check : FontAwesomeIcon.Plus, (width / scale) - 7, tall / scale / 2, 11, watching ? Theme.Good : hovered ? Theme.Text : Theme.Muted);
                Widgets.Outline(at, at + new Vector2(width, tall), 6 * scale);
                at.Y += tall;
            }

            tallest = Math.Max(tallest, at.Y - top);
        }

        ImGui.SetCursorScreenPos(new Vector2(origin.X, top + tallest));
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
        Note("Give characters on the same service account the same label, such as \"Main\", so EstateKeeper can spot housing eligibility conflicts.");
        FlashEnd(flash);
        Widgets.LinkText("Why a label?", "The game doesn't share which characters are on one account. EstateKeeper uses the label to warn when one account would try for more than one private house on the same world. Free Company houses are counted separately. To move a house you already own, name it as the old house in a goal, on House Hunt's Plan page.");
        ImGuiHelpers.ScaledDummy(3f);

        var characters = registry.All;
        if (characters.Count == 0)
        {
            Note("No characters yet. Log in with each one once.");
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var frame = ImGui.GetFrameHeight();
        var field = 130 * scale;
        var tall = Math.Max(48 * scale, frame + (16 * scale));
        foreach (var character in characters)
        {
            var id = character.ContentId;
            var top = ImGui.GetCursorScreenPos();
            var width = ImGui.GetContentRegionAvail().X;
            Widgets.Rule(top, width);
            ImGui.SetCursorScreenPos(top + new Vector2(0, (tall - (frame * 1.25f)) / 2));
            Widgets.Avatar(character.Name, Theme.Plain);
            var name = (ImGui.GetItemRectSize().X / scale) + 12;
            var start = width - field - frame - (8 * scale);
            var pen = new Lettering(ImGui.GetWindowDrawList(), top);
            var middle = tall / scale / 2;
            pen.Write(fonts.Strong, name, middle - 20, 21, Theme.Text, pen.Fit(fonts.Strong, character.Name, (start / scale) - name - 12));
            pen.Write(fonts.Note, name, middle + 1, 18, Theme.Muted, character.HomeWorldName);

            ImGui.SetCursorScreenPos(top + new Vector2(start, (tall - FieldTall) / 2));
            var tag = character.AccountTag ?? string.Empty;
            ImGui.SetNextItemWidth(field);
            using (Field())
            {
                if (ImGui.InputTextWithHint($"##tag-{id}", "Account label", ref tag, 32))
                {
                    registry.SetAccountTag(id, tag);
                }
            }

            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                plugin.Store.Save();
            }

            NextInRow(8, FieldTall, frame);
            using (ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero).Push(ImGuiCol.Text, Theme.Muted))
            {
                if (Widgets.IconButton($"##forget-{id}", FontAwesomeIcon.TrashAlt))
                {
                    // Forgetting asks first (Renomaly approved, 2026-12-16).
                    forgetCharacter = id;
                    Question.Open("Forget this character?##forget-character");
                }
            }

            Tip("Forget this character");
            ImGui.SetCursorScreenPos(top + new Vector2(0, tall));
        }

        DrawForgetCharacter();
    }

    private void DrawForgetCharacter()
    {
        var open = true;
        using var question = Question.Ask("Forget this character?##forget-character", "Forget this character?", 400, ref open);
        if (!question)
        {
            return;
        }

        var registry = plugin.Store.Characters;
        var character = registry.All.FirstOrDefault(c => c.ContentId == forgetCharacter);
        if (character is null)
        {
            Question.Close();
            return;
        }

        Question.Tell($"{character.Name} leaves this list, with its account label. Its lottery entries and houses stay saved.");
        Question.Explain("Log in with it again to add it back. The label then needs setting again.");
        if (Question.Answers(("Cancel", Answer.Plain), ("Forget", Answer.Stop)) is not { } answer)
        {
            return;
        }

        if (answer == 1)
        {
            registry.Remove(character.ContentId);
            plugin.Store.Save();
        }

        forgetCharacter = null;
        Question.Close();
    }

    private void DrawSchedule()
    {
        // Use the next real boundary, not the anchor: the anchor's date may fall in a different daylight-saving period for
        // the player and would show a time an hour off.
        var next = plugin.Store.Clock.StateAt(DateTimeOffset.UtcNow).PhaseEndsAt;
        var time = TimeZoneInfo.ConvertTime(next, TimeZoneInfo.Local).ToString("t", System.Globalization.CultureInfo.CurrentCulture);
        Section("Lottery cycle", first: true);
        ValueRow("Each cycle", "5 days of entries, then 4 days of results");
        BeginRow("Phases switch at", null, "your time", ImGui.CalcTextSize(time));
        ImGui.TextColored(Theme.Text, time);
        EndRow();
        Note("The switch time can move by an hour when your clocks change for daylight saving.");

        Section("All dates");
        var scale = ImGuiHelpers.GlobalScale;
        var slider = 160 * scale;
        var cycles = Config.ScheduleCycles;
        BeginRow("Cycles shown", "How many lottery cycles All dates lists.", "under House Hunt, This cycle", new Vector2(slider + (30 * scale), ImGui.GetFrameHeight()));
        ImGui.SetNextItemWidth(slider);
        if (Widgets.Slider("##schedule-cycles", ref cycles, 2, 8))
        {
            Config.ScheduleCycles = cycles;
            plugin.SaveConfiguration();
        }

        var amount = cycles.ToString(System.Globalization.CultureInfo.CurrentCulture);
        NextInRow(12, ImGui.GetFrameHeight(), ImGui.GetTextLineHeight());
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (18 * scale) - ImGui.CalcTextSize(amount).X);
        ImGui.TextColored(Theme.Text, amount);
        EndRow();
    }

    /// <summary>The lottery reference date, under Data and privacy › Diagnostics (moved from Schedule, 2026-12-16).</summary>
    private void DrawScheduleReference()
    {
        var clock = plugin.Store.Clock;
        Note($"Counted from the entry period that opened {TimeZoneInfo.ConvertTime(clock.Anchor, TimeZoneInfo.Local):d MMM yyyy, h:mm tt}.");
        if (clock.Anchor != LotteryClock.DefaultAnchor)
        {
            Widgets.Pill("Corrected from live data", Theme.Muted);
        }
    }
}
