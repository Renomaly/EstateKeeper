namespace EstateKeeper.Core.Updates;

/// <summary>One published update and what it brought.</summary>
/// <param name="Release">Increases by one with every stable update; what the "what's new" window compares.</param>
/// <param name="Date">When it was published.</param>
/// <param name="Title">A short name for the update.</param>
/// <param name="Changes">What changed, in plain words for players.</param>
public sealed record ChangelogEntry(int Release, DateOnly Date, string Title, IReadOnlyList<string> Changes);

/// <summary>
/// The history of stable updates, newest first. Add an entry (with the next <see cref="ChangelogEntry.Release"/>)
/// whenever a stable update is published, so players see it when they next open EstateKeeper.
/// </summary>
public static class Changelog
{
    public static IReadOnlyList<ChangelogEntry> Entries { get; } =
    [
        new(4, new DateOnly(2026, 12, 10), "Live plot data, the PaissaHouse way",
        [
            "Live plot data now stays connected to PaissaDB and receives changes as they happen, the way the PaissaHouse website does, instead of asking for whole worlds every few minutes. Counts update sooner and PaissaDB does far less work.",
            "Projected odds learn faster: final lottery counts from every world on your data centre are kept, not just your watched worlds. They already arrive over the live connection, so nothing extra is downloaded.",
            "Type /estate backtest to check EstateKeeper's projections against your own finished lotteries. It saves a report in EstateKeeper's data folder.",
            "EstateKeeper now also learns how bidding grows from running entry counts on every world in your data centre, taken from the live connection it already has.",
            "Smarter projected entries: EstateKeeper learns how bidding builds up through each lottery (including plots that usually get a late rush), trusts the current count more as the close nears, and allows for counts that are a few hours old. Plots now show \"Accelerating\", \"Slower than expected\" or \"Late surge expected\" when that applies.",
            "Clearer odds: each plot shows its last reported entries and how old they are, projected final entries as a range, your current odds and projected odds at the close. Click the odds line for full details, prediction confidence and what the prediction is based on.",
            "Plot details now show how many comparable plots are open this period and point out unusual periods, such as far more or fewer plots than usual, or the only plot of its kind. EstateKeeper records what's on offer each period and will adjust projections for it only once finished lotteries show that helps.",
            "Add your own entries to a plot's odds: several characters or your Free Company, entries you still plan to make, and whether the count already includes them, so nothing is counted twice.",
            "The Lottery tab now keeps your record: successful and unsuccessful entries, your win rate, and a breakdown per character.",
            "Right-click any plot and choose Lottery history to see every past lottery EstateKeeper knows for it, with dates and final entry counts.",
            "Settings > Predictions explains in plain words how projected entries and odds are worked out and what the labels mean.",
            "Live plot data is now always on, so open plots, entry counts and odds work straight away. There's no switch any more; Settings > Live data shows the connection and has a Reconnect button.",
            "The Plots tab is now a ranked list of housing opportunities: best projected odds first, one plain reason per plot (such as lower competition than comparable plots, or accelerating bidding), and new ways to sort, including lowest projected competition, best odds within budget and relocation opportunities. Plots your characters can't buy are hidden, and click any plot to see why it's recommended.",
            "Optional watchlist alerts: when a watched plot opens, its projected competition changes a lot, it becomes a favourable opportunity, or another plot fits the same goal with clearly better odds. All off until you turn them on in Settings > Alerts, and limited so they never spam you.",
            "The What's new window now only shows changes you haven't seen yet.",
            "Faster and lighter with a long lottery history: odds are worked out in the background, and the history is kept in its own compact file that's saved every few minutes instead of with every change.",
            "Settings > Advanced shows how much lottery data EstateKeeper has collected, what it has learned from, and how its projections compared with real final counts once there are enough finished lotteries to say. You can also export a diagnostic report or the history as CSV, rebuild the learning data, or clear the history.",
            "A clearer Overview that answers three questions at a glance: what needs your attention (each with where it is and a coloured deadline), how close you are to your housing goals, and the best opportunity for you right now. Active entries, the watchlist, best plots and characters are still there: turn them on with Customize.",
            "Housing goals work like projects: one primary goal and any number of secondary ones, which you can pause, mark completed or archive. Link goals into a path, such as a small FC house now and a large one later, and see each step's progress. Each goal shows spendable gil and lottery deposits apart, which other goals share the same gil, and a Find matching plots button. Deleting a goal now asks first, with an option to archive it instead.",
            "Plot predictions in two layers: the key numbers first (last reported entries, expected final entries, current chance and estimated final chance), with the price, your submitted entries, confidence and a plain-language key insight. Everything technical is under View prediction details.",
            "New in plot details: how busy a plot is expected to be compared with similar plots, similar plots with a better chance, a warning when an early count is likely to grow a lot, a chart of how bidding usually builds up, and how accurate predictions have been once there are finished lotteries to check.",
            "Mark watched plots as Favourite, Would like or Backup, and the entry planner weighs that against the chance.",
            "Entry simulator (Plots tab, or Simulate entries on a plot): try your entries, other players' entries and a late rush, and see whether stacking your entries on one plot or spreading them gives the better chance.",
            "Click straight through to what you need: an entry or result on the Overview opens that entry, a housing goal opens its budget, a demolition warning or chore opens its estate, and a plot opens its details. Clicking an alert pop-up does the same, and the countdown opens the schedule.",
            "More honest demolition timers. A house's timer is marked \"not confirmed\" until EstateKeeper sees a visit, and every date is the earliest the game could demolish it, never a promise that it's safe.",
            "Free Company houses only count visits by characters the game lists as in the company that owns it, and EstateKeeper tells you when none of your characters are members any more or the game stops listing a house.",
            "Record a Square Enix auto-demolition suspension on the Estates tab and the timer stops counting while it lasts, then carries on from the time that was left.",
            "EstateKeeper reads the demolition notice from the game's own Timers window. Once the game has scheduled a demolition, its exact date replaces EstateKeeper's estimate, and it counts visits by every company member, not just yours.",
            "Chances never round up to 100% any more. Very likely wins show \">99%\", a plot nobody else has entered shows \"Currently uncontested\" while entries are open, and 100% only appears once entries have closed with you as the only entrant.",
            "If EstateKeeper can't save (a full disk, or the file open in another program), you now get a warning straight away, a red banner in the window with a Try again button, and a message when saving works again. It keeps retrying every minute.",
            "Predictions are worked out in the background from the start, so opening EstateKeeper never pauses the game. A short note shows while they're being prepared.",
            "A quick setup when you first use EstateKeeper: say whether you're looking for a house, own one, manage a Free Company house or want to relocate, and the Overview and alerts are set up to match. Run it again any time from Settings.",
            "Clearer plot cards: your estimated winning chance comes first, with what it assumes about your entries (\"Assuming you enter once\" until you have some), and eligibility and budget are shown up front. Expected competing entries never include your own.",
        ]),
        new(3, new DateOnly(2026, 12, 9), "Housing goals, smarter odds and a new dashboard",
        [
            "A new Overview dashboard: what needs attention, your entries with deposit, participants and current and closing odds, your watchlist, housing goals, estates and the best plots for your goals.",
            "The Overview puts what matters to you first: your houses and demolition timers if you own one, entries, plots and odds if you're house hunting. Use Customize to hide or reorder sections.",
            "More room for each tab: the big countdown and summary tiles now only show on the Overview. Other tabs show the time left in the period pill at the top, and the header and tabs stay put while you scroll.",
            "Simpler tabs: Entries is now Lottery (entries, results, refunds and history), and Budget and Plan are joined in one Housing Planner tab.",
            "Housing goals: set a goal such as a personal medium house or a small FC house, and EstateKeeper works towards it with a Budget, Furnishings, Strategy and Relocation section. Have as many goals as you like.",
            "A goal's size, ownership, districts and world are used everywhere: its recommended entries, its furnishings, and the Plots tab's \"Show plots for\" buttons, so you only enter them once.",
            "Gil held in lottery deposits is now kept apart from gil you can spend. Budgets show Fully funded, Funded if lottery refunded or Insufficient funds, and how much is committed in lotteries.",
            "Smarter projected odds: EstateKeeper now learns from the plot itself, the same spot in other wards, similar plots, your world and your data centre, trusting each more as evidence builds up. Recent lotteries count for more, and one unusual lottery can't skew a plot.",
            "Plots are tagged Highly sought, Popular, Quiet or Very quiet from their own history, compared only with plots of the same size and buyers.",
            "More trustworthy odds: entry counts are checked before they're kept. Counts from an earlier period, with no time, that go down, or off the lottery schedule are left out, and only final counts seen after entries close are learned from. Settings > Live data shows what the history holds.",
            "New Plots tab: your watchlist and the open plot browser now have their own tab, sorted by best odds, cheapest, newest or location, with projected odds at the close on every lottery plot.",
            "Right-click any plot to travel there in one click with Lifestream (which uses vnavmesh), or to copy its address.",
            "New Privacy page in Settings: what EstateKeeper stores, what it reads from the game, and what it fetches from the internet.",
            "Notification settings split by lottery entry, lottery results and property, with alerts when a period begins, a sound option, and \"only notify me about relevant lottery activity\".",
            "Alerts you missed while logged out are shown when you next log in, once per deadline.",
            "Entry strategy (in the Planner tab): the entry planner suggests which plot each of your characters should enter for the best chance that at least one wins, within the gil you want to deposit.",
            "The planner warns when one service account would try for more than one private house on the same world, or already owns one there. Free Company houses are counted separately, and moving a house is planned as a relocation.",
            "Projected odds: entry counts are estimated for when entries close. They get more accurate with every entry period, learning how busy each plot and each kind of plot (district, size and buyers) gets, and plots that draw a crowd or stay quiet are marked Popular or Quiet.",
            "Relocation planner: what moving a house costs after the refund, and which furnishings wouldn't come along.",
            "Goals & budgets (in the Planner tab): see the gil on each character and their retainers, read automatically. Open a summoning bell to include retainers.",
            "Set savings goals for a plot or an apartment. Pick the plot size and one of its five prices, and the construction permit is added for you.",
            "Lottery deposits you'll get back, extra costs and your furnishing wishlist all count towards a budget.",
            "Furnishing wishlist: search any furnishing, click it to add it, and track how many you want and have.",
            "Market board prices from Universalis for the world you pick (your home world by default), with the cheapest price elsewhere in your region.",
            "Gil amounts are typed and shown in full, with commas added as you type.",
            "Times show in your own local time, without a time zone label.",
            "Tidier buttons in Recommended plugins, and icon buttons no longer get cut off.",
        ]),
        new(2, new DateOnly(2026, 12, 9), "Your estates",
        [
            "Tracks the houses, apartments and chambers your characters own, and when each was last visited.",
            "Warnings at 30, 40 and 44 days without a visit, before a house can be demolished at 45.",
            "Upkeep chores such as watering the garden, with reminders.",
            "Recommended plugins in Settings, with buttons to install them.",
        ]),
        new(1, new DateOnly(2026, 12, 9), "First release",
        [
            "Lottery countdown with alerts before entries and results close.",
            "Record lottery entries for all your characters, and see the full lottery schedule.",
            "Reads For Sale placards: add a plot to your watchlist or record your entry in one click.",
            "Reminders when results are in, before a won plot must be claimed, and before a refund expires.",
        ]),
    ];

