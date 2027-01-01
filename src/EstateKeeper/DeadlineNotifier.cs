using Dalamud.Interface;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Prediction;
using EstateKeeper.Windows;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look.Props;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Notifications;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Travel;

namespace EstateKeeper;

/// <summary>Checks for due lottery deadline alerts about once a minute and shows them.</summary>
internal sealed class DeadlineNotifier
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);

    private readonly Plugin plugin;
    private readonly EstateStore store;
    private readonly Configuration configuration;
    private readonly Action<NavTarget> open;
    private readonly Action<AlertToast> post;
    private static readonly TimeSpan OpportunityInterval = TimeSpan.FromMinutes(5);

    private DateTimeOffset nextCheck = DateTimeOffset.MinValue;
    private DateTimeOffset nextOpportunityCheck = DateTimeOffset.MinValue;
    private DateTimeOffset nextSearchCheck = DateTimeOffset.MinValue;

    /// <summary>How soon after login the summary shows, and the longest it waits for live plot counts.</summary>
    private static readonly TimeSpan SummaryDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan SummaryWait = TimeSpan.FromSeconds(25);

    /// <summary>The summary isn't shown again within this long (switching characters, a quick relog).</summary>
    private static readonly TimeSpan SummaryQuiet = TimeSpan.FromHours(1);

    private bool sessionChecked;
    private bool noticed;
    private DateTimeOffset? summaryFrom;
    private DateTimeOffset summaryGiveUpAt;
    private DateTimeOffset nextSummaryLook;
    private TimeSpan? summaryAway;
    private readonly List<string> summaryMissed = [];

    // When the gardens were last looked at, by their own clock.
    private DateTimeOffset? gardensLookedAt;

    public DeadlineNotifier(Plugin plugin, Action<NavTarget> open, Action<AlertToast> post)
    {
        this.plugin = plugin;
        store = plugin.Store;
        configuration = plugin.Configuration;
        this.open = open;
        this.post = post;
    }

    /// <summary>Gets a value indicating whether a login summary is on its way.</summary>
    public bool SummaryPending => summaryFrom is not null;

    /// <summary>Gets the last time the player was away, or null when EstateKeeper hasn't seen them come back yet.</summary>
    public TimeAway? Away { get; private set; }

    /// <summary>Gets what became of the watched plots since the player left, as far as their worlds' plots are known.</summary>
    /// <param name="now">Now.</param>
    public IReadOnlyList<SummaryRow> WatchesSinceAway(DateTimeOffset now) =>
        Away is { } away ? [.. LoginSummaries.Watchlist(store.Watchlist.All, away.Watches, NowOf, p => TakesEntries(p, now))] : [];

    /// <summary>Shows an alert another part of EstateKeeper found (price drops) through the player's chosen channels.</summary>
    public void Present(AlertToast toast) => Show(toast);

    /// <summary>The character logged out: the next login is a new session, checked at once and summarised.</summary>
    public void LoggedOut()
    {
        sessionChecked = noticed = false;
        summaryFrom = null;
        summaryMissed.Clear();
        nextCheck = DateTimeOffset.MinValue;
    }

    // Who had no house at setup got no demolition warnings, and never heard of them again once they had one (found
    // 2026-12-25). The same goes for the reminders about an entry.
    private void TurnOnWhatIsNeeded(DateTimeOffset now)
    {
        if (configuration is { WarnFromFirstHouse: false, RemindFromFirstEntry: false })
        {
            return;
        }

        var waited = (configuration.WarnFromFirstHouse, configuration.RemindFromFirstEntry);
        var house = store.Estates.All.Any(e => e.CanBeDemolished);
        configuration.WaitForWhatIsOff(house, store.Data.Entries.Count > 0);
        var (warnings, reminders) = configuration.TurnOnWhatIsNeeded(house, store.Entries.InCycle(now).Any());
        if (waited != (configuration.WarnFromFirstHouse, configuration.RemindFromFirstEntry))
        {
            plugin.SaveConfiguration();
        }

        if (warnings)
        {
            Say("Your home", "Demolition warnings are on", "You have a house now, so EstateKeeper reminds you to visit it in time.", NavTarget.Open(MainTab.Estates), 1);
        }

        if (reminders)
        {
            Say("Lottery", "Reminders about your entry are on", "EstateKeeper tells you when results are in, and before a claim or a refund runs out.", NavTarget.Open(MainTab.Overview), 0);
        }

        // In the alerts' own place: a notification of Dalamud's lay over the buttons of one (DalamudQA on PR 129).
        void Say(string kind, string title, string body, NavTarget target, int tab) => Show(new AlertToast(AlertTone.Info, FontAwesomeIcon.Bell, kind, title, body, target)
        {
            Buttons = [new AlertButton("Open Settings", () => plugin.OpenNotificationSettings(tab), Primary: true)],
            Duration = TimeSpan.FromSeconds(15),
            Key = $"came-on-{tab}",
            Prop = AlertProp.Bell,
        });
    }

    public void Tick(DateTimeOffset now)
    {
        TickSummary(now);
        if (now < nextCheck)
        {
            // A timer of a minute came up to a minute late (DalamudQA on PR 223). Everything else can wait for the next check.
            if (AskedReminder.TimeIsUp(store.Data.AskedReminders, now) && RemindOfAsked(now, plugin.GardenTime.Now))
            {
                store.Save();
            }

            return;
        }

        nextCheck = now + CheckInterval;
        TurnOnWhatIsNeeded(now);

        // First run: start from now, so installing the plugin does not replay old alerts. Ticks only run while
        // logged in, so anything that came due while the player was away shows at the next login.
        var since = store.Data.LastAlertCheck ?? now;
        var alerts = DeadlineAlerts.Due(store.Clock, since, now, configuration.AlertChoices())
            .Where(a => !configuration.OnlyRelevantAlerts || IsRelevant(a))
            .ToList();
        var reminders = EntryReminders.Due(store.Entries, since, now, configuration.ClaimLeads())
            .Where(r => r.Kind switch
            {
                EntryReminderKind.ResultsOpen => configuration.AlertResultsOpen,
                EntryReminderKind.ClaimDeadline => configuration.AlertUnclaimedWin,
                EntryReminderKind.RefundExpiring => configuration.AlertUncollectedRefund,
                _ => true,
            })
            .ToList();

        // With entries recorded, each entry's own "results are in" says more than the general one.
        if (reminders.Any(r => r.Kind == EntryReminderKind.ResultsOpen))
        {
            alerts.RemoveAll(a => a.Kind == DeadlineKind.ResultsOpen);
        }

        var demolition = configuration.DemolitionWarnings
            ? store.Estates.DueWarnings(since, now).Where(w => w.Days switch
            {
                30 => configuration.DemolitionWarn30,
                40 => configuration.DemolitionWarn40,
                _ => configuration.DemolitionWarn44,
            }).ToList()
            : [];
        var chores = ChoreTicks.CameDue(store.Chores, since, now);

        // Gardening's own clock can be ahead of the others in a test, and may jump. Whatever came due on the way counts.
        var gardensNow = plugin.GardenTime.Now;
        var tending = DueGardens(gardensLookedAt is { } before && before <= gardensNow ? before : gardensNow - (now - since), gardensNow);
        gardensLookedAt = gardensNow;

        // The first check after login: when the login summary will show, the alerts missed while offline that it
        // covers are folded into it instead of arriving as a stack of "While you were away" cards.
        if (!sessionChecked)
        {
            sessionChecked = true;
            if (SummaryDue(now))
            {
                var sections = configuration.SummarySections();
                summaryFrom = now + SummaryDelay;
                summaryGiveUpAt = now + SummaryWait;
                summaryAway = store.Data.LastAlertCheck is { } last ? now - last : null;
                summaryMissed.Clear();
                if (sections.HasFlag(SummarySections.Lottery))
                {
                    summaryMissed.AddRange(alerts.Where(a => IsMissed(a.FireAt, now)).Select(AlertMessages.Title).Distinct());
                    alerts.RemoveAll(a => IsMissed(a.FireAt, now));
                    reminders.RemoveAll(r => IsMissed(r.FireAt, now));
                }

                if (sections.HasFlag(SummarySections.Homes))
                {
                    demolition.RemoveAll(w => IsMissed(w.FireAt, now));
                    chores = [];
                    tending = [];
                }
            }
        }

        store.Data.LastAlertCheck = now;
        Notice(now);

        foreach (var alert in alerts)
        {
            var target = NavTarget.For(alert);
            Show(new AlertToast(AlertTone.Deadline, FontAwesomeIcon.Stopwatch, "Lottery", AlertMessages.Title(alert), Missed(alert.FireAt, now) + AlertMessages.Body(alert, TimeZoneInfo.Local), target)
            {
                Buttons = [new AlertButton("Open House Hunt", () => open(target), Primary: true, Closes: false)],
                Snooze = alert.Kind == DeadlineKind.EntryCloses,
                Prop = alert.Kind switch
                {
                    DeadlineKind.EntryOpens => AlertProp.RaffleDrum,
                    DeadlineKind.ResultsOpen => AlertProp.Letter,
                    _ => AlertProp.Hourglass,
                },
                Due = alert.DueAt,
            }, QuietHours.For(alert));
        }

        foreach (var reminder in reminders)
        {
            var name = store.Characters.Find(reminder.Entry.CharacterId)?.Name ?? "your character";
            var entry = reminder.Entry;
            var target = NavTarget.For(reminder);
            var urgent = reminder.Kind is EntryReminderKind.ClaimDeadline or EntryReminderKind.RefundExpiring;
            Show(new AlertToast(urgent ? AlertTone.Deadline : AlertTone.Info, urgent ? FontAwesomeIcon.Stopwatch : FontAwesomeIcon.Ticket, "Lottery", EntryReminders.Title(reminder), Missed(reminder.FireAt, now) + EntryReminders.Body(reminder, name, TimeZoneInfo.Local), target)
            {
                Plot = new AlertPlot(entry.District, entry.Ward, entry.Plot, $"{entry.Size}, {name}"),
                Buttons = WithTravel(plugin, new AlertButton("Open entry", () => open(target), Primary: true, Closes: false), Trip.For(entry)),
                Duration = reminder.Kind == EntryReminderKind.ClaimDeadline ? null : TimeSpan.FromSeconds(15),
                Prop = reminder.Kind switch
                {
                    EntryReminderKind.ClaimDeadline => AlertProp.KeyAndCandle,
                    EntryReminderKind.RefundExpiring => AlertProp.RattlingJar,
                    _ => AlertProp.Letter,
                },
            });
        }

        foreach (var warning in demolition)
        {
            var estate = warning.Estate;
            var status = store.Estates.Status(estate, now);
            var (title, body) = DemolitionText.Warning(warning, status, store.Characters.Find(estate.OwnerCharacterId)?.Name);
            var target = NavTarget.Estate(estate.Id);
            var left = DemolitionText.Left(status, now);
            Show(new AlertToast(warning.Days >= 40 || !status.Confirmed ? AlertTone.Risk : AlertTone.Deadline, FontAwesomeIcon.Home, "Your home", title, Missed(warning.FireAt, now) + body, target)
            {
                Plot = new AlertPlot(estate.District, estate.Ward, estate.Plot, Estate.KindName(estate.Kind))
                {
                    Value = left,
                    ValueColour = Theme.Lost,
                    Note = left is null ? null : "earliest demolition",
                },
                Buttons = WithTravel(plugin, new AlertButton("Open Homes", () => open(target), Primary: true, Closes: false), Trip.For(status)),
                Duration = null,
                Prop = AlertProp.StormyWindow,
                Display = configuration.LookOf(estate.Look).Display,
            }, QuietPass.HomeAtRisk);
        }

        foreach (var chore in chores)
        {
            Show(ChoreToast(chore));
        }

        plugin.Toasts.Refresh();
        RemindOfGardens(tending, gardensNow);
        var asked = RemindOfAsked(now, gardensNow);
        var opportunities = CheckOpportunities(now);
        opportunities |= CheckSavedSearches(now);

        if (alerts.Count > 0 || reminders.Count > 0 || demolition.Count > 0 || chores.Count > 0 || tending.Count > 0 || asked || opportunities || since == now)
        {
            store.Save();
        }
    }

    // Remembers when the player was here, and how the plots they watch looked then.
    private void Notice(DateTimeOffset now)
    {
        if (!noticed)
        {
            noticed = true;
            Away = TimeAway.Returning(store.Data.LastSeen, now, Away);
        }

        store.Data.LastSeen = new LastSeen { At = now, Watches = LoginSummaries.Snapshot(store.Watchlist.All, store.Data.LastSeen?.Watches ?? [], NowOf, p => TakesEntries(p, now)) };
    }

    private bool IsFresh(string world) => configuration.LivePlotData && plugin.Live.IsConnected && !plugin.Live.IsFetching && store.LiveWorld(world) is not null;

    private bool TakesEntries(Core.Live.LivePlot plot, DateTimeOffset now) => store.Status(plot, now).Status == Core.Live.PlotAvailabilityStatus.TakingEntries;

    private (bool Fresh, Core.Live.LivePlot? Live) NowOf(Core.Watchlist.WatchedPlot plot) =>
        IsFresh(plot.World) ? (true, store.FindLive(plot.World, plot.District, plot.Ward, plot.Plot)) : (false, null);

    /// <summary>The card for a chore. It follows the chore, so it goes once that's done, as a garden's does (DalamudQA on PR 157).</summary>
    private AlertToast ChoreToast(Chore chore)
    {
        var home = chore.HomeId is { } id ? store.Estates.Find(id) : null;
        var target = NavTarget.Chores;
        var main = new AlertButton("Open Homes", () => open(target), Primary: true, Closes: false);
        return new AlertToast(AlertTone.Info, FontAwesomeIcon.Tasks, "Chores", chore.Title, home is null ? "Due now." : $"Due now at {HomeText.Name(home, brief: false)}.", target)
        {
            Buttons = home is null ? [main] : WithTravel(plugin, main, Trip.For(home)),
            Prop = AlertProp.Broom,

            // One for all homes takes the card's own colours.
            District = home?.District,
            Display = home is null ? null : configuration.LookOf(home.Look).Display,
            Key = $"chore-{chore.Id}",
            Again = () => ChoreTicks.StillDue(store.Chores, chore.Id, DateTimeOffset.UtcNow) is { } still ? ChoreToast(still) : null,
        };
    }

    /// <summary>
    /// Gets every home with a garden, as it is now. A home the game stopped listing has none any more, and in a build without
    /// Gardening no home has one: no reminder, and no line in the login summary.
    /// </summary>
    private List<HomeGarden> GardensAt(DateTimeOffset now) => !Features.Gardening ? [] :
        [.. from home in store.Estates.All.Concat(store.Estates.Shared)
            where home is { NotListedSince: null, Garden.Planters.Count: > 0 }
            select new HomeGarden(home, new GardenPage(home.Garden!, now, TimeZoneInfo.Local, plugin.Crops.Name))];

    // What has to be watered comes first, the most urgent before the rest.
    private List<GardenReminder> DueGardens(DateTimeOffset since, DateTimeOffset now) =>
        [.. GardensAt(now).SelectMany(g => GardenReminders.Due(g, since, now, configuration.GardenReminders())).OrderBy(r => r.Kind).ThenBy(r => r.DueAt)];

    private void RemindOfGardens(List<GardenReminder> reminders, DateTimeOffset now)
    {
        foreach (var reminder in reminders)
        {
            Show(GardenToast(reminder));

            // Without the crop or the home: the log mustn't say where that is.
            Plugin.Log.Debug($"Garden: reminder given, {reminder.Kind}, {reminder.Beds.Count} {(reminder.Beds.Count == 1 ? "bed" : "beds")}.");
            if (reminder is { Kind: GardenReminderKind.Water, Only: false, Home.Garden: { } garden })
            {
                garden.WaterToldAt = now;
            }
        }
    }

    /// <summary>
    /// Tells what the player asked Caretaker to be reminded of (Renomaly, 2026-12-27: "Remind me when my onions are ready"),
    /// once each. What came due while they were away comes at the next login.
    /// </summary>
    /// <returns>Whether one was told or isn't needed any more, so there's something to save.</returns>
    private bool RemindOfAsked(DateTimeOffset now, DateTimeOffset gardensNow)
    {
        var asked = store.Data.AskedReminders;
        if (asked is not { Count: > 0 })
        {
            return false;
        }

        var gardens = asked.Any(r => r.Crop is not null) ? GardensAt(gardensNow) : [];
        var states = asked.Select(r => (Reminder: r, State: StateOf(r))).Where(r => r.State != AskedState.Waiting).ToList();
        foreach (var (reminder, state) in states)
        {
            asked.Remove(reminder);
            if (state == AskedState.Due)
            {
                Show(AskedToast(reminder, now), asked: true);
            }
        }

        return states.Count > 0;

        AskedState StateOf(AskedReminder reminder)
        {
            if (reminder.Crop is not { } crop)
            {
                return reminder.StateAt(now);
            }

            // It keeps until this build knows of gardens again.
            if (!Features.Gardening)
            {
                return AskedState.Waiting;
            }

            var beds = gardens.Find(g => g.Home.Id == reminder.Home)?.Page.Spots.Where(s => s.Bed.Growing?.Id == crop && s.Reading.State is not BedState.Dead).ToList() ?? [];
            return reminder.StateOf(beds.Count, beds.Count(b => b.Reading.State == BedState.Ready));
        }
    }

    private AlertToast AskedToast(AskedReminder reminder, DateTimeOffset now)
    {
        var home = store.Estates.All.Concat(store.Estates.Shared).FirstOrDefault(h => h.Id == reminder.Home);
        var crops = reminder.Crop is not null && home is not null;
        var target = crops ? NavTarget.GardenOf(home!.Id) : NavTarget.Open(MainTab.Overview);
        var when = IsMissed(reminder.At, now) && !crops ? $"You asked me to remind you {new GardenClock(now, TimeZoneInfo.Local).Past(reminder.At)}." : "You asked me to remind you.";
        return new AlertToast(crops ? AlertTone.Ready : AlertTone.Info, crops ? FontAwesomeIcon.Check : FontAwesomeIcon.Bell, "Caretaker", reminder.Words.Length > 0 ? reminder.Words : "Time's up", when, target)
        {
            Buttons = crops ? WithTravel(plugin, new AlertButton("Open garden", () => open(target), Primary: true, Closes: false), Trip.For(home!)) : [new AlertButton("Got it", () => { }, Primary: true)],
            Duration = null,
            Snooze = !crops,
            Key = $"asked-{reminder.Id}",
        };
    }

