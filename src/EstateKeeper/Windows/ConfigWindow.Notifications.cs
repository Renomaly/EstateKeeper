using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Notifications;

namespace EstateKeeper.Windows;

/// <summary>
/// Settings › Notifications: what EstateKeeper tells the player about the lottery and their homes, and how it reaches
/// them (Renomaly approved the Daylight mock-ups, 2026-12-23; the settings are the same as before).
/// </summary>
internal sealed partial class ConfigWindow
{
    private bool DemolitionDay(bool day) => Config.DemolitionWarnings && day;

    // The day chips sit on top of the old on/off switch: turning one on from all-off starts with only that day,
    // and turning the last one off turns demolition warnings off.
    private void SetDemolitionDay(bool on, Action set)
    {
        if (on && !Config.DemolitionWarnings)
        {
            Config.DemolitionWarn30 = Config.DemolitionWarn40 = Config.DemolitionWarn44 = false;
            Config.DemolitionWarnings = true;
        }

        set();
        if (!Config.DemolitionWarn30 && !Config.DemolitionWarn40 && !Config.DemolitionWarn44)
        {
            Config.DemolitionWarnings = false;
        }
    }

    // Same idea for visitors: the two sound chips replace the Visitor alerts switch.
    private void SetVisitorSound(bool on, Action set)
    {
        if (on && !Config.VisitorAlerts)
        {
            Config.VisitorArrivals = Config.VisitorDepartures = false;
            Config.VisitorAlerts = true;
        }

        set();
        if (!Config.VisitorArrivals && !Config.VisitorDepartures)
        {
            Config.VisitorAlerts = false;
        }
    }

    private void DrawAlerts()
    {
        var changed = Tab switch
        {
            0 => DrawLotteryAlerts(),
            1 => DrawHomeAlerts(),
            _ => DrawDelivery(),
        };
        if (changed)
        {
            plugin.SaveConfiguration();
        }

        if (!Config.AlertsReachPlayer)
        {
            ImGuiHelpers.ScaledDummy(4f);
            Widgets.Pill("Alerts are off", Theme.Attention);
            Note("Turn on the pop-up, the chat message or the sound under Delivery to get them.");
        }
    }