    /// <summary>Gets the newest release number.</summary>
    public static int Latest => Entries.Max(e => e.Release);

    /// <summary>Gets a short, stable key for one change line, so a line added to an update can be told apart from ones already seen.</summary>
    public static string Key(string change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(change));
        return Convert.ToHexString(hash, 0, 6);
    }

    /// <summary>Gets the keys of every change in the newest update.</summary>
    public static IReadOnlyList<string> LatestKeys() => Entries.First(e => e.Release == Latest).Changes.Select(Key).ToList();

    /// <summary>Gets the updates after <paramref name="lastSeen"/>, newest first.</summary>
    public static IReadOnlyList<ChangelogEntry> Since(int lastSeen) =>
        Entries.Where(e => e.Release > lastSeen).OrderByDescending(e => e.Release).ToList();

    /// <summary>
    /// Gets only what the player hasn't seen, newest first: whole updates after <paramref name="seenRelease"/>, and in
    /// the newest update only lines whose keys aren't in <paramref name="seenKeys"/> (lines added since it was last
    /// shown). Updates with nothing new are left out, so this is empty when everything has been seen.
    /// </summary>
    public static IReadOnlyList<ChangelogEntry> Unseen(int? seenRelease, IReadOnlyCollection<string>? seenKeys)
    {
        var seen = seenRelease ?? 0;
        var keys = seenKeys ?? [];
        return Entries
            .Where(e => e.Release >= seen)
            .Select(e => e.Release > seen ? e : e with { Changes = e.Release == Latest ? e.Changes.Where(c => !keys.Contains(Key(c))).ToList() : [] })
            .Where(e => e.Changes.Count > 0)
            .OrderByDescending(e => e.Release)
            .ToList();
    }
}
