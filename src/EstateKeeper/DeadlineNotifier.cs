using Dalamud.Interface.ImGuiNotification;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper;

/// <summary>Checks for due lottery deadline alerts about once a minute and shows them.</summary>
internal sealed class DeadlineNotifier
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);

    private readonly EstateStore store;
    private readonly Configuration configuration;
    private DateTimeOffset nextCheck = DateTimeOffset.MinValue;

    public DeadlineNotifier(EstateStore store, Configuration configuration)
    {
        this.store = store;
        this.configuration = configuration;
    }

    public void Tick(DateTimeOffset now)
    {
        if (now < nextCheck)
        {
            return;
        }

        nextCheck = now + CheckInterval;

        // First run: start from now, so installing the plugin does not replay old alerts.
        var since = store.Data.LastAlertCheck ?? now;
        var alerts = DeadlineAlerts.Due(store.Clock, since, now, configuration.AlertLeads());
        store.Data.LastAlertCheck = now;

        foreach (var alert in alerts)
        {
            Show(alert);
        }

        if (alerts.Count > 0 || since == now)
        {
            store.Save();
        }
    }

    private void Show(DeadlineAlert alert)
    {
        var title = AlertMessages.Title(alert);
        var body = AlertMessages.Body(alert, TimeZoneInfo.Local);

        if (configuration.AlertsInChat)
        {
            Plugin.ChatGui.Print($"{title}: {body}", "EstateKeeper");
        }

        if (configuration.AlertsAsToast)
        {
            Plugin.NotificationManager.AddNotification(new Notification
            {
                Title = title,
                Content = body,
                Type = NotificationType.Info,
            });
        }
    }
}
