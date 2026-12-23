// Compiled only into QA and Dev builds, which are never published. See EstateKeeper.csproj.
#if TEST_COMMANDS
using System.Text.Json;
using Dalamud.Interface.Windowing;

namespace EstateKeeper.Qa;

/// <summary>Takes a command as it arrives over IPC and answers whether it was accepted. Shared by the QA and Dev builds.</summary>
internal static class QaCommandDesk
{
    /// <summary>IPC name suffix for the snapshot.</summary>
    public const string SnapshotSuffix = ".Qa.Snapshot";

    /// <summary>IPC name suffix for test commands to this build's own controls and windows.</summary>
    public const string CommandSuffix = ".Qa.Command";

    /// <summary>Carries out a command, or passes it to the control it names.</summary>
    /// <param name="json">The command.</param>
    /// <param name="window">Finds a window by its test name.</param>
    /// <param name="refuse">The build's own reason not to take it, or null.</param>
    /// <returns>JSON: accepted, seq and reason.</returns>
    public static string Run(string? json, Func<string, Window?> window, Func<QaCommandRequest, string?> refuse)
    {
        try
        {
            var request = QaCommandRequest.Parse(json ?? string.Empty);
            var (seq, refused) = refuse(request) is { } reason ? (0, reason) : Do(request, window);
            if (refused is null)
            {
                Plugin.Log.Information($"Test command {request.Op} {request.Id}");
            }

            return JsonSerializer.Serialize(new { accepted = refused is null, seq, reason = refused });
        }
        catch (JsonException)
        {
            return JsonSerializer.Serialize(new { accepted = false, seq = 0L, reason = "not a command" });
        }
    }

    private static (long Seq, string? Refused) Do(QaCommandRequest request, Func<string, Window?> window)
    {
        var commands = QaProbe.Commands;
        switch (request.Op)
        {
            case "background":
                if (request.On is not { } on)
                {
                    return (0, "say on or off");
                }

                commands.SetBackground(on);
                return (0, null);

            case "window":
                if (!commands.Background)
                {
                    return (0, "background mode is off");
                }

                if (window(request.Id ?? string.Empty) is not { } target)
                {
                    return (0, "no such window");
                }

                if (request.Width is null != request.Height is null
                    || request.Width is < QaWindows.MinSize or > QaWindows.MaxSize || request.Height is < QaWindows.MinSize or > QaWindows.MaxSize)
                {
                    return (0, $"give a width and a height from {QaWindows.MinSize} to {QaWindows.MaxSize}");
                }

                QaWindows.Place(target, request.Open, request.Width, request.Height);
                return (0, null);

            default:
                return commands.Queue(request.Op ?? string.Empty, request.Id ?? string.Empty, request.Text, request.Submit);
        }
    }
}
#endif
