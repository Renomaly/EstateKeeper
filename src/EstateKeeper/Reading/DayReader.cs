using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Chat;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace EstateKeeper.Reading;

/// <summary>Reads the day's counts and notices from the running game.</summary>
internal sealed unsafe class DayReader : IDayGame
{
    private const string MailWindow = "LetterList";
    private const string RetainersWindow = "RetainerList";

    // Finding it searches the game's code, so that waits until it's first asked for.
    private GameTimerReader? timers;

    public DayReader()
    {
        Plugin.ChatGui.LogMessage += OnLogMessage;
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, MailWindow, OnMail);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, RetainersWindow, OnRetainers);
    }

    /// <inheritdoc/>
    public event Action<uint>? Said;

    /// <inheritdoc/>
    public event Action<DayWindow>? Opened;

    /// <inheritdoc/>
    public bool Counts => UIState.Instance() != null && QuestManager.Instance() != null;

    /// <inheritdoc/>
    public int SocietyQuests
    {
        get
        {
            var finished = 0;
            foreach (ref readonly var quest in QuestManager.Instance()->DailyQuests)
            {
                finished += quest.QuestId != 0 && quest.IsCompleted ? 1 : 0;
            }

            return finished;
        }
    }

    /// <inheritdoc/>
    public bool TimersOpen => GameTimerReader.WindowOpen;

    /// <inheritdoc/>
    public (int[] Statuses, ulong[] Deadlines)? Notices => (timers ??= new()).ReadRaw();

    /// <inheritdoc/>
    public string DescribeNotices() => (timers ??= new()).Describe();

    /// <inheritdoc/>
    public bool RouletteDone(byte id) => UIState.Instance()->InstanceContent.IsRouletteComplete(id);

    public void Dispose()
    {
        Plugin.ChatGui.LogMessage -= OnLogMessage;
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostSetup, MailWindow, OnMail);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostSetup, RetainersWindow, OnRetainers);
    }

    private void OnLogMessage(ILogMessage message) => Said?.Invoke(message.LogMessageId);

    private void OnMail(AddonEvent type, AddonArgs args) => Opened?.Invoke(DayWindow.Mail);

    private void OnRetainers(AddonEvent type, AddonArgs args) => Opened?.Invoke(DayWindow.Retainers);
}
