using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace EstateKeeper.Windows;

/// <summary>
/// Settings search (Renomaly approved it with the seven-page mock-ups, 2026-12-16): one list of every row's label, its
/// page and tab and a few extra words. Picking a result opens the page and tab, scrolls to the row and flashes it.
/// The row helpers (CompactSetting, ChipLine, the Decorate rows, Fold) flash by label, so rows need no code of their own.
/// </summary>
internal sealed partial class ConfigWindow
{
    private sealed record SearchEntry(string Label, Page Page, int Tab, string Words = "", string? Fold = null);

    // Keep in step with the rows: the label must match the row's label exactly for the flash to find it.
    private static readonly SearchEntry[] SearchIndex =
    [
        new("Watching", Page.Housing, 0, "watched worlds remove world"),
        new("Offer to watch plots from placards", Page.Housing, 0, "placard watchlist prompt for sale"),
        new("Offer to attach screenshots", Page.Housing, 0, "photo screenshot picture watched plot"),
        new("Add a world", Page.Housing, 0, "data centre datacenter region europe north america japan oceania search world"),
        new("Characters", Page.Housing, 1, "account label service account alt forget remove eligibility"),
        new("Phases switch at", Page.Housing, 2, "schedule lottery cycle time daylight saving timezone"),
        new("Cycles shown", Page.Housing, 2, "schedule window cycles"),
        new("Entries", Page.Notifications, 0, "reminder entry period open close lottery"),
        new("Results", Page.Notifications, 0, "reminder results period"),
        new("Don't miss", Page.Notifications, 0, "unclaimed win uncollected refund forfeit"),
        new("Alert me when", Page.Notifications, 0, "watchlist plot opens competition favourable better match"),
        new("New plots matching a search", Page.Notifications, 0, "saved search preset bell alert new plot matches"),
        new("Only when it's relevant to me", Page.Notifications, 0, "relevant skip reminders"),
        new("No visit for", Page.Notifications, 1, "demolition demolish 45 days visit house estate"),
        new("Play a sound", Page.Notifications, 1, "visitor arrives leaves doorbell"),
        new("Name visitors", Page.Notifications, 1, "visitor names chat"),
        new("Wishlist price drops", Page.Notifications, 1, "price drop cheaper market board wishlist furnishings decorate shopping list alert universalis"),
        new("Cheaper by at least", Page.Notifications, 1, "price drop percent cheaper"),
        new("Look on", Page.Notifications, 1, "price drop world data centre region"),
        new("Chat message", Page.Notifications, 2, "delivery chat log"),
        new("Pop-up notification", Page.Notifications, 2, "toast popup corner delivery"),
        new("Sound notification", Page.Notifications, 2, "sound muted delivery"),
        new("Quiet hours", Page.Notifications, 2, "quiet hours night sleep do not disturb mute silence"),
        new("Days", Page.Notifications, 2, "quiet hours days weekdays weekends"),
        new("Let through", Page.Notifications, 2, "quiet hours home at risk last hour visitors"),
        new("Catch-up card when it ends", Page.Notifications, 2, "quiet hours catch up missed held"),
        new("Summary when I log in", Page.Notifications, 2, "login summary digest log in away missed"),
        new("Include", Page.Notifications, 2, "login summary lottery watchlist homes shopping run"),
        new("Show when all caught up", Page.Notifications, 2, "login summary caught up nothing"),
        new("Automatic shopping", Page.Shopping, 0, "beta buy travel retainers automation"),
        new("Pay up to", Page.Shopping, 0, "price tolerance cap over planned tax purchasing"),
        new("When a planned listing is gone", Page.Shopping, 0, "fallback price increase seller world purchasing"),
        new("Always keep", Page.Shopping, 0, "gil reserve minimum keep purchasing"),
        new("Extra pieces allowed", Page.Shopping, 0, "excess stack quantity purchasing"),
        new("Strategy", Page.Shopping, 1, "maximum savings balanced fastest travel route"),
        new("Where to shop", Page.Shopping, 1, "scope home world data centre region travel"),
        new("Return home when done", Page.Shopping, 1, "home world travel"),
        new("An extra world must save", Page.Shopping, 1, "threshold savings balanced world"),
        new("A data centre transfer must save", Page.Shopping, 1, "threshold savings balanced data center transfer"),
        new("Excluded worlds", Page.Shopping, 1, "skip world never travel"),
        new("Pieces in retainers and storerooms", Page.Decorate, 0, "owned retrieval retainer storeroom inventory"),
        new("Pieces placed in another house", Page.Decorate, 0, "owned placed other estate inventory"),
        new("Pieces on other characters", Page.Decorate, 0, "owned alt character inventory"),
        new("Collect pieces from my retainers first", Page.Shopping, 2, "retainer collect inventory"),
        new("Hand purchases to retainers and carry on", Page.Shopping, 2, "retainer deposit full bags inventory"),
        new("Retainers to use", Page.Shopping, 2, "retainer"),
        new("Ignore market prices older than", Page.Shopping, 3, "price age old freshness pricing"),
        new("Warn when a price is older than", Page.Shopping, 3, "price age warn freshness pricing"),
        new("Treat as stale after", Page.Shopping, 3, "price stale freshness pricing"),
        new("Live price updates", Page.Shopping, 3, "universalis live feed price refresh pricing"),
        new("Opens at", Page.Appearance, 0, "start page resume where i left off house hunt homes shopping open window"),
        new("Lock position and size", Page.Appearance, 0, "window lock move resize"),
        new("Click through", Page.Appearance, 0, "window clickthrough mouse"),
        new("Background opacity", Page.Appearance, 0, "window transparency opacity alpha display"),
        new("PaissaDB", Page.Integrations, 0, "live data connection reconnect plots entry counts paissa"),
        new("Universalis", Page.Integrations, 0, "prices market board live feed"),
        new("PaissaHouse", Page.Integrations, 1, "plugin companion install paissa"),
        new("Lifestream", Page.Integrations, 1, "plugin travel teleport install"),
        new("vnavmesh", Page.Integrations, 1, "plugin walk navmesh install"),
        new("Artisan", Page.Integrations, 1, "plugin craft crafting install"),
        new("What EstateKeeper stores", Page.DataPrivacy, 0, "privacy data stored", "privacy-stores"),
        new("What it reads from the game", Page.DataPrivacy, 0, "privacy game", "privacy-game"),
        new("What it fetches from the internet", Page.DataPrivacy, 0, "privacy internet paissadb universalis", "privacy-fetch"),
        new("How long data is kept", Page.DataPrivacy, 0, "privacy retention days", "privacy-retention"),
        new("Data folder", Page.DataPrivacy, 1, "storage open folder files location"),
        new("Backups", Page.DataPrivacy, 1, "safety copy backup restore storage"),
        new("Rebuild learning data", Page.DataPrivacy, 1, "rebuild history storage"),
        new("Clear history", Page.DataPrivacy, 1, "delete clear history reset storage"),
        new("Housing data", Page.DataPrivacy, 2, "diagnostics observations counts results lotteries coverage world", "diag-housing"),
        new("Prediction diagnostics", Page.DataPrivacy, 2, "diagnostics prediction accuracy error coverage model", "diag-predictions"),
        new("Connection diagnostics", Page.DataPrivacy, 2, "diagnostics connection error paissadb universalis", "diag-connection"),
        new("Troubleshooting and exports", Page.DataPrivacy, 2, "export diagnostics csv history bug report", "diag-tools"),
        new("Lottery schedule reference", Page.DataPrivacy, 2, "schedule anchor reference date corrected", "diag-schedule"),
        new("Version", Page.Help, 0, "about version channel testing stable release licence developer"),
        new("Run setup again", Page.Help, 1, "setup wizard getting started"),
        new("Reading the numbers", Page.Help, 2, "predictions odds chance confidence competing entries", "help-reading"),
        new("Early vs late in the lottery", Page.Help, 2, "predictions early late", "help-early"),
        new("Housing opportunities", Page.Help, 2, "predictions opportunities ranking", "help-opportunities"),
        new("Changelog", Page.Help, 3, "release notes what's new changes"),
        new("Discord", Page.Help, 4, "support help bug report suggestion"),
    ];