    // Each period is one row of chips for when to be told (Renomaly chose this, 2026-12-12). A chip's sentence is its hover.
    private bool DrawLotteryAlerts()
    {
        ChipsAfter(room == Room.Wide ? ["Entries", "Results", "Don't miss", "Watched plots"] : ["Entries", "Results", "Always", "Watched"]);
        var changed = ChipRow("Entries",
        [
            new("When they open", "When a new 5-day entry period opens.", Config.AlertEntryOpens, v => Config.AlertEntryOpens = v, "Open"),
            new("1 day left", "A day's notice to place any remaining entries.", Config.AlertEntryCloseDay, v => Config.AlertEntryCloseDay = v, "1 day"),
            new("1 hour left", "A last call before entries close.", Config.AlertEntryCloseHour, v => Config.AlertEntryCloseHour = v),
        ]);
        changed |= ChipRow("Results",
        [
            new("When they're in", "When results are in. With entries recorded, you get one per entry instead.", Config.AlertResultsOpen, v => Config.AlertResultsOpen = v, "Open"),
            new("1 day left", "A day's notice before the results period ends.", Config.AlertResultsCloseDay, v => Config.AlertResultsCloseDay = v, "1 day"),
            new("1 hour left", "A last call before the results period ends.", Config.AlertResultsCloseHour, v => Config.AlertResultsCloseHour = v),
        ]);
        changed |= ChipRow("Don't miss",
        [
            new("Unclaimed win", "A day and an hour before a won plot is forfeited, while it's still marked as won.", Config.AlertUnclaimedWin, v => Config.AlertUnclaimedWin = v),
            new("Uncollected refund", "A week and a day before a losing entry's refund expires.", Config.AlertUncollectedRefund, v => Config.AlertUncollectedRefund = v),
        ], small: "Always");
        changed |= ChipRow("Watched plots",
        [
            new("Opens", "When a plot on your watchlist starts taking lottery entries.", Config.AlertWatchedOpens, v => Config.AlertWatchedOpens = v),
            new("Gets busier or quieter", "When a watched plot's projected competition falls or rises a lot. Only from recent counts and confident predictions.", Config.AlertWatchedCompetition, v => Config.AlertWatchedCompetition = v, "Busier or quieter"),
            new("Good odds on the last day", "When a watched plot looks unusually favourable on the last day of entries, once counts mean something. Once per lottery.", Config.AlertWatchedFavourable, v => Config.AlertWatchedFavourable = v, "Good last-day odds"),
            new("Better match", "When another open plot fits the same housing goal with clearly better odds. Once per lottery.", Config.AlertBetterMatch, v => Config.AlertBetterMatch = v),
        ], small: "Watched", help: "The plots on your watchlist. At most one alert per plot every 6 hours, and a few per lottery.");

        // Renomaly's mock-up estatekeeper/saved-search-alerts-concept.png, 2026-12-17.
        var presets = plugin.Store.Data.PlotPresets;
        var belled = presets.Count(p => p.Alert);
        changed |= SwitchRow(
            "New plots that match a search",
            "When a plot that matches one of your saved searches comes up for sale on one of your worlds. Only searches with their bell on in Plots › Presets, and only plots that come up after you turn the bell on. Each plot alerts once.",
            Config.SavedSearchAlerts,
            v => Config.SavedSearchAlerts = v,
            note: presets.Count == 0 ? "no saved searches yet" : $"{belled} of {presets.Count} saved {(presets.Count == 1 ? "search has its" : "searches have their")} bell on");
        changed |= SwitchRow(
            "Only what concerns me",
            "Skips entry reminders once all your characters have entered, and results reminders when you have no outstanding entries. Anything you miss while offline is shown when you next log in.",
            Config.OnlyRelevantAlerts,
            v => Config.OnlyRelevantAlerts = v,
            note: "quiet once all your characters have entered");
        if (room == Room.Wide)
        {
            Section("How it reaches you");
            changed |= DrawWays(brief: true);
        }

        return changed;
    }

    private bool DrawHomeAlerts()
    {
        ChipsAfter("No visit for", "Play a sound");
        var changed = ChipRow("No visit for",
        [
            new("30 days", "A first notice that a home hasn't had a visit from your characters for 30 days. Houses can be demolished at 45. Treat these as a backup to the game's own Timers notice.", DemolitionDay(Config.DemolitionWarn30), v => SetDemolitionDay(v, () => Config.DemolitionWarn30 = v)),
            new("40 days", "A reminder at 40 days without a visit. Houses can be demolished at 45.", DemolitionDay(Config.DemolitionWarn40), v => SetDemolitionDay(v, () => Config.DemolitionWarn40 = v)),
            new("44 days", "A last call. Houses can be demolished at 45 days without a visit.", DemolitionDay(Config.DemolitionWarn44), v => SetDemolitionDay(v, () => Config.DemolitionWarn44 = v)),
        ], note: "houses can go at 45 days");
        if (HasGardens)
        {
            changed |= DrawGardenReminders();
        }

        changed |= DrawPriceDropSettings();
        if (Features.VisitorAlerts)
        {
            Section("Visitors");
            changed |= ChipRow("Play a sound",
            [
                new("Someone arrives", "While you're inside one of your homes, play EstateKeeper's doorbell when another player arrives.", Config.VisitorAlerts && Config.VisitorArrivals, v => SetVisitorSound(v, () => Config.VisitorArrivals = v)),
                new("Someone leaves", "While you're inside one of your homes, play a soft chime when another player leaves.", Config.VisitorAlerts && Config.VisitorDepartures, v => SetVisitorSound(v, () => Config.VisitorDepartures = v)),
            ], note: "while you're home");
            changed |= SwitchRow("Name visitors", "Shows who arrived or left in your chat log and on an EstateKeeper card, visible only to you.", Config.VisitorChat, v => Config.VisitorChat = v, note: "only you see it");
        }

        return changed;
    }

