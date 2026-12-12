using Dalamud.Interface;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Prediction;
using EstateKeeper.Windows;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;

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

    public DeadlineNotifier(Plugin plugin, Action<NavTarget> open, Action<AlertToast> post)
    {
        this.plugin = plugin;
        store = plugin.Store;
        configuration = plugin.Configuration;
        this.open = open;
        this.post = post;
    }

    public void Tick(DateTimeOffset now)
    {
        if (now < nextCheck)
        {
            return;
        }

        nextCheck = now + CheckInterval;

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
        var chores = store.Estates.DueChores(since, now);
        store.Data.LastAlertCheck = now;

        foreach (var alert in alerts)
        {
            var target = NavTarget.For(alert);
            Show(new AlertToast(AlertTone.Deadline, FontAwesomeIcon.Stopwatch, "Lottery", AlertMessages.Title(alert), Missed(alert.FireAt, now) + AlertMessages.Body(alert, TimeZoneInfo.Local), target)
            {
                Buttons = [new AlertButton("Open Lottery", () => open(target), Primary: true, Closes: false)],
                Snooze = alert.Kind == DeadlineKind.EntryCloses,
                Due = alert.DueAt,
            });
        }

        foreach (var reminder in reminders)
        {
            var name = store.Characters.Find(reminder.Entry.CharacterId)?.Name ?? "your character";
            var entry = reminder.Entry;
            var target = NavTarget.For(reminder);
            var urgent = reminder.Kind is EntryReminderKind.ClaimDeadline or EntryReminderKind.RefundExpiring;
            Show(new AlertToast(urgent ? AlertTone.Deadline : AlertTone.Info, urgent ? FontAwesomeIcon.Stopwatch : FontAwesomeIcon.Ticket, "Lottery", EntryReminders.Title(reminder), Missed(reminder.FireAt, now) + EntryReminders.Body(reminder, name, TimeZoneInfo.Local), target)
            {
                Plot = new AlertPlot(entry.District, entry.Ward, entry.Plot, $"{entry.Size} · {name}"),
                Buttons = WithTravel([new AlertButton("Open entry", () => open(target), Primary: true, Closes: false)], entry.World, entry.District, entry.Ward, entry.Plot),
                Duration = reminder.Kind == EntryReminderKind.ClaimDeadline ? null : TimeSpan.FromSeconds(15),
            });
        }

        foreach (var warning in demolition)
        {
            var estate = warning.Estate;
            var status = store.Estates.Status(estate, now);
            var (title, body) = DemolitionText.Warning(warning, status, store.Characters.Find(estate.OwnerCharacterId)?.Name);
            var target = NavTarget.Estate(estate.Id);
            var left = status.EarliestAt is { } earliest ? Math.Max(0, (int)Math.Ceiling((earliest - now).TotalDays)) : (int?)null;
            Show(new AlertToast(warning.Days >= 40 || !status.Confirmed ? AlertTone.Risk : AlertTone.Deadline, FontAwesomeIcon.Home, "Your home", title, Missed(warning.FireAt, now) + body, target)
            {
                Plot = new AlertPlot(estate.District, estate.Ward, estate.Plot, Estate.KindName(estate.Kind))
                {
                    Value = left is { } d ? (d == 1 ? "1 day" : $"{d} days") : null,
                    ValueColour = Theme.Bad,
                    Note = left is null ? null : "earliest demolition",
                },
                Buttons = [new AlertButton("Open Estates", () => open(target), Primary: true, Closes: false)],
                Duration = null,
            });
        }

        foreach (var (estate, chore) in chores)
        {
            var target = NavTarget.Estate(estate.Id);
            Show(new AlertToast(AlertTone.Info, FontAwesomeIcon.Tasks, "Your home", chore.Title, $"Due now at {estate.Label}.", target)
            {
                Buttons = [new AlertButton("Open Estates", () => open(target), Primary: true, Closes: false)],
            });
        }

        var opportunities = CheckOpportunities(now);

        if (alerts.Count > 0 || reminders.Count > 0 || demolition.Count > 0 || chores.Count > 0 || opportunities || since == now)
        {
            store.Save();
        }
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
                Buttons = buttons,
                Duration = TimeSpan.FromSeconds(15),
            });
        }

        return true;
    }

    /// <summary>"While you were away: " for an alert that came due well before this check.</summary>
    private static string Missed(DateTimeOffset fireAt, DateTimeOffset now) =>
        now - fireAt > TimeSpan.FromMinutes(5) ? "While you were away: " : string.Empty;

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

    /// <summary>Shows an alert: chat line, sound, and EstateKeeper's own pop-up, which opens what it's about when clicked.</summary>
    private void Show(AlertToast toast)
    {
        if (configuration.AlertsInChat)
        {
            Plugin.ChatGui.Print($"{toast.Title}: {toast.Body}", "EstateKeeper");
        }

        if (configuration.AlertsWithSound)
        {
            AlertSounds.Play(AlertSounds.For(toast.Tone));
        }

        if (configuration.AlertsAsToast)
        {
            post(toast);
        }
    }

    /// <summary>Adds Travel (through Lifestream) when it's loaded.</summary>
    private static List<AlertButton> WithTravel(List<AlertButton> buttons, string world, ResidentialDistrict district, int ward, int plot)
    {
        if (LifestreamTravel.IsAvailable && world.Length > 0)
        {
            buttons.Add(new AlertButton("Travel", () =>
            {
                if (LifestreamTravel.GoTo(world, district, ward, plot))
                {
                    Plugin.ChatGui.Print($"Travelling to {HousingInfo.Name(district)}, Ward {ward}, Plot {plot}, {world} with Lifestream.", "EstateKeeper");
                }
            }, Closes: false));
        }

        return buttons;
    }

    private static PlacardInfo ToPlacard(Core.Live.LivePlot plot) =>
        new(plot.District, plot.Ward, plot.Plot, plot.Size, plot.Price, plot.AllowsFreeCompany, plot.AllowsPersonal);

    /// <summary>The plot strip for an opportunity alert: chance on the right, entries and scan age under it.</summary>
    private static AlertPlot OpportunityStrip(Opportunity o)
    {
        var plot = o.Plot;
        var outlook = o.Outlook;
        var chance = outlook is null ? null : (outlook.Count.EntriesOpen ? outlook.ProjectedChance : null) ?? outlook.CurrentChance;
        var rough = outlook is { Count.EntriesOpen: true } && outlook.Confidence.Level is ConfidenceLevel.Low or ConfidenceLevel.InsufficientData;
        var entries = outlook?.Count.Reported;
        var age = outlook?.CountAge;
        return new AlertPlot(plot.District, plot.Ward, plot.Plot, $"{plot.Size} · {Gil.Short(plot.Price)}")
        {
            Buyers = (plot.AllowsPersonal, plot.AllowsFreeCompany),
            Value = chance is { } c ? OddsFormat.Percent(c) : null,
            Rough = rough && chance is not null,
            Note = outlook is { Count.EntriesOpen: true, ProjectedChanceLow: { } l, ProjectedChanceHigh: { } h } && chance is not null
                ? $"Likely {OddsFormat.Percent(l).TrimEnd('%')}–{OddsFormat.Percent(h)}"
                : null,
            Entries = entries,
            Age = entries is not null && age is { } a ? AlertToasts.Ago(a) : null,
            AgeColour = age is { } g && g > TimeSpan.FromDays(1) ? Theme.Bad : outlook?.Freshness == CountFreshness.Stale ? Theme.Caution : Theme.Muted,
        };
    }

}
