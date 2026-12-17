namespace EstateKeeper.Core.Instances;

/// <summary>Which copy of EstateKeeper a build is. A higher kind wins when two are loaded.</summary>
public enum InstanceKind
{
    /// <summary>The published plugin (testing or stable channel).</summary>
    Published = 1,

    /// <summary>A private developer build, loaded as a Dalamud dev plugin.</summary>
    Developer = 2,

    /// <summary>The isolated QA test build.</summary>
    Qa = 3,
}

/// <summary>
/// Keeps only one copy of EstateKeeper active. Dalamud lets plugins with different internal names load side by side and
/// only logs a warning for a duplicate assembly, so two copies would both poll prices, raise alerts and show windows.
/// <para>
/// Rule: a copy stands by while a higher kind is loaded. A higher kind also stands by while a lower kind is loaded that
/// hasn't confirmed it is standing by (for example a published build from before this guard existed), so two never run
/// at once even during the switch.
/// </para>
/// </summary>
public static class InstanceGuard
{
    /// <summary>The published plugin's internal name; the other copies add a suffix to it.</summary>
    public const string BaseName = "EstateKeeper";

    /// <summary>How often each copy re-checks, in milliseconds.</summary>
    public const int CheckIntervalMs = 1_000;

    /// <summary>The name of the IPC function each copy registers to say whether it is standing by.</summary>
    /// <param name="internalName">The copy's internal name.</param>
    /// <returns>The IPC name.</returns>
    public static string StandingByIpc(string internalName) => internalName + ".Instance.StandingBy";

    /// <summary>Gets which EstateKeeper copy an internal name belongs to, or null for any other plugin.</summary>
    /// <param name="internalName">A plugin's internal name.</param>
    /// <returns>The kind, or null.</returns>
    public static InstanceKind? KindOf(string? internalName)
    {
        if (internalName is null || !internalName.StartsWith(BaseName, StringComparison.Ordinal))
        {
            return null;
        }

        // Compared by suffix so the published build never carries the other copies' full names.
        return internalName[BaseName.Length..] switch
        {
            "" => InstanceKind.Published,
            "Dev" => InstanceKind.Developer,
            "QA" => InstanceKind.Qa,
            _ => null,
        };
    }

    /// <summary>A name people recognise, for messages.</summary>
    /// <param name="kind">The copy.</param>
    /// <returns>The display name.</returns>
    public static string DisplayName(InstanceKind kind) => kind switch
    {
        InstanceKind.Developer => "EstateKeeper Dev",
        InstanceKind.Qa => "the EstateKeeper QA build",
        _ => "the installed EstateKeeper",
    };

    /// <summary>Decides whether this copy should stand by.</summary>
    /// <param name="self">This copy's internal name.</param>
    /// <param name="plugins">Every installed plugin's internal name and whether it is loaded.</param>
    /// <param name="isStandingBy">Asks another copy whether it is standing by; false when it can't answer.</param>
    /// <returns>Why this copy should stand by, or null when it may run.</returns>
    public static string? StandByReason(string self, IEnumerable<(string InternalName, bool IsLoaded)> plugins, Func<string, bool> isStandingBy)
    {
        ArgumentNullException.ThrowIfNull(plugins);
        ArgumentNullException.ThrowIfNull(isStandingBy);
        var mine = KindOf(self) ?? throw new ArgumentException($"'{self}' is not an EstateKeeper copy", nameof(self));
        string? reason = null;
        foreach (var (name, loaded) in plugins)
        {
            if (!loaded || string.Equals(name, self, StringComparison.Ordinal) || KindOf(name) is not { } other)
            {
                continue;
            }

            if (other > mine)
            {
                return $"{DisplayName(other)} is running, so this copy is paused. Turn {DisplayName(other)} off to use this one.";
            }

            if (other < mine && !SafeAsk(isStandingBy, name))
            {
                reason ??= $"{DisplayName(other)} is still running and hasn't stepped aside. Turn it off in the plugin installer to use {DisplayName(mine)}.";
            }
        }

        return reason;
    }

    private static bool SafeAsk(Func<string, bool> isStandingBy, string name)
    {
        try
        {
            return isStandingBy(name);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
