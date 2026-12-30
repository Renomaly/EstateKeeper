using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// The gil there is for the goals, on House Hunt's Plan (Renomaly approved the Daylight mock-ups, 2026-12-23): who has it, what
/// is always kept, and the deposits that come back. A small window has it on one line that opens.
/// </summary>
internal sealed partial class MainWindow
{
    // Whether a small window shows more than the sum, and whether each character's gil shows.
    private bool showGil;
    private bool showPurses;

    /// <summary>The gil, from a place on the page down. Returns where it ends.</summary>
    /// <param name="pen">What to write with, from the page's corner.</param>
    /// <param name="x">Where it starts.</param>
    /// <param name="y">Where it starts.</param>
    /// <param name="width">How wide it is.</param>
    /// <param name="small">Whether it's one line in a small window, or a column of its own.</param>
    /// <param name="now">The time.</param>
    private float DrawGilToSpend(Lettering pen, float x, float y, float width, bool small, DateTimeOffset now)
    {
        const float Title = 26.4f;
        var fonts = plugin.Fonts;
        var spend = Gil.Short(saving.ToSpend) + Lettering.Coin;
        if (small)
        {
            y = DrawGilLine(pen, x, y, width, $"{spend} available");
            return showGil ? DrawGilRows(pen, x, y, width, 5, now) + 7 : y;
        }

        var end = pen.Right(fonts.Heading, x + width, y, Title, Theme.Text, spend) - 14;
        const string Words = "Available gil";
        pen.Write(fonts.Heading, x, y, Title, Theme.Pale, pen.Fit(fonts.Heading, Words, end - x));
        if (Lantern.Any)
        {
            Lantern.Spot(GilKey, pen.At(x - 10, y - 6), pen.At(x + width + 10, y + Title + 6));
        }

        y += Title + 10;
        Widgets.Rule(pen.At(x, y), width * ImGuiHelpers.GlobalScale);
        return DrawGilRows(pen, x, y + 12, width, 7, now) + 14;
    }

    /// <summary>The sum on a line of its own, which a click opens. Returns where it ends.</summary>
    private float DrawGilLine(Lettering pen, float x, float y, float width, string words)
    {
        const float Tall = 45.4f;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var (from, size) = (pen.At(x, y), new Vector2(width, Tall) * scale);
        ImGui.SetCursorScreenPos(from);
        var clicked = ImGui.InvisibleButton("##gil", size);
#if TEST_COMMANDS
        Qa.TestHook.Press("plan.gil", ref clicked, showGil ? "open" : null);
#endif
        if (clicked)
        {
            showGil = !showGil;
        }

        var hovered = ImGui.IsItemHovered();
        Widgets.Rule(from, size.X);
        Widgets.Outline(from, from + size, 8 * scale);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        var middle = y + 1 + ((Tall - 1) / 2);
        var end = pen.Write(fonts.Heading, x, y + 1, Tall - 1, Theme.Pale, words) + 14;
        pen.Icon(showGil ? FontAwesomeIcon.ChevronUp : FontAwesomeIcon.ChevronDown, x + width - 5, middle, 10, hovered ? Theme.Text : Theme.Faint);
        var (drawn, waiting) = (saving.InDraw.Sum(e => e.Deposit), saving.ToCollect.Sum(e => e.Deposit));
        var more = drawn > 0 ? $"and {Gil.Short(drawn)} in the lottery" : waiting > 0 ? $"and {Gil.Short(waiting)} of refunds to collect" : string.Empty;
        if (more.Length > 0 && x + width - 20 - pen.Width(fonts.Note, more) >= end)
        {
            pen.Right(fonts.Note, x + width - 20, y + 1, Tall - 1, Theme.Muted, more);
        }

        return y + Tall;
    }

    /// <summary>Where the gil is, a line each. Returns where the last one ends.</summary>
    private float DrawGilRows(Lettering pen, float x, float y, float width, float gap, DateTimeOffset now)
    {
        const string Keep = "##always-keep";
        var characters = plugin.Store.Characters.All;
        var row = new GilRow(pen, plugin.Fonts, x, width);

        // Both say whose it is once they're open.
        var opens = saving.Purses.Count > 0;
        var clicked = row.Draw("holders", y, GoalWords.Holders(saving.Purses), string.Empty, Gil.Short(saving.Carried), opens ? showPurses : null, "The gil of each character");
        y += GilRow.Line + gap;
        clicked |= row.Draw("retainers", y, "Retainers", string.Empty, Gil.Short(saving.OnRetainers), null, "The gil of each character");
        y += GilRow.Line + gap;
        if (clicked)
        {
            showPurses = !showPurses;
        }

        if (showPurses && opens)
        {
            y = DrawPurses(pen, x, y, width, now) + gap;
        }

        var keeping = ImGui.IsPopupOpen(Keep);
        if (row.Draw("always-keep", y, "Always keep", string.Empty, saving.Keep > 0 ? $"-{Gil.Short(saving.Keep)}" : "0", keeping, keeping ? null : "Gil that no goal counts on, and that shopping never spends"))
        {
            ImGui.OpenPopup(Keep);
        }

        y += GilRow.Line + gap;
        DrawAlwaysKeep(Keep, pen.At(x, y - gap + 4));
        if (saving.InDraw.Count > 0)
        {
            var drawn = saving.InDraw.Any(e => now >= plugin.Store.Entries.CycleOf(e).ResultsStartAt);
            if (row.Draw("in-draw", y, "In the lottery now", GoalWords.InDraw(saving.InDraw, characters, drawn), Gil.Short(saving.InDraw.Sum(e => e.Deposit)), null, "Open This cycle"))
            {
                Navigate(NavTarget.Open(MainTab.Overview));
            }

            y += GilRow.Line + gap;
        }

        if (saving.ToCollect.Count > 0)
        {
            var until = GoalWords.ToCollect(saving.ToCollect, characters, e => plugin.Store.Entries.CycleOf(e).EndsAt + EntryLedger.RefundWindow, TimeZoneInfo.Local);
            if (row.Draw("to-collect", y, "Refunds to collect", until, Gil.Short(saving.ToCollect.Sum(e => e.Deposit)), null, "Open This cycle"))
            {
                Navigate(NavTarget.Open(MainTab.Overview));
            }

            y += GilRow.Line + gap;
        }

        return y - gap;
    }

