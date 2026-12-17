using Dalamud.Interface.ImGuiNotification;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using EstateKeeper.Core.Instances;

namespace EstateKeeper;

/// <summary>
/// What Dalamud loads. It runs <see cref="Plugin"/> only while no other copy of EstateKeeper should have priority
/// (see <see cref="InstanceGuard"/>): the installed plugin pauses while EstateKeeper Dev or the QA build is loaded, and
/// starts again when they are turned off. Paused means the plugin is fully unloaded apart from this small shell: no
/// windows, alerts, price polling or live feeds.
/// </summary>
public sealed class EntryPoint : IDalamudPlugin
{
    private readonly IDalamudPluginInterface pi;
    private readonly IFramework framework;
    private readonly IPluginLog log;
    private readonly INotificationManager notifications;
    private readonly ICallGateProvider<bool> standingByIpc;
    private Plugin? core;
    private bool starting;
    private bool failed;
    private bool disposed;
    private string? pausedBecause;
    private long nextCheck;

    /// <summary>Initializes a new instance of the <see cref="EntryPoint"/> class.</summary>
    /// <param name="pi">The plugin interface.</param>
    /// <param name="framework">The framework, for the once-a-second check.</param>
    /// <param name="log">The plugin log.</param>
    /// <param name="notifications">Notifications, to say when this copy pauses or resumes.</param>
    public EntryPoint(IDalamudPluginInterface pi, IFramework framework, IPluginLog log, INotificationManager notifications)
    {
        this.pi = pi;
        this.framework = framework;
        this.log = log;
        this.notifications = notifications;

        // Other copies ask this to know whether this one has stepped aside.
        standingByIpc = pi.GetIpcProvider<bool>(InstanceGuard.StandingByIpc(pi.InternalName));
        standingByIpc.RegisterFunc(() => core is null && !starting);

#if QA_BUILD
        // The QA build polices itself more strictly (QaMode): it refuses to load at all beside another copy.
        core = Start();
#else
        pausedBecause = CheckOthers();
        if (pausedBecause is null)
        {
            core = Start();
        }
        else
        {
            log.Information($"EstateKeeper is paused: {pausedBecause}");
        }
#endif

        pi.UiBuilder.OpenMainUi += SayWhyPaused;
        pi.UiBuilder.OpenConfigUi += SayWhyPaused;
        framework.Update += OnUpdate;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        disposed = true;
        framework.Update -= OnUpdate;
        pi.UiBuilder.OpenMainUi -= SayWhyPaused;
        pi.UiBuilder.OpenConfigUi -= SayWhyPaused;
        standingByIpc.UnregisterFunc();
        core?.Dispose();
        core = null;
    }

    private Plugin Start() =>
        pi.Create<Plugin>() ?? throw new InvalidOperationException("EstateKeeper couldn't start. The Dalamud log has the details.");

#if !QA_BUILD
    private string? CheckOthers() =>
        InstanceGuard.StandByReason(
            pi.InternalName,
            pi.InstalledPlugins.Select(p => (p.InternalName, p.IsLoaded)),
            name => pi.GetIpcSubscriber<bool>(InstanceGuard.StandingByIpc(name)).InvokeFunc());
#endif

    private void OnUpdate(IFramework fw)
    {
        var now = Environment.TickCount64;
        if (now < nextCheck || starting || failed || disposed)
        {
            return;
        }

        nextCheck = now + InstanceGuard.CheckIntervalMs;
#if DEV_BUILD
        if (Dev.DevMode.CopyRequested && core is { } running)
        {
            core = null;
            running.Dispose();
            Dev.DevMode.CopyRealData(pi);
            Resume();
            return;
        }
#endif
#if !QA_BUILD
        var reason = CheckOthers();
        if (core is { } current && reason is not null)
        {
            core = null;
            pausedBecause = reason;
            current.Dispose();
            log.Information($"EstateKeeper paused: {reason}");
            Tell($"Paused. {reason}");
        }
        else if (core is null && reason is null)
        {
            pausedBecause = null;
            Resume();
        }
        else
        {
            pausedBecause = reason;
        }
#endif
    }

    private void Resume()
    {
        starting = true;
        pi.CreateAsync<Plugin>().ContinueWith(task => framework.RunOnFrameworkThread(() =>
        {
            starting = false;
            if (task.IsCompletedSuccessfully)
            {
                if (disposed)
                {
                    task.Result.Dispose();
                    return;
                }

                core = task.Result;
                log.Information($"{pi.Manifest.Name} is running.");
            }
            else
            {
                // Never retried in a loop: a plugin that fails to start stays off until it is reloaded.
                failed = true;
                pausedBecause = "EstateKeeper couldn't start again. Reload it in the plugin installer.";
                log.Error(task.Exception, "EstateKeeper couldn't start again.");
                Tell(pausedBecause);
            }
        }));
    }

    private void SayWhyPaused()
    {
        if (core is null && pausedBecause is not null)
        {
            Tell($"Paused. {pausedBecause}");
        }
    }

    private void Tell(string text) =>
        notifications.AddNotification(new Notification { Title = pi.Manifest.Name, Content = text, Type = NotificationType.Info });
}