    // They're there once EstateKeeper knows of a garden.
    private bool HasGardens => Features.Gardening && plugin.Store.Estates.All.Concat(plugin.Store.Estates.Shared).Any(e => e.Garden is { Any: true });

    /// <summary>When to be told about the gardens (Renomaly approved the mock-up, 2026-12-24).</summary>
    private bool DrawGardenReminders()
    {
        Section("Garden");
        var changed = ChipRow("Water",
        [
            new("2 hours before they wilt", "At least two hours before a crop wilts. It goes on growing while it wilts, but dies about a day later.", Config.GardenBeforeWilting, v => Config.GardenBeforeWilting = v, "2h before wilting"),
            new("When they wilt", "When a crop starts to wilt. It dies about 24 hours later.", Config.GardenWilting, v => Config.GardenWilting = v, "Wilting"),
            new("3 hours before they die", "A last call before a crop can die. Its times are measured by players, so don't wait for the last hour.", Config.GardenBeforeDying, v => Config.GardenBeforeDying = v, "3h before dying"),
        ]);
        changed |= ChipRow("Harvest",
        [
            new("When a crop is ready", "As soon as something can be harvested. Ripe crops keep, so there's no hurry.", Config.GardenHarvest == HarvestReminder.EachCrop, v => Config.GardenHarvest = v ? HarvestReminder.EachCrop : HarvestReminder.Off, "Each crop"),
            new("Wait for the whole patch", "Once everything in a patch is ready, in place of each crop.", Config.GardenHarvest == HarvestReminder.WholePatch, v => Config.GardenHarvest = v ? HarvestReminder.WholePatch : HarvestReminder.Off, "Whole patch"),
        ]);
        changed |= SwitchRow("Empty beds", "Tells you once a day that nothing grows in a bed or a flowerpot.", Config.GardenEmptyBeds, v => Config.GardenEmptyBeds = v, note: "once a day while a bed is empty");
        changed |= SwitchRow("One reminder per garden", "One card for everything there is to water or to harvest in a garden. Turn it off for a card for each crop.", Config.GardenOneReminder, v => Config.GardenOneReminder = v, note: "not one for each bed");
        return changed;
    }

    private bool DrawDelivery()
    {
        var changed = DrawWays(brief: false);
        ChipsAfter("Days", "Let through", "Include");
        changed |= QuietHoursSection();

        // Renomaly approved estatekeeper/login-summary-concept.png, 2026-12-16.
        Section("Login summary");
        changed |= SwitchRow("Summary when I log in", "A few seconds after you log in, one card lists what needs you across all your characters. Alerts you missed while offline are folded into it. It isn't shown again within an hour, so switching characters doesn't repeat it.", Config.LoginSummary, v => Config.LoginSummary = v, note: "one card instead of a pile");
        changed |= ChipRow("Include",
        [
            new("Lottery", "Claims, refunds and results to check, with the lottery phase on top.", Config.LoginSummaryLottery, v => Config.LoginSummaryLottery = v),
            new("Watchlist", "Watched plots that started taking entries, got a lot busier or may have sold since your last summary.", Config.LoginSummaryWatchlist, v => Config.LoginSummaryWatchlist = v),
            new("Homes", HasGardens ? "Homes at risk of demolition, chores that are due, and crops to water or harvest." : "Homes at risk of demolition and chores that are due.", Config.LoginSummaryHomes, v => Config.LoginSummaryHomes = v),
            new("Shopping run", "A shopping run that was interrupted with items still to buy, and items you need that got cheaper on the market board.", Config.LoginSummaryShopping, v => Config.LoginSummaryShopping = v),
        ]);
        changed |= SwitchRow("Show when all caught up", "Shows a one-line card with the lottery phase even when nothing needs you. It closes by itself.", Config.LoginSummaryWhenCaughtUp, v => Config.LoginSummaryWhenCaughtUp = v, note: "a one-line card");
        return changed;
    }

