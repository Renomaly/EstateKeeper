using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using EstateKeeper.Windows;

namespace EstateKeeper;

/// <summary>Entry point loaded by Dalamud.</summary>
public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/estate";

    private readonly WindowSystem windowSystem = new("EstateKeeper");
    private readonly MainWindow mainWindow;
    private readonly ConfigWindow configWindow;
    private readonly DeadlineNotifier notifier;
    private ulong lastObservedContentId;

    /// <summary>Initializes a new instance of the <see cref="Plugin"/> class.</summary>
    public Plugin()
    {
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Store = new EstateStore(PluginInterface.GetPluginConfigDirectory());
        notifier = new DeadlineNotifier(Store, Configuration);
        Fonts = new Fonts();

        mainWindow = new MainWindow(this);
        configWindow = new ConfigWindow(this);
        windowSystem.AddWindow(mainWindow);
        windowSystem.AddWindow(configWindow);

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open EstateKeeper. Use \"/estate config\" for settings.",
        });

        PluginInterface.UiBuilder.Draw += windowSystem.Draw;
        PluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;
        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
        Framework.Update += OnFrameworkUpdate;
        ClientState.Logout += OnLogout;
    }

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static INotificationManager NotificationManager { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    internal Configuration Configuration { get; }

    internal EstateStore Store { get; }

    internal Fonts Fonts { get; }

    /// <inheritdoc/>
    public void Dispose()
    {
        Framework.Update -= OnFrameworkUpdate;
        ClientState.Logout -= OnLogout;
        PluginInterface.UiBuilder.Draw -= windowSystem.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        CommandManager.RemoveHandler(CommandName);
        windowSystem.RemoveAllWindows();
        Fonts.Dispose();
        Store.Save();
    }

    internal void SaveConfiguration() => PluginInterface.SavePluginConfig(Configuration);

    internal void ToggleMainUi() => mainWindow.Toggle();

    internal void ToggleConfigUi() => configWindow.Toggle();

    private void OnCommand(string command, string args)
    {
        if (args.Trim().Equals("config", StringComparison.OrdinalIgnoreCase))
        {
            ToggleConfigUi();
        }
        else
        {
            ToggleMainUi();
        }
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        var now = DateTimeOffset.UtcNow;
        ObserveCurrentCharacter(now);
        notifier.Tick(now);
    }

    private void ObserveCurrentCharacter(DateTimeOffset now)
    {
        if (!PlayerState.IsLoaded || PlayerState.ContentId == 0 || PlayerState.ContentId == lastObservedContentId)
        {
            return;
        }

        var homeWorld = PlayerState.HomeWorld;
        var worldName = homeWorld.IsValid ? homeWorld.Value.Name.ToString() : string.Empty;
        Store.Characters.Observe(PlayerState.ContentId, PlayerState.CharacterName, homeWorld.RowId, worldName, now);
        lastObservedContentId = PlayerState.ContentId;
        Store.Save();
    }

    private void OnLogout(int type, int code) => lastObservedContentId = 0;
}
