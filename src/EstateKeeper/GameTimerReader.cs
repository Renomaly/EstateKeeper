using EstateKeeper.Core.Estates;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace EstateKeeper;

/// <summary>
/// Reads the estate demolition notice the game keeps for its Timers window (Duty > Timers), so EstateKeeper can use the
/// game's own date instead of its count. Read-only. The two field offsets inside the game's ContentsTimer agent are found
/// by signature at load; if a game update moves them, or they fail a sanity check, reading switches itself off and
/// EstateKeeper falls back to counting visits.
/// </summary>
internal sealed unsafe class GameTimerReader
{
    // Signatures and slot layout from LlamaLibrary's AgentContentsInfo (https://github.com/nt153133/__LlamaLibrary),
    // MIT licence, Copyright (c) 2022 nt153133.
    // add rcx, <status array offset> / lea r14, [rbx + <deadline array offset>] in the agent's estate loop.
    private const string StatusSignature = "48 81 C1 ?? ?? ?? ?? 41 8B FC 66 0F 6F 05 ?? ?? ?? ?? 41 BC ?? ?? ?? ??";
    private const string DeadlineSignature = "4C 8D B3 ?? ?? ?? ?? 48 2B CE B8 ?? ?? ?? ?? F3 0F 7F 45 ?? 48 81 C1 ?? ?? ?? ?? 41 8B FC 66 0F 6F 05 ?? ?? ?? ?? 41 BC ?? ?? ?? ??";
    private const int AgentSize = 0x1820;
    private const string TimersWindow = "ContentsInfo";

    private readonly int statusOffset;
    private readonly int deadlineOffset;

    public GameTimerReader()
    {
        try
        {
            if (Plugin.SigScanner.TryScanText(StatusSignature, out var status) && Plugin.SigScanner.TryScanText(DeadlineSignature, out var deadline))
            {
                statusOffset = *(int*)(status + 3);
                deadlineOffset = *(int*)(deadline + 3);
                var statusEnd = statusOffset + (GameNoticeDecoder.Slots * sizeof(int));
                var deadlineEnd = deadlineOffset + (GameNoticeDecoder.Slots * sizeof(ulong));
                Available = statusOffset >= 0x28 && deadlineOffset >= 0x28 && statusEnd <= AgentSize && deadlineEnd <= AgentSize
                    && (statusEnd <= deadlineOffset || deadlineEnd <= statusOffset);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Couldn't find the game's demolition timer data.");
        }

        Problem = Available ? null : "The game's demolition timer data wasn't found in this game version, so EstateKeeper counts visits instead.";
        if (!Available)
        {
            Plugin.Log.Information(Problem!);
        }
    }

    /// <summary>Gets a value indicating whether the game's timers can be read.</summary>
    public bool Available { get; }

    /// <summary>Gets why reading is off, if it is.</summary>
    public string? Problem { get; }

    /// <summary>Gets a value indicating whether the Timers window is open.</summary>
    public static bool WindowOpen
    {
        get
        {
            var addon = Plugin.GameGui.GetAddonByName(TimersWindow);
            return addon.Address != nint.Zero && ((AtkUnitBase*)addon.Address)->IsVisible;
        }
    }

    /// <summary>Reads the raw estate slots, or null when unavailable.</summary>
    public (int[] Statuses, ulong[] Deadlines)? ReadRaw()
    {
        if (!Available)
        {
            return null;
        }

        var module = AgentModule.Instance();
        if (module == null)
        {
            return null;
        }

        var agent = (byte*)module->GetAgentByInternalId(AgentId.ContentsTimer);
        if (agent == null)
        {
            return null;
        }

        var statuses = new int[GameNoticeDecoder.Slots];
        var deadlines = new ulong[GameNoticeDecoder.Slots];
        for (var i = 0; i < GameNoticeDecoder.Slots; i++)
        {
            statuses[i] = *(int*)(agent + statusOffset + (i * sizeof(int)));
            deadlines[i] = *(ulong*)(agent + deadlineOffset + (i * sizeof(ulong)));
        }

        return (statuses, deadlines);
    }

    /// <summary>Reads the personal and Free Company notices for the logged-in character.</summary>
    public IReadOnlyList<GameNotice> Read() =>
        ReadRaw() is { } raw ? GameNoticeDecoder.Decode(raw.Statuses, raw.Deadlines, WindowOpen) : [];

    /// <summary>Describes the raw data for the /estate timers check.</summary>
    public string Describe()
    {
        if (!Available)
        {
            return Problem ?? "Unavailable.";
        }

        if (ReadRaw() is not { } raw)
        {
            return "The Timers data isn't loaded right now.";
        }

        var slots = Enumerable.Range(0, GameNoticeDecoder.Slots).Select(i =>
            $"slot {i}: status {raw.Statuses[i]}, deadline {raw.Deadlines[i]}"
            + (raw.Statuses[i] == GameNoticeDecoder.ScheduledStatus && raw.Deadlines[i] is > 0 and < 253402300799UL
                ? $" ({DateTimeOffset.FromUnixTimeSeconds((long)raw.Deadlines[i]).ToLocalTime():d MMM HH:mm})"
                : string.Empty));
        return $"Offsets 0x{statusOffset:X}/0x{deadlineOffset:X}, Timers window {(WindowOpen ? "open" : "closed")}. " + string.Join("; ", slots);
    }
}