    /// <summary>The ways an alert reaches the player.</summary>
    /// <param name="brief">Whether they stand under the lottery's alerts: quiet hours are then one row that leads to Delivery.</param>
    private bool DrawWays(bool brief)
    {
        // The last one is there once the player has dragged them somewhere.
        string[] corners = ["Bottom right", "Top right", "Bottom left", "Top left", .. Config.AlertSpot is null ? Array.Empty<string>() : ["Where you put them"]];
        var corner = Config.AlertSpot is null ? Math.Clamp((int)Config.AlertCorner, 0, corners.Length - 1) : corners.Length - 1;
        var moved = false;
        const string move = "Move them";
        var gap = 14 * ImGuiHelpers.GlobalScale;
        var changed = SwitchRow(
            "Pop-up",
            "An EstateKeeper card on the screen. Drag one by any empty part of it, and they all show up there from then on. Pick a corner to put them back.",
            Config.AlertsAsToast,
            v => Config.AlertsAsToast = v,
            note: !brief ? "drag a card to move them" : Config.AlertSpot is null ? $"a card in the {corners[corner].ToLowerInvariant()} corner" : "a card where you put it",
            extra: brief || !Config.AlertsAsToast ? null : (Widgets.LinkWidth(move) + gap + Widgets.PlainComboWidth(corners[corner]), () =>
            {
                var at = ImGui.GetCursorScreenPos();
                ImGui.SetCursorPosY(ImGui.GetCursorPosY() + ImGui.GetStyle().FramePadding.Y);
                if (Widgets.LinkText(move, "Shows a card to drag where you like."))
                {
                    plugin.Toasts.AddToMove();
                }

                ImGui.SetCursorScreenPos(at + new Vector2(Widgets.LinkWidth(move) + gap, 0));
                using var list = Widgets.PlainCombo("##alert-corner", corners[corner]);
                if (list && PickFrom(corners, ref corner))
                {
                    (Config.AlertCorner, Config.AlertSpot) = ((AlertCorner)corner, null);
                    moved = true;
                }
            }));
        changed |= moved;
        changed |= SwitchRow("Chat message", "Printed in your chat log, visible only to you.", Config.AlertsInChat, v => Config.AlertsInChat = v, note: "only you see it");
        const string hear = "Hear them";
        changed |= SwitchRow(
            "Sound",
            "Plays EstateKeeper's own sound for each kind of alert: opportunities, deadlines, homes at risk and everything else. You'll hear it even with the game muted.",
            Config.AlertsWithSound,
            v => Config.AlertsWithSound = v,
            note: "a different one for each kind",
            extra: (Widgets.LinkWidth(hear), () => HearSounds(hear)));
        if (brief)
        {
            var culture = CultureInfo.CurrentCulture;
            LeadRow(
                "Quiet hours",
                QuietHelp,
                Config.QuietHours ? DaysText(Config.QuietDays) : "no sounds or pop-ups while you sleep",
                Config.QuietHours ? $"{QuietHours.Clock(Config.QuietStart, culture)} to {QuietHours.Clock(Config.QuietEnd, culture)}" : "Off",
                () => Open(Page.Notifications, 2, "Quiet hours"));
        }

        return changed;
    }

    /// <summary>A link to a small list that plays each of EstateKeeper's sounds.</summary>
    private static void HearSounds(string words)
    {
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + ImGui.GetStyle().FramePadding.Y);
        if (Widgets.LinkText(words))
        {
            ImGui.OpenPopup("##sounds");
        }

