using Dalamud.Interface.ImGuiNotification;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;

namespace EstateKeeper;

/// <summary>Checks for due lottery deadline alerts about once a minute and shows them.</summary>
internal sealed class DeadlineNotifier
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);

    private readonly EstateStore store;
    private readonly Configuration configuration;
    private readonly Action<NavTarget> open;
    private static readonly TimeSpan OpportunityInterval = TimeSpan.FromMinutes(5);

    private DateTimeOffset nextCheck = DateTimeOffset.MinValue;
    private DateTimeOffset nextOpportunityCheck = DateTimeOffset.MinValue;

    public DeadlineNotifier(EstateStore store, Configuration configuration, Action<NavTarget> open)
    {
        this.store = store;
        this.configuration = configuration;
        this.open = open;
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

        var demolition = configuration.DemolitionWarnings ? store.Estates.DueWarnings(since, now) : [];
        var chores = store.Estates.DueChores(since, now);
        store.Data.LastAlertCheck = now;

        foreach (var alert in alerts)
        {
            Show(AlertMessages.Title(alert), Missed(alert.FireAt, now) + AlertMessages.Body(alert, TimeZoneInfo.Local), NotificationType.Info, NavTarget.For(alert));
        }

        foreach (var reminder in reminders)
        {
            var name = store.Characters.Find(reminder.Entry.CharacterId)?.Name ?? "your character";
            var type = reminder.Kind == EntryReminderKind.ClaimDeadline ? NotificationType.Warning : NotificationType.Info;
            Show(EntryReminders.Title(reminder), Missed(reminder.FireAt, now) + EntryReminders.Body(reminder, name, TimeZoneInfo.Local), type, NavTarget.For(reminder));
        }

        foreach (var warning in demolition)
        {
            var estate = warning.Estate;
            var who = estate.AnyCharacterCounts ? "any of your characters in the company" : store.Characters.Find(estate.OwnerCharacterId)?.Name ?? "its owner";
            var left = (int)Math.Ceiling((estate.DemolitionAt - now).TotalDays);
            Show(
                $"House not visited for {warning.Days} days",
                $"{estate.Label} is demolished in {left} {(left == 1 ? "day" : "days")} unless {who} goes inside.",
                warning.Days >= 40 ? NotificationType.Warning : NotificationType.Info,
                NavTarget.Estate(estate.Id));
        }

        foreach (var (estate, chore) in chores)
        {
            Show($"{chore.Title}", $"Due now at {estate.Label}.", NotificationType.Info, NavTarget.Estate(estate.Id));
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
        if (!choices.Any || watched.Count == 0 || now < nextOpportunityCheck)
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
        var found = OpportunityAlerts.Check(pairs, market, store.Data.OpportunityAlerts, store.Clock.CycleAt(now).EntryStartsAt, now, choices);
        foreach (var alert in found)
        {
            var watch = watched.FirstOrDefault(w => w.Id == alert.WatchId);
            var target = watch is null ? NavTarget.Open(MainTab.Plots) : NavTarget.Plot(watch.World, watch.District, watch.Ward, watch.Plot);
            Show(alert.Title, alert.Body, alert.Kind == OpportunityAlertKind.CompetitionRose ? NotificationType.Warning : NotificationType.Info, target);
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

    /// <summary>Shows an alert. Clicking its toast opens EstateKeeper at what the alert is about.</summary>
    private void Show(string title, string body, NotificationType type, NavTarget target)
    {
        if (configuration.AlertsInChat)
        {
            Plugin.ChatGui.Print($"{title}: {body}", "EstateKeeper");
        }

        if (configuration.AlertsWithSound)
        {
            PlaySound(configuration.AlertSound);
        }

        if (configuration.AlertsAsToast)
        {
            var toast = Plugin.NotificationManager.AddNotification(new Notification
            {
                Title = title,
                Content = body,
                Type = type,
            });
            toast.Click += _ =>
            {
                open(target);
                toast.DismissNow();
            };
        }
    }

    /// <summary>Plays one of the 16 chat sound effects (the ones &lt;se.1&gt; to &lt;se.16&gt; play).</summary>
    internal static unsafe void PlaySound(int effect) =>
        FFXIVClientStructs.FFXIV.Client.UI.UIGlobals.PlayChatSoundEffect((uint)Math.Clamp(effect, 1, 16));
}
