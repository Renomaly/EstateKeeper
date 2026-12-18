using System.Globalization;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Notifications;

namespace EstateKeeper.Windows;

/// <summary>Settings › Notifications: Lottery, Estates and Delivery (renamed 2026-12-16; settings unchanged).</summary>
internal sealed partial class ConfigWindow
{
    private bool CornerCombo()
    {
        string[] corners = ["Bottom right", "Top right", "Bottom left", "Top left"];
        var corner = (int)Config.AlertCorner;
        var changed = false;
        ImGui.SetNextItemWidth(130 * ImGuiHelpers.GlobalScale);
        using var combo = ImRaii.Combo("##alert-corner", corners[Math.Clamp(corner, 0, corners.Length - 1)]);
        if (ImGui.IsItemHovered() && !combo)
        {
            Widgets.Tooltip("Which corner of the screen pop-ups appear in.");
        }

        if (combo)
        {
            for (var i = 0; i < corners.Length; i++)
            {
                if (ImGui.Selectable(corners[i], i == corner))
                {
                    Config.AlertCorner = (AlertCorner)i;
                    changed = true;
                }
            }
        }

        return changed;
    }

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
        var changed = false;

        if (Tab == 0)
        {
            // Timeline chips (Renomaly chose this layout, 2026-12-12): each phase is one line of tick-chips for
            // when to be reminded; each chip's sentence is its hover.
            Widgets.Eyebrow("Remind me");
            changed |= ChipLine("Entries",
            [
                ("Open", "When a new 5-day entry period opens.", Config.AlertEntryOpens, v => Config.AlertEntryOpens = v),
                ("24h before close", "A day's notice to place any remaining entries.", Config.AlertEntryCloseDay, v => Config.AlertEntryCloseDay = v),
                ("1h before close", "A last call before entries close.", Config.AlertEntryCloseHour, v => Config.AlertEntryCloseHour = v),
            ]);
            changed |= ChipLine("Results",
            [
                ("Open", "When results are in. With entries recorded, you get one per entry instead.", Config.AlertResultsOpen, v => Config.AlertResultsOpen = v),
                ("24h before close", "A day's notice before the results period ends.", Config.AlertResultsCloseDay, v => Config.AlertResultsCloseDay = v),
                ("1h before close", "A last call before the results period ends.", Config.AlertResultsCloseHour, v => Config.AlertResultsCloseHour = v),
            ]);
            changed |= ChipLine("Don't miss",
            [
                ("Unclaimed win", "A day and an hour before a won plot is forfeited, while it's still marked as won.", Config.AlertUnclaimedWin, v => Config.AlertUnclaimedWin = v),
                ("Uncollected refund", "A week and a day before a losing entry's refund expires.", Config.AlertUncollectedRefund, v => Config.AlertUncollectedRefund = v),
            ], note: "wins and refunds");

            ImGuiHelpers.ScaledDummy(4f);
            Widgets.Eyebrow("Watchlist");
            changed |= ChipLine("Alert me when",
            [
                ("Plot opens", "When a plot on your watchlist starts taking lottery entries.", Config.AlertWatchedOpens, v => Config.AlertWatchedOpens = v),
                ("Competition changes", "When a watched plot's projected competition falls or rises a lot. Only from recent counts and confident predictions.", Config.AlertWatchedCompetition, v => Config.AlertWatchedCompetition = v),
                ("Favourable on the last day", "When a watched plot looks unusually favourable on the last day of entries, once counts mean something. Once per lottery.", Config.AlertWatchedFavourable, v => Config.AlertWatchedFavourable = v),
                ("Better match", "When another open plot fits the same housing goal with clearly better odds. Once per lottery.", Config.AlertBetterMatch, v => Config.AlertBetterMatch = v),
            ], note: "on your watched plots");
            Note("At most one watchlist alert per plot every 6 hours, and a few per lottery.");

            // Saved search alerts (Renomaly's mock-up estatekeeper/saved-search-alerts-concept.png, 2026-12-17).
            ImGuiHelpers.ScaledDummy(4f);
            Widgets.Eyebrow("Saved searches");
            var presets = plugin.Store.Data.PlotPresets;
            var belled = presets.Count(p => p.Alert);
            var searchNote = presets.Count == 0 ? "no saved searches yet"
                : $"{belled} of {presets.Count} {(presets.Count == 1 ? "search has its" : "searches have their")} bell on";
            changed |= CompactSetting("New plots matching a search", "When a plot that matches one of your saved searches comes up for sale on one of your worlds. Only searches with their bell on in Plots › Presets, and only plots that come up after you turn the bell on. Each plot alerts once.", Config.SavedSearchAlerts, v => Config.SavedSearchAlerts = v, note: searchNote);
            Note("Turn a search's bell on or off in Plots › Presets.");

            ImGuiHelpers.ScaledDummy(4f);
            Widgets.Eyebrow("Options");
            changed |= CompactSetting("Only when it's relevant to me", "Skips entry reminders once all your characters have entered, and results reminders when you have no outstanding entries. Anything you miss while offline is shown when you next log in.", Config.OnlyRelevantAlerts, v => Config.OnlyRelevantAlerts = v);
            Note("Placard and screenshot prompts are in Housing › Worlds.");
        }