        using var menu = Widgets.Popup("##sounds");
        if (!menu)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        (AlertSound Sound, string Name)[] sounds =
        [
            (AlertSound.Opportunity, "An opportunity"),
            (AlertSound.Deadline, "A deadline"),
            (AlertSound.HomeAtRisk, "A home at risk"),
            (AlertSound.Other, "Everything else"),
            (AlertSound.Visitor, "A visitor"),
        ];
        foreach (var (sound, name) in sounds.Where(s => s.Sound != AlertSound.Visitor || Features.VisitorAlerts))
        {
            var at = ImGui.GetCursorScreenPos();
            if (ImGui.Selectable($"##{sound}", false, ImGuiSelectableFlags.DontClosePopups, new Vector2(150 * scale, 0)))
            {
                AlertSounds.Play(sound);
            }

            var draw = ImGui.GetWindowDrawList();
            Widgets.DrawIcon(FontAwesomeIcon.Play, at + new Vector2(7 * scale, ImGui.GetTextLineHeight() / 2), 10 * scale, ImGui.GetColorU32(Theme.Text));
            draw.AddText(at + new Vector2(22 * scale, 0), ImGui.GetColorU32(Theme.Text), name);
        }
    }

    private const string QuietHelp = "During these hours EstateKeeper's alerts make no sound and don't pop up. They still print in your chat log, and the pop-ups are listed on one card when quiet hours end. Times can run past midnight; the same start and end time is a whole day.";

    private static readonly QuietDays[] Week = [QuietDays.Monday, QuietDays.Tuesday, QuietDays.Wednesday, QuietDays.Thursday, QuietDays.Friday, QuietDays.Saturday, QuietDays.Sunday];

    private static string DaysText(QuietDays days) => Week.Count(day => days.HasFlag(day)) switch
    {
        7 => "every day",
        0 => "on no day",
        1 => "one day a week",
        var count => $"{count} days a week",
    };

    /// <summary>
    /// Quiet hours (Renomaly approved estatekeeper/quiet-hours-concept.png, 2026-12-18): the times and the switch, then
    /// the days, the alerts let through and the catch-up card, with an orange line while it's quiet.
    /// </summary>
    private bool QuietHoursSection()
    {
        Section("Quiet hours");
        var changed = QuietHoursRow();
        changed |= ChipRow("Days",
        [
            .. Week.Select(day => new RowChip(
                day.ToString()[..3],
                $"Quiet hours that start on a {day} are on. A night that runs past midnight counts as the day it starts.",
                Config.QuietDays.HasFlag(day),
                v => Config.QuietDays = v ? Config.QuietDays | day : Config.QuietDays & ~day)),
        ], ticks: false);
        changed |= ChipRow("Let through",
        [
            new("Home at risk", "Warnings that one of your homes hasn't had a visit for 30, 40 or 44 days still sound and pop up during quiet hours.", Config.QuietLetThrough.HasFlag(QuietPass.HomeAtRisk), v => SetLetThrough(QuietPass.HomeAtRisk, v)),
            new("Last hour to enter", "The \"entries close in 1 hour\" alert still sounds and pops up during quiet hours.", Config.QuietLetThrough.HasFlag(QuietPass.LastHourToEnter), v => SetLetThrough(QuietPass.LastHourToEnter, v)),
            new("Visitors", "The doorbell and chime for people arriving at or leaving your home still play during quiet hours.", Config.QuietLetThrough.HasFlag(QuietPass.Visitors), v => SetLetThrough(QuietPass.Visitors, v)),
        ], note: "still sound and pop up");
        changed |= SwitchRow("Catch-up card when it ends", "When quiet hours end, one EstateKeeper card lists the pop-ups that were held back, instead of showing each one. Visitors aren't listed.", Config.QuietCatchUp, v => Config.QuietCatchUp = v, note: "one card, not a pile");
        Note("Chat messages still print, quietly. The login summary isn't affected.");

        var now = DateTimeOffset.UtcNow;
        var culture = CultureInfo.CurrentCulture;
        if (plugin.Quiet.QuietUntil(now) is { } until)
        {
            ImGuiHelpers.ScaledDummy(2f);
            Widgets.Icon(FontAwesomeIcon.Moon, Theme.Pending);

            ImGui.SameLine(0, 6 * ImGuiHelpers.GlobalScale);
            var allDay = Config.QuietStart == Config.QuietEnd;
            ImGui.TextColored(Theme.Pending, allDay ? $"Quiet all day, until {until.ToString("t", culture)}{(until.Date > DateTime.Now.Date ? " tomorrow" : string.Empty)}" : $"Quiet now, until {until.ToString("t", culture)}");
            if (allDay && ImGui.IsItemHovered())
            {
                Widgets.Tooltip("The start and end times are the same, so quiet hours last a whole day. Change one of the times for a shorter window.");
            }

            SameLineIfFits(Widgets.LinkWidth("Not tonight"), 10);
            if (Widgets.LinkText("Not tonight"))
            {
                plugin.Quiet.SkipTonight(now);
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Alerts sound and pop up again now. Quiet hours start again at the usual time.");
            }
        }
        else if (Config.QuietHours && Config.QuietSkippedUntil is { } skipped && now < skipped)
        {
            ImGuiHelpers.ScaledDummy(2f);
            ImGui.TextColored(Theme.Muted, $"Off tonight, until {skipped.ToLocalTime().ToString("t", culture)}.");
            SameLineIfFits(Widgets.LinkWidth("Undo"), 10);
            if (Widgets.LinkText("Undo"))
            {
                plugin.Quiet.Unskip();
            }
        }

        return changed;
    }

    /// <summary>Continues on the same line when an item this wide still fits, else starts a new line.</summary>
    private static void SameLineIfFits(float width, float gap)
    {
        ImGui.SameLine(0, gap * ImGuiHelpers.GlobalScale);
        if (ImGui.GetContentRegionAvail().X < width)
        {
            ImGui.NewLine();
        }
    }

    private void SetLetThrough(QuietPass pass, bool on) => Config.QuietLetThrough = on ? Config.QuietLetThrough | pass : Config.QuietLetThrough & ~pass;

    /// <summary>The from and to times and the switch of quiet hours.</summary>
    private bool QuietHoursRow()
    {
        var culture = CultureInfo.CurrentCulture;
        var changed = false;
        var (start, end) = (Config.QuietStart, Config.QuietEnd);
        var gap = 8 * ImGuiHelpers.GlobalScale;
        var width = Widgets.PlainComboWidth(QuietHours.Clock(start, culture)) + Widgets.PlainComboWidth(QuietHours.Clock(end, culture)) + ImGui.CalcTextSize("to").X + (2 * gap);
        var switched = SwitchRow(
            "No sounds or pop-ups",
            QuietHelp,
            Config.QuietHours,
            v =>
            {
                Config.QuietHours = v;
                Config.QuietSkippedUntil = null;
            },
            extra: (width, () =>
            {
                if (TimeList("##quiet-start", ref start, "When quiet hours start."))
                {
                    Config.QuietStart = start;
                    changed = true;
                }

                ImGui.SameLine(0, gap);
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(Theme.Muted, "to");
                ImGui.SameLine(0, gap);
                if (TimeList("##quiet-end", ref end, "When quiet hours end."))
                {
                    Config.QuietEnd = end;
                    changed = true;
                }
            }));
        return switched || changed;
    }

    /// <summary>A time of day in half-hour steps, written the way the player's clock writes it.</summary>
    private static bool TimeList(string id, ref int minute, string tip)
    {
        var culture = CultureInfo.CurrentCulture;
        using var list = Widgets.PlainCombo(id, QuietHours.Clock(minute, culture));
        if (!list)
        {
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(tip);
            }

            return false;
        }

        var changed = false;
        for (var m = 0; m < QuietHours.Day; m += 30)
        {
            var selected = m == minute;
            if (ImGui.Selectable(QuietHours.Clock(m, culture), selected))
            {
                minute = m;
                changed = true;
            }

            if (selected && ImGui.IsWindowAppearing())
            {
                ImGui.SetItemDefaultFocus();
            }
        }

        return changed;
    }
}