#if QA_BUILD
    /// <summary>Shows the garden reminders of the last day, for the test gardens.</summary>
    /// <returns>How many there are.</returns>
    internal int QaRemindOfGardens(DateTimeOffset now)
    {
        var due = DueGardens(now.AddDays(-1), now);
        RemindOfGardens(due, now);
        return due.Count;
    }
#endif

    /// <summary>
    /// The card for a garden (Renomaly approved the mock-up, 2026-12-24): what to do, where, and what happens if nobody does.
    /// It follows the garden, so it goes once somebody did it.
    /// </summary>
    private AlertToast GardenToast(GardenReminder reminder)
    {
        var home = reminder.Home;
        var target = NavTarget.GardenOf(home.Id);
        var (tone, icon, prop) = reminder.Kind switch
        {
            GardenReminderKind.Water => (AlertTone.Deadline, FontAwesomeIcon.Tint, (AlertProp?)AlertProp.Watering),
            GardenReminderKind.Harvest => (AlertTone.Ready, FontAwesomeIcon.Check, AlertProp.FlowerOpens),
            _ => (AlertTone.Info, FontAwesomeIcon.Seedling, null),
        };
        var crop = reminder.Beds.Select(b => b.Bed.Growing).FirstOrDefault(c => c is not null);
        var (name, address) = (HomeText.Name(home, brief: false), HomeText.Address(home));
        return new AlertToast(tone, icon, "Garden", reminder.Title, string.Empty, target)
        {
            Items = [new AlertItemRow(crop is null ? 0 : plugin.Crops.Icon(crop), name, name == address ? Estate.KindName(home.Kind) : address)],
            Status = reminder.Note,
            Buttons = WithTravel(plugin, new AlertButton("Open garden", () => open(target), Primary: true, Closes: false), Trip.For(home)),
            Duration = reminder.Note.Tone == Tone.Lost ? null : TimeSpan.FromSeconds(15),
            Snooze = reminder.Kind != GardenReminderKind.Empty,
            Due = reminder.DueAt,
            Key = reminder.Key,
            Width = 430,
            Prop = prop,
            District = home.District,
            Display = configuration.LookOf(home.Look).Display,
            ChatText = $"{name}{(name == address ? string.Empty : $" ({address})")}. {reminder.Note.Words}.",
            Again = () => GardensAt(plugin.GardenTime.Now).Find(g => g.Home.Id == home.Id) is { } garden && GardenReminders.Again(garden, reminder) is { } still ? GardenToast(still) : null,
        };
    }

    /// <summary>
    /// Optional watchlist opportunity alerts (all off by default), checked every few minutes. The rules that keep them
    /// rare (quiet first look, once per period, cooldowns, caps, reliable projections only) live in OpportunityAlerts.
    /// Returns true when saved state changed.
    /// </summary>
    private bool CheckOpportunities(DateTimeOffset now)
    {
        var choices = configuration.OpportunityChoices();
        var watched = store.Watchlist.All;
        if (!choices.Any || watched.Count == 0 || now < nextOpportunityCheck || !store.PredictionsReady)
        {
            return false;
        }

        nextOpportunityCheck = now + OpportunityInterval;
        var profile = store.Profile();
        var market = watched.Select(w => w.World).Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(world => store.Opportunities(world, now, profile))
            .ToList();
        var pairs = watched
            .Select(w => (w, market.FirstOrDefault(o => o.Plot.IsAt(w.World, w.District, w.Ward, w.Plot))))
            .Where(p => store.LiveWorld(p.w.World) is not null)
            .ToList();
        var found = OpportunityAlerts.Check(pairs, market, store.Data.OpportunityAlerts, store.Clock.CycleAt(now).EntryStartsAt, now, choices, store.Data.OpportunityPairsSent ??= []);
        // Plots the player checked and crossed on a must-have get no favourable or better-match alerts.
        var checklist = store.Data.ViewingChecklist ?? [];
        bool Missing(Core.Live.LivePlot? plot) => plot is not null
            && Core.Watchlist.ViewingChecklist.RuledOut(watched.FirstOrDefault(w => w.IsAt(plot.World, plot.District, plot.Ward, plot.Plot)), checklist);
        // Once this character has entered this lottery, suggesting other plots is no use (it can only enter once).
        var entered = Plugin.PlayerState.IsLoaded && store.Entries.InCycle(now).Any(e => e.CharacterId == Plugin.PlayerState.ContentId);
        found = found.Where(a => a.Kind switch
        {
            OpportunityAlertKind.BetterMatch or OpportunityAlertKind.Favourable when entered => false,
            OpportunityAlertKind.Favourable => !watched.Any(w => w.Id == a.WatchId && Core.Watchlist.ViewingChecklist.RuledOut(w, checklist)),
            OpportunityAlertKind.BetterMatch => !Missing(a.Better?.Plot),
            _ => true,
        }).ToList();
        foreach (var alert in found)
        {
            var watch = watched.FirstOrDefault(w => w.Id == alert.WatchId);
            var target = watch is null ? NavTarget.Open(MainTab.Plots) : NavTarget.Plot(watch.World, watch.District, watch.Ward, watch.Plot);
            var rose = alert.Kind == OpportunityAlertKind.CompetitionRose;
            var o = alert.Better ?? pairs.FirstOrDefault(p => p.w.Id == alert.WatchId).Item2;
            if (alert.Better is { } better)
            {
                var plot = better.Plot;
                target = NavTarget.Plot(plot.World, plot.District, plot.Ward, plot.Plot);
            }

            var buttons = new List<AlertButton> { new("Open plot", () => open(target), Primary: true, Closes: false) };
            if (alert.Better is { } suggested)
            {
                var plot = suggested.Plot;
                if (store.Watchlist.Find(plot.World, ToPlacard(plot)) is null)
                {
                    buttons.Add(new AlertButton("Watch it", () =>
                    {
                        store.Watchlist.Add(plot.World, ToPlacard(plot), DateTimeOffset.UtcNow);
                        store.Save();
                    }));
                }
            }
            else if (rose && watch is not null)
            {
                buttons.Add(new AlertButton("Compare", () => plugin.OpenCompare(watch.Id), Closes: false));
            }
            else if (watch is not null)
            {
                buttons.Add(new AlertButton("Map", () => PlotMap.Toggle(watch.District, watch.Plot), Closes: false));
            }

            buttons.Add(new AlertButton("Not now", () => { }));
            Show(new AlertToast(rose ? AlertTone.Deadline : AlertTone.Opportunity, rose ? FontAwesomeIcon.ArrowTrendUp : FontAwesomeIcon.ArrowTrendDown, "Plot opportunity", alert.Title, alert.Body, target)
            {
                Plot = o is null ? null : OpportunityStrip(o),
                District = watch?.District,
                Prop = alert.Kind switch
                {
                    OpportunityAlertKind.CompetitionRose => AlertProp.NotesPinnedOn,
                    OpportunityAlertKind.BetterMatch => AlertProp.Telescope,
                    OpportunityAlertKind.NowOpen => AlertProp.RaffleDrum,
                    _ => AlertProp.NotesBlownAway,
                },
                Buttons = buttons,
                Duration = TimeSpan.FromSeconds(15),
            });
        }

        return true;
    }

    /// <summary>New plots matching saved searches whose bell is on, if any are on.</summary>
    private IReadOnlyList<SavedSearchAlert> FindSavedSearchMatches()
    {
        var saved = store.Data.PlotPresets;
        if (!configuration.SavedSearchAlerts || !saved.Any(p => p.Alert))
        {
            return [];
        }

        var plots = configuration.WatchedWorlds
            .Select(store.LiveWorld)
            .OfType<Core.Live.LiveWorld>()
            .SelectMany(w => w.Plots)
            .ToList();
        return plots.Count == 0 ? [] : SavedSearchAlerts.Check(saved, plots, store.Data.SavedSearchSent ??= []);
    }

    /// <summary>
    /// Saved search alerts (Renomaly's mock-up estatekeeper/saved-search-alerts-concept.png, 2026-12-17): one card per
    /// search, checked every few minutes. While a login summary is on its way, matches wait for it and show there.
    /// Returns true when saved state changed.
    /// </summary>
    private bool CheckSavedSearches(DateTimeOffset now)
    {
        if (now < nextSearchCheck || (summaryFrom is not null && configuration.SummarySections().HasFlag(SummarySections.Watchlist)))
        {
            return false;
        }

        nextSearchCheck = now + OpportunityInterval;
        var found = FindSavedSearchMatches();
        if (found.Count == 0)
        {
            return false;
        }

        var cycle = store.Clock.CycleAt(now);
        var opens = TimeZoneInfo.ConvertTime(cycle.EndsAt, TimeZoneInfo.Local);
        var manyWorlds = configuration.WatchedWorlds.Count > 1;

        // Only a fresh scan in this entry period may say "taking entries now" (see PlotAvailability).
        string When(Core.Live.LivePlot p) => store.Status(p, now) switch
        {
            { Status: Core.Live.PlotAvailabilityStatus.ForSale } => "listed without a lottery (check the placard)",
            { Status: Core.Live.PlotAvailabilityStatus.TakingEntries } => "taking entries now",
            { Status: Core.Live.PlotAvailabilityStatus.ExpectedRelist, EntryPeriod: true } => "expected to be taking entries (not confirmed yet)",
            { Status: Core.Live.PlotAvailabilityStatus.InDraw } => $"in the current draw; entries reopen on {opens:ddd d MMM}",
            { Status: Core.Live.PlotAvailabilityStatus.AwaitingConfirmation } => "not confirmed yet (check the placard)",
            _ => $"opens for entries on {opens:ddd d MMM}",
        };

        foreach (var alert in found)
        {
            if (alert.Plots.Count == 1)
            {
                var plot = alert.Plots[0];
                var target = NavTarget.Plot(plot.World, plot.District, plot.Ward, plot.Plot);
                var opportunity = store.LiveWorld(plot.World) is null ? null : store.Opportunities(plot.World, now).FirstOrDefault(o => o.Plot.IsAt(plot.World, plot.District, plot.Ward, plot.Plot));
                var when = When(plot);
                var entries = plot.Entries is { } n && when == "taking entries now" ? $", {PlotCard.EntriesOf(n)} so far" : string.Empty;
                var buttons = new List<AlertButton> { new("Open plot", () => open(target), Primary: true, Closes: false) };
                if (store.Watchlist.Find(plot.World, ToPlacard(plot)) is null)
                {
                    buttons.Add(new AlertButton("Watch it", () =>
                    {
                        store.Watchlist.Add(plot.World, ToPlacard(plot), DateTimeOffset.UtcNow);
                        store.Save();
                    }));
                }

                buttons.Add(new AlertButton("Map", () => PlotMap.Toggle(plot.District, plot.Plot), Closes: false));
                buttons.Add(new AlertButton("Not now", () => { }));
                var sentence = when.StartsWith("opens", StringComparison.Ordinal) ? $"It {when}." : $"It's {when}.";
                var body = manyWorlds ? $"On {plot.World}. {sentence}" : sentence;
                Show(new AlertToast(AlertTone.Opportunity, FontAwesomeIcon.Bell, "Saved search", $"New plot matches \"{alert.Search}\"", body, target)
                {
                    Plot = opportunity is null ? AlertPlot.ForSale(ToPlacard(plot)) : OpportunityStrip(opportunity),
                    Buttons = buttons,
                    Prop = AlertProp.Telescope,
                    Duration = TimeSpan.FromSeconds(15),
                    ChatText = $"{SavedSearchAlerts.Short(plot, manyWorlds)} ({plot.Size}, {Gil.Short(plot.Price)}), {when}{entries}.",
                });
            }
            else
            {
                var whens = alert.Plots.Select(When).Distinct().ToList();
                var tail = whens.Count == 1 ? $" They're {whens[0].Replace("opens", "opening", StringComparison.Ordinal)}." : string.Empty;
                var list = SavedSearchAlerts.List(alert.Plots, manyWorlds);
                var name = alert.Search;
                var plots = alert.Plots;
                Show(new AlertToast(AlertTone.Opportunity, FontAwesomeIcon.Bell, "Saved search", $"{plots.Count} new plots match \"{name}\"", $"{list}.{tail}", NavTarget.Open(MainTab.Plots))
                {
                    Buttons =
                    [
                        new AlertButton("Show them", () => plugin.ShowSavedSearch(name, plots), Primary: true, Closes: false),
                        new AlertButton("Not now", () => { }),
                    ],
                    Duration = TimeSpan.FromSeconds(15),
                    Prop = AlertProp.Telescope,
                    District = plots[0].District,
                });
            }
        }

        return true;
    }

    /// <summary>"While you were away: " for an alert that came due well before this check.</summary>
    private static string Missed(DateTimeOffset fireAt, DateTimeOffset now) =>
        IsMissed(fireAt, now) ? "While you were away: " : string.Empty;

    private static bool IsMissed(DateTimeOffset fireAt, DateTimeOffset now) => now - fireAt > TimeSpan.FromMinutes(5);

    /// <summary>
    /// Whether this login gets a summary: it's switched on, alerts reach the player, EstateKeeper has run before (no
    /// summary on a fresh install), setup is done, no shopping run is travelling, and none was shown in the last hour.
    /// </summary>
    private bool SummaryDue(DateTimeOffset now) =>
        configuration.LoginSummary
        && (configuration.AlertsAsToast || configuration.AlertsInChat)
        && configuration.SetupDone
        && store.Data.LastAlertCheck is not null
        && !plugin.ShoppingBusy
        && (store.Data.LastLoginSummary is not { } last || now - last >= SummaryQuiet || last > now);

    /// <summary>
    /// Shows the login summary a few seconds after login, once live counts for the watched worlds are in (or after
    /// about 25 seconds without them).
    /// </summary>
    private void TickSummary(DateTimeOffset now)
    {
        if (summaryFrom is not { } from || now < from || now < nextSummaryLook)
        {
            return;
        }

        nextSummaryLook = now + TimeSpan.FromSeconds(1);
        var sections = configuration.SummarySections();
        var watched = store.Watchlist.All;
        if (sections.HasFlag(SummarySections.Watchlist) && configuration.LivePlotData && now < summaryGiveUpAt
            && watched.Any(w => !IsFresh(w.World)))
        {
            return;
        }

        // The login price check, so its drops go in the summary instead of a card of their own.
        if (sections.HasFlag(SummarySections.Shopping) && plugin.PriceDrops.Busy && now < summaryGiveUpAt)
        {
            return;
        }

        summaryFrom = null;
        try
        {
            ShowSummary(now, sections, watched);
        }
        catch (Exception ex)
        {
            // The summary is a convenience: never let it break the alerts.
            Plugin.Log.Warning($"Login summary skipped: {ex.GetType().Name}");
        }
    }

    private void ShowSummary(DateTimeOffset now, SummarySections sections, IReadOnlyList<Core.Watchlist.WatchedPlot> watched)
    {
        var rows = new List<SummaryRow>();
        var characters = store.Characters.All;
        if (sections.HasFlag(SummarySections.Lottery))
        {
            rows.AddRange(LoginSummaries.Lottery(store.Entries.ActionItems(now), id => store.Characters.Find(id)?.Name, characters.Count > 1, now));
        }

        if (sections.HasFlag(SummarySections.Homes))
        {
            rows.AddRange(LoginSummaries.Homes(store.Estates.Statuses(now), store.Chores, store.Estates.Find, now));
            rows.AddRange(LoginSummaries.Gardens(GardensAt(plugin.GardenTime.Now), plugin.GardenTime.Now));
        }

        bool Taking(Core.Live.LivePlot p) => TakesEntries(p, now);
        var before = store.Data.LoginSummaryWatches ?? [];
        if (sections.HasFlag(SummarySections.Watchlist))
        {
            rows.AddRange(LoginSummaries.Watchlist(watched, before, NowOf, Taking));
        }

        store.Data.LoginSummaryWatches = LoginSummaries.Snapshot(watched, before, NowOf, Taking);
        if (sections.HasFlag(SummarySections.Watchlist))
        {
            rows.AddRange(LoginSummaries.SavedSearches(FindSavedSearchMatches()));
        }

        if (sections.HasFlag(SummarySections.Shopping) && Features.AutomaticShopping && Plugin.PlayerState.IsLoaded)
        {
            var me = Plugin.PlayerState.ContentId;
            var doubt = store.Data.ActiveRun is { Blocked: true } run && run.ContentId == me;
            // The newest run of a list that still exists: a run of a deleted list mustn't hide an older one that can
            // still be continued (PR 31 QA, 2026-12-19).
            var lists = store.Data.DecorProjects.Select(p => p.Id).ToHashSet();
            bool Exists(Guid? id) => id is not { } listId || lists.Contains(listId);
            var latest = store.Data.ShoppingHistory.Where(r => r.ContentId == me && Exists(r.ProjectId)).MaxBy(r => r.Ended);
            if (LoginSummaries.Shopping(doubt, latest, now, Exists) is { } shopping)
            {
                rows.Add(shopping);
            }
        }

        if (sections.HasFlag(SummarySections.Shopping) && LoginSummaries.PriceDrops(plugin.PriceDrops.TakeForSummary()) is { } drops)
        {
            rows.Add(drops);
        }

        var summary = new LoginSummary(
            LoginSummaries.Phase(store.Clock, store.Entries.All, characters.Count, now),
            LoginSummaries.Order(rows),
            [.. summaryMissed]);
        summaryMissed.Clear();
        store.Data.LastLoginSummary = now;
        store.Save();

        if (!summary.HasNews && !configuration.LoginSummaryWhenCaughtUp)
        {
            return;
        }

        if (configuration.AlertsInChat)
        {
            foreach (var line in summary.ChatLines())
            {
                Plugin.ChatGui.Print(line, "EstateKeeper");
            }
        }

        if (configuration.AlertsWithSound && summary.HasNews)
        {
            AlertSounds.Play(AlertSounds.For(summary.Pressing ? AlertTone.Deadline : AlertTone.Info));
        }

        if (!configuration.AlertsAsToast)
        {
            return;
        }

        // The window opens where the first thing to do is. The rows open their own.
        var first = summary.Shown.Select(r => r.Target).FirstOrDefault(t => t is not null) ?? NavTarget.Open(MainTab.Overview);
        var tone = summary.HasNews ? AlertTone.Info : AlertTone.Opportunity;
        post(new AlertToast(tone, summary.HasNews ? FontAwesomeIcon.Sun : FontAwesomeIcon.Check, "Login summary", summary.Title, summary.Subtitle(summaryAway) ?? string.Empty, first)
        {
            Summary = new SummaryCard(summary, row =>
            {
                if (row.Target is { } target)
                {
                    open(target);
                }
                else
                {
                    plugin.ShowShoppingWindow();
                }
            }),
            Buttons = summary.HasNews
                ? [new AlertButton("Open EstateKeeper", () => open(first), Primary: true), new AlertButton("Not now", () => { })]
                : [],
            Duration = summary.HasNews ? null : TimeSpan.FromSeconds(8),
            Width = 440,
            Key = "login-summary",
            Prop = AlertProp.Curtains,
            District = store.Estates.All.FirstOrDefault()?.District,
        });
    }

    /// <summary>
    /// Entry alerts matter while a character hasn't entered that cycle (or none are known yet); results
    /// alerts matter while an entry of that cycle is waiting on results or a claim.
    /// </summary>
    private bool IsRelevant(DeadlineAlert alert)
    {
        var cycle = DeadlineAlerts.CycleOf(store.Clock, alert);
        var entries = store.Entries.All.Where(e => e.CycleStart == cycle.EntryStartsAt).ToList();
        return alert.Kind switch
        {
            DeadlineKind.EntryOpens or DeadlineKind.EntryCloses =>
                store.Characters.All.Count == 0 || store.Characters.All.Any(c => entries.All(e => e.CharacterId != c.ContentId)),
            _ => entries.Any(e => e.Outcome is EntryOutcome.Entered or EntryOutcome.Won),
        };
    }

    /// <summary>
    /// Shows an alert: chat line, sound, and EstateKeeper's own pop-up, which opens what it's about when clicked. During
    /// quiet hours only the chat line shows, unless the player lets this kind through; the pop-up waits for the
    /// catch-up card.
    /// </summary>
    private void Show(AlertToast toast, QuietPass pass = QuietPass.None, bool asked = false)
    {
        if (configuration.AlertsInChat)
        {
            Plugin.ChatGui.Print($"{toast.Title}: {toast.ChatText ?? toast.Body}", "EstateKeeper");
        }

        // What the player asked for comes at the time they asked for, also with every other alert switched off.
        var loud = asked || plugin.Quiet.Allows(pass, DateTimeOffset.UtcNow);
        if (configuration.AlertsWithSound && loud)
        {
            AlertSounds.Play(AlertSounds.For(toast.Tone));
        }

        if (configuration.AlertsAsToast || (asked && !configuration.AlertsInChat))
        {
            if (loud)
            {
                post(toast);
            }
            else
            {
                plugin.Quiet.Hold(toast);
            }
        }
    }

    /// <summary>
    /// Adds Travel (through Lifestream) to a pop-up's button, when it's loaded and the logged-in character is one who can
    /// do what the pop-up is about. Its words already name the character otherwise. A pop-up can come up during a
    /// shopping run or a trip, so whether one can start is asked when it's clicked.
    /// </summary>
    internal static IReadOnlyList<AlertButton> WithTravel(Plugin plugin, AlertButton main, Trip? trip)
    {
        if (trip is null || !LifestreamTravel.IsAvailable || !Plugin.PlayerState.IsLoaded || !trip.Suits(Plugin.PlayerState.ContentId))
        {
            return [main];
        }

        void Travel()
        {
            if (plugin.TravelBlocked is { } why)
            {
                Plugin.ChatGui.PrintError(why, "EstateKeeper");
                return;
            }

            LifestreamTravel.Start(trip.Place);
        }

        return [main, new AlertButton("Travel", Travel, Closes: false)];
    }

    private static PlacardInfo ToPlacard(Core.Live.LivePlot plot) =>
        new(plot.District, plot.Ward, plot.Plot, plot.Size, plot.Price, plot.AllowsFreeCompany, plot.AllowsPersonal);

    /// <summary>The plot strip for an opportunity alert: its entries, when they were observed, and the chance at the right.</summary>
    private static AlertPlot OpportunityStrip(Opportunity o)
    {
        var plot = o.Plot;
        var outlook = o.Outlook;
        var chance = outlook is null ? null : (outlook.Count.EntriesOpen ? outlook.ProjectedChance : null) ?? outlook.CurrentChance;
        var rough = outlook is { Count.EntriesOpen: true } && outlook.Confidence.Level is ConfidenceLevel.Low or ConfidenceLevel.InsufficientData;
        var entries = outlook?.Count.Reported;
        return AlertPlot.ForSale(ToPlacard(plot)) with
        {
            Value = chance is { } c ? OddsFormat.Percent(c) : null,
            Rough = rough && chance is not null,
            Note = outlook is { Count.EntriesOpen: true, ProjectedChanceLow: { } l, ProjectedChanceHigh: { } h } && chance is not null
                ? $"likely {OddsFormat.Between(l, h)}"
                : null,
            Entries = entries,
            Seen = entries is not null && outlook?.CountAge is { } age ? OddsFormat.Observed(age) : [],
            SeenTone = o.Status is { } status ? PlotReading.Of(plot, status, outlook).Doubt?.Tone ?? Tone.Plain : Tone.Plain,
        };
    }

}