        if (Tab == 1)
        {
            // Same chip style as Lottery (Renomaly approved the mock-up, 2026-12-12).
            Widgets.Eyebrow("Your homes");
            changed |= ChipLine("No visit for",
            [
                ("30 days", "A first notice that a home hasn't had a visit from your characters for 30 days. Houses can be demolished at 45. Treat these as a backup to the game's own Timers notice.", DemolitionDay(Config.DemolitionWarn30), v => SetDemolitionDay(v, () => Config.DemolitionWarn30 = v)),
                ("40 days", "A reminder at 40 days without a visit. Houses can be demolished at 45.", DemolitionDay(Config.DemolitionWarn40), v => SetDemolitionDay(v, () => Config.DemolitionWarn40 = v)),
                ("44 days", "A last call. Houses can be demolished at 45 days without a visit.", DemolitionDay(Config.DemolitionWarn44), v => SetDemolitionDay(v, () => Config.DemolitionWarn44 = v)),
            ], note: "houses can go at 45 days");

            ImGuiHelpers.ScaledDummy(4f);
            changed |= DrawPriceDropSettings();

            if (Features.VisitorAlerts)
            {
                ImGuiHelpers.ScaledDummy(4f);
                Widgets.Eyebrow("Visitors");
                changed |= ChipLine("Play a sound",
                [
                    ("Someone arrives", "While you're inside one of your homes, play EstateKeeper's doorbell when another player arrives.", Config.VisitorAlerts && Config.VisitorArrivals, v => SetVisitorSound(v, () => Config.VisitorArrivals = v)),
                    ("Someone leaves", "While you're inside one of your homes, play a soft chime when another player leaves.", Config.VisitorAlerts && Config.VisitorDepartures, v => SetVisitorSound(v, () => Config.VisitorDepartures = v)),
                ], note: "while you're home");
                changed |= CompactSetting("Name visitors", "Shows who arrived or left in your chat log and on an EstateKeeper card, visible only to you.", Config.VisitorChat, v => Config.VisitorChat = v, note: "only you see it");
            }
        }

        if (Tab == 2)
        {
            Widgets.Eyebrow("Notification method");
            var cornerChanged = false;
            changed |= CompactSetting("Chat message", "Printed in your chat log, visible only to you.", Config.AlertsInChat, v => Config.AlertsInChat = v, note: "only you see it");
            changed |= CompactSetting("Pop-up notification", "An EstateKeeper card in a corner of the screen. Click it to open what it's about.", Config.AlertsAsToast, v => Config.AlertsAsToast = v, Config.AlertsAsToast ? () => cornerChanged = CornerCombo() : null);
            changed |= cornerChanged;
            changed |= CompactSetting("Sound notification", "Plays EstateKeeper's own sound for each kind of alert: opportunities, deadlines, homes at risk and everything else. You'll hear it even with the game muted.", Config.AlertsWithSound, v => Config.AlertsWithSound = v, note: "plays even with the game muted");
            changed |= QuietHoursSection();

            // Login summary (Renomaly approved estatekeeper/login-summary-concept.png, 2026-12-16).
            ImGuiHelpers.ScaledDummy(4f);
            Widgets.Eyebrow("Login summary");
            changed |= CompactSetting("Summary when I log in", "A few seconds after you log in, one card lists what needs you across all your characters. Alerts you missed while offline are folded into it. It isn't shown again within an hour, so switching characters doesn't repeat it.", Config.LoginSummary, v => Config.LoginSummary = v, note: "one card instead of a pile");
            changed |= ChipLine("Include",
            [
                ("Lottery", "Claims, refunds and results to check, with the lottery phase on top.", Config.LoginSummaryLottery, v => Config.LoginSummaryLottery = v),
                ("Watchlist", "Watched plots that started taking entries, got a lot busier or may have sold since your last summary.", Config.LoginSummaryWatchlist, v => Config.LoginSummaryWatchlist = v),
                ("Homes", "Homes at risk of demolition and chores that are due.", Config.LoginSummaryHomes, v => Config.LoginSummaryHomes = v),
                ("Shopping run", "A shopping run that was interrupted with items still to buy, and items you need that got cheaper on the market board.", Config.LoginSummaryShopping, v => Config.LoginSummaryShopping = v),
            ]);
            changed |= CompactSetting("Show when all caught up", "Shows a one-line card with the lottery phase even when nothing needs you. It closes by itself.", Config.LoginSummaryWhenCaughtUp, v => Config.LoginSummaryWhenCaughtUp = v, note: "a one-line card");
        }

