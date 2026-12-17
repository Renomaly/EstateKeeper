using System.Numerics;
using Dalamud.Game.ClientState.Conditions;

namespace EstateKeeper.Shopping;

/// <summary>The game itself, for the shopping run: each member is the call the run used to make directly.</summary>
internal sealed class GameShopping : IShoppingGame, IDisposable
{
    public GameShopping()
    {
        Plugin.ChatGui.ChatMessage += OnChatMessage;
    }

    /// <inheritdoc/>
    public event Action<string>? ChatLine;

    /// <inheritdoc/>
    public long Now => Environment.TickCount64;

    /// <inheritdoc/>
    public void Print(string text, string tag) => Plugin.ChatGui.Print(text, tag);

    /// <inheritdoc/>
    public void PrintError(string text, string tag) => Plugin.ChatGui.PrintError(text, tag);

    /// <inheritdoc/>
    public bool IsLoggedIn => Plugin.ClientState.IsLoggedIn;

    /// <inheritdoc/>
    public bool PlayerLoaded => Plugin.PlayerState.IsLoaded;

    /// <inheritdoc/>
    public ulong ContentId => Plugin.PlayerState.ContentId;

    /// <inheritdoc/>
    public uint Territory => Plugin.ClientState.TerritoryType;

    /// <inheritdoc/>
    public Vector3? Position => Plugin.ObjectTable.LocalPlayer is { } me ? me.Position : null;

    /// <inheritdoc/>
    public string CurrentWorld =>
        Plugin.ObjectTable.LocalPlayer is { } player && player.CurrentWorld.IsValid ? player.CurrentWorld.Value.Name.ToString() : string.Empty;

    /// <inheritdoc/>
    public string HomeWorld =>
        Plugin.ObjectTable.LocalPlayer is { } player && player.HomeWorld.IsValid ? player.HomeWorld.Value.Name.ToString() : string.Empty;

    /// <inheritdoc/>
    public bool InCombat => Plugin.Condition[ConditionFlag.InCombat];

    /// <inheritdoc/>
    public bool InDuty => Plugin.Condition[ConditionFlag.BoundByDuty] || Plugin.Condition[ConditionFlag.BoundByDuty56] || Plugin.Condition[ConditionFlag.BoundByDuty95];

    /// <inheritdoc/>
    public bool BetweenAreasOrCasting =>
        Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BetweenAreas51] || Plugin.Condition[ConditionFlag.Casting];

    /// <inheritdoc/>
    public bool AtSummoningBell => Plugin.Condition[ConditionFlag.OccupiedSummoningBell];

    /// <inheritdoc/>
    public void Dispose() => Plugin.ChatGui.ChatMessage -= OnChatMessage;

    private void OnChatMessage(Dalamud.Game.Chat.IHandleableChatMessage message) => ChatLine?.Invoke(message.Message.TextValue);
}
