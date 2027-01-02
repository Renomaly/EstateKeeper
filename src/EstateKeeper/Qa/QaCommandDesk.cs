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

#if QA_BUILD
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

#endif
    /// <summary>Carries out a command, or passes it to the control it names.</summary>
    /// <param name="json">The command.</param>
    /// <param name="window">Finds a window by its test name.</param>
    /// <param name="refuse">The build's own reason not to take it, or null.</param>
    /// <param name="open">Opens a page by name. Only the QA build has it.</param>
    /// <param name="pretend">Makes the build think something happened in the game, or says why not. Only the QA build has it.</param>
    /// <returns>JSON: accepted, seq and reason.</returns>
    public static string Run(string? json, Func<string, Window?> window, Func<QaCommandRequest, string?> refuse, Func<string, bool>? open = null,
        Func<QaCommandRequest, string?>? pretend = null)
    {
        try
        {
            var request = QaCommandRequest.Parse(json ?? string.Empty);
            var no = refuse(request);
#if QA_BUILD
            if (request.Op == "read" && no is null)
            {
                // Read only, so it needs no background mode. The page asked for now is in a later answer.
                var asked = QaStage.Ask();
                return JsonSerializer.Serialize(new { accepted = true, seq = 0L, reason = (string?)null, asked, page = QaStage.Page }, Json);
            }

#endif
            var (seq, refused) = no is null ? Do(request, window, open, pretend) : (0, no);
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

    private static (long Seq, string? Refused) Do(QaCommandRequest request, Func<string, Window?> window, Func<string, bool>? open, Func<QaCommandRequest, string?>? pretend)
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
                if (on && window("whats-new") is { } news)
                {
                    news.IsOpen = false; // It opened when the build loaded, over the page a test is about to check.
                }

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

#if QA_BUILD
            // The Dev build has none of these: there, a test only uses the controls it names (Dev/DevIpc.cs).
            case "page":
                if (!commands.Background)
                {
                    return (0, "background mode is off");
                }

                return (0, open?.Invoke(request.Page ?? string.Empty) == true ? null : "no such page");

            case "scale":
                return commands.Background ? (0, QaStage.SetScale(request.Scale)) : (0, "background mode is off");

            case "lottery" or "placard" or "garden" or "world" or "home" or "outfit":
                return (0, commands.Background ? pretend is null ? "not in this build" : pretend(request) : "background mode is off");

            case "click" or "rightclick" or "hover" or "drag" or "scroll" or "leave":
                return commands.QueuePointer(new QaCommand(0, request.Op, request.Id ?? string.Empty, request.Text, false, 0)
                {
                    Window = request.Window, Nth = request.Nth, X = request.X, Y = request.Y, Dx = request.Dx, Dy = request.Dy,
                });

#endif
            default:
                return commands.Queue(request.Op ?? string.Empty, request.Id ?? string.Empty, request.Text, request.Submit);
        }
    }
}
#endif
