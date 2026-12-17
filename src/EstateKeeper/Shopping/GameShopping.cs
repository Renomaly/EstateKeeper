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
    public void Dispose() => Plugin.ChatGui.ChatMessage -= OnChatMessage;

    private void OnChatMessage(Dalamud.Game.Chat.IHandleableChatMessage message) => ChatLine?.Invoke(message.Message.TextValue);
}