    /// <summary>What each character carries and has on retainers, and when that was read. Returns where the last one ends.</summary>
    private float DrawPurses(Lettering pen, float x, float y, float width, DateTimeOffset now)
    {
        const float Line = 21, In = 14;
        var fonts = plugin.Fonts;
        foreach (var purse in saving.Purses)
        {
            var words = purse.Seen switch
            {
                null => "Log in there to read it",
                { RetainerGil: null } => $"{Gil.Short(purse.Carried)}, retainers not read yet",
                _ => $"{Gil.Short(purse.Carried)}, {Gil.Short(purse.OnRetainers)} on retainers",
            };
            var start = pen.Right(fonts.Note, x + width, y, Line, purse.Seen is null ? Theme.Muted : Theme.Text, pen.Fit(fonts.Note, words, width * 0.7f));
            pen.Write(fonts.Note, x + In, y, Line, Theme.Muted, pen.Fit(fonts.Note, purse.Character.Name, start - 12 - x - In));
            if (OnRow(pen.At(x, y), pen.At(x + width, y + Line)) && purse.Seen is { } seen)
            {
                Widgets.Tooltip($"Read {AlertMessages.Ago(now - seen.GilAt)}."
                    + (seen.RetainerGil is null ? " Open a summoning bell to read what the retainers have."
                        : seen.RetainerGilAt is { } at && now - at > TimeSpan.FromHours(1) ? $" The retainers' gil was read {AlertMessages.Ago(now - at)}." : string.Empty));
            }

            y += Line;
        }

        return y;
    }

    private void DrawAlwaysKeep(string id, Vector2 at)
    {
        ImGui.SetNextWindowPos(at, ImGuiCond.Appearing);
        using var popup = Widgets.Popup(id);
        if (!popup)
        {
            return;
        }

        var kept = plugin.Configuration.ShoppingMinGil;
        foreach (var gil in KeptOffered)
        {
            if (ImGui.Selectable(gil == 0 ? "Keep nothing back" : Gil.Full(gil), gil == kept))
            {
                SetAlwaysKeep(gil);
            }
        }

        ImGuiHelpers.ScaledDummy(2f);
        Widgets.GroupName("Another amount");
        NumberWithUnit("##kept-number", 120, kept, int.MaxValue, "gil", SetAlwaysKeep);
        Widgets.Note("Shopping never spends it either.");
    }

    // The same amount as in Settings, which shopping runs leave alone too.
    private void SetAlwaysKeep(long gil)
    {
        plugin.Configuration.ShoppingMinGil = gil;
        plugin.SaveConfiguration();
        plugin.Planner.Invalidate();
        HuntChanged();
    }

    /// <summary>Lines with something at the left and an amount at the right.</summary>
    private sealed class GilRow(Lettering pen, Fonts fonts, float x, float width)
    {
        public const float Line = 21;

        /// <summary>Draws a line, and returns true when it's clicked.</summary>
        /// <param name="id">Its id.</param>
        /// <param name="y">Where it stands.</param>
        /// <param name="words">What the gil is.</param>
        /// <param name="note">More about it, or empty.</param>
        /// <param name="amount">How much.</param>
        /// <param name="open">Whether what it opens is open, or null when it has no arrow.</param>
        /// <param name="tip">What a click does.</param>
        public bool Draw(string id, float y, string words, string note, string amount, bool? open, string? tip)
        {
            var scale = ImGuiHelpers.GlobalScale;
            var (from, size) = (pen.At(x, y), new Vector2(width, Line) * scale);
            ImGui.SetCursorScreenPos(from);
            var clicked = ImGui.InvisibleButton($"##{id}", size);
#if TEST_COMMANDS
            Qa.TestHook.Press($"plan.gil.{id}", ref clicked, amount);
#endif
            var hovered = ImGui.IsItemHovered();
            Widgets.Outline(from, from + size, 6 * scale);
            var end = pen.Right(fonts.Strong, x + width, y, Line, Theme.Text, amount + Lettering.Coin) - 12;
            var at = pen.Write(fonts.Body, x, y, Line, Theme.Text, pen.Fit(fonts.Body, words, end - x)) + 9;
            if (open is { } shown && at + 10 <= end)
            {
                pen.Icon(shown ? FontAwesomeIcon.ChevronUp : FontAwesomeIcon.ChevronDown, at + 4, y + (Line / 2), 10, hovered ? Theme.Text : Theme.Faint);
                at += 18;
            }

            // All of the note, or what's before its comma. The tooltip has the rest.
            foreach (var part in (string[])[note, note.Split(',')[0]])
            {
                if (pen.Width(fonts.Note, part) <= end - at)
                {
                    pen.Write(fonts.Note, at, y, Line, Theme.Muted, part);
                    break;
                }
            }

            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (tip is not null)
                {
                    Widgets.Tooltip(note.Length > 0 ? $"{note}.\n{tip}" : tip);
                }
            }

            return clicked;
        }
    }
}