        if (changed)
        {
            plugin.SaveConfiguration();
        }

        if (!Config.AlertsReachPlayer)
        {
            ImGuiHelpers.ScaledDummy(6f);
            Widgets.Pill("Alerts are off", Theme.Results);
        }
    }
    /// <summary>
    /// Quiet hours (Renomaly approved estatekeeper/quiet-hours-concept.png, 2026-12-18): times and switch on one row, then
    /// days, the alerts let through and the catch-up card, with an amber line while it's quiet.
    /// </summary>
    private bool QuietHoursSection()
    {
        var changed = false;
        ImGuiHelpers.ScaledDummy(4f);
        Widgets.Eyebrow("Quiet hours");
        changed |= QuietHoursRow();

        QuietDays[] week = [QuietDays.Monday, QuietDays.Tuesday, QuietDays.Wednesday, QuietDays.Thursday, QuietDays.Friday, QuietDays.Saturday, QuietDays.Sunday];
        changed |= ChipLine("Days",
        [
            .. week.Select(day => (
                day.ToString()[..3],
                $"Quiet hours that start on a {day} are on. A night that runs past midnight counts as the day it starts.",
                Config.QuietDays.HasFlag(day),
                (Action<bool>)(v => Config.QuietDays = v ? Config.QuietDays | day : Config.QuietDays & ~day))),
        ], note: "your computer's time");

        changed |= ChipLine("Let through",
        [
            ("Home at risk", "Warnings that one of your homes hasn't had a visit for 30, 40 or 44 days still sound and pop up during quiet hours.", Config.QuietLetThrough.HasFlag(QuietPass.HomeAtRisk), v => SetLetThrough(QuietPass.HomeAtRisk, v)),
            ("Last hour to enter", "The \"entries close in 1 hour\" alert still sounds and pops up during quiet hours.", Config.QuietLetThrough.HasFlag(QuietPass.LastHourToEnter), v => SetLetThrough(QuietPass.LastHourToEnter, v)),
            ("Visitors", "The doorbell and chime for people arriving at or leaving your home still play during quiet hours.", Config.QuietLetThrough.HasFlag(QuietPass.Visitors), v => SetLetThrough(QuietPass.Visitors, v)),
        ], note: "still sound and pop up");

        changed |= CompactSetting("Catch-up card when it ends", "When quiet hours end, one EstateKeeper card lists the pop-ups that were held back, instead of showing each one. Visitors aren't listed.", Config.QuietCatchUp, v => Config.QuietCatchUp = v, note: "one card, not a pile");
        Widgets.WrappedText(Theme.Faint, "Chat messages still print, quietly. The login summary isn't affected.");

        var now = DateTimeOffset.UtcNow;
        var culture = CultureInfo.CurrentCulture;
        if (plugin.Quiet.QuietUntil(now) is { } until)
        {
            ImGuiHelpers.ScaledDummy(2f);
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                ImGui.TextColored(Theme.Caution, FontAwesomeIcon.Moon.ToIconString());
            }

            ImGui.SameLine(0, 6 * ImGuiHelpers.GlobalScale);
            var allDay = Config.QuietStart == Config.QuietEnd;
            ImGui.TextColored(Theme.Caution, allDay ? $"Quiet all day, until {until.ToString("t", culture)}{(until.Date > DateTime.Now.Date ? " tomorrow" : string.Empty)}" : $"Quiet now, until {until.ToString("t", culture)}");
            if (allDay && ImGui.IsItemHovered())
            {
                Widgets.Tooltip("The start and end times are the same, so quiet hours last a whole day. Change one of the times for a shorter window.");
            }

            SameLineIfFits(ImGui.CalcTextSize("Not tonight").X, 10);
            if (Widgets.LinkText("Not tonight"))
            {
                plugin.Quiet.SkipTonight(now);
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Alerts sound and pop up again now. Quiet hours start again at the usual time.");
            }

            SameLineIfFits(ImGui.CalcTextSize("(alerts back on now)").X, 6);
            ImGui.TextColored(Theme.Faint, "(alerts back on now)");
        }
        else if (Config.QuietHours && Config.QuietSkippedUntil is { } skipped && now < skipped)
        {
            ImGuiHelpers.ScaledDummy(2f);
            ImGui.TextColored(Theme.Faint, $"Off tonight, until {skipped.ToLocalTime().ToString("t", culture)}.");
            SameLineIfFits(ImGui.CalcTextSize("Undo").X, 10);
            if (Widgets.LinkText("Undo"))
            {
                plugin.Quiet.Unskip();
            }
        }

        return changed;
    }

    /// <summary>Continues on the same line when an item this wide still fits before the switch column, else starts a new line.</summary>
    private static void SameLineIfFits(float width, float gap)
    {
        ImGui.SameLine(0, gap * ImGuiHelpers.GlobalScale);
        if (ImGui.GetContentRegionAvail().X - (18 * ImGuiHelpers.GlobalScale) < width)
        {
            ImGui.NewLine();
        }
    }

    private void SetLetThrough(QuietPass pass, bool on) => Config.QuietLetThrough = on ? Config.QuietLetThrough | pass : Config.QuietLetThrough & ~pass;

    /// <summary>"Quiet hours", its short note, the from and to times and the switch, right-aligned like every other switch.</summary>
    private bool QuietHoursRow()
    {
        const string label = "Quiet hours";
        const string note = "no sounds or pop-ups";
        const string help = "During these hours EstateKeeper's alerts make no sound and don't pop up. They still print in your chat log, and the pop-ups are listed on one card when quiet hours end. Times can run past midnight; the same start and end time is a whole day.";
        var flash = FlashBegin(label);
        var scale = ImGuiHelpers.GlobalScale;
        var comboWidth = 100 * scale;
        var gap = 8 * scale;
        var toggleWidth = (ImGui.GetFrameHeight() * 0.8f * 1.8f) + (18 * scale);
        var controls = (comboWidth * 2) + ImGui.CalcTextSize("to").X + (gap * 2) + (10 * scale) + toggleWidth;

        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Text, label);
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(help);
        }

        var room = ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(label).X;
        if (room - (10 * scale) - ImGui.CalcTextSize(note).X - (10 * scale) >= controls)
        {
            ImGui.SameLine(0, 10 * scale);
            ImGui.TextColored(Theme.Faint, note);
        }

        if (room - (10 * scale) < controls)
        {
            ImGui.NewLine();
        }

        Widgets.SameLineRight(controls);
        var changed = false;
        var start = Config.QuietStart;
        if (TimeCombo("##quiet-start", ref start, comboWidth, "When quiet hours start."))
        {
            Config.QuietStart = start;
            changed = true;
        }

        ImGui.SameLine(0, gap);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Faint, "to");
        ImGui.SameLine(0, gap);
        var end = Config.QuietEnd;
        if (TimeCombo("##quiet-end", ref end, comboWidth, "When quiet hours end."))
        {
            Config.QuietEnd = end;
            changed = true;
        }

        ImGui.SameLine(0, 10 * scale);
        var on = Config.QuietHours;
        if (Widgets.Toggle($"##{label}", ref on))
        {
            Config.QuietHours = on;
            Config.QuietSkippedUntil = null;
            changed = true;
        }

        RowRule();
        FlashEnd(flash);
        return changed;
    }

    /// <summary>A time of day in half-hour steps, written the way the player's clock writes it.</summary>
    private static bool TimeCombo(string id, ref int minute, float width, string tip)
    {
        var culture = CultureInfo.CurrentCulture;
        ImGui.SetNextItemWidth(width);
        using var combo = ImRaii.Combo(id, QuietHours.Clock(minute, culture));
        if (ImGui.IsItemHovered() && !combo)
        {
            Widgets.Tooltip(tip);
        }

        if (!combo)
        {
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

            if (selected)
            {
                ImGui.SetItemDefaultFocus();
            }
        }

        return changed;
    }
}
