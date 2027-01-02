using System.Numerics;
using System.Text.RegularExpressions;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace EstateKeeper.Windows;

/// <summary>
/// Settings search (Renomaly approved it with the seven-page mock-ups, 2026-12-16): one list of every row's label, its
/// page and tab and a few extra words. Picking a result opens the page and tab, scrolls to the row and lights it up.
/// Every kind of row does that by its name, so rows need no code of their own.
/// </summary>
internal sealed partial class ConfigWindow
{
    /// <summary>A setting the search finds.</summary>
    /// <param name="Label">What the list calls the row.</param>
    /// <param name="Page">The page it's on.</param>
    /// <param name="Tab">The tab it's on.</param>
    /// <param name="Words">More words that find it.</param>
    /// <param name="Fold">The fold it's in, or null.</param>
    /// <param name="Row">The row's own label where that says too little away from its page.</param>
    /// <param name="Garden">Whether the row is only there for a player with a garden.</param>
    /// <param name="Tends">Whether it's only there when EstateKeeper can tend that garden.</param>
    private sealed record SearchEntry(string Label, Page Page, int Tab, string Words = "", string? Fold = null, string? Row = null, bool Garden = false, bool Tends = false);

    // Keep in step with the rows: the label, or the row's own, must match the row's exactly for the flash to find it.
    private static readonly SearchEntry[] SearchIndex =
    [
        new("Watching", Page.Housing, 0, "watched worlds remove world"),
        new("Offer to watch plots from placards", Page.Housing, 0, "placard watchlist prompt for sale"),
        new("Offer to attach screenshots", Page.Housing, 0, "photo screenshot picture watched plot"),
        new("Add a world", Page.Housing, 0, "data centre datacenter region europe north america japan oceania search world"),
        new("Characters", Page.Housing, 1, "account label service account alt forget remove eligibility"),
        new("Phases switch at", Page.Housing, 2, "schedule lottery cycle time daylight saving timezone"),
        new("Cycles shown", Page.Housing, 2, "schedule all dates cycles"),
        new("Entries", Page.Notifications, 0, "reminder entry period open close lottery"),
        new("Results", Page.Notifications, 0, "reminder results period"),
        new("Don't miss", Page.Notifications, 0, "unclaimed win uncollected refund forfeit"),
        new("Watched plots", Page.Notifications, 0, "watchlist alert plot opens busier quieter competition favourable good odds better match"),
        new("New plots that match a search", Page.Notifications, 0, "saved search preset bell alert matching"),
        new("Only what concerns me", Page.Notifications, 0, "relevant skip reminders quiet"),
        new("No visit for", Page.Notifications, 1, "demolition demolish 45 days visit house estate"),
        new("Water", Page.Notifications, 1, "garden crop wilt wilting die reminder gardening", Garden: true),
        new("Harvest", Page.Notifications, 1, "garden crop ready ripe patch reminder gardening", Garden: true),
        new("Empty beds", Page.Notifications, 1, "garden flowerpot plant reminder gardening", Garden: true),
        new("One reminder per garden", Page.Notifications, 1, "garden bed crop reminder gardening", Garden: true),
        new("Play a sound", Page.Notifications, 1, "visitor arrives leaves doorbell"),
        new("Name visitors", Page.Notifications, 1, "visitor names chat"),
        new("Wishlist price drops", Page.Notifications, 1, "price drop cheaper market board wishlist furnishings decorate shopping list alert universalis"),
        new("Cheaper by at least", Page.Notifications, 1, "price drop percent cheaper"),
        new("Look on", Page.Notifications, 1, "price drop world data centre region"),
        new("Pop-up", Page.Notifications, 2, "toast popup notification card corner delivery move drag position place"),
        new("Chat message", Page.Notifications, 2, "delivery chat log notification"),
        new("Sound", Page.Notifications, 2, "hear notification muted delivery"),
        new("Quiet hours", Page.Notifications, 2, "quiet hours night sleep do not disturb mute silence"),
        new("Days", Page.Notifications, 2, "quiet hours days weekdays weekends"),
        new("Let through", Page.Notifications, 2, "quiet hours home at risk last hour visitors"),
        new("Catch-up card when it ends", Page.Notifications, 2, "quiet hours catch up missed held"),
        new("Summary when I log in", Page.Notifications, 2, "login summary digest log in away missed"),
        new("Include", Page.Notifications, 2, "login summary lottery watchlist homes shopping run"),
        new("Show when all caught up", Page.Notifications, 2, "login summary caught up nothing"),
        new("Automatic gardening", Page.Gardening, 0, "garden tend automation round", Tends: true),
        new("Water", Page.Gardening, 0, "garden tend patch crop round", Tends: true),
        new("Harvest", Page.Gardening, 0, "garden tend crop ready round", Tends: true),
        new("Plant", Page.Gardening, 0, "garden tend seed soil free beds round", Tends: true),
        new("Fertilise", Page.Gardening, 0, "garden tend fertilizer fertiliser fish meal round", Tends: true),
        new("Start", Page.Gardening, 0, "garden tend yard button automatic round", Tends: true),
        new("Ask before using soil worth more than", Page.Gardening, 0, "garden tend topsoil gil limit protection", Tends: true),
        new("Garden button", Page.Gardening, 0, "garden game screen disable always visible estate floating", Garden: true),
        new("Automatic shopping", Page.Shopping, 0, "beta buy travel retainers automation"),
#if PARTNER_TRIPS
        new(RelicariumRow, Page.Shopping, 0, "relic weapon plugin trips poetics automatic"),
#endif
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
        new("Pieces in retainers and storerooms", Page.Homes, 0, "what counts as owned retrieval retainer storeroom inventory decorate shopping"),
        new("Pieces placed in another house", Page.Homes, 0, "what counts as owned placed other estate inventory decorate shopping"),
        new("Pieces on other characters", Page.Homes, 0, "what counts as owned alt character inventory decorate shopping"),
        new("Collect pieces from my retainers first", Page.Shopping, 2, "retainer collect inventory"),
        new("Hand purchases to retainers and carry on", Page.Shopping, 2, "retainer deposit full bags inventory"),
        new("Retainers to use", Page.Shopping, 2, "retainer"),
        new("Ignore market prices older than", Page.Shopping, 3, "price age old freshness pricing"),
        new("Warn when a price is older than", Page.Shopping, 3, "price age warn freshness pricing"),
        new("Treat as stale after", Page.Shopping, 3, "price stale freshness pricing"),
        new("Live price updates", Page.Shopping, 3, "universalis live feed price refresh pricing"),
        new("Display options", Page.Appearance, 0, "immersive compact minimal landscape header pictures density rows size"),
        new("Picture", Page.Appearance, 0, "landscape own screenshot gpose photo home"),
        new("Light", Page.Appearance, 0, "day night eorzea time picture"),
        new("On the picture", Page.Appearance, 0, "estate name address words home"),
        new("Colours follow the home", Page.Appearance, 0, "district colour palette theme blue"),
        new("Moving sky, clouds and fireworks", Page.Appearance, 0, "animation moving pictures still motion win"),
        new("Opens at", Page.Appearance, 0, "start page resume where i left off house hunt homes shopping open window"),
        new("Lock position and size", Page.Appearance, 0, "window lock move resize"),
        new("Click through", Page.Appearance, 0, "window clickthrough mouse"),
        new("Background", Page.Appearance, 0, "window transparency opacity alpha see through"),
        new("Caretaker", Page.Appearance, 0, "assistant questions answers help figure question mark"),
        new("Caretaker's question field", Page.Appearance, 0, "hide show text field input assistant", Row: "Question field"),
        new("Caretaker's size", Page.Appearance, 0, "large small bigger smaller resize scale assistant", Row: "Size"),
        new("Caretaker's bubble colour", Page.Appearance, 0, "color dark light ocean forest burgundy plum walnut cream sky blossom assistant", Row: "Bubble colour"),
        new("Bring reminders in person", Page.Appearance, 0, "caretaker reminder pop-up popup notification tells hops out"),
        new("Mini window when closing", Page.Appearance, 0, "show bring it back small compact overlay hud while playing close", Row: "Show mini window when closing"),
        new("Mini window in duties", Page.Appearance, 0, "show hide duty dungeon raid", Row: "Show it in duties"),
        new("Lock the mini window", Page.Appearance, 0, "move position place", Row: "Lock its place"),
        new("Mini window click through", Page.Appearance, 0, "clickthrough clicks mouse", Row: "Let clicks through it"),
        new("Mini window background", Page.Appearance, 0, "transparency opacity alpha see through", Row: "Its background"),
        new("PaissaDB", Page.Integrations, 0, "live data connection reconnect plots entry counts paissa"),
        new("Universalis", Page.Integrations, 0, "prices market board live feed"),
        new("PaissaHouse", Page.Integrations, 1, "plugin companion install paissa"),
        new("Lifestream", Page.Integrations, 1, "plugin travel teleport install"),
        new("vnavmesh", Page.Integrations, 1, "plugin walk navmesh install mappingtherealm mtr"),
        new("Artisan", Page.Integrations, 1, "plugin craft crafting install"),
        new("What EstateKeeper stores", Page.DataPrivacy, 0, "privacy data stored", "privacy-stores"),
        new("What it reads from the game", Page.DataPrivacy, 0, "privacy game", "privacy-game"),
        new("What it fetches online", Page.DataPrivacy, 0, "privacy internet paissadb universalis", "privacy-fetch"),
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
        new("What the colours mean", Page.Help, 1, "color green blue lilac orange red yellow status legend"),
        new("Reading the numbers", Page.Help, 2, "predictions odds chance confidence competing entries", "help-reading"),
        new("Early vs late in the lottery", Page.Help, 2, "predictions early late", "help-early"),
        new("Choosing a plot", Page.Help, 2, "predictions opportunities ranking sort icons rating favourite backup odds calculator plan", "help-opportunities"),
        new("What moved", Page.Help, 3, "overview lottery estates decorate planner address book where old pages new look"),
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

        var gardens = HasGardens;
        var tends = gardens && plugin.Gardener.Possible;
        return SearchIndex
            .Where(e => IsThere(e, gardens, tends))
            .Select(e => (Entry: e, Text: $"{e.Label} {Pages[(int)e.Page].Name} {TabName(e)} {e.Words}".ToLowerInvariant()))
            .Where(e => words.All(w => e.Text.Contains(w, StringComparison.Ordinal)))
            .OrderByDescending(e => e.Entry.Label.Contains(words[0], StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Entry)
            .Take(12)
            .ToList();
    }

    // Whether this player has the row at all.
    private static bool IsThere(SearchEntry entry, bool gardens, bool tends)
    {
#if PARTNER_TRIPS
        if (entry.Label == RelicariumRow && !Partners.PartnerIpc.Installed)
        {
            return false;
        }

#endif
        return (gardens || !entry.Garden) && (tends || !entry.Tends);
    }

    /// <summary>Gets the settings that a question may be about, the likeliest first: their names, where they are, and how to open them.</summary>
    /// <param name="question">The question, such as "How do I turn off the sounds?".</param>
    /// <param name="most">How many at most.</param>
    internal IReadOnlyList<(string Name, string Where, Action Open)> Find(string question, int most)
    {
        var gardens = HasGardens;
        var tends = gardens && plugin.Gardener.Possible;
        List<SearchEntry> all =
        [
            .. SearchIndex.Where(e => IsThere(e, gardens, tends)),

            // A page or a tab is an answer as well: "Where are the notification settings?".
            .. Enumerable.Range(0, Pages.Length).Where(i => (Page)i != Page.Gardening || gardens).SelectMany(i => Pages[i].Tabs is { Length: > 0 } tabs
                ? tabs.Select((t, at) => new SearchEntry(string.Empty, (Page)i, at, string.Empty)).Prepend(new(string.Empty, (Page)i, -1, Pages[i].About)) : [new(string.Empty, (Page)i, -1, Pages[i].About)]),
        ];
        var words = SettingWords().Replace(question, " ");

        // The page is called Notifications, and what comes from it are reminders to many players.
        var reminders = question.Contains("remind", StringComparison.OrdinalIgnoreCase);
        var found = Nearest.Of(words, all, e => e.Label.Length > 0 ? e.Label : $"{(e.Page == Page.Notifications && reminders ? "Reminders" : Pages[(int)e.Page].Name)} {TabName(e)}".Trim(), e => $"{Pages[(int)e.Page].Name} {TabName(e)} {e.Words}");
        return found.Count == 0 ? [] : [.. found.Where(f => f.Score >= found[0].Score * 0.55).Take(most).Select(f => (f.Item.Label, f.Item.Tab < 0 ? Pages[(int)f.Item.Page].Name : PathOf(f.Item), (Action)(() => Go(f.Item))))];
    }

    // What says that a setting is meant, but not which.
    [GeneratedRegex(@"\b(settings?|options?|preferences|configure|configuration|change|turn(ed)? (on|off)|switch(ed)? (on|off)|enable|disable|stop|set|setup)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SettingWords();

    private static string TabName(SearchEntry e) => Pages[(int)e.Page].Tabs is { Length: > 0 } t ? t[Math.Clamp(e.Tab, 0, t.Length - 1)] : string.Empty;

    private static string PathOf(SearchEntry e) => TabName(e) is { Length: > 0 } tab ? $"{Pages[(int)e.Page].Name} › {tab}" : Pages[(int)e.Page].Name;

    private void Go(SearchEntry e)
    {
        Open(e.Page, Math.Max(0, e.Tab), e.Label.Length == 0 ? null : e.Row ?? e.Label, e.Fold);
        search = string.Empty;
    }

    private const string SearchMenu = "##settings-search";

    /// <summary>The search under the header's button, for a window without a wide side list.</summary>
    private void DrawSearchMenu()
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.SetNextWindowPos(ImGui.GetWindowPos() + new Vector2(ImGui.GetWindowWidth() - (12 * scale), ImGui.GetCursorPosY() - (4 * scale)), ImGuiCond.Always, new Vector2(1, 0));
        ImGui.SetNextWindowSize(new Vector2(300 * scale, 0));
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(12) * scale);
        using var popup = Widgets.Popup(SearchMenu);
        if (!popup)
        {
            return;
        }

        if (ImGui.IsWindowAppearing())
        {
            ImGui.SetKeyboardFocusHere();
        }

        if (SearchInput(ImGui.GetContentRegionAvail().X) || DrawResults())
        {
            ImGui.CloseCurrentPopup();
        }
    }

    // The input; Enter opens the first result. Returns true when a result was opened.
    private bool SearchInput(float width)
    {
        ImGui.SetNextItemWidth(width);
        var enter = Widgets.SearchField("##settings-search-input", "Search settings", ref search, 48, ImGuiInputTextFlags.EnterReturnsTrue);
        if (enter && SearchResults() is { Count: > 0 } results)
        {
            Go(results[0]);
            return true;
        }

        return false;
    }

    // The matches under the box: the row's name, then where it is. Returns true when one was opened.
    private bool DrawResults()
    {
        if (search.Trim().Length == 0)
        {
            return false;
        }

        var results = SearchResults();
        if (results.Count == 0)
        {
            Note("Nothing matches.");
            return false;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var width = ImGui.GetContentRegionAvail().X;
        var size = new Vector2(width, 44 * scale);
        var opened = false;
        for (var i = 0; i < results.Count; i++)
        {
            var entry = results[i];
            var at = ImGui.GetCursorScreenPos();
            var space = (width / scale) - 16;
            if (ImGui.InvisibleButton($"##found-{i}", size))
            {
                Go(entry);
                opened = true;
            }

            if (ImGui.IsItemHovered())
            {
                draw.AddRectFilled(at, at + size, ImGui.GetColorU32(Theme.Surface2), 8 * scale);
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (new Lettering(draw, at).Width(fonts.Medium, entry.Label) > space)
                {
                    // The side list is narrower than the longest names.
                    Widgets.Tooltip(entry.Label);
                }
            }

            Widgets.Outline(at, at + size, 8 * scale);
            var pen = new Lettering(draw, at);
            pen.Write(fonts.Medium, 8, 3, 21, Theme.Text, pen.Fit(fonts.Medium, entry.Label, space));
            pen.Write(fonts.Note, 8, 23, 17, Theme.Muted, pen.Fit(fonts.Note, PathOf(entry), space));
            ImGui.SetCursorScreenPos(at + new Vector2(0, size.Y + (2 * scale)));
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

    /// <summary>Ends a row started with <see cref="FlashBegin"/>: a fading yellow wash over it, down to the cursor.</summary>
    private void FlashEnd(Vector2? start)
    {
        if (start is not { } from)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var fade = (float)Math.Clamp(1 - ((ImGui.GetTime() - flashAt) / 1.8), 0, 1);
        var reach = new Vector2(8 * scale, 0);
        var to = new Vector2(from.X + ImGui.GetContentRegionAvail().X, ImGui.GetCursorScreenPos().Y);
        ImGui.GetWindowDrawList().AddRectFilled(from - reach, to + reach, ImGui.GetColorU32(Theme.WithAlpha(Theme.Accent, 0.24f * fade)), 8 * scale);
    }
}
