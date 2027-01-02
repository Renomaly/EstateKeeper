using System.Numerics;
using Dalamud.Configuration;
using EstateKeeper.Core.Look;

namespace EstateKeeper;

/// <summary>Player settings. Tracked game data lives in a separate file; see <see cref="Core.Storage.EstateData"/>.</summary>
[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    /// <inheritdoc/>
    public int Version { get; set; } = 1;

    /// <summary>
    /// Gets or sets a new value at every save. Stable 0.1.0.349 and earlier drop it, so a settings file without it was
    /// last saved by one of them, and the settings they dropped are put back from the safety copy.
    /// </summary>
    public string? SaveStamp { get; set; }

    /// <summary>
    /// Gets or sets settings written by a newer EstateKeeper that this version doesn't know. They are saved back as they
    /// were, so going back to an older version and forward again loses no settings.
    /// </summary>
    [Newtonsoft.Json.JsonExtensionData]
    public IDictionary<string, Newtonsoft.Json.Linq.JToken>? NewerSettings { get; set; }

    /// <summary>
    /// Takes every setting this version knows out of <see cref="NewerSettings"/>. A read-only setting saved by an
    /// earlier build ("AlertsReachPlayer") can't be set when loading, so it landed there and was then saved twice;
    /// Renomaly's log, 2026-12-16: the file with the name twice stopped the plugin from loading. Returns whether
    /// anything was taken out, so the file can be saved clean.
    /// </summary>
    public bool KeepOnlyUnknownSettings()
    {
        if (NewerSettings is not { } newer)
        {
            return false;
        }

        var removed = false;
        foreach (var property in typeof(Configuration).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            removed |= newer.Remove(property.Name);
        }

        if (newer.Count == 0)
        {
            NewerSettings = null;
        }

        return removed;
    }

    /// <summary>Gets or sets the worlds whose housing EstateKeeper follows.</summary>
    public List<string> WatchedWorlds { get; set; } = [];

    /// <summary>
    /// Gets or sets whether the watched worlds have been started. A fresh install starts with the logged-in character's
    /// home world (Renomaly, 2026-12-12), not a fixed world.
    /// </summary>
    public bool WorldsSeeded { get; set; }

    /// <summary>Gets or sets where the main window opens: where it was left, or always in one place (Renomaly, 2026-12-23).</summary>
    public Core.Dashboard.OpensAt OpensAt { get; set; }

    /// <summary>Gets or sets the names of the main window's pages, the one open last first (see <see cref="Core.Dashboard.Places"/>).</summary>
    public List<string> RecentPages { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether deadline alerts print to chat.</summary>
    public bool AlertsInChat { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether deadline alerts show as toasts.</summary>
    public bool AlertsAsToast { get; set; } = true;

    /// <summary>Gets or sets the corner of the screen EstateKeeper's alert pop-ups stack in.</summary>
    public AlertCorner AlertCorner { get; set; } = AlertCorner.BottomRight;

    /// <summary>
    /// Gets or sets where the player dragged the pop-ups, as a part of the screen from 0 to 1, or null for the corner itself.
    /// The corner is then the nearest one, which says how they stack (see <see cref="Core.Notifications.AlertPlace"/>).
    /// </summary>
    public System.Numerics.Vector2? AlertSpot { get; set; }

    /// <summary>Gets or sets whether the floating Directory button is on screen.</summary>
    public bool DirectoryButton { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the Chores list leaves out the suggested chores that tick themselves.</summary>
    public bool HideSuggestedChores { get; set; }

    /// <summary>Gets or sets a value indicating whether the Chores on Homes are folded away, so that only how many are done shows.</summary>
    public bool ChoresFolded { get; set; }

    /// <summary>Gets or sets a value indicating whether the floating Address Book button hides in duties and combat.</summary>
    public bool DirectoryButtonHideInDuty { get; set; } = true;

    /// <summary>Gets or sets whether the Directory button stays where it is.</summary>
    public bool DirectoryButtonLocked { get; set; }

    /// <summary>Gets or sets where the Directory button sits on screen, or null for its starting place.</summary>
    public System.Numerics.Vector2? DirectoryButtonPosition { get; set; }

    /// <summary>Gets or sets when the garden button is on screen.</summary>
    public GardenButtonShown GardenButton { get; set; } = GardenButtonShown.OnEstate;

    /// <summary>Gets or sets a value indicating whether the garden button stays where it is.</summary>
    public bool GardenButtonLocked { get; set; }

    /// <summary>Gets or sets where the garden button sits on screen, or null for beside the Address Book's.</summary>
    public System.Numerics.Vector2? GardenButtonPosition { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether EstateKeeper may water, harvest, plant and fertilize for the player. Off until
    /// they turn it on: "Automatic gardening is disabled by default" (Renomaly, 2026-12-26). The choices below are kept
    /// while it's off.
    /// </summary>
    public bool AutomaticGardening { get; set; }

    /// <summary>Gets or sets a value indicating whether automatic gardening waters.</summary>
    public bool GardeningWaters { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether automatic gardening harvests.</summary>
    public bool GardeningHarvests { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether automatic gardening plants the crop chosen for free beds, which uses up seeds and soil.</summary>
    public bool GardeningPlants { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether automatic gardening fertilizes, which uses up Fish Meal.</summary>
    public bool GardeningFertilizes { get; set; } = true;

    /// <summary>Gets or sets what a soil may be worth, in gil, before the player is asked about using it in free beds.</summary>
    public int GardeningSoilUpTo { get; set; } = 1_000;

    /// <summary>Gets or sets when automatic gardening starts.</summary>
    public Core.Gardening.TendStart GardeningStarts { get; set; }

    /// <summary>Gets what automatic gardening may do.</summary>
    public Core.Gardening.TendChoices GardeningChoices() => new(GardeningWaters, GardeningHarvests, GardeningPlants, GardeningFertilizes);

    /// <summary>Gets or sets a value indicating whether to alert when an entry period begins.</summary>
    public bool AlertEntryOpens { get; set; }

    /// <summary>Gets or sets a value indicating whether to alert 24 hours before entries close.</summary>
    public bool AlertEntryCloseDay { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to alert 1 hour before entries close.</summary>
    public bool AlertEntryCloseHour { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to alert when the results period begins.</summary>
    public bool AlertResultsOpen { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to alert 24 hours before results close.</summary>
    public bool AlertResultsCloseDay { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to alert 1 hour before results close.</summary>
    public bool AlertResultsCloseHour { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to remind about a winning entry that hasn't been claimed.</summary>
    public bool AlertUnclaimedWin { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to remind about a refund that hasn't been collected.</summary>
    public bool AlertUncollectedRefund { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to alert when a watched plot opens for entries (optional, off by default).</summary>
    public bool AlertWatchedOpens { get; set; }

    /// <summary>Gets or sets a value indicating whether to alert when a watched plot's projected competition falls or rises materially.</summary>
    public bool AlertWatchedCompetition { get; set; }

    /// <summary>Gets or sets a value indicating whether to alert when a watched plot becomes a favourable opportunity.</summary>
    public bool AlertWatchedFavourable { get; set; }

    /// <summary>Gets or sets a value indicating whether to alert when another open plot matches the same preferences with clearly better odds.</summary>
    public bool AlertBetterMatch { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether saved searches with their bell on alert about new matching plots
    /// (Renomaly's saved search alerts, 2026-12-17). On by default: each bell is the player's own choice.
    /// </summary>
    public bool SavedSearchAlerts { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether items still needed alert when they get cheaper on the market board
    /// (Renomaly's wishlist price drop alerts, 2026-12-18; mock-up estatekeeper/price-drop-alerts-concept.png). On by default.
    /// </summary>
    public bool PriceDropAlerts { get; set; } = true;

    /// <summary>Gets or sets how much cheaper than the price in the list an item must be to alert, in percent.</summary>
    public int PriceDropPercent { get; set; } = Core.Money.PriceDrops.DefaultPercent;

    /// <summary>Gets or sets where price drop alerts look: home world, home data centre or the whole region.</summary>
    public Core.Money.PriceDropScope PriceDropScope { get; set; } = Core.Money.PriceDropScope.Region;

    /// <summary>Gets the watchlist opportunity alerts the player chose.</summary>
    public Core.Planning.OpportunityAlertChoices OpportunityChoices() =>
        new(AlertWatchedOpens, AlertWatchedCompetition, AlertWatchedFavourable, AlertBetterMatch);

    /// <summary>Gets or sets a value indicating whether a sound plays when someone arrives at or leaves your home while you're inside.</summary>
    public bool VisitorAlerts { get; set; }

    /// <summary>Gets or sets a value indicating whether visitor alerts sound when someone arrives.</summary>
    public bool VisitorArrivals { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether visitor alerts sound when someone leaves.</summary>
    public bool VisitorDepartures { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether visitor alerts also name the player in chat (only you see it).</summary>
    public bool VisitorChat { get; set; }

    /// <summary>Gets or sets a value indicating whether alerts also play a sound.</summary>
    public bool AlertsWithSound { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether quiet hours are on (Renomaly approved estatekeeper/quiet-hours-concept.png,
    /// 2026-12-18): during them background alerts make no sound and don't pop up. Off by default.
    /// </summary>
    public bool QuietHours { get; set; }

    /// <summary>Gets or sets when quiet hours start, in minutes after local midnight.</summary>
    public int QuietStart { get; set; } = 22 * 60;

    /// <summary>Gets or sets when quiet hours end, in minutes after local midnight. Earlier than the start runs past midnight.</summary>
    public int QuietEnd { get; set; } = 8 * 60;

    /// <summary>Gets or sets the days quiet hours start on.</summary>
    public Core.Notifications.QuietDays QuietDays { get; set; } = Core.Notifications.QuietDays.All;

    /// <summary>Gets or sets the kinds of alert that still sound and pop up during quiet hours.</summary>
    public Core.Notifications.QuietPass QuietLetThrough { get; set; } = Core.Notifications.QuietPass.HomeAtRisk;

    /// <summary>Gets or sets a value indicating whether one catch-up card lists the alerts held back when quiet hours end.</summary>
    public bool QuietCatchUp { get; set; } = true;

    /// <summary>Gets or sets "Not tonight": quiet hours don't apply before this time.</summary>
    public DateTimeOffset? QuietSkippedUntil { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether one summary card is shown at login (Renomaly approved
    /// estatekeeper/login-summary-concept.png, 2026-12-16). Alerts missed while offline are folded into it.
    /// </summary>
    public bool LoginSummary { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the login summary covers claims, refunds and results.</summary>
    public bool LoginSummaryLottery { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the login summary covers changes to watched plots.</summary>
    public bool LoginSummaryWatchlist { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the login summary covers homes at risk, due chores and gardens.</summary>
    public bool LoginSummaryHomes { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the login summary covers an interrupted shopping run.</summary>
    public bool LoginSummaryShopping { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the login summary also shows when nothing needs the player.</summary>
    public bool LoginSummaryWhenCaughtUp { get; set; }

    /// <summary>Gets what the login summary covers, from its switches.</summary>
    public Core.Dashboard.SummarySections SummarySections() =>
        (LoginSummaryLottery ? Core.Dashboard.SummarySections.Lottery : 0)
        | (LoginSummaryWatchlist ? Core.Dashboard.SummarySections.Watchlist : 0)
        | (LoginSummaryHomes ? Core.Dashboard.SummarySections.Homes : 0)
        | (LoginSummaryShopping ? Core.Dashboard.SummarySections.Shopping : 0);

    /// <summary>
    /// Gets or sets a value indicating whether lottery alerts only fire when they matter: entry reminders
    /// while a character still hasn't entered, and results reminders while an entry is waiting on results or a claim.
    /// </summary>
    public bool OnlyRelevantAlerts { get; set; } = true;

    /// <summary>
    /// Gets a value indicating whether live plot data from PaissaDB is used. Always on since EstateKeeper switched to
    /// PaissaDB's websocket, as its maintainer asked (2026-12-10). Older saved settings that had it off are ignored.
    /// </summary>
    [Newtonsoft.Json.JsonIgnore]
    public bool LivePlotData => true;

    /// <summary>
    /// Gets or sets the newest changelog release the player has seen, or null before EstateKeeper
    /// first decides (a fresh install sees nothing; someone updating sees the latest update).
    /// </summary>
    public int? SeenRelease { get; set; }

    /// <summary>Gets or sets the player's own order of the sections of Release 16's Overview (no longer used, kept for going back to it).</summary>
    public List<Core.Dashboard.DashboardSection>? DashboardOrder { get; set; }

    /// <summary>Gets or sets Overview sections hidden with an older version (no longer used, kept for going back to it).</summary>
    public List<Core.Dashboard.DashboardSection>? HiddenDashboard { get; set; }

    /// <summary>Gets or sets the sections of Release 16's Overview the player chose to show or hide (no longer used, kept for going back to it).</summary>
    public Dictionary<Core.Dashboard.DashboardSection, bool>? DashboardChoices { get; set; }

    /// <summary>Gets or sets the keys of the newest update's changes already shown, so lines added to it later show up as new.</summary>
    public List<string>? SeenChanges { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the player has seen where Release 16's pages are now. Who installs
    /// EstateKeeper later never knew them, so it's on from the start for them.
    /// </summary>
    public bool KnowsWhatMoved { get; set; }

    /// <summary>Gets or sets the world wishlist prices come from, or null for the current character's home world.</summary>
    public string? PriceWorld { get; set; }

    /// <summary>Gets or sets a value indicating whether to warn at 30, 40 and 44 days without a visit.</summary>
    public bool DemolitionWarnings { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether a screenshot taken soon after opening a watched plot's placard offers to attach it.</summary>
    public bool OfferPlotPhotos { get; set; } = true;

    /// <summary>
    /// Gets or sets the plot details sections the player has flipped from their default (Your notes starts open, the rest folded).
    /// </summary>
    public List<string> DetailsFoldsToggled { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether to warn at 30 days without a visit.</summary>
    public bool DemolitionWarn30 { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to warn at 40 days without a visit.</summary>
    public bool DemolitionWarn40 { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to warn at 44 days without a visit.</summary>
    public bool DemolitionWarn44 { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to tell the player two hours before their crops wilt.</summary>
    public bool GardenBeforeWilting { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to tell the player when their crops wilt.</summary>
    public bool GardenWilting { get; set; }

    /// <summary>Gets or sets a value indicating whether to tell the player three hours before their crops can die.</summary>
    public bool GardenBeforeDying { get; set; } = true;

    /// <summary>Gets or sets when to tell the player that crops can be harvested.</summary>
    public Core.Gardening.HarvestReminder GardenHarvest { get; set; }

    /// <summary>Gets or sets a value indicating whether to tell the player once a day that a bed is empty.</summary>
    public bool GardenEmptyBeds { get; set; }

    /// <summary>Gets or sets a value indicating whether a garden gets one reminder rather than one for each crop.</summary>
    public bool GardenOneReminder { get; set; } = true;

    /// <summary>Gets what the player wants to be told about their gardens.</summary>
    public Core.Gardening.GardenReminderChoices GardenReminders() =>
        new(GardenBeforeWilting, GardenWilting, GardenBeforeDying, GardenHarvest, GardenEmptyBeds, GardenOneReminder);

    /// <summary>
    /// Gets or sets a value indicating whether setup left demolition warnings off because the player had no house yet. They
    /// come on with the first one. Null until it's known: setup didn't say in versions before Release 17.
    /// </summary>
    public bool? WarnFromFirstHouse { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether setup left the lottery's reminders off because the player wasn't after a plot.
    /// The ones about an entry come on with the first one. Null until it's known, as above.
    /// </summary>
    public bool? RemindFromFirstEntry { get; set; }

    /// <summary>
    /// Has what is off wait for the first house or entry, for who went through setup in a version that didn't say. Who has
    /// one already keeps what they have: they may have turned it off themselves.
    /// </summary>
    /// <param name="house">Whether the player has a house that can be demolished.</param>
    /// <param name="entered">Whether one of their characters has ever entered in a lottery.</param>
    public void WaitForWhatIsOff(bool house, bool entered)
    {
        if (SetupDone)
        {
            WarnFromFirstHouse ??= !house && !DemolitionWarnings;
            RemindFromFirstEntry ??= !entered && !RemindsOfEntries;
        }
    }

    private bool RemindsOfEntries => AlertResultsOpen || AlertResultsCloseDay || AlertResultsCloseHour || AlertUnclaimedWin || AlertUncollectedRefund;

    /// <summary>Turns on what setup left off for want of a house or an entry, once there is one.</summary>
    /// <param name="house">Whether the player has a house that can be demolished.</param>
    /// <param name="entered">Whether one of their characters has entered in this lottery.</param>
    /// <returns>Whether the demolition warnings came on, and whether the reminders about an entry did.</returns>
    public (bool Warnings, bool Reminders) TurnOnWhatIsNeeded(bool house, bool entered)
    {
        var (warnings, reminders) = (false, false);
        if (house && WarnFromFirstHouse == true)
        {
            WarnFromFirstHouse = false;
            if (!DemolitionWarnings && (DemolitionWarn30 || DemolitionWarn40 || DemolitionWarn44))
            {
                DemolitionWarnings = warnings = true;
            }
        }

        if (entered && RemindFromFirstEntry == true)
        {
            RemindFromFirstEntry = false;
            if (!RemindsOfEntries)
            {
                AlertResultsOpen = AlertResultsCloseDay = AlertResultsCloseHour = AlertUnclaimedWin = AlertUncollectedRefund = reminders = true;
            }
        }

        return (warnings, reminders);
    }

    /// <summary>Gets or sets a value indicating whether the first-time setup wizard was finished or dismissed.</summary>
    public bool SetupDone { get; set; }

    /// <summary>
    /// Gets or sets how far from the right and the top of each window its bar was put when the player minimised it, at 100%
    /// UI scale. ImGui keeps where the bar is, but not that, so the window would open a little aside in the next session.
    /// </summary>
    public Dictionary<string, Vector2> BarPlaces { get; set; } = [];

    /// <summary>Gets or sets how many lottery cycles All dates shows (2 to 8).</summary>
    public int ScheduleCycles { get; set; } = 3;

    /// <summary>Gets or sets a value indicating whether opening a For Sale placard asks to add the plot to the watchlist.</summary>
    public bool AskToWatchPlacards { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the Watchlist on the Plots tab is folded away (no longer used: the Watchlist has its own page).</summary>
    public bool WatchlistCollapsed { get; set; }

    /// <summary>Gets or sets a value indicating whether Plots shows cards (two columns) instead of the compact list.</summary>
    public bool PlotsAsCards { get; set; }

    /// <summary>Gets or sets how far above the price shown the shopping run pays on the market board, in percent.</summary>
    public int ShoppingPriceCap { get; set; } = 10;

    /// <summary>Gets or sets the gil the shopping run never spends below (Renomaly, 2026-12-13; editable in Phase 4).</summary>
    public long ShoppingMinGil { get; set; } = 100_000;

    /// <summary>Gets or sets whether retainer and storeroom pieces reduce what a project buys (Renomaly's default: yes).</summary>
    public bool DecorCountRetrieval { get; set; } = true;

    /// <summary>
    /// Gets or sets whether Decorate has already shown the "Which home is this design for?" hint. It shows once, on
    /// the first project opened without a home (Renomaly 2026-12-21: "Hint should only popup once").
    /// </summary>
    public bool DecorHomeHintShown { get; set; }

    /// <summary>Gets or sets whether Import layout also brings in the layout's exterior fixtures (roof, walls, windows, doors, fence…).</summary>
    public bool DecorImportFixtures { get; set; }

    /// <summary>Gets or sets what the last import of a layout with an interior and an exterior brought in; the import window starts on it.</summary>
    public Core.Decorating.LayoutImportChoice DecorImportChoice { get; set; }

    /// <summary>Gets or sets whether pieces placed in another of the player's houses count (default no).</summary>
    public bool DecorCountPlacedElsewhere { get; set; }

    /// <summary>Gets or sets whether other characters' pieces count (default no).</summary>
    public bool DecorCountOtherCharacters { get; set; }

    /// <summary>Gets or sets the most extra pieces a market stack may add beyond the need (default 0).</summary>
    public int ShoppingMaxExcess { get; set; }

    /// <summary>
    /// Gets or sets what another world may charge when a planned listing is gone: 0 keep the planned ceiling, 1 a
    /// limited increase (default), 2 anything within the run's limit (Renomaly, 2026-12-15).
    /// </summary>
    public int ShoppingFallbackRule { get; set; } = 1;

    /// <summary>Gets or sets how far above the price first planned another world may go, in percent (default 25).</summary>
    public int ShoppingFallbackPercent { get; set; } = 25;

    /// <summary>
    /// Gets or sets a value indicating whether a run with full bags hands its purchases to retainers and carries on
    /// (Renomaly, 2026-12-14). Off by default.
    /// </summary>
    public bool ShoppingUseRetainers { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a shopping run first collects the pieces a list needs from the
    /// player's retainers (plan Phase 7; Renomaly approved estatekeeper/retainer-collect-concept.png, 2026-12-15).
    /// </summary>
    public bool ShoppingCollectFromRetainers { get; set; }

    /// <summary>
    /// Gets or sets the retainers a run may hand purchases to, by the game's retainer id (Renomaly, 2026-12-14).
    /// Empty = any retainer with room.
    /// </summary>
    public List<ulong> ShoppingRetainers { get; set; } = [];

    /// <summary>Gets or sets the default shopping strategy: 0 Maximum Savings, 1 Balanced, 2 Fastest (Renomaly approved Balanced, 2026-12-13).</summary>
    public int ShoppingStrategy { get; set; } = 1;

    /// <summary>Gets or sets the default travel scope: 0 home world, 1 home data centre, 2 region.</summary>
    public int ShoppingScope { get; set; } = 2;

    /// <summary>Gets or sets what an extra world must save for Balanced to visit it.</summary>
    public long ShoppingWorldThreshold { get; set; } = 20_000;

    /// <summary>Gets or sets what a data centre transfer must save for Balanced to make it.</summary>
    public long ShoppingTransferThreshold { get; set; } = 100_000;

    /// <summary>Gets or sets worlds a shopping run never visits.</summary>
    public List<string> ShoppingExcludedWorlds { get; set; } = [];

    /// <summary>Gets or sets which of its two pages a project opened on in Release 16's Decorate (no longer used, kept for going back to it).</summary>
    public int DecorProjectView { get; set; }

    /// <summary>Gets or sets the view the Shopping tab opens on: 0 To buy, 1 Plan, 2 Past runs.</summary>
    public int ShoppingListView { get; set; }

    /// <summary>Gets or sets the Shopping tab list last open.</summary>
    public Guid ShoppingLastList { get; set; }

    /// <summary>Gets or sets a value indicating whether the Shopping tab last showed the unsorted wishlist (from Decorate).</summary>
    public bool ShoppingLastUnsorted { get; set; }

    /// <summary>Gets or sets the project that was open last, so its page opens on it again. Empty = the unsorted wishlist, or a home without a project.</summary>
    public Guid DecorLastProject { get; set; }

    /// <summary>Gets or sets the home whose page was open last, or null when it was a project without a home.</summary>
    public Guid? DecorLastHome { get; set; }

    /// <summary>Gets or sets the market data age, in hours, that gets a warning (default 1).</summary>
    public double PriceWarnHours { get; set; } = 1;

    /// <summary>Gets or sets the market data age, in hours, that counts as stale (default 6).</summary>
    public double PriceStaleHours { get; set; } = 6;

    /// <summary>Gets or sets the age, in hours, past which market data is only a historical estimate (default 24).</summary>
    public double PriceHistoricalHours { get; set; } = 24;

    /// <summary>Gets or sets whether Universalis' live feed keeps prices current while a project or run is open (default on).</summary>
    public bool UniversalisLiveFeed { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the shopping run finds shop lines by name instead of item id. Item ids
    /// (values 441 on) were confirmed in game on 2026-12-14, so id is the default; `/estate shopcheck mode name` switches.
    /// </summary>
    public bool ShopLookupByName { get; set; }

    /// <summary>Gets or sets how many values the shop buy callback sends, 3 or 4 (experimental, `/estate shopcheck args`).</summary>
    public int ShopCallbackArgs { get; set; } = 4;

    /// <summary>
    /// Gets or sets a value indicating whether automatic shopping (beta) is switched on in Settings › Shopping. Off for
    /// everyone until they turn it on (Renomaly, 2026-12-16); it only counts once <see cref="AutomaticShoppingAcknowledgedAt"/> is set.
    /// </summary>
    public bool AutomaticShoppingOn { get; set; }

    /// <summary>Gets or sets a value indicating whether the automatic shopping (beta) warning has opened by itself once, after the update or a fresh install.</summary>
    public bool AutomaticShoppingIntroduced { get; set; }

    /// <summary>Gets or sets a value indicating whether the player closed the notice about what only works with the game in English.</summary>
    public bool EnglishOnlyNoticeSeen { get; set; }

    /// <summary>Gets or sets when the player accepted the one-time automatic shopping warning, or null if they never have.</summary>
    public DateTimeOffset? AutomaticShoppingAcknowledgedAt { get; set; }

#if PARTNER_TRIPS
    /// <summary>
    /// Gets or sets a value indicating whether Relicarium may start shopping trips (<see cref="Partners.PartnerTrips"/>).
    /// On from the start (Renomaly, 2027-01-02): a trip still needs automatic shopping, and the player confirms it in Relicarium.
    /// </summary>
    public bool RelicariumShopping { get; set; } = true;

#endif
    /// <summary>Gets or sets a value indicating whether the shopping run returns to the home world when done.</summary>
    public bool ShoppingReturnHome { get; set; } = true;

    /// <summary>Gets or sets how much of each window goes to the picture, and with it how tall rows are (Settings › Appearance).</summary>
    public DisplayOption Display { get; set; }

    /// <summary>Gets or sets the light on the homes' pictures.</summary>
    public PictureLight HomeLight { get; set; }

    /// <summary>Gets or sets a value indicating whether a home's pages take the colours of its district, or one blue everywhere.</summary>
    public bool ColoursFollowHome { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the player's own picture takes the landscape's place on homes that have one.</summary>
    public bool HomeOwnPictures { get; set; }

    /// <summary>Gets or sets a value indicating whether a home's name stands on its picture.</summary>
    public bool HomeShowsName { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether a home's address stands on its picture.</summary>
    public bool HomeShowsAddress { get; set; } = true;

    /// <summary>Gets how the page of a home looks: what was chosen for that home alone, and these settings for the rest.</summary>
    /// <param name="own">The home's own choices, or null when it has none.</param>
    public PageLook LookOf(HomeLook? own) =>
        new PageLook(Display, HomeLight, HomeOwnPictures, HomeShowsName, HomeShowsAddress).For(own);

    /// <summary>Gets or sets a value indicating whether the pictures move: the clouds, and day turning into night.</summary>
    public bool MovingPictures { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the main and shopping run windows stay where they are (Settings › Appearance).</summary>
    public bool WindowsLocked { get; set; }

    /// <summary>Gets or sets a value indicating whether clicks pass through the main and shopping run windows to the game.</summary>
    public bool WindowsClickThrough { get; set; }

    /// <summary>Gets or sets the background opacity of the main and shopping run windows, 0.2 to 1.</summary>
    public float WindowOpacity { get; set; } = 0.98f;

    /// <summary>Gets or sets a value indicating whether the mini window is on. It shows while the main window is closed.</summary>
    public bool MiniWindow { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the mini window comes back when the main window closes. Off, closing that
    /// one closes EstateKeeper (Renomaly, 2026-12-25).
    /// </summary>
    public bool MiniComesBack { get; set; }

    /// <summary>Gets or sets a value indicating whether the mini window is minimised.</summary>
    public bool MiniMinimised { get; set; }

    /// <summary>Gets or sets the places whose lines are folded away in the mini window. A saved list is added to this one, so it starts empty.</summary>
    public List<Core.Dashboard.MainPlace> MiniFolded { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether the mini window shows in duties too.</summary>
    public bool MiniInDuties { get; set; }

    /// <summary>Gets or sets a value indicating whether the mini window stays where it is.</summary>
    public bool MiniLocked { get; set; }

    /// <summary>Gets or sets a value indicating whether clicks pass through the mini window to the game.</summary>
    public bool MiniClickThrough { get; set; }

    /// <summary>Gets or sets the background opacity of the mini window, 0.2 to 1.</summary>
    public float MiniOpacity { get; set; } = 0.98f;

    /// <summary>Gets or sets a value indicating whether Caretaker answers questions, called by its face in the window's header.</summary>
    public bool Caretaker { get; set; } = true;

    /// <summary>Gets or sets how large Caretaker is, in percent of how it comes.</summary>
    public int CaretakerSize { get; set; } = 100;

    /// <summary>Gets or sets a value indicating whether Caretaker has told the player who it is, and that it can be carried around.</summary>
    public bool CaretakerMet { get; set; }

    /// <summary>Gets or sets a value indicating whether Caretaker stands there without its field for questions, until it's clicked.</summary>
    public bool CaretakerQuiet { get; set; }

    /// <summary>Gets or sets where the player put Caretaker's feet on the screen, or null for beside the window.</summary>
    public System.Numerics.Vector2? CaretakerAt { get; set; }

    /// <summary>Gets or sets where Caretaker's own corner is on the screen, or null while it has none.</summary>
    public System.Numerics.Vector2? CaretakerCorner { get; set; }

    /// <summary>Gets or sets what the player told Caretaker to call them, or null. It never belongs in a log or a bug report.</summary>
    public string? CaretakerCallsYou { get; set; }

    /// <summary>Gets or sets the favourite crop the player told Caretaker, or null. It never belongs in a log or a bug report.</summary>
    public string? CaretakerFavouriteCrop { get; set; }

    /// <summary>Gets or sets a value indicating whether Caretaker brings reminders itself, in place of the pop-ups.</summary>
    public bool CaretakerBrings { get; set; }

    /// <summary>Gets or sets a value indicating whether Caretaker dresses up while one of the game's yearly events runs.</summary>
    public bool CaretakerOutfits { get; set; } = true;

    /// <summary>Gets or sets the colour of Caretaker's bubble.</summary>
    public CaretakerColour CaretakerColour { get; set; }

    /// <summary>Gets or sets when one of Caretaker's settings last changed, in milliseconds since 1970. The last change counts in every plugin that shares it.</summary>
    public long CaretakerChangedAt { get; set; }

    /// <summary>Gets or sets when the single ones changed, as Caretaker's shared code writes it, or null. Of each setting, the last change counts.</summary>
    public string? CaretakerChangeTimes { get; set; }

    /// <summary>Gets or sets a value indicating whether the main window hides while a shopping run goes.</summary>
    public bool ShoppingHideMain { get; set; } = true;

    /// <summary>Gets or sets the old grouping (0 none, 1 cheapest world, 2 data centre, 3 where to get it); kept so older builds still read it.</summary>
    public int DecorGroupBy { get; set; } = 1;

    /// <summary>Gets or sets the old grouping of a project's furnishings; kept so older builds still read it.</summary>
    public int DecorGrouping { get; set; }

    /// <summary>Gets or sets what the old checklist of furnishings was sorted by; kept so older builds still read it.</summary>
    public int DecorChecklistSort { get; set; }

    /// <summary>Gets or sets what the furnishings a project is missing are sorted by.</summary>
    public Core.Decorating.FurnishingSort MissingSort { get; set; }

    /// <summary>Gets or sets the Furnishings checklist's optional columns, all off by default (see MainWindow.ChecklistColumn).</summary>
    public int DecorColumns { get; set; }

    /// <summary>Gets or sets whether the Shopping Planner's acquisition breakdown is open (folded by default).</summary>
    public bool ShoppingBreakdownExpanded { get; set; }

    /// <summary>Gets or sets how a Decorate project's items are sorted: 0 name, 1 price, 2 cost to finish.</summary>
    public int DecorSortBy { get; set; } = 2;

    /// <summary>
    /// Gets or sets how Plots is laid out, as last picked (null: from <see cref="PlotsAsCards"/> for older settings, else
    /// the list).
    /// </summary>
    public PlotsView? PlotsView { get; set; }

    /// <summary>
    /// Gets how Plots is laid out now. Table and Split are one list since Renomaly's choice of 2026-12-30; a saved Split stays
    /// as it is until the player picks a layout, for a return to an older version.
    /// </summary>
    internal PlotsView PlotsShownAs =>
        (PlotsView ?? (PlotsAsCards ? EstateKeeper.PlotsView.Comfortable : EstateKeeper.PlotsView.Table)) == EstateKeeper.PlotsView.Comfortable
            ? EstateKeeper.PlotsView.Comfortable
            : EstateKeeper.PlotsView.Table;

    /// <summary>Gets or sets the watched plots on the Compare page, up to three (null: the first three watched).</summary>
    public List<Guid>? ComparePlots { get; set; }

    /// <summary>Gets or sets how the Watchlist is sorted.</summary>
    public Core.Watchlist.WatchlistSort WatchlistSort { get; set; }

    /// <summary>Gets or sets the crop the player chose last under Create growing plan: its row in the game's GardeningSeed sheet.</summary>
    public int CrossTarget { get; set; } = 50;

    /// <summary>Gets or sets how many of it are wanted.</summary>
    public int CrossWanted { get; set; } = 10;

    /// <summary>Gets or sets a value indicating whether only its seeds are wanted, and not the crops.</summary>
    public bool CrossSeedsOnly { get; set; }

    /// <summary>Gets or sets a value indicating whether the plan has no end, and keeps growing the crop until the player stops it.</summary>
    public bool CrossKeeps { get; set; }

    /// <summary>Gets or sets a value indicating whether a plan that keeps growing uses the player's flowerpots too.</summary>
    public bool CrossPots { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the player gathers a plan's seeds and soils themselves where that's possible, and doesn't buy them.</summary>
    public bool CrossGathers { get; set; }

    /// <summary>Gets or sets a value indicating whether Gather &amp; Chill gathers them for the player.</summary>
    public bool CrossGathersForMe { get; set; }

    /// <summary>Gets or sets how a new plan fertilises its crops, or null until the player chooses. With automatic gardening the plan decides then.</summary>
    public Core.Gardening.CrossFeeding? CrossFeeds { get; set; }

    /// <summary>Gets or sets the Guide's suggestions that the player doesn't want, by what each is remembered by.</summary>
    public List<string> GuideHidden { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether the player has read what it means to let another plugin gather.</summary>
    public bool GatheringNoticed { get; set; }

    /// <summary>Gets or sets which watched world the Plots page shows, when more than one is watched (null: the first).</summary>
    public string? PlotsWorld { get; set; }

    /// <summary>
    /// Gets or sets the Plots preset the player last picked or saved (null: none, or Clear all), so the Presets button
    /// still names it, and says when it's been edited, after a reload (QA on PR 54).
    /// </summary>
    public string? PlotsPresetName { get; set; }

    /// <summary>Gets or sets the kind of <see cref="PlotsPresetName"/> (built-in, from a goal, or saved).</summary>
    public Core.Planning.PresetKind PlotsPresetKind { get; set; }

    /// <summary>Gets the lottery alerts the player chose.</summary>
    public Core.Lottery.AlertChoices AlertChoices() => new(
        AlertEntryOpens,
        Leads(AlertEntryCloseDay, AlertEntryCloseHour),
        AlertResultsOpen,
        Leads(AlertResultsCloseDay, AlertResultsCloseHour));

    /// <summary>Gets how long before a won plot's claim deadline to remind.</summary>
    public IReadOnlyCollection<TimeSpan> ClaimLeads() => AlertUnclaimedWin ? [TimeSpan.FromDays(1), TimeSpan.FromHours(1)] : [];

    /// <summary>Gets the player's quiet hours.</summary>
    public Core.Notifications.QuietSchedule QuietSchedule() => new(QuietHours, QuietStart, QuietEnd, QuietDays, QuietSkippedUntil);

    /// <summary>Gets a value indicating whether any alert can reach the player.</summary>
    [Newtonsoft.Json.JsonIgnore]
    public bool AlertsReachPlayer => AlertsInChat || AlertsAsToast || AlertsWithSound;

    private static List<TimeSpan> Leads(bool day, bool hour)
    {
        var leads = new List<TimeSpan>(2);
        if (day)
        {
            leads.Add(TimeSpan.FromDays(1));
        }

        if (hour)
        {
            leads.Add(TimeSpan.FromHours(1));
        }

        return leads;
    }
}

/// <summary>The layouts of the Plots page.</summary>
public enum PlotsView
{
    /// <summary>The list: one row per plot over the full width, with the open plot's details beside it.</summary>
    Table = 0,

    /// <summary>Cards view: plot cards in as many columns as fit.</summary>
    Comfortable = 1,

    /// <summary>The list with a plot's details always beside it, until 2026-12-30. Only in older settings; shown as the list.</summary>
    Split = 2,
}

/// <summary>When the garden button is on screen (Renomaly's three choices, 2026-12-24). Saved as a number.</summary>
public enum GardenButtonShown
{
    /// <summary>Never.</summary>
    Never,

    /// <summary>On the plot and inside a home with a garden.</summary>
    OnEstate,

    /// <summary>Everywhere.</summary>
    Always,
}

/// <summary>Which corner of the screen EstateKeeper's alerts stack in.</summary>
public enum AlertCorner
{
    /// <summary>Bottom right (default).</summary>
    BottomRight,

    /// <summary>Top right.</summary>
    TopRight,

    /// <summary>Bottom left.</summary>
    BottomLeft,

    /// <summary>Top left.</summary>
    TopLeft,
}