    private string search = string.Empty;
    private string? flashLabel;
    private double flashAt;
    private bool flashScroll;

    private List<SearchEntry> SearchResults()
    {
        var words = search.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return [];
        }

        return SearchIndex
            .Select(e => (Entry: e, Text: $"{e.Label} {Pages[(int)e.Page].Name} {TabName(e)} {e.Words}".ToLowerInvariant()))
            .Where(e => words.All(w => e.Text.Contains(w, StringComparison.Ordinal)))
            .OrderByDescending(e => e.Entry.Label.Contains(words[0], StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Entry)
            .Take(12)
            .ToList();
    }

    private static string TabName(SearchEntry e) => Pages[(int)e.Page].Tabs is { Length: > 0 } t ? t[Math.Clamp(e.Tab, 0, t.Length - 1)] : string.Empty;

    private static string PathOf(SearchEntry e) => TabName(e) is { Length: > 0 } tab ? $"{Pages[(int)e.Page].Name} › {tab}" : Pages[(int)e.Page].Name;

    private void Go(SearchEntry e)
    {
        Open(e.Page, e.Tab, e.Label, e.Fold);
        search = string.Empty;
    }

    /// <summary>Draws the search box (wide) or its magnifier (rail). Returns true when results replaced the page list.</summary>
    private bool DrawSearchBox(bool rail, float width)
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (rail)
        {
            using (ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero))
            {
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ((width - ImGui.GetFrameHeight()) / 2));
                if (Widgets.IconButton("##search-open", FontAwesomeIcon.Search))
                {
                    ImGui.OpenPopup("##settings-search");
                }
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Search settings");
            }

            ImGui.SetNextWindowSize(new Vector2(280 * scale, 0));
            using (var popup = ImRaii.Popup("##settings-search"))
            {
                if (popup)
                {
                    if (ImGui.IsWindowAppearing())
                    {
                        ImGui.SetKeyboardFocusHere();
                    }

                    if (SearchInput(-1) || DrawResults())
                    {
                        ImGui.CloseCurrentPopup();
                    }
                }
            }

            ImGuiHelpers.ScaledDummy(4f);
            return false;
        }

        SearchInput(width);
        if (search.Trim().Length == 0)
        {
            return false;
        }

        ImGuiHelpers.ScaledDummy(2f);
        DrawResults();
        return true;
    }

    // The input; Enter opens the first result. Returns true when a result was opened.
    private bool SearchInput(float width)
    {
        ImGui.SetNextItemWidth(width);
        var enter = ImGui.InputTextWithHint("##settings-search-input", "Search settings", ref search, 48, ImGuiInputTextFlags.EnterReturnsTrue);
        if (enter && SearchResults() is { Count: > 0 } results)
        {
            Go(results[0]);
            return true;
        }

        return false;
    }

    // The matches under the box: the row's name, then where it lives. Returns true when one was opened.
    private bool DrawResults()
    {
        var results = SearchResults();
        if (search.Trim().Length == 0)
        {
            return false;
        }

        if (results.Count == 0)
        {
            Note("Nothing matches.");
            return false;
        }

        var opened = false;
        for (var i = 0; i < results.Count; i++)
        {
            var e = results[i];
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X);
            ImGui.BeginGroup();
            ImGui.TextColored(Theme.Text, e.Label);
            ImGui.TextColored(Theme.Faint, PathOf(e));
            ImGui.EndGroup();
            ImGui.PopTextWrapPos();
            var min = ImGui.GetItemRectMin();
            var max = new Vector2(min.X + ImGui.GetContentRegionAvail().X, ImGui.GetItemRectMax().Y);
            if (ImGui.IsMouseHoveringRect(min, max))
            {
                ImGui.GetWindowDrawList().AddRectFilled(min - new Vector2(2, 1), max + new Vector2(0, 1), ImGui.GetColorU32(Theme.WithAlpha(Theme.Accent, 0.12f)), 4 * ImGuiHelpers.GlobalScale);
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                {
                    Go(e);
                    opened = true;
                }
            }

            ImGuiHelpers.ScaledDummy(3f);
        }

        return opened;
    }

    /// <summary>Starts a row; when it is the row search picked, scrolls to it and returns where it starts.</summary>
    private Vector2? FlashBegin(string label)
    {
        if (flashLabel is null || !string.Equals(flashLabel, label, StringComparison.Ordinal))
        {
            return null;
        }

        if (ImGui.GetTime() - flashAt > 1.8)
        {
            flashLabel = null;
            return null;
        }

        if (flashScroll)
        {
            ImGui.SetScrollHereY(0.3f);
            flashScroll = false;
        }

        return ImGui.GetCursorScreenPos();
    }

    /// <summary>Ends a row started with <see cref="FlashBegin"/>: a fading accent wash and bar behind it.</summary>
    private void FlashEnd(Vector2? start)
    {
        if (start is not { } from)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var fade = (float)Math.Clamp(1 - ((ImGui.GetTime() - flashAt) / 1.8), 0, 1);
        var to = new Vector2(from.X + ImGui.GetContentRegionAvail().X - (18 * scale), ImGui.GetCursorScreenPos().Y - (2 * scale));
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(from - new Vector2(6 * scale, 1 * scale), to, ImGui.GetColorU32(Theme.WithAlpha(Theme.Accent, 0.16f * fade)), 3 * scale);
        draw.AddRectFilled(from - new Vector2(6 * scale, 1 * scale), new Vector2(from.X - (3 * scale), to.Y), ImGui.GetColorU32(Theme.WithAlpha(Theme.Accent, fade)));
    }
}
